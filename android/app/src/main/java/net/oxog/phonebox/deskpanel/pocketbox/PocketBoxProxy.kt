package net.oxog.phonebox.deskpanel.pocketbox

import android.content.Context
import android.graphics.Bitmap
import android.os.SystemClock
import android.util.Base64
import com.google.zxing.BarcodeFormat
import com.google.zxing.qrcode.QRCodeWriter
import io.netty.util.NetUtil
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.Socket
import java.net.URL
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

object PocketBoxProxy {
    const val DEFAULT_PORT = 10808
    private const val LOOPBACK = "127.0.0.1"
    private const val DEFAULT_SOURCE = "127.0.0.1:12334"
    private const val PREFS = "pocketbox-proxy"
    private const val PROBE_BYTES = 1_048_576
    private const val IP_TTL_MS = 300_000L
    private const val IP_RETRY_MS = 60_000L

    private data class Settings(val revision: String = "", val enabled: Boolean = false,
                                val address: String = LOOPBACK, val port: Int = DEFAULT_PORT,
                                val mode: String = "direct", val source: String = DEFAULT_SOURCE, val sourceProtocol: String = "socks5") {
        fun upstream(): ProxyListener.Upstream? =
            if (mode == "upstream") sourceAddress(source)?.let { ProxyListener.Upstream(it, sourceProtocol == "http") } else null
    }
    private data class State(val phase: String = "off", val error: String? = null, val bound: Settings? = null,
                             val network: DeviceStatus.LanAddress? = null, val sourceOnLan: Boolean = false)

    private val worker = Executors.newSingleThreadScheduledExecutor { task -> Thread(task, "pocketbox-proxy").apply { isDaemon = true } }
    private val tester = Executors.newSingleThreadExecutor { task -> Thread(task, "pocketbox-speed-test").apply { isDaemon = true } }
    private val testing = AtomicBoolean()
    @Volatile private var diagnostic = JSONObject()
    @Volatile private var publicIp = JSONObject()
    @Volatile private var checkingIp = false
    private var nextIpCheckAt = 0L
    @Volatile private var settings = Settings()
    @Volatile private var state = State()
    @Volatile private var profiles: ProxyProfiles? = null
    @Volatile private var listener: ProxyListener? = null
    private var timer: ScheduledFuture<*>? = null
    private var checkpointsAt = 0L

    @Synchronized fun initialize(context: Context) {
        if (profiles != null) return
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        settings = Settings(prefs.getString("revision", "").orEmpty(), prefs.getBoolean("enabled", false),
            prefs.getString("address", LOOPBACK) ?: LOOPBACK, prefs.getInt("port", DEFAULT_PORT),
            prefs.getString("mode", null) ?: if (prefs.contains("revision")) "upstream" else "direct",
            prefs.getString("source", DEFAULT_SOURCE) ?: DEFAULT_SOURCE, prefs.getString("sourceProtocol", "socks5") ?: "socks5")
        profiles = ProxyProfiles(context.applicationContext)
    }

    @Synchronized fun configure(context: Context, command: JSONObject): Boolean {
        initialize(context)
        val next = Settings(command.optString("revision"), command.optBoolean("proxyEnabled"),
            command.optString("address", LOOPBACK), command.optInt("port", DEFAULT_PORT),
            command.optString("mode", "upstream"), command.optString("source", DEFAULT_SOURCE), command.optString("sourceProtocol", "socks5"))
        if (next.revision.isBlank() || ipv4(next.address) == null || next.port !in 1024..65535 ||
            next.port in setOf(8765, 8790) || next.mode !in setOf("direct", "upstream") ||
            next.mode == "upstream" && (next.sourceProtocol !in setOf("socks5", "http") || next.upstream() == null ||
                next.source == next.address + ":" + next.port)) return false
        if (next == settings) return true
        if (next.enabled && !StorageReserve.canWrite(DeviceStatus.availableBytes(context), 8192, 0)) return false
        val saved = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
            .putString("revision", next.revision).putBoolean("enabled", next.enabled)
            .putString("address", next.address).putInt("port", next.port).putString("mode", next.mode)
            .putString("source", next.source).putString("sourceProtocol", next.sourceProtocol).commit()
        if (!saved) return false
        val old = settings
        settings = next
        if (old.copy(revision = next.revision) != next) {
            closeListener()
            diagnostic = JSONObject()
        }
        if (old.mode != next.mode || old.source != next.source || old.sourceProtocol != next.sourceProtocol) {
            publicIp = JSONObject()
            nextIpCheckAt = 0
        }
        if (timer != null) worker.execute { checkListener() }
        return true
    }

    @Synchronized fun open(context: Context) {
        initialize(context)
        if (timer == null) timer = worker.scheduleWithFixedDelay({
            try { checkListener() } catch (_: Exception) {
                synchronized(this) { closeListener(); if (timer != null) state = State("error", "The proxy could not start.") }
            }
        }, 0, 4, TimeUnit.SECONDS)
    }

    @Synchronized fun close() {
        timer?.cancel(false)
        timer = null
        closeListener()
        worker.execute { profiles?.checkpoint() }
    }

    @Synchronized private fun closeListener() {
        state = State()
        listener?.close()
        listener = null
    }

    private fun checkListener() {
        val next = settings
        synchronized(this) {
            if (timer == null || !next.enabled) { closeListener(); return }
        }
        val loopback = next.address == LOOPBACK
        val addresses = DeviceStatus.lanAddresses()
        val network = addresses.firstOrNull { it.address.hostAddress == next.address }
        val source = next.upstream()
        val upstream = source?.address
        val sourceOnLan = upstream?.address?.isLoopbackAddress == true && !loopback &&
            addresses.any { connects(InetSocketAddress(it.address, upstream.port)) }
        val problem = when {
            !loopback && network == null ->
                "The selected phone address is unavailable. Check the hotspot or choose another address."
            next.mode == "upstream" && upstream == null -> "Choose a valid source proxy endpoint."
            upstream != null && upstream.port == next.port && upstream.address.hostAddress == next.address ->
                "The source proxy and listener need different endpoints."
            upstream != null && addresses.any { it.address == upstream.address } ->
                "Use the source proxy's loopback address when it runs on this phone."
            upstream?.address?.isLoopbackAddress == true && !connects(upstream) -> "Waiting for the source proxy at " + next.source + "."
            else -> null
        }

        val accounts = synchronized(this) {
            if (timer == null || next !== settings) return
            if (problem != null) {
                closeListener()
                state = State("waiting", problem)
                null
            } else if (listener?.running != true || state.network != network) {
                closeListener()
                state = State("starting")
                profiles
            } else {
                if (state.sourceOnLan != sourceOnLan) state = state.copy(sourceOnLan = sourceOnLan)
                null
            }
        }
        if (accounts != null) {
            val created = ProxyListener(accounts, source) { peer -> if (loopback) peer.isLoopbackAddress else network?.contains(peer) == true }
            val bound = runCatching { created.start(InetSocketAddress(next.address, next.port)) }.isSuccess
            synchronized(this) {
                if (timer == null || next !== settings) created.close()
                else if (bound) {
                    listener = created
                    state = State("running", bound = next, network = network, sourceOnLan = sourceOnLan)
                } else {
                    created.close()
                    state = State("error", "Could not listen on " + next.address + ":" + next.port + ". Check for a port conflict.")
                }
            }
        }
        val now = SystemClock.elapsedRealtime()
        if (now - checkpointsAt >= 30_000) {
            profiles?.checkpoint()
            checkpointsAt = now
        }
    }

    fun snapshot(context: Context): JSONObject {
        initialize(context)
        val observed = state
        val chosen = settings
        return JSONObject().put("state", observed.phase).put("running", observed.bound != null && listener?.running == true)
            .put("enabled", chosen.enabled).put("address", chosen.address).put("port", chosen.port)
            .put("mode", chosen.mode).put("source", chosen.source).put("sourceProtocol", chosen.sourceProtocol)
            .put("endpoint", observed.bound?.let { it.address + ":" + it.port } ?: JSONObject.NULL)
            .put("sourceOnLan", observed.sourceOnLan)
            .put("error", observed.error ?: JSONObject.NULL).put("profiles", profiles?.snapshot() ?: JSONArray())
            .put("diagnostic", diagnostic).put("testing", testing.get())
            .put("publicIp", publicIp).put("checkingIp", checkingIp)
    }

    fun action(context: Context, operation: String, argument: String): JSONObject = try {
        initialize(context)
        when (operation) {
            "enroll" -> enroll(argument)
            "revoke" -> {
                require(argument.matches(Regex("pb-[A-Za-z0-9_-]{12}"))) { "Invalid proxy device." }
                check(profiles?.remove(argument) == true) { "Could not save the device change." }
                listener?.revoke(argument)
                JSONObject().put("ok", true)
            }
            "test" -> {
                val tested = settings
                if (testing.compareAndSet(false, true)) tester.execute {
                    try {
                        val result = runCatching { measure(tested) }.getOrElse {
                            JSONObject().put("error", "The selected route could not complete the test.").put("sampledAt", System.currentTimeMillis())
                        }
                        if (settings == tested) diagnostic = result
                    } finally { testing.set(false) }
                }
                JSONObject().put("ok", true)
            }
            "ip" -> {
                checkPublicIp()
                JSONObject().put("ok", true)
            }
            else -> JSONObject().put("error", "Unknown proxy action.")
        }
    } catch (failure: IllegalArgumentException) { JSONObject().put("error", failure.message ?: "Invalid proxy request.") }
      catch (failure: IllegalStateException) { JSONObject().put("error", failure.message ?: "The proxy action failed.") }
      catch (_: Exception) { JSONObject().put("error", "The proxy action failed.") }

    @Synchronized private fun enroll(label: String): JSONObject {
        val bound = state.bound
        check(listener?.running == true && bound != null) { "Start the authenticated proxy from the laptop's General settings." }
        val credential = checkNotNull(profiles).add(label)
        val endpoint = bound.address + ":" + bound.port
        val authority = credential.username + ":" + credential.password + "@" + endpoint
        val uri = "socks5://" + authority
        val httpUri = "http://" + authority
        return JSONObject().put("endpoint", endpoint).put("username", credential.username)
            .put("password", credential.password).put("uri", uri).put("qr", qrCode(uri))
            .put("httpUri", httpUri).put("httpQr", qrCode(httpUri))
    }

    private fun qrCode(uri: String): String {
        val size = 256
        val matrix = QRCodeWriter().encode(uri, BarcodeFormat.QR_CODE, size, size)
        val pixels = IntArray(size * size) { index -> if (matrix.get(index % size, index / size)) 0xff000000.toInt() else -1 }
        val bitmap = Bitmap.createBitmap(pixels, size, size, Bitmap.Config.ARGB_8888)
        return try {
            val png = ByteArrayOutputStream()
            bitmap.compress(Bitmap.CompressFormat.PNG, 100, png)
            "data:image/png;base64," + Base64.encodeToString(png.toByteArray(), Base64.NO_WRAP)
        } finally { bitmap.recycle() }
    }

    private fun connects(address: InetSocketAddress) = runCatching {
        Socket().use { socket -> socket.connect(address, 300) }
        true
    }.getOrDefault(false)

    private fun ipv4(address: String): InetAddress? {
        val bytes = address.split('.').mapNotNull(String::toIntOrNull)
        if (bytes.size != 4 || bytes.any { it !in 0..255 } || bytes.joinToString(".") != address ||
            bytes[0] !in 1..223 || bytes[0] == 127 && address != LOOPBACK) return null
        return InetAddress.getByAddress(ByteArray(4) { bytes[it].toByte() })
    }

    private fun sourceAddress(value: String): InetSocketAddress? {
        val split = value.split(':', limit = 3)
        if (split.size != 2) return null
        val host = ipv4(split[0]) ?: return null
        val port = split[1].toIntOrNull() ?: return null
        return if (port in 1..65535 && port.toString() == split[1]) InetSocketAddress(host, port) else null
    }

    @Synchronized private fun checkPublicIp() {
        if (checkingIp || SystemClock.elapsedRealtime() < nextIpCheckAt) return
        val chosen = settings
        checkingIp = true
        tester.execute {
            val result = runCatching { fetchPublicIp(chosen) }.getOrElse {
                JSONObject().put("error", "Public IP lookup unavailable.").put("sampledAt", System.currentTimeMillis())
            }
            synchronized(this) {
                val current = settings
                if (current.mode == chosen.mode && current.source == chosen.source && current.sourceProtocol == chosen.sourceProtocol) {
                    publicIp = result
                    nextIpCheckAt = SystemClock.elapsedRealtime() + if (result.has("ip")) IP_TTL_MS else IP_RETRY_MS
                }
                checkingIp = false
            }
        }
    }

    private fun fetchPublicIp(route: Settings): JSONObject {
        val response = routeConnection(URL("https://www.cloudflare.com/cdn-cgi/trace"), route)
        val started = SystemClock.elapsedRealtime()
        try {
            check(response.responseCode == 200)
            val bytes = ByteArray(4097)
            var length = 0
            response.inputStream.use { input ->
                while (length < bytes.size) {
                    check(SystemClock.elapsedRealtime() - started < 10_000)
                    val count = input.read(bytes, length, bytes.size - length)
                    if (count < 0) break
                    length += count
                }
            }
            check(length < bytes.size)
            val fields = String(bytes, 0, length, Charsets.UTF_8).lineSequence()
            var ip = ""
            var country = ""
            for (line in fields) {
                if (line.startsWith("ip=")) ip = line.substring(3).trim()
                if (line.startsWith("loc=")) country = line.substring(4).trim()
            }
            check(NetUtil.isValidIpV4Address(ip) || NetUtil.isValidIpV6Address(ip))
            return JSONObject().put("ip", ip).put("countryCode", country.takeIf { it.matches(Regex("[A-Z]{2}")) && it != "XX" })
                .put("sampledAt", System.currentTimeMillis())
        } finally { response.disconnect() }
    }

    private fun routeConnection(url: URL, route: Settings): HttpURLConnection {
        val source = route.upstream()
        check(route.mode == "direct" || source != null)
        val proxy = if (source == null) Proxy.NO_PROXY else Proxy(if (source.http) Proxy.Type.HTTP else Proxy.Type.SOCKS, source.address)
        return (url.openConnection(proxy) as HttpURLConnection).apply {
            setRequestProperty("Accept-Encoding", "identity")
            useCaches = false
            connectTimeout = 4000
            readTimeout = 3000
            instanceFollowRedirects = false
        }
    }

    private fun measure(route: Settings): JSONObject {
        val start = SystemClock.elapsedRealtime()
        val url = URL("https://speed.cloudflare.com/__down?bytes=" + PROBE_BYTES)
        val response = routeConnection(url, route)
        try {
            check(response.responseCode == 200)
            val firstByteAt: Long
            response.inputStream.use { input ->
                check(input.read() >= 0)
                firstByteAt = SystemClock.elapsedRealtime()
                var remaining = PROBE_BYTES - 1
                val buffer = ByteArray(16384)
                while (remaining > 0) {
                    check(SystemClock.elapsedRealtime() - start < 12_000)
                    val read = input.read(buffer, 0, minOf(buffer.size, remaining))
                    check(read > 0)
                    remaining -= read
                }
            }
            val elapsed = (SystemClock.elapsedRealtime() - firstByteAt).coerceAtLeast(1)
            return JSONObject().put("sampledAt", System.currentTimeMillis()).put("latencyMs", firstByteAt - start)
                .put("downloadMbps", PROBE_BYTES * 0.008 / elapsed).put("bytes", PROBE_BYTES)
                .put("source", if (route.mode == "direct") "Phone internet" else "Upstream proxy")
        } finally { response.disconnect() }
    }
}

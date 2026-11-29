package net.oxog.phonebox.deskpanel.pocketbox

import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.Handler
import android.os.Looper
import net.oxog.phonebox.deskpanel.AgentLink
import org.json.JSONObject
import java.io.ByteArrayInputStream
import java.io.FilterInputStream
import net.oxog.phonebox.deskpanel.pocketbox.http.NativeChannel
import java.net.HttpURLConnection
import java.net.URL
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.atomic.AtomicLong

/** Runtime health and input settings; Activity lifetime never owns the listener. */
object PocketBoxRuntime {
    const val PORT = 8790
    const val PREFS = "pocketbox"
    data class Guard(val enabled: Boolean = false, val height: Float = 0.2f, val holdMs: Int = 3000)
    @Volatile var guard = Guard()
        private set
    @Volatile private var server: PocketBoxServer? = null
    @Volatile private var phase = "stopped"
    @Volatile private var error: String? = null
    @Volatile private var requestedOverride: Boolean? = null
    private val observers = CopyOnWriteArrayList<() -> Unit>()
    private var initialized = false
    private val guardWrites = Any()
    private val guardRevision = AtomicLong()
    private fun changed() { observers.forEach { callback -> runCatching { callback() } } }
    fun observe(callback: () -> Unit) { observers.add(callback) }
    fun forget(callback: () -> Unit) { observers.remove(callback) }
    @Synchronized fun initialize(context: Context) {
        if (initialized) return
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        guard = runCatching { Guard(prefs.getBoolean("guard", false),
            prefs.getFloat("height", 0.2f).coerceIn(0.01f, 0.9f), prefs.getInt("holdMs", 3000).coerceIn(1000, 10000)) }
            .getOrDefault(Guard())
        initialized = true
    }
    fun requested(context: Context) = requestedOverride ?: context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getBoolean("enabled", false)
    fun isRunning() = server?.isRunning() == true
    fun begin() { error = null; phase = "starting"; changed() }
    fun ready(value: PocketBoxServer) { server = value; phase = "running"; error = null; changed() }
    fun ended(problem: String? = null) {
        server = null
        if (problem != null) error = problem
        phase = if (error == null) "stopped" else "error"
        changed()
    }
    @Synchronized fun start(context: Context) {
        initialize(context)
        if (isRunning() || phase == "starting" || phase == "stopping") return
        requestedOverride = true
        begin()
        Thread({
            if (requestedOverride != true) return@Thread
            if (!StorageReserve.canWrite(DeviceStatus.availableBytes(context), 16384, 0)) {
                requestedOverride = false
                ended("At least 3 GiB free internal storage plus settings space is required.")
                return@Thread
            }
            if (!context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putBoolean("enabled", true).commit()) {
                requestedOverride = false; ended("Could not save the server setting."); return@Thread
            }
            if (requestedOverride != true) {
                context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putBoolean("enabled", false).commit()
                return@Thread
            }
            try {
                val intent = Intent(context, PocketBoxService::class.java)
                if (Build.VERSION.SDK_INT >= 26) context.startForegroundService(intent) else context.startService(intent)
            } catch (_: Exception) {
                requestedOverride = false
                context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putBoolean("enabled", false).commit()
                ended("Android could not start the foreground service.")
            }
        }, "pocketbox-start").start()
    }
    @Synchronized fun stop(context: Context) {
        requestedOverride = false; error = null; phase = "stopping"; changed()
        Thread({
            val saved = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putBoolean("enabled", false).commit()
            if (!saved) error = "The service stopped, but its setting could not be saved."
            context.stopService(Intent(context, PocketBoxService::class.java))
            if (!isRunning()) ended()
        }, "pocketbox-stop").start()
    }
    fun stopAfterReply(context: Context) { Handler(Looper.getMainLooper()).post { stop(context) } }
    fun setGuard(context: Context, enabled: Boolean, height: Float, holdMs: Int): String? {
        if (!height.isFinite() || height !in 0.01f.. 0.9f || holdMs !in 1000..10000) return "Invalid touch protection settings."
        val next = Guard(enabled, height, holdMs)
        val revision = guardRevision.incrementAndGet()
        // Disable first; an older HTTP write must never re-enable an emergency unlock.
        if (!enabled) { guard = next; changed() }
        fun save(): String? = synchronized(guardWrites) {
            if (revision != guardRevision.get()) return@synchronized "Settings changed; reload the current values."
            if (enabled && !StorageReserve.canWrite(DeviceStatus.availableBytes(context), 16384, 0))
                return@synchronized "Storage reserve prevents saving settings."
            val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            val saved = prefs.edit().putBoolean("guard", enabled).putFloat("height", height).putInt("holdMs", holdMs).commit()
            if (revision != guardRevision.get()) {
                val current = guard
                prefs.edit().putBoolean("guard", current.enabled).putFloat("height", current.height).putInt("holdMs", current.holdMs).commit()
                return@synchronized "Settings changed while saving; reload."
            }
            if (!saved) return@synchronized "Setting could not be saved; a disabled guard stays off for this session."
            guard = next; changed()
            null
        }
        if (Looper.myLooper() == Looper.getMainLooper()) {
            Thread({ save()?.let { error = it; changed() } }, "pocketbox-guard").start()
            return null
        }
        return save()
    }
    fun pairingCode(): JSONObject? = server?.pairingCode()
    fun status(context: Context, checkpoint: Boolean = false): JSONObject {
        initialize(context)
        val g = guard
        return JSONObject().put("service", JSONObject().put("state", if (phase == "running" && !isRunning()) "error" else phase)
            .put("running", isRunning()).put("requested", requested(context))
            .put("error", error ?: JSONObject.NULL).put("port", PORT).put("lanEnabled", false))
            .put("device", DeviceStatus.read(context))
            .put("proxy", PocketBoxProxy.snapshot(context))
            .put("plan", MobilePlan.status(context, checkpoint))
            .put("touchGuard", JSONObject().put("enabled", g.enabled).put("height", g.height).put("holdMs", g.holdMs))
    }
    /** Authenticated HTTP adapter preserves the existing asset origin and localStorage. */
    fun localRequest(method: String, target: String, payload: ByteArray = ByteArray(0)): AgentLink.Reply? {
        val current = server ?: return null
        if (!current.isRunning() || !target.startsWith("/") || target.startsWith("//") || target.length > 16300) return null
        return try {
            val connection = URL("http://127.0.0.1:" + PORT + target).openConnection() as HttpURLConnection
            connection.requestMethod = method
            connection.instanceFollowRedirects = false
            connection.connectTimeout = 800; connection.readTimeout = 35000
            val channel = current.nativeChannel()
            val nonce = channel.nonce()
            connection.setRequestProperty("X-PocketBox-Nonce", nonce)
            connection.setRequestProperty("X-PocketBox-Request-Mac", channel.requestMac(method, target, nonce, payload))
            if (payload.isNotEmpty()) {
                connection.doOutput = true
                connection.setRequestProperty("Content-Type", "application/json")
                connection.setFixedLengthStreamingMode(payload.size)
                connection.outputStream.use { it.write(payload) }
            }
            val code = connection.responseCode
            if (!channel.validResponse(method, target, nonce, code, connection.getHeaderField("X-PocketBox-Response-Mac"))) {
                connection.disconnect()
                throw java.io.IOException("Local server identity could not be verified")
            }
            val body = (if (code >= 400) connection.errorStream else connection.inputStream)
                ?: ByteArrayInputStream(ByteArray(0))
            val stream = object : FilterInputStream(body) {
                override fun close() { try { super.close() } finally { connection.disconnect() } }
            }
            AgentLink.Reply(code, connection.contentType, stream)
        } catch (_: Exception) {
            AgentLink.Reply(503, "text/plain; charset=utf-8", ByteArrayInputStream("Local server unavailable".toByteArray()))
        }
    }
}

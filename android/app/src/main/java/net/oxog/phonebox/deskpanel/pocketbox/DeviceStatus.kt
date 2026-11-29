package net.oxog.phonebox.deskpanel.pocketbox

import android.app.ActivityManager
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.TrafficStats
import android.os.BatteryManager
import android.os.Build
import android.os.PowerManager
import android.os.Process
import android.os.StatFs
import android.os.SystemClock
import org.json.JSONArray
import org.json.JSONObject
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface

/** Public observations only; device counters are never combined with proxy/carrier usage. */
object DeviceStatus {
    private var cached = "{}"
    private var sampled = -1L
    private var cpu = -1L
    private var rx = -1L
    private var tx = -1L
    @Synchronized fun read(context: Context): JSONObject {
        val now = SystemClock.elapsedRealtime()
        if (sampled >= 0 && now - sampled < 2000) return JSONObject(cached)
        val elapsed = now - sampled
        val cpuNow = Process.getElapsedCpuTime()
        val currentRx = TrafficStats.getTotalRxBytes()
        val currentTx = TrafficStats.getTotalTxBytes()
        val cores = Runtime.getRuntime().availableProcessors().coerceAtLeast(1)
        val cpuPercent: Any = if (cpu >= 0 && elapsed > 0)
            (100.0 * (cpuNow - cpu) / elapsed / cores).coerceIn(0.0, 100.0) else JSONObject.NULL
        fun rate(value: Long, previous: Long): Any = if (previous >= 0 && value >= previous && elapsed > 0)
            ((value - previous) * (1000.0 / elapsed)).toLong().toString() else JSONObject.NULL
        val memory = ActivityManager.MemoryInfo()
        (context.getSystemService(Context.ACTIVITY_SERVICE) as ActivityManager).getMemoryInfo(memory)
        val battery = context.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
        val level = battery?.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) ?: -1
        val scale = battery?.getIntExtra(BatteryManager.EXTRA_SCALE, 100) ?: 100
        val available = availableBytes(context)
        val network = JSONObject()
        runCatching {
            val manager = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
            val active = if (Build.VERSION.SDK_INT >= 23) manager.activeNetwork else
                @Suppress("DEPRECATION") manager.allNetworks.firstOrNull { manager.getNetworkInfo(it)?.isConnected == true }
            val capabilities = active?.let { manager.getNetworkCapabilities(it) }
            val addresses = active?.let { manager.getLinkProperties(it)?.linkAddresses }
            network.put("connected", active != null)
                .put("transport", when {
                    capabilities?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true -> "Wi-Fi"
                    capabilities?.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) == true -> "Mobile"
                    capabilities?.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) == true -> "Ethernet"
                    capabilities?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true -> "VPN"
                    active != null -> "Other"
                    else -> "Disconnected"
                })
                .put("addresses", JSONArray().apply { addresses?.forEach { put(it.address.hostAddress) } })
        }.onFailure { network.put("connected", JSONObject.NULL).put("transport", "Unavailable") }
        network.put("lan", JSONArray().apply { lanAddresses().forEach { put(JSONObject().put("interface", it.name)
            .put("address", it.address.hostAddress).put("prefix", it.prefix)) } })
        fun counter(value: Long): Any = if (value < 0) JSONObject.NULL else value.toString()
        val thermal: Any = if (Build.VERSION.SDK_INT >= 29)
            runCatching { (context.getSystemService(Context.POWER_SERVICE) as PowerManager).currentThermalStatus }
                .getOrNull() ?: JSONObject.NULL else JSONObject.NULL
        val snapshot = JSONObject()
            .put("model", Build.MANUFACTURER + " " + Build.MODEL)
            .put("android", Build.VERSION.RELEASE).put("sdk", Build.VERSION.SDK_INT)
            .put("sampledUptimeMs", now.toString()).put("thermalStatus", thermal)
            .put("cpu", JSONObject().put("phoneBoxPercent", cpuPercent).put("logicalCores", cores))
            .put("memory", JSONObject().put("totalBytes", memory.totalMem.toString())
                .put("availableBytes", memory.availMem.toString()).put("low", memory.lowMemory))
            .put("battery", JSONObject()
                .put("level", if (level >= 0 && scale > 0) level * 100 / scale else -1)
                .put("plugged", (battery?.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) ?: 0) != 0)
                .put("temp", (battery?.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, 0) ?: 0) / 10.0))
            .put("storage", JSONObject().put("availableBytes", available.toString())
                .put("reserveBytes", StorageReserve.BYTES.toString())
                .put("writableBytes", StorageReserve.writableBytes(available).toString())
                .put("reserveMet", available >= StorageReserve.BYTES))
            .put("network", network)
            .put("traffic", JSONObject().put("source", "Android device counters since boot")
                .put("receivedBytes", counter(currentRx)).put("sentBytes", counter(currentTx))
                .put("receiveBytesPerSecond", rate(currentRx, rx)).put("sendBytesPerSecond", rate(currentTx, tx))
                .put("carrierBilling", false))
        cpu = cpuNow; rx = currentRx; tx = currentTx
        cached = snapshot.toString(); sampled = now
        return JSONObject(cached)
    }

    data class LanAddress(val name: String, val address: Inet4Address, val prefix: Int) {
        fun contains(peer: InetAddress): Boolean {
            if (peer !is Inet4Address || prefix !in 1..32) return false
            val local = address.address
            val remote = peer.address
            return local.indices.all { index ->
                val bits = (prefix - 8 * index).coerceIn(0, 8)
                val mask = (0xff shl (8 - bits)) and 0xff
                (local[index].toInt() and mask) == (remote[index].toInt() and mask)
            }
        }
    }

    fun lanAddresses(): List<LanAddress> = runCatching {
        NetworkInterface.getNetworkInterfaces().toList().flatMap { net ->
            if (!net.isUp || listOf("wlan", "swlan", "ap", "wifi", "eth", "en", "usb", "rndis").none(net.name::startsWith))
                return@flatMap emptyList()
            net.interfaceAddresses.mapNotNull { binding ->
                val address = binding.address as? Inet4Address ?: return@mapNotNull null
                val prefix = binding.networkPrefixLength.toInt()
                if (prefix !in 1..32 || address.isAnyLocalAddress || address.isLoopbackAddress || address.isMulticastAddress)
                    return@mapNotNull null
                LanAddress(net.name, address, prefix)
            }
        }.distinctBy { it.address }.sortedBy { it.address.hostAddress }
    }.getOrDefault(emptyList())
    fun availableBytes(context: Context): Long =
        runCatching { StatFs(context.filesDir.absolutePath).availableBytes }.getOrDefault(0L)
}

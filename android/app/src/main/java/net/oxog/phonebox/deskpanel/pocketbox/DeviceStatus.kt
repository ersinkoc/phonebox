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
import android.os.StatFs
import android.os.SystemClock
import org.json.JSONArray
import org.json.JSONObject

/** Public observations only; device counters are never combined with proxy/carrier usage. */
object DeviceStatus {
    private var cached = "{}"
    private var sampled = -1L
    @Synchronized fun read(context: Context): JSONObject {
        val now = SystemClock.elapsedRealtime()
        if (sampled >= 0 && now - sampled < 2000) return JSONObject(cached)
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
        fun counter(value: Long): Any = if (value < 0) JSONObject.NULL else value.toString()
        val thermal: Any = if (Build.VERSION.SDK_INT >= 29)
            runCatching { (context.getSystemService(Context.POWER_SERVICE) as PowerManager).currentThermalStatus }
                .getOrNull() ?: JSONObject.NULL else JSONObject.NULL
        val snapshot = JSONObject()
            .put("model", Build.MANUFACTURER + " " + Build.MODEL)
            .put("android", Build.VERSION.RELEASE).put("sdk", Build.VERSION.SDK_INT)
            .put("sampledUptimeMs", now.toString()).put("thermalStatus", thermal)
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
                .put("receivedBytes", counter(TrafficStats.getTotalRxBytes()))
                .put("sentBytes", counter(TrafficStats.getTotalTxBytes())).put("carrierBilling", false))
        cached = snapshot.toString(); sampled = now
        return JSONObject(cached)
    }

    fun availableBytes(context: Context): Long =
        runCatching { StatFs(context.filesDir.absolutePath).availableBytes }.getOrDefault(0L)
}

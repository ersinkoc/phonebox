package net.oxog.phonebox.deskpanel.pocketbox

import android.content.Context
import android.content.SharedPreferences
import android.os.SystemClock
import net.oxog.phonebox.deskpanel.AgentLink
import org.json.JSONObject
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit

/** Sends observations and applies settings over the phone's existing authenticated connection. */
object PocketBoxDesktop {
    private val worker = Executors.newSingleThreadScheduledExecutor { task -> Thread(task, "pocketbox-desktop").apply { isDaemon = true } }
    private var activity = false
    private var service = false
    private var timer: ScheduledFuture<*>? = null
    private var pairing: SharedPreferences? = null
    @Volatile private var linkChanged = false
    private var link: AgentLink? = null
    private var pairCode: JSONObject? = null
    private var pairUntil = 0L
    private val pairingListener = SharedPreferences.OnSharedPreferenceChangeListener { _, key ->
        if (key == "active" || key == "pcs") linkChanged = true
    }

    @Synchronized fun activityVisible(context: Context, visible: Boolean) {
        activity = visible
        update(context.applicationContext)
    }

    @Synchronized fun serviceRunning(context: Context, running: Boolean) {
        service = running
        update(context.applicationContext)
    }

    private fun update(context: Context) {
        if (activity || service) {
            if (timer != null) return
            pairing = context.getSharedPreferences("pairing", Context.MODE_PRIVATE)
            pairing?.registerOnSharedPreferenceChangeListener(pairingListener)
            timer = worker.scheduleWithFixedDelay({ runCatching { exchange(context) } }, 0, 4, TimeUnit.SECONDS)
        } else if (timer != null) {
            pairing?.unregisterOnSharedPreferenceChangeListener(pairingListener)
            pairing = null
            timer?.cancel(false)
            timer = null
            worker.execute { link?.close(); link = null }
        }
    }

    private fun exchange(context: Context) {
        if (linkChanged) {
            linkChanged = false
            link?.close()
            link = null
        }
        val client = link ?: AgentLink(context).also { link = it }
        val prefs = context.getSharedPreferences("pocketbox-desktop", Context.MODE_PRIVATE)
        val report = PocketBoxRuntime.status(context, checkpoint = true)
            .put("appliedTouch", prefs.getString("touch", ""))
            .put("appliedService", prefs.getString("service", ""))
        if (SystemClock.elapsedRealtime() < pairUntil) report.put("browserPair", pairCode)
        else pairCode = null
        val response = client.request("POST", "/api/pocketbox/phone", report.toString().toByteArray(Charsets.UTF_8), "application/json")
        val config = response.body.use { body ->
            if (response.code != 200) return
            val buffer = ByteArray(16385)
            var size = 0
            while (size < buffer.size) {
                val read = body.read(buffer, size, buffer.size - size)
                if (read < 0) break
                size += read
            }
            if (size == buffer.size) return
            JSONObject(String(buffer, 0, size, Charsets.UTF_8))
        }
        synchronized(this) { if (!activity && !service) return }
        config.optJSONObject("touch")?.let { touch ->
            val revision = touch.optString("revision")
            if (revision.isNotBlank() && revision != prefs.getString("touch", null)
                && PocketBoxRuntime.setGuard(context, touch.optBoolean("enabled"), touch.optInt("heightPercent") / 100f, 3000) == null) {
                prefs.edit().putString("touch", revision).commit()
            }
        }
        config.optJSONObject("service")?.let { request ->
            val revision = request.optString("revision")
            if (revision.isNotBlank() && revision != prefs.getString("service", null) && PocketBoxProxy.configure(context, request)) {
                prefs.edit().putString("service", revision).commit()
                val enabled = request.optBoolean("enabled")
                if (enabled && !PocketBoxRuntime.isRunning()) PocketBoxRuntime.start(context)
                else if (!enabled && (PocketBoxRuntime.requested(context) || PocketBoxRuntime.isRunning())) PocketBoxRuntime.stop(context)
            }
        }
        config.optJSONObject("plan")?.let { MobilePlan.configure(context, it) }
        val browser = config.optString("browserRequest")
        if (browser.isNotBlank() && browser != "null" && browser != prefs.getString("browser", null)) {
            val code = PocketBoxRuntime.pairingCode()
            if (code != null) {
                // Keep this one-time code only in memory. The laptop's admin port is the only reader.
                pairCode = code.put("request", browser).put("expiresAt", System.currentTimeMillis() + 120_000)
                pairUntil = SystemClock.elapsedRealtime() + 120_000
                prefs.edit().putString("browser", browser).commit()
            }
        }
    }
}

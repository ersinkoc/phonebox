package net.oxog.phonebox.deskpanel.pocketbox

import android.content.Context
import android.net.TrafficStats
import android.os.Build
import android.os.SystemClock
import android.provider.Settings
import org.json.JSONObject

/** An estimate against Android's mobile counters, independent of the proxy's meter. */
object MobilePlan {
    private const val PREFS = "pocketbox-plan"
    private const val MAX_BYTES = 1_000_000_000_000_000L

    private fun mobileBytes(): Long {
        val rx = TrafficStats.getMobileRxBytes()
        val tx = TrafficStats.getMobileTxBytes()
        return if (rx < 0 || tx < 0 || rx > Long.MAX_VALUE - tx) -1 else rx + tx
    }

    private fun bootCount(context: Context): Int = if (Build.VERSION.SDK_INT >= 24)
        runCatching { Settings.Global.getInt(context.contentResolver, Settings.Global.BOOT_COUNT, -1) }.getOrDefault(-1) else -1

    @Synchronized fun configure(context: Context, plan: JSONObject): Boolean {
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        val revision = plan.optString("revision")
        if (revision.isBlank()) return false
        val enabled = plan.optBoolean("enabled")
        val explicitStart = plan.optLong("startsAt")
        val sameRevision = revision == prefs.getString("revision", null)
        // A phone may have accepted this revision before the plan included a start date.
        if (sameRevision && (!enabled || explicitStart <= 0 || explicitStart == prefs.getLong("starts", 0))) return true
        if (!StorageReserve.canWrite(DeviceStatus.availableBytes(context), 8192, 0)) return false
        if (!enabled) return prefs.edit().clear().putString("revision", revision).commit()
        val total = plan.optLong("totalBytes", -1)
        val remaining = plan.optLong("remainingBytes", -1)
        val expires = plan.optLong("expiresAt", -1)
        val now = System.currentTimeMillis()
        val starts = explicitStart.takeIf { it > 0 } ?: now.coerceAtMost(expires - 1)
        if (total !in 1..MAX_BYTES || remaining !in 0..total || starts !in 1 until expires) return false
        val previousStart = prefs.getLong("starts", prefs.getLong("baselineAt", now))
        val sameActiveBalance = prefs.getLong("total", 0) == total && prefs.getLong("remaining", -1) == remaining &&
            previousStart <= now && starts <= now && prefs.getLong("expires", 0) > now
        val edit = prefs.edit().putString("revision", revision).putLong("starts", starts).putLong("expires", expires)
            .putString("zone", plan.optString("timeZone").take(80))
        if (sameRevision || sameActiveBalance) return edit.commit()
        return edit.putLong("total", total).putLong("remaining", remaining)
            .putLong("baselineAt", now).putLong("counter", if (starts <= now) mobileBytes() else -1)
            .putInt("boot", bootCount(context))
            .putLong("sampled", SystemClock.elapsedRealtime()).putLong("used", 0).commit()
    }

    @Synchronized fun status(context: Context, checkpoint: Boolean = false): JSONObject {
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        val total = prefs.getLong("total", 0)
        val result = JSONObject().put("revision", prefs.getString("revision", null)).put("enabled", total > 0)
        if (total == 0L) return result
        val now = SystemClock.elapsedRealtime()
        val boot = bootCount(context)
        val previous = prefs.getLong("counter", -1)
        val previousBoot = prefs.getInt("boot", -1)
        val sampled = prefs.getLong("sampled", 0)
        val current = mobileBytes()
        val baseline = prefs.getLong("remaining", 0)
        val wall = System.currentTimeMillis()
        val start = prefs.getLong("starts", prefs.getLong("baselineAt", wall))
        val expired = wall >= prefs.getLong("expires", 0)
        val started = wall >= start
        val reboot = (boot >= 0 && previousBoot >= 0 && boot != previousBoot) || now < sampled
        val delta = when {
            !started || expired || current < 0 || previous < 0 -> 0L
            reboot -> current
            current < previous -> 0L
            else -> current - previous
        }
        val used = prefs.getLong("used", 0).coerceIn(0, baseline) + delta.coerceAtMost(baseline)
        if (checkpoint && started && !expired && current >= 0 && (previous < 0 || reboot || now - sampled >= 30_000) &&
            StorageReserve.canWrite(DeviceStatus.availableBytes(context), 8192, 0)) {
            prefs.edit().putLong("used", used.coerceAtMost(baseline)).putLong("counter", current)
                .putInt("boot", boot).putLong("sampled", now).commit()
        }
        return result.put("totalBytes", total.toString()).put("baselineBytes", baseline.toString())
            .put("remainingBytes", if (started && (current < 0 || previous < 0)) JSONObject.NULL else (baseline - used).coerceAtLeast(0).toString())
            .put("baselineAt", prefs.getLong("baselineAt", 0)).put("expiresAt", prefs.getLong("expires", 0))
            .put("startsAt", start).put("started", started)
            .put("timeZone", prefs.getString("zone", "")).put("expired", expired)
            .put("source", "Estimate from Android mobile counters")
    }
}

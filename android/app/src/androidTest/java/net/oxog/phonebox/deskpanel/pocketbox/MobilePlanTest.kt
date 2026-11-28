package net.oxog.phonebox.deskpanel.pocketbox

import android.content.Context
import android.content.ContextWrapper
import android.content.SharedPreferences
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class MobilePlanTest {
    @Test fun appliesMissingStartDateWithoutResettingUsage() {
        val target = InstrumentationRegistry.getInstrumentation().targetContext
        val prefs = target.getSharedPreferences("pocketbox-plan-test", Context.MODE_PRIVATE)
        val context = object : ContextWrapper(target) {
            override fun getSharedPreferences(name: String, mode: Int): SharedPreferences = prefs
        }
        assertTrue(prefs.edit().clear().commit())
        try {
            val now = System.currentTimeMillis()
            val day = 86_400_000L
            val plan = JSONObject().put("revision", "plan-revision").put("enabled", true)
                .put("totalBytes", 10_000).put("remainingBytes", 7_000)
                .put("expiresAt", now + day).put("timeZone", "UTC")
            assertTrue(MobilePlan.configure(context, plan))
            assertTrue(prefs.edit().putLong("used", 1_000).commit())
            val before = MobilePlan.status(context)
            val baseline = before.getLong("baselineAt")
            assertEquals(baseline, before.getLong("startsAt"))

            val start = now - day
            assertTrue(MobilePlan.configure(context, plan.put("startsAt", start)))
            val after = MobilePlan.status(context)
            assertEquals(before.getString("revision"), after.getString("revision"))
            assertEquals(start, after.getLong("startsAt"))
            assertEquals(baseline, after.getLong("baselineAt"))
            assertEquals(1_000L, prefs.getLong("used", -1))
        } finally {
            prefs.edit().clear().commit()
        }
    }
}

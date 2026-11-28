package net.oxog.phonebox.deskpanel

import android.app.Activity
import android.app.KeyguardManager
import android.app.NotificationManager
import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.PowerManager
import android.os.SystemClock
import android.view.InputDevice
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.ViewGroup
import android.webkit.WebView
import androidx.test.core.app.ActivityScenario
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import androidx.test.runner.lifecycle.ActivityLifecycleMonitorRegistry
import androidx.test.runner.lifecycle.Stage
import net.oxog.phonebox.deskpanel.pocketbox.PocketBoxRuntime
import org.json.JSONObject
import org.junit.After
import org.junit.Assert.*
import org.junit.Assume.assumeTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.net.HttpURLConnection
import java.net.URL
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

/** Real Android service/bridge checks; credentials remain in memory and are never logged. */
@RunWith(AndroidJUnit4::class)
class PocketBoxIntegrationTest {
    private val instrumentation get() = InstrumentationRegistry.getInstrumentation()
    private val context get() = instrumentation.targetContext
    private lateinit var activity: Activity
    private lateinit var scenario: ActivityScenario<MainActivity>
    private lateinit var originalGuard: PocketBoxRuntime.Guard
    private var originallyEnabled = false

    private fun waitFor(label: String, timeoutMs: Long = 10000, condition: () -> Boolean) {
        val until = SystemClock.elapsedRealtime() + timeoutMs
        while (SystemClock.elapsedRealtime() < until) {
            if (condition()) return
            SystemClock.sleep(50)
        }
        fail(label)
    }
    private fun web(): WebView = activity.findViewById<ViewGroup>(android.R.id.content).getChildAt(0) as WebView
    private fun evaluate(script: String): String {
        val latch = CountDownLatch(1)
        var result = "null"
        instrumentation.runOnMainSync { web().evaluateJavascript(script) { result = it; latch.countDown() } }
        assertTrue("WebView evaluation timed out", latch.await(10, TimeUnit.SECONDS))
        return result
    }
    @Before fun open() {
        PocketBoxRuntime.initialize(context)
        originalGuard = PocketBoxRuntime.guard
        originallyEnabled = PocketBoxRuntime.requested(context)
        scenario = ActivityScenario.launch(Intent(context, MainActivity::class.java)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK))
        scenario.onActivity { activity = it }
        waitFor("Panel did not boot", 20000) { evaluate("window.__pbUp === true") == "true" }
        assertNull(PocketBoxRuntime.setGuard(context, false, originalGuard.height, originalGuard.holdMs))
    }
    @After fun restore() {
        if (::originalGuard.isInitialized) PocketBoxRuntime.setGuard(context, originalGuard.enabled, originalGuard.height, originalGuard.holdMs)
        if (!originallyEnabled) {
            PocketBoxRuntime.stop(context)
            waitFor("Server did not stop") { !PocketBoxRuntime.isRunning() }
        }
        if (::scenario.isInitialized) scenario.close()
    }
    private data class Reply(val status: Int, val body: String, val cookie: String?)
    private fun request(path: String, method: String = "GET", cookie: String? = null, data: String? = null): Reply {
        val connection = URL("http://127.0.0.1:8790" + path).openConnection() as HttpURLConnection
        connection.requestMethod = method
        connection.instanceFollowRedirects = false
        connection.connectTimeout = 2000; connection.readTimeout = 5000
        connection.setRequestProperty("Origin", "http://127.0.0.1:8790")
        if (cookie != null) connection.setRequestProperty("Cookie", cookie)
        if (data != null) {
            val body = data.toByteArray(Charsets.UTF_8)
            connection.doOutput = true
            connection.setRequestProperty("Content-Type", "application/json")
            connection.setFixedLengthStreamingMode(body.size)
            connection.outputStream.use { it.write(body) }
        }
        try {
            val status = connection.responseCode
            val stream = if (status >= 400) connection.errorStream else connection.inputStream
            val body = stream?.bufferedReader()?.use { it.readText() } ?: ""
            return Reply(status, body, connection.getHeaderField("Set-Cookie")?.substringBefore(';'))
        } finally { connection.disconnect() }
    }

    @Test fun serviceSurvivesBackgroundAndAuthenticatesBrowsers() {
        PocketBoxRuntime.start(context)
        waitFor("Foreground server did not start") { PocketBoxRuntime.isRunning() }
        assertEquals(401, request("/api/pocketbox/status").status)
        val code = PocketBoxRuntime.pairingCode()!!.getString("code")
        val login = request("/api/pocketbox/login", "POST", data = JSONObject().put("code", code).toString())
        assertEquals(200, login.status); assertNotNull(login.cookie)
        assertEquals(401, request("/api/pocketbox/login", "POST", data = JSONObject().put("code", code).toString()).status)
        val state = request("/api/pocketbox/status", cookie = login.cookie)
        assertEquals(200, state.status)
        assertTrue(JSONObject(state.body).getJSONObject("service").getBoolean("running"))
        if (Build.VERSION.SDK_INT >= 23) {
            val manager = context.getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
            if (Build.VERSION.SDK_INT >= 24) assertTrue("App notifications are disabled", manager.areNotificationsEnabled())
            waitFor("Foreground notification missing", 5000) { manager.activeNotifications.any { it.id == 8790 } }
        }
        instrumentation.runOnMainSync { activity.moveTaskToBack(true) }
        instrumentation.waitForIdleSync()
        val native = PocketBoxRuntime.localRequest("GET", "/api/pocketbox/status")
        assertNotNull(native)
        native!!.body.use {
            assertEquals(200, native.code)
            assertTrue(JSONObject(it.bufferedReader().readText()).getJSONObject("service").getBoolean("running"))
        }
        instrumentation.runOnMainSync {
            activity.startActivity(Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_REORDER_TO_FRONT))
        }
        instrumentation.waitForIdleSync()
        PocketBoxRuntime.stop(context)
        waitFor("Server did not stop") { !PocketBoxRuntime.isRunning() }
        PocketBoxRuntime.start(context)
        waitFor("Server did not restart on the same port") { PocketBoxRuntime.isRunning() }
        assertEquals(401, request("/api/pocketbox/status", cookie = login.cookie).status)
    }

    @Test fun damagedStripStopsWebViewInput() {
        val downs = java.util.concurrent.atomic.AtomicInteger()
        instrumentation.runOnMainSync {
            web().setOnTouchListener { _, event ->
                if (event.deviceId == 0 && event.actionMasked == MotionEvent.ACTION_DOWN) downs.incrementAndGet()
                false
            }
        }
        fun tap(height: Float) {
            val start = SystemClock.uptimeMillis()
            fun dispatch(action: Int) = instrumentation.runOnMainSync {
                val view = web()
                val position = IntArray(2).also(view::getLocationInWindow)
                val touch = MotionEvent.PointerProperties().apply { id = 0; toolType = MotionEvent.TOOL_TYPE_FINGER }
                val point = MotionEvent.PointerCoords().apply {
                    x = position[0] + view.width * .5f
                    y = position[1] + view.height * height
                    pressure = 1f
                    size = .05f
                }
                val event = MotionEvent.obtain(start, SystemClock.uptimeMillis(), action, 1,
                    arrayOf(touch), arrayOf(point), 0, 0, 1f, 1f, 0, 0, InputDevice.SOURCE_TOUCHSCREEN, 0)
                try { activity.dispatchTouchEvent(event) } finally { event.recycle() }
            }
            dispatch(MotionEvent.ACTION_DOWN)
            SystemClock.sleep(60)
            dispatch(MotionEvent.ACTION_UP)
        }
        try {
            tap(.1f)
            assertEquals("Before enabling protection the WebView must receive input in the top region", 1, downs.get())
            assertNull(PocketBoxRuntime.setGuard(context, true, 0.2f, 3000))
            tap(.1f)
            assertEquals("The protected region must keep input away from the WebView", 1, downs.get())
            tap(.7f)
            assertEquals("Input below the protected region must reach the WebView", 2, downs.get())
        } finally {
            instrumentation.runOnMainSync { web().setOnTouchListener(null) }
        }
    }

    @Test fun volumeHoldTogglesProtectionInForeground() {
        val keyguard = context.getSystemService(Context.KEYGUARD_SERVICE) as KeyguardManager
        val power = context.getSystemService(Context.POWER_SERVICE) as PowerManager
        assumeTrue("The foreground key test requires an awake, unlocked phone", power.isInteractive && !keyguard.isKeyguardLocked)
        waitFor("PhoneBox must be in the foreground to handle volume keys") {
            var resumed = false
            instrumentation.runOnMainSync {
                resumed = ActivityLifecycleMonitorRegistry.getInstance().getLifecycleStageOf(activity) == Stage.RESUMED
            }
            resumed
        }
        fun holdVolumeUp() {
            val down = KeyEvent(KeyEvent.ACTION_DOWN, KeyEvent.KEYCODE_VOLUME_UP)
            instrumentation.runOnMainSync { activity.dispatchKeyEvent(down) }
            SystemClock.sleep(3250)
            instrumentation.runOnMainSync { activity.dispatchKeyEvent(KeyEvent(KeyEvent.ACTION_UP, KeyEvent.KEYCODE_VOLUME_UP)) }
        }
        assertNull(PocketBoxRuntime.setGuard(context, true, .2f, 3000))
        holdVolumeUp()
        waitFor("A three-second hold must disable protection") { !PocketBoxRuntime.guard.enabled }
        holdVolumeUp()
        waitFor("A three-second hold must enable protection again") { PocketBoxRuntime.guard.enabled }
    }
}

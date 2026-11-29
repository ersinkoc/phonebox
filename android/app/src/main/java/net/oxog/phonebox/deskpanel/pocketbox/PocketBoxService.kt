package net.oxog.phonebox.deskpanel.pocketbox

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import net.oxog.phonebox.deskpanel.MainActivity

/** User-enabled foreground lifetime; no wake lock or boot receiver. */
class PocketBoxService : Service() {
    private var server: PocketBoxServer? = null
    override fun onCreate() {
        super.onCreate()
        if (Build.VERSION.SDK_INT >= 26) (getSystemService(NOTIFICATION_SERVICE) as NotificationManager)
            .createNotificationChannel(NotificationChannel(CHANNEL, "PocketBox server", NotificationManager.IMPORTANCE_LOW))
    }
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == STOP || !PocketBoxRuntime.requested(this)) {
            PocketBoxRuntime.stop(this); stopSelf(); return START_NOT_STICKY
        }
        val pendingFlags = PendingIntent.FLAG_UPDATE_CURRENT or
            (if (Build.VERSION.SDK_INT >= 23) PendingIntent.FLAG_IMMUTABLE else 0)
        val open = Intent(this, MainActivity::class.java).setAction(OPEN)
            .addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_NEW_TASK)
        val stop = Intent(this, PocketBoxService::class.java).setAction(STOP)
        val notification = (if (Build.VERSION.SDK_INT >= 26) Notification.Builder(this, CHANNEL) else
            @Suppress("DEPRECATION") Notification.Builder(this))
            .setContentTitle("PocketBox").setContentText("Local dashboard running on port " + PocketBoxRuntime.PORT)
            .setSmallIcon(android.R.drawable.stat_notify_sync).setOngoing(true)
            .setContentIntent(PendingIntent.getActivity(this, 1, open, pendingFlags))
            .addAction(android.R.drawable.ic_menu_close_clear_cancel, "Stop",
                PendingIntent.getService(this, 2, stop, pendingFlags)).build()
        try {
            if (Build.VERSION.SDK_INT >= 34) startForeground(NOTIFICATION, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
            else startForeground(NOTIFICATION, notification)
            if (server?.isRunning() != true) {
                server?.close()
                val next = PocketBoxServer(applicationContext)
                try { next.start() } catch (failure: Exception) { next.close(); throw failure }
                server = next; PocketBoxRuntime.ready(next)
                PocketBoxProxy.open(applicationContext)
                PocketBoxDesktop.serviceRunning(applicationContext, true)
            }
        } catch (_: Exception) {
            getSharedPreferences(PocketBoxRuntime.PREFS, MODE_PRIVATE).edit().putBoolean("enabled", false).apply()
            PocketBoxRuntime.ended("Could not bind port " + PocketBoxRuntime.PORT + " or start the foreground service.")
            stopSelf()
            return START_NOT_STICKY
        }
        return START_STICKY
    }
    override fun onDestroy() {
        PocketBoxDesktop.serviceRunning(applicationContext, false)
        PocketBoxProxy.close()
        server?.close(); server = null
        PocketBoxRuntime.ended()
        super.onDestroy()
    }
    override fun onBind(intent: Intent?): IBinder? = null
    companion object {
        const val OPEN = "net.oxog.phonebox.OPEN_POCKETBOX"
        private const val STOP = "net.oxog.phonebox.STOP_POCKETBOX"
        private const val CHANNEL = "pocketbox-server"
        private const val NOTIFICATION = 8790
    }
}

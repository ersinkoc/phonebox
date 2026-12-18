package net.oxog.phonebox.deskpanel

import android.Manifest
import android.app.Activity
import android.content.pm.PackageManager
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.MediaRecorder
import android.net.LocalServerSocket
import android.net.LocalSocket
import android.view.Gravity
import android.widget.FrameLayout
import java.io.DataOutputStream
import kotlin.concurrent.thread

/** Foreground-only USB capture for Android 10. Only adbd may receive audio. */
class UsbMic(private val activity: Activity) {
    @Volatile private var listener: LocalServerSocket? = null
    @Volatile private var client: LocalSocket? = null
    private val badge = android.widget.TextView(activity).apply {
        text = " ● MIC "
        setTextColor(android.graphics.Color.WHITE)
        setBackgroundColor(0xff9e1836.toInt())
        textSize = 10f
    }

    private fun updateBadge() {
        if (listener == null || client == null) { hide(); return }
        if (badge.parent == null)
            activity.addContentView(badge, FrameLayout.LayoutParams(-2, -2, Gravity.TOP or Gravity.CENTER_HORIZONTAL))
    }
    fun start() {
        if (android.os.Build.VERSION.SDK_INT != 29 || listener != null || activity.checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) return
        val server = try { LocalServerSocket("phonebox.usbmic.v1") } catch (_: java.io.IOException) { return }
        listener = server
        updateBadge()
        thread(name = "PhoneBox USB mic", isDaemon = true) {
            try {
                while (listener === server) {
                    server.accept().use { peer ->
                        if (listener === server && peer.peerCredentials.uid in setOf(0, 2000)) {
                            client = peer
                            try { stream(peer, server) }
                            catch (e: Exception) { android.util.Log.i("UsbMic", e.javaClass.simpleName) }
                            finally { client = null; activity.runOnUiThread { updateBadge() } }
                        }
                    }
                }
            } catch (_: java.io.IOException) {
                // The activity was paused.
            } finally { runCatching { server.close() } }
        }
    }

    @android.annotation.SuppressLint("MissingPermission")
    private fun stream(peer: LocalSocket, server: LocalServerSocket) {
        val mono = AudioFormat.CHANNEL_IN_MONO
        val pcm = AudioFormat.ENCODING_PCM_16BIT
        val record = AudioRecord(MediaRecorder.AudioSource.MIC, 48000, mono, pcm,
            maxOf(7680, AudioRecord.getMinBufferSize(48000, mono, pcm)))
        try {
            if (listener !== server) return
            record.startRecording()
            check(record.recordingState == AudioRecord.RECORDSTATE_RECORDING)
            activity.runOnUiThread { updateBadge() }
            val out = DataOutputStream(peer.outputStream.buffered())
            out.writeByte(0)
            out.write(android.os.Build.MODEL.toByteArray().copyOf(64))
            out.writeInt(0x726177)
            val samples = ByteArray(1920)
            val stereo = ByteArray(3840)
            var frames = 0L
            while (listener === server) {
                val n = record.read(samples, 0, samples.size)
                if (n <= 0) break
                for (i in 0 until n step 2) {
                    stereo[i*2] = samples[i]
                    stereo[i*2+1] = samples[i+1]
                    stereo[i*2+2] = samples[i]
                    stereo[i*2+3] = samples[i+1]
                }
                out.writeLong(frames * 1000000 / 48000)
                out.writeInt(n*2)
                out.write(stereo, 0, n*2)
                out.flush()
                frames += n/2
            }
        } finally { record.release() }
    }

    private fun hide() { (badge.parent as? android.view.ViewGroup)?.removeView(badge) }

    fun stop() {
        val server = listener
        listener = null
        runCatching { client?.close() }
        runCatching { server?.let { android.system.Os.shutdown(it.fileDescriptor, android.system.OsConstants.SHUT_RDWR) } }
        runCatching { server?.close() }
        hide()
    }
}

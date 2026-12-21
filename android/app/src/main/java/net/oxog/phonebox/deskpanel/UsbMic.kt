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

/** Android 10 foreground capture. USB via adbd takes priority over pinned, paired Wi-Fi. */
class UsbMic(private val activity: Activity, private val link: AgentLink) {
    private val captureLock = Any()
    @Volatile private var wifiRecording = false
    @Volatile private var recorder: AudioRecord? = null
    @Volatile private var listener: LocalServerSocket? = null
    @Volatile private var client: LocalSocket? = null
    private val badge = android.widget.TextView(activity).apply {
        text = " ● MIC "
        setTextColor(android.graphics.Color.WHITE)
        setBackgroundColor(0xff9e1836.toInt())
        textSize = 10f
    }

    private fun updateBadge() {
        if (listener == null || (client == null && !wifiRecording)) { hide(); return }
        badge.text = if (wifiRecording) " ● MIC · Wi-Fi " else " ● MIC · USB "
        if (badge.parent == null)
            activity.addContentView(badge, FrameLayout.LayoutParams(-2, -2, Gravity.TOP or Gravity.CENTER_HORIZONTAL))
    }
    fun start() {
        if (android.os.Build.VERSION.SDK_INT != 29 || listener != null || activity.checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) return
        val server = try { LocalServerSocket("phonebox.usbmic.v1") } catch (_: java.io.IOException) { return }
        listener = server
        thread(name = "PhoneBox Wi-Fi mic", isDaemon = true) {
            while (listener === server) {
                val pc = link.activePc()
                if (pc != null && client == null && link.route == AgentLink.Route.WIFI) {
                    try {
                        if (link.micFrame(pc, ByteArray(0))) synchronized(captureLock) {
                            if (listener === server && client == null && link.route == AgentLink.Route.WIFI)
                                stream(null, server, pc)
                        }
                    } catch (e: Exception) { android.util.Log.i("WifiMic", e.javaClass.simpleName) }
                }
                Thread.sleep(400)
            }
        }
        updateBadge()
        thread(name = "PhoneBox USB mic", isDaemon = true) {
            try {
                while (listener === server) {
                    server.accept().use { peer ->
                        if (listener === server && peer.peerCredentials.uid in setOf(0, 2000)) {
                            client = peer
                            try { synchronized(captureLock) { stream(peer, server, null) } }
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
    private fun stream(peer: LocalSocket?, server: LocalServerSocket, pc: AgentLink.Pc?) {
        val mono = AudioFormat.CHANNEL_IN_MONO
        val pcm = AudioFormat.ENCODING_PCM_16BIT
        val record = AudioRecord(MediaRecorder.AudioSource.MIC, 48000, mono, pcm,
            maxOf(7680, AudioRecord.getMinBufferSize(48000, mono, pcm)))
        try {
            recorder = record
            if (listener !== server) return
            record.startRecording()
            check(record.recordingState == AudioRecord.RECORDSTATE_RECORDING)
            wifiRecording = pc != null
            activity.runOnUiThread { updateBadge() }
            val out = peer?.let { DataOutputStream(it.outputStream.buffered()) }
            if (out != null) {
                out.writeByte(0)
                out.write(android.os.Build.MODEL.toByteArray().copyOf(64))
                out.writeInt(0x726177)
            }
            val samples = ByteArray(if (pc == null) 1920 else 3840)
            val stereo = ByteArray(samples.size * 2)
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
                if (pc != null) {
                    if (listener !== server || client != null ||
                        !link.micFrame(pc, if (n == samples.size) stereo else stereo.copyOf(n*2))) break
                    continue
                }
                checkNotNull(out)
                out.writeLong(frames * 1000000 / 48000)
                out.writeInt(n*2)
                out.write(stereo, 0, n*2)
                out.flush()
                frames += n/2
            }
        } finally {
            recorder = null
            record.release()
            wifiRecording = false
            activity.runOnUiThread { updateBadge() }
        }
    }

    private fun hide() { (badge.parent as? android.view.ViewGroup)?.removeView(badge) }

    fun stop() {
        val server = listener
        listener = null
        runCatching { recorder?.stop() }
        runCatching { client?.close() }
        runCatching { server?.let { android.system.Os.shutdown(it.fileDescriptor, android.system.OsConstants.SHUT_RDWR) } }
        runCatching { server?.close() }
        hide()
    }
}

package net.oxog.phonebox.deskpanel

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioManager
import android.media.AudioTrack
import android.net.Uri
import android.os.Build
import android.provider.Settings
import java.io.Closeable
import java.io.DataInputStream
import java.io.EOFException
import java.security.MessageDigest

/**
 * Plays live PC desktop audio streamed from PhoneBox Agent (/api/speaker/stream) through a native low-latency
 * Android AudioTrack over either USB or Wi-Fi. Channel selection (Left / Right / Stereo), volume, mute and sync delay
 * are applied on the agent per device id so multiple Android phones and PWAs can act as synchronized L/R speakers.
 */
class PhoneSpeakerPlayer(
    private val context: Context,
    private val link: AgentLink,
    private val onStateChanged: (running: Boolean) -> Unit = {},
) {
    private val prefs = context.getSharedPreferences("phonebox_speaker", Context.MODE_PRIVATE)
    private val gate = Any()
    @Volatile private var wanted = false
    @Volatile private var generation = 0
    @Volatile private var currentBody: Closeable? = null
    @Volatile private var currentTrack: AudioTrack? = null
    private var worker: Thread? = null

    val deviceId: String = buildDeviceId(context)
    val deviceName: String = (Build.MODEL ?: "Android").trim().ifEmpty { "Android" }
    val isRunning: Boolean get() = wanted

    fun restoreIfEnabled() {
        if (prefs.getBoolean("enabled", false)) setEnabled(true)
    }

    fun setEnabled(enable: Boolean) {
        prefs.edit().putBoolean("enabled", enable).apply()
        if (enable) start() else stop()
    }

    fun start() {
        val thread: Thread
        synchronized(gate) {
            if (wanted) return
            wanted = true
            val gen = ++generation
            thread = Thread({ loop(gen) }, "phone-speaker").apply { isDaemon = true }
            worker = thread
        }
        onStateChanged(true)
        thread.start()
    }

    fun stop() {
        val body: Closeable?
        val track: AudioTrack?
        val thread: Thread?
        val wasWanted: Boolean
        synchronized(gate) {
            wasWanted = wanted
            wanted = false
            ++generation
            body = currentBody
            currentBody = null
            track = currentTrack
            currentTrack = null
            thread = worker
            worker = null
        }
        runCatching { body?.close() }
        runCatching {
            track?.pause()
            track?.flush()
            track?.release()
        }
        thread?.interrupt()
        if (wasWanted) onStateChanged(false)
    }

    private fun loop(gen: Int) {
        val alive = { wanted && gen == generation }
        val encodedId = Uri.encode(deviceId)
        val encodedName = Uri.encode(deviceName)
        val path = "/api/speaker/stream?id=$encodedId&name=$encodedName&kind=android"
        var backoffMs = 800L

        while (alive()) {
            var track: AudioTrack? = null
            var body: Closeable? = null
            try {
                val reached = link.stream(path, readTimeoutMs = 15_000)
                if (reached == null) {
                    Thread.sleep(backoffMs)
                    backoffMs = (backoffMs * 2).coerceAtMost(4000L)
                    continue
                }
                val reply = reached.reply
                if (reply.code != 200) {
                    runCatching { reply.body.close() }
                    Thread.sleep(backoffMs)
                    backoffMs = (backoffMs * 2).coerceAtMost(4000L)
                    continue
                }
                backoffMs = 800L
                body = reply.body
                val audioTrack = createTrack(48_000)
                track = audioTrack
                val attached = synchronized(gate) {
                    if (!alive()) false
                    else {
                        currentBody = body
                        currentTrack = audioTrack
                        true
                    }
                }
                if (!attached) break

                audioTrack.play()
                val dis = DataInputStream(reply.body)
                val lenBuf = ByteArray(4)
                var packetBuf = ByteArray(4096)

                while (alive()) {
                    dis.readFully(lenBuf)
                    val len = (lenBuf[0].toInt() and 0xFF) or
                        ((lenBuf[1].toInt() and 0xFF) shl 8) or
                        ((lenBuf[2].toInt() and 0xFF) shl 16) or
                        ((lenBuf[3].toInt() and 0xFF) shl 24)
                    if (len == 0) continue // keepalive
                    if (len < 8 || len > 65536) break
                    if (packetBuf.size < len) packetBuf = ByteArray(len)
                    dis.readFully(packetBuf, 0, len)
                    val flags = packetBuf[7].toInt() and 0xFF
                    if ((flags and 0x01) != 0 || len <= 8) continue
                    val pcmLen = len - 8
                    audioTrack.write(packetBuf, 8, pcmLen)
                }
            } catch (_: EOFException) {
                // Reconnect cleanly while enabled
            } catch (_: InterruptedException) {
                break
            } catch (_: Exception) {
                if (alive()) {
                    runCatching { Thread.sleep(backoffMs) }
                    backoffMs = (backoffMs * 2).coerceAtMost(4000L)
                }
            } finally {
                synchronized(gate) {
                    if (currentBody === body) currentBody = null
                    if (currentTrack === track) currentTrack = null
                }
                runCatching { body?.close() }
                runCatching {
                    track?.pause()
                    track?.flush()
                    track?.release()
                }
            }
        }
    }

    private fun createTrack(sampleRate: Int): AudioTrack {
        val minBuf = AudioTrack.getMinBufferSize(
            sampleRate,
            AudioFormat.CHANNEL_OUT_STEREO,
            AudioFormat.ENCODING_PCM_16BIT
        ).coerceAtLeast(3840 * 2)
        // ~40-60 ms hardware buffer for low latency without crackling
        val bufSize = (minBuf.coerceAtLeast(3840 * 2)).coerceAtMost(3840 * 4)
        val attrs = AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_MEDIA)
            .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
            .build()
        val format = AudioFormat.Builder()
            .setSampleRate(sampleRate)
            .setChannelMask(AudioFormat.CHANNEL_OUT_STEREO)
            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
            .build()
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M) {
            val builder = AudioTrack.Builder()
                .setAudioAttributes(attrs)
                .setAudioFormat(format)
                .setTransferMode(AudioTrack.MODE_STREAM)
                .setBufferSizeInBytes(bufSize)
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
                builder.setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY)
            }
            return builder.build()
        }
        return AudioTrack(attrs, format, bufSize, AudioTrack.MODE_STREAM, AudioManager.AUDIO_SESSION_ID_GENERATE)
    }

    companion object {
        private fun buildDeviceId(context: Context): String {
            val raw = runCatching {
                Settings.Secure.getString(context.contentResolver, Settings.Secure.ANDROID_ID)
            }.getOrNull().orEmpty() + "|" + (Build.MODEL ?: "android")
            val digest = MessageDigest.getInstance("SHA-256").digest(raw.toByteArray(Charsets.UTF_8))
            val hex = digest.take(6).joinToString("") { "%02x".format(it) }
            return "android-$hex"
        }
    }
}

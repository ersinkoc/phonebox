package net.oxog.phonebox.deskpanel.pocketbox

import android.content.Context
import android.util.Base64
import org.json.JSONArray
import org.json.JSONObject
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicLong

internal class ProxyProfiles(private val context: Context) {
    internal class Profile(val username: String, val label: String, val digest: ByteArray, up: Long, down: Long, seen: Long) {
        val upload = AtomicLong(up)
        val download = AtomicLong(down)
        val lastSeen = AtomicLong(seen)
        val sessions = AtomicInteger()

        fun summary() = JSONObject().put("username", username).put("label", label)
            .put("uploadBytes", upload.get().toString()).put("downloadBytes", download.get().toString())
            .put("lastSeen", lastSeen.get()).put("sessions", sessions.get())
    }

    data class NewCredentials(val username: String, val password: String)

    private val prefs = context.getSharedPreferences("pocketbox-proxy-profiles", Context.MODE_PRIVATE)
    private val random = SecureRandom()
    private val profiles = linkedMapOf<String, Profile>()
    private var saved = prefs.getString("profiles", "[]") ?: "[]"

    init {
        runCatching {
            val existing = JSONArray(saved)
            for (i in 0 until minOf(existing.length(), MAX_PROFILES)) {
                val entry = existing.getJSONObject(i)
                val id = entry.getString("username")
                val digest = Base64.decode(entry.getString("digest"), Base64.NO_WRAP)
                if (id.startsWith("pb-") && digest.size == 32) profiles[id] = Profile(id, entry.getString("label").take(48),
                    digest, entry.optLong("uploadBytes").coerceAtLeast(0), entry.optLong("downloadBytes").coerceAtLeast(0),
                    entry.optLong("lastSeen").coerceAtLeast(0))
            }
        }
    }

    @Synchronized fun authenticate(username: String, password: String): Profile? {
        if (username.length > 32 || password.length !in 20..64) return null
        val profile = profiles[username] ?: return null
        return profile.takeIf { MessageDigest.isEqual(profile.digest, digest(password)) }
    }

    @Synchronized fun current(profile: Profile) = profiles[profile.username] === profile

    @Synchronized fun add(label: String): NewCredentials {
        val name = label.trim()
        require(name.length in 1..48 && name.none(Char::isISOControl)) { "Enter a device name of 1–48 characters." }
        require(profiles.size < MAX_PROFILES) { "Remove an unused proxy device before adding another." }
        var id: String
        do { id = "pb-" + token(9) } while (id in profiles)
        val password = token(18)
        val added = LinkedHashMap(profiles).apply { put(id, Profile(id, name, digest(password), 0, 0, 0)) }
        check(persist(added)) { "Could not save the device while preserving the storage reserve." }
        profiles.putAll(added)
        return NewCredentials(id, password)
    }

    @Synchronized fun remove(id: String): Boolean {
        if (id !in profiles) return true
        val remaining = LinkedHashMap(profiles).apply { remove(id) }
        if (!persist(remaining)) return false
        profiles.remove(id)
        return true
    }

    @Synchronized fun snapshot() = JSONArray().apply { profiles.values.forEach { put(it.summary()) } }

    @Synchronized fun checkpoint() { persist(profiles) }

    private fun token(size: Int) = Base64.encodeToString(ByteArray(size).also(random::nextBytes),
        Base64.URL_SAFE or Base64.NO_PADDING or Base64.NO_WRAP)

    // These are 144-bit, generated-only passwords. Keep a one-way verifier and reveal each password at creation.
    private fun digest(value: String) = MessageDigest.getInstance("SHA-256").digest(value.toByteArray(Charsets.UTF_8))

    private fun persist(value: Map<String, Profile>): Boolean {
        val json = JSONArray().apply { value.values.forEach { entry ->
            put(entry.summary().put("digest", Base64.encodeToString(entry.digest, Base64.NO_WRAP)).apply { remove("sessions") })
        } }.toString()
        if (json == saved) return true
        if (!StorageReserve.canWrite(DeviceStatus.availableBytes(context), 32768, 0)) return false
        if (!prefs.edit().putString("profiles", json).commit()) return false
        saved = json
        return true
    }

    companion object { private const val MAX_PROFILES = 24 }
}

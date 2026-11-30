package net.oxog.phonebox.deskpanel

import org.json.JSONArray
import org.json.JSONObject

/**
 * The phone's own recent notifications for the panel's "Phone notifications" widget: the panel runs full screen, so
 * WhatsApp, Telegram or Instagram messages would otherwise go unseen. Fed by [PhoneNotificationListener] with what its
 * app list lets through (the same list the Mac gets), kept in memory only (never stored or logged), at most [MAX] of
 * them, and a notification the app removes (read on another device, dismissed) leaves the list too.
 */
object PanelNotifications {
    /** WiFiNotify (the owner's phone-to-phone relay) posts "App: title"; the app's name goes in the label instead. */
    const val RELAY_PKG = "com.local.wifinotify"

    /**
     * For a relayed notification: the original app's name (an "App: " prefix of the title, else the sub text unless it says
     * "from <phone>") and the title without that prefix. Any other notification keeps its own app label and title.
     */
    fun relayed(pkg: String, label: String, title: String, subText: String?): Pair<String, String> {
        if (pkg != RELAY_PKG) return label to title
        // WiFiNotify writes "Telegram: Mum" as the title and "from <phone>" as the sub text: the prefix names the app
        val colon = title.indexOf(": ")
        if (colon in 1..40) return title.substring(0, colon).trim() to title.substring(colon + 2).trim()
        val sub = subText?.trim().orEmpty()
        return if (sub.isNotEmpty() && !sub.startsWith("from ", ignoreCase = true)) sub.take(60) to title else label to title
    }

    private const val MAX = 30
    private data class Item(val key: String, val pkg: String, val app: String, val title: String, val text: String, val time: Long, val iconId: String?)
    private val items = ArrayList<Item>()
    /** The icons of the listed notifications (base64 PNG) by id; an icon no item uses any more is dropped. */
    private val icons = HashMap<String, String>()

    /** A short id for an icon: the same picture (every WhatsApp message) gets the same id. */
    fun iconId(icon: String): String = Integer.toHexString(icon.hashCode()) + Integer.toHexString(icon.length)

    fun icon(id: String): String? = synchronized(items) { icons[id] }

    fun posted(key: String, pkg: String, app: String, title: String, text: String, time: Long, icon: String? = null) {
        if (title.isBlank() && text.isBlank()) return
        synchronized(items) {
            val id = icon?.let { iconId(it).also { id -> icons[id] = it } }
            items.removeAll { it.key == key }
            items.add(0, Item(key, pkg, app, title.take(200), text.take(500), time, id))
            while (items.size > MAX) items.removeAt(items.size - 1)
            prune()
        }
    }

    private fun prune() { icons.keys.retainAll(items.mapNotNull { it.iconId }.toSet()) }

    fun removed(key: String) { synchronized(items) { items.removeAll { it.key == key }; prune() } }

    fun clear() { synchronized(items) { items.clear(); icons.clear() } }

    fun json(): String = synchronized(items) {
        JSONArray().apply {
            items.forEach { put(JSONObject().put("key", it.key).put("pkg", it.pkg).put("app", it.app)
                .put("title", it.title).put("text", it.text).put("time", it.time).put("icon", it.iconId ?: "")) }
        }.toString()
    }
}

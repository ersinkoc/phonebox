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
    private const val MAX = 30
    private data class Item(val key: String, val pkg: String, val app: String, val title: String, val text: String, val time: Long)
    private val items = ArrayList<Item>()

    fun posted(key: String, pkg: String, app: String, title: String, text: String, time: Long) {
        if (title.isBlank() && text.isBlank()) return
        synchronized(items) {
            items.removeAll { it.key == key }
            items.add(0, Item(key, pkg, app, title.take(200), text.take(500), time))
            while (items.size > MAX) items.removeAt(items.size - 1)
        }
    }

    fun removed(key: String) { synchronized(items) { items.removeAll { it.key == key } } }

    fun clear() { synchronized(items) { items.clear() } }

    fun json(): String = synchronized(items) {
        JSONArray().apply {
            items.forEach { put(JSONObject().put("key", it.key).put("pkg", it.pkg).put("app", it.app)
                .put("title", it.title).put("text", it.text).put("time", it.time)) }
        }.toString()
    }
}

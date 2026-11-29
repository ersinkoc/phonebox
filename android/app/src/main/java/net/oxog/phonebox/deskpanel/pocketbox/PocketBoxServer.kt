package net.oxog.phonebox.deskpanel.pocketbox

import android.content.Context
import android.content.SharedPreferences
import net.oxog.phonebox.deskpanel.AgentLink
import net.oxog.phonebox.deskpanel.pocketbox.http.AssetPaths
import net.oxog.phonebox.deskpanel.pocketbox.http.BrowserSessions
import net.oxog.phonebox.deskpanel.pocketbox.http.LocalHttpServer
import net.oxog.phonebox.deskpanel.pocketbox.http.NativeChannel
import org.json.JSONObject
import java.net.URLDecoder

/** One router and frontend for native WebView requests and authenticated local browsers. */
class PocketBoxServer(private val context: Context) : AutoCloseable {
    private val sessions = BrowserSessions { android.os.SystemClock.elapsedRealtime() }
    private val channel = NativeChannel(sessions.ownerToken()) { android.os.SystemClock.elapsedRealtime() }
    @Volatile private var peer = AgentLink(context)
    private val pairing = context.getSharedPreferences("pairing", Context.MODE_PRIVATE)
    private val pairingListener = SharedPreferences.OnSharedPreferenceChangeListener { _, _ ->
        val old = peer; peer = AgentLink(context); old.close()
    }
    private val http = LocalHttpServer(PocketBoxRuntime.PORT, ::route)
    fun start() { http.start(); pairing.registerOnSharedPreferenceChangeListener(pairingListener) }
    fun isRunning() = http.isRunning
    fun nativeChannel(): NativeChannel = channel
    fun pairingCode() = JSONObject().put("code", sessions.pairingCode()).put("expiresInSeconds", 120)
    override fun close() {
        pairing.unregisterOnSharedPreferenceChangeListener(pairingListener)
        http.close(); sessions.clear(); peer.close()
    }
    private fun json(code: Int, value: JSONObject): LocalHttpServer.Response =
        LocalHttpServer.Response.text(code, "application/json; charset=utf-8", value.toString())
    private fun error(code: Int, message: String) = json(code, JSONObject().put("error", message))
    private fun route(request: LocalHttpServer.Request): LocalHttpServer.Response {
        val nonce = request.header("x-pocketbox-nonce")
        val native = channel.validRequest(request.method, request.target, nonce,
            request.header("x-pocketbox-request-mac"), request.body)
        val response = dispatch(request, native)
        if (native) response.header("X-PocketBox-Response-Mac", channel.responseMac(request.method, request.target, nonce, response.status))
        return response
    }
    private fun dispatch(request: LocalHttpServer.Request, native: Boolean): LocalHttpServer.Response {
        val path = request.path
        if (path == "/login" && request.method == "GET") return asset("pocketbox-login.html")
        if (path in setOf("/assets/www/pocketbox.css", "/assets/www/pocketbox-login.js") && request.method == "GET")
            return asset(path.removePrefix("/assets/www/"))
        if (path == "/api/pocketbox/login") {
            if (request.method != "POST") return error(405, "Use POST.")
            val input = runCatching { JSONObject(String(request.body, Charsets.UTF_8)) }.getOrNull()
                ?: return error(400, "Invalid login request.")
            val login = sessions.login(input.optString("code"))
            return when (login.result) {
                BrowserSessions.Result.ACCEPTED -> json(200, JSONObject().put("ok", true))
                    .header("Set-Cookie", "pb-admin=" + login.token + "; Path=/; HttpOnly; SameSite=Strict; Max-Age=14400")
                BrowserSessions.Result.LOCKED -> error(429, "Too many attempts. Generate a new code in the app.")
                else -> error(401, "Pairing code invalid or expired.")
            }
        }
        if (!native && !sessions.authorize(request.header("authorization"), request.header("cookie"))) {
            return if (request.method == "GET" && (path == "/" || path.endsWith("/index.html")))
                LocalHttpServer.Response.text(302, "").header("Location", "/login")
            else error(401, "Authentication required.")
        }
        if (path == "/api/pocketbox/status" && request.method == "GET") return json(200, PocketBoxRuntime.status(context))
        if (path == "/api/pocketbox/proxy/action" && request.method == "POST") {
            val input = runCatching { JSONObject(String(request.body, Charsets.UTF_8)) }.getOrNull()
                ?: return error(400, "Invalid proxy request.")
            return json(200, PocketBoxProxy.action(context, input.optString("action"), input.optString("argument")))
        }
        if (path == "/api/pocketbox/pair" && request.method == "POST") return json(200, pairingCode())
        if (path == "/api/pocketbox/stop" && request.method == "POST")
            return json(200, JSONObject().put("requestedStop", true)).afterSend { PocketBoxRuntime.stopAfterReply(context) }
        if (path == "/api/pocketbox/logout" && request.method == "POST") {
            sessions.logout(request.header("cookie"))
            return json(200, JSONObject().put("ok", true)).header("Set-Cookie", "pb-admin=; Path=/; HttpOnly; SameSite=Strict; Max-Age=0")
        }
        if (path == "/api/pocketbox/guard" && request.method == "POST") {
            val parameters = runCatching { parameters(request.target) }.getOrNull()
                ?: return error(400, "Invalid settings.")
            if (parameters.keys != setOf("enabled", "height", "holdMs")) return error(400, "Invalid settings.")
            val enabled = when (parameters["enabled"]) { "true" -> true; "false" -> false; else -> return error(400, "Invalid enabled value.") }
            val height = parameters["height"]?.toFloatOrNull() ?: return error(400, "Invalid height.")
            val hold = parameters["holdMs"]?.toIntOrNull() ?: return error(400, "Invalid hold duration.")
            val problem = PocketBoxRuntime.setGuard(context, enabled, height, hold)
            return if (problem == null) json(200, PocketBoxRuntime.status(context)) else error(400, problem)
        }
        if (path.startsWith("/api/pocketbox/")) return error(405, "Unsupported operation.")
        if (path.startsWith("/agent/api/") && request.method in setOf("GET", "POST", "DELETE", "PUT")) {
            val remote = peer.request(request.method, request.target.removePrefix("/agent"),
                request.body.takeIf { it.isNotEmpty() }, request.header("content-type").takeIf { it.isNotEmpty() })
            return LocalHttpServer.Response(if (remote.code in 100..599 && remote.code !in 300..399) remote.code else 502,
                remote.contentType ?: "application/octet-stream", remote.body)
        }
        if (request.method != "GET") return error(405, "Use GET.")
        val file = AssetPaths.resolve(path) ?: return error(404, "Not found.")
        return asset(file)
    }
    private fun asset(file: String): LocalHttpServer.Response {
        val type = when (file.substringAfterLast('.')) {
            "html" -> "text/html; charset=utf-8"
            "js" -> "text/javascript; charset=utf-8"
            "css" -> "text/css; charset=utf-8"
            else -> "application/octet-stream"
        }
        return try { LocalHttpServer.Response(200, type, context.assets.open("www/" + file)) }
        catch (_: Exception) { error(404, "Not found.") }
    }
    private fun parameters(target: String): Map<String, String> {
        val result = mutableMapOf<String, String>()
        val query = target.substringAfter('?', "")
        for (part in query.split('&')) {
            val values = part.split('=', limit = 2)
            require(values.size == 2)
            val key = URLDecoder.decode(values[0], "UTF-8")
            require(!result.containsKey(key))
            result[key] = URLDecoder.decode(values[1], "UTF-8")
        }
        return result
    }
}

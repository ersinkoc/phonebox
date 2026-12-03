package net.oxog.phonebox.deskpanel

import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.ResolveInfo
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.drawable.Drawable
import android.util.AtomicFile
import android.webkit.WebResourceResponse
import androidx.webkit.WebViewAssetLoader
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayInputStream
import java.io.File
import java.io.IOException
import java.security.MessageDigest

/**
 * The phone's own apps and icons, without the computer or network.
 * The WebView bridge generates icons off the UI thread; the resource handler reads cacheDir/phoneicons.
 * Regenerate on every query so app updates, launcher changes and locale changes cannot leave stale icons.
 */
class PhoneApps(private val context: Context) {

    private val pm get() = context.packageManager
    private val iconDir get() = iconDir(context)

    /** Match the official app card's query; stable deduplication keeps labels, icons and launches on one entry. */
    private fun launcherActivities(): List<ResolveInfo> = try {
        val intent = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
        @Suppress("DEPRECATION")
        val infos = pm.queryIntentActivities(intent, 0)
        infos.filter {
            val activity = it.activityInfo ?: return@filter false
            val app = activity.applicationInfo ?: return@filter false
            val permission = activity.permission
            activity.packageName != context.packageName && PACKAGE_REGEX.matches(activity.packageName) &&
                activity.exported && activity.enabled && app.enabled &&
                (permission.isNullOrEmpty() || pm.checkPermission(permission, context.packageName) == PackageManager.PERMISSION_GRANTED)
        }.sortedBy { it.activityInfo.name }
            .distinctBy { it.activityInfo.packageName }
    } catch (_: Exception) { emptyList() }

    /** Only publish a PNG content version after its write succeeds, so the page can invalidate its icon cache. */
    fun list(): JSONArray {
        val infos = launcherActivities()
        val versions = writeIcons(infos)
        val apps = infos.map { info ->
            val pkg = info.activityInfo.packageName
            val label = runCatching { info.loadLabel(pm)?.toString()?.trim() }.getOrNull().orEmpty().ifEmpty { pkg }
            JSONObject().put("id", pkg).put("name", label).apply {
                versions[pkg]?.let { put("iconVersion", it) }
            }
        }.sortedWith { a, b -> a.getString("name").compareTo(b.getString("name"), ignoreCase = true) }
        return JSONArray(apps)
    }

    /** Re-query the allow-list for every launch; accept a package name, never an intent or component. */
    fun launch(pkg: String): Boolean {
        if (!PACKAGE_REGEX.matches(pkg)) return false
        return try {
            val info = launcherActivities().firstOrNull { it.activityInfo.packageName == pkg } ?: return false
            val intent = Intent.makeMainActivity(ComponentName(pkg, info.activityInfo.name))
            context.startActivity(intent)
            true
        } catch (_: Exception) { false }
    }

    /** Share the AtomicFile lock with readers so rendering cannot expose a partial PNG. */
    private fun writeIcons(infos: Collection<ResolveInfo>): Map<String, String> {
        val versions = LinkedHashMap<String, String>()
        for (info in infos) {
            val pkg = info.activityInfo.packageName
            val version = synchronized(ICON_LOCK) {
                val dir = iconDir
                val file = AtomicFile(File(dir, "$pkg.png"))
                try {
                    if (!dir.isDirectory && !dir.mkdirs()) throw IOException("Cannot create phone icon cache directory")
                    val png = renderPng(info.loadIcon(pm)) ?: throw IOException("Cannot encode phone app icon")
                    val digest = MessageDigest.getInstance("SHA-256").digest(png).joinToString("") { "%02x".format(it) }
                    val output = file.startWrite()
                    try {
                        output.write(png)
                        file.finishWrite(output)
                    } catch (e: Exception) {
                        file.failWrite(output)
                        throw e
                    }
                    digest
                } catch (_: Exception) {
                    // Let the page show its fallback instead of an icon from an old version or launcher entry.
                    file.delete()
                    null
                } catch (_: OutOfMemoryError) {
                    file.delete()
                    null
                }
            }
            if (version != null) versions[pkg] = version
        }
        return versions
    }

    private fun renderPng(drawable: Drawable): ByteArray? {
        val size = ICON_PX
        val bitmap = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        try {
            val canvas = Canvas(bitmap)
            // Keep regular, alias and adaptive icons centered without changing their proportions.
            val w = drawable.intrinsicWidth.takeIf { it > 0 } ?: size
            val h = drawable.intrinsicHeight.takeIf { it > 0 } ?: size
            val scale = minOf(size.toFloat() / w, size.toFloat() / h)
            val dw = (w * scale).toInt().coerceAtLeast(1)
            val dh = (h * scale).toInt().coerceAtLeast(1)
            drawable.setBounds((size - dw) / 2, (size - dh) / 2, (size - dw) / 2 + dw, (size - dh) / 2 + dh)
            drawable.draw(canvas)
            val out = java.io.ByteArrayOutputStream()
            return if (bitmap.compress(Bitmap.CompressFormat.PNG, 100, out)) out.toByteArray() else null
        } finally {
            bitmap.recycle()
        }
    }

    /** Restrict /phoneicons/<package>.png to package names, never paths or arbitrary files. */
    class IconHandler(private val dir: File) : WebViewAssetLoader.PathHandler {
        override fun handle(path: String): WebResourceResponse? {
            val name = path.removePrefix("/")
            if (!name.endsWith(".png")) return null
            val pkg = name.removeSuffix(".png")
            if (!PACKAGE_REGEX.matches(pkg)) return null
            return try {
                // Copy under the lock so the response does not share a file with the next regeneration.
                val png = synchronized(ICON_LOCK) { AtomicFile(File(dir, "$pkg.png")).readFully() }
                WebResourceResponse("image/png", null, 200, "OK",
                    mapOf("Cache-Control" to "no-store", "X-Content-Type-Options" to "nosniff"), ByteArrayInputStream(png))
            } catch (_: Exception) { null } catch (_: OutOfMemoryError) { null }
        }
    }

    companion object {
        private const val ICON_PX = 96
        private val PACKAGE_REGEX = Regex("[A-Za-z0-9_]+(\\.[A-Za-z0-9_]+)+")
        // Share across Activity recreation; directory creation and icon I/O stay on bridge or resource threads.
        private val ICON_LOCK = Any()
        fun iconDir(context: Context): File = File(context.cacheDir, "phoneicons")
    }
}

package net.oxog.phonebox.deskpanel.pocketbox.http;
/** Resolve only bundled files, never filesystem paths or percent-encoded traversal. */
public final class AssetPaths {
    private AssetPaths() {}
    public static String resolve(String path) {
        if (path == null || !path.startsWith("/") || path.startsWith("//") || path.contains("%") || path.contains("\\")) return null;
        if (path.equals("/")) return "index.html";
        String prefix = "/assets/www/";
        String file = path.startsWith(prefix) ? path.substring(prefix.length()) : path.substring(1);
        return file.matches("(widgets/)?[A-Za-z0-9_.-]+") && !file.contains("..") ? file : null;
    }
}

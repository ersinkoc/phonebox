using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public class WindowsAppsCatalogTests
{
    [Fact]
    public void ScanRootsFindsLnkAppsSkipsUninstallersAndAddsRemovesShortcut()
    {
        var root = Path.Combine(Path.GetTempPath(), "pb-winapps-" + Guid.NewGuid());
        var cfgPath = Path.Combine(root, "config.json");
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "Visual Studio Code.lnk"), "");
            File.WriteAllText(Path.Combine(root, "Uninstall Something.lnk"), "");
            File.WriteAllText(Path.Combine(root, "ReadMe.lnk"), "");

            var apps = WindowsAppsCatalog.ScanRoots([root]);
            var app = Assert.Single(apps);
            Assert.Equal("Visual Studio Code", app.Name);
            Assert.StartsWith(WindowsAppsCatalog.IdPrefix, app.Id);

            var store = new ConfigStore(cfgPath);
            var push = new PushStore(NullLogger<PushStore>.Instance);
            var (addStatus, _) = WindowsAppsCatalog.AddShortcut(app.Id, store, push, [root]);
            Assert.Equal(200, addStatus);
            Assert.Contains(store.Get().Shortcuts, s => s.Id == app.Id && s.Label == "Visual Studio Code");

            var (rmStatus, _) = WindowsAppsCatalog.RemoveShortcut(app.Id, store, push);
            Assert.Equal(200, rmStatus);
            Assert.DoesNotContain(store.Get().Shortcuts, s => s.Id == app.Id);

            // Browser allowlist checks for new PWA endpoints
            Assert.True(BrowserPanel.AllowedForBrowser("/api/browser/trackpad", "GET"));
            Assert.True(BrowserPanel.AllowedForBrowser("/api/browser/trackpad", "POST"));
            Assert.True(BrowserPanel.AllowedForBrowser("/api/browser/android-page", "POST"));
            Assert.True(BrowserPanel.AllowedForBrowser("/api/shortcuts/windows-apps", "GET"));
            Assert.True(BrowserPanel.AllowedForBrowser("/api/shortcuts/windows-apps/add", "POST"));
            Assert.True(BrowserPanel.AllowedForBrowser("/api/shortcuts/windows-apps/remove", "POST"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}

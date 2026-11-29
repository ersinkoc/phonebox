using System.Net.Sockets;
using PhoneBox.Agent;
using Xunit;

/// <summary>Where the agent looks for Discord's IPC socket on Linux, including a Flatpak or Snap Discord.</summary>
public sealed class DiscordIpcPathTests
{
    private static Func<string, string?> Env(params (string Key, string Value)[] vars) =>
        key => vars.FirstOrDefault(v => v.Key == key).Value;

    [Fact]
    public void TheRuntimeFolderComesFirstThenTheSandboxes()
    {
        var paths = DiscordMonitor.IpcSockets(Env(("XDG_RUNTIME_DIR", "/run/user/1000"))).ToList();
        Assert.Equal("/run/user/1000/discord-ipc-0", paths[0]);
        Assert.Equal("/run/user/1000/discord-ipc-9", paths[9]);
        Assert.Equal("/tmp/discord-ipc-0", paths[10]);
        Assert.Contains("/run/user/1000/app/com.discordapp.Discord/discord-ipc-0", paths); // Flatpak
        Assert.Contains("/run/user/1000/snap.discord/discord-ipc-0", paths);                 // Snap
        Assert.Contains("/run/user/1000/app/dev.vencord.Vesktop/discord-ipc-0", paths);
        Assert.True(paths.IndexOf("/tmp/discord-ipc-9") < paths.IndexOf("/run/user/1000/app/com.discordapp.Discord/discord-ipc-0"));
        Assert.Equal(paths.Count, paths.Distinct().Count());
    }

    [Fact]
    public void WithoutARuntimeFolderTheTemporaryFoldersAreUsed()
    {
        var paths = DiscordMonitor.IpcSockets(Env(("TMPDIR", "/var/folders/x/T"))).ToList(); // macOS
        Assert.Equal("/var/folders/x/T/discord-ipc-0", paths[0]);
        Assert.Contains("/tmp/discord-ipc-0", paths);
    }

    [Fact]
    public async Task AFlatpakDiscordsSocketIsReached()
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "pb-ipc-" + Guid.NewGuid().ToString("N")[..8]); // a socket path has ~100 bytes
        var dir = Path.Combine(root, "app", "com.discordapp.Discord");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "discord-ipc-0");
        try
        {
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen(1);
            var accepted = listener.AcceptAsync();
            await using var stream = await DiscordMonitor.ConnectIpc(DiscordMonitor.IpcSockets(Env(("XDG_RUNTIME_DIR", root))), CancellationToken.None);
            using var server = await accepted.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(server.Connected);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task NoSocketAnywhereSaysDiscordIsNotRunning()
    {
        var root = Path.Combine(Path.GetTempPath(), "pb-ipc-" + Guid.NewGuid().ToString("N")[..8]);
        await Assert.ThrowsAsync<IOException>(() => DiscordMonitor.ConnectIpc(
            DiscordMonitor.IpcSockets(Env(("XDG_RUNTIME_DIR", root))).Where(p => p.StartsWith(root)), CancellationToken.None));
    }
}

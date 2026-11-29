using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

public sealed class PiHookTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static string TempDir(string tag)
    {
        var dir = Path.Combine(Path.GetTempPath(), "phonebox-pi-hook-" + tag + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void InstallWritesAnExtensionThatAsksOnlyForDangerousTools()
    {
        var dir = TempDir("install");
        try
        {
            var path = Path.Combine(dir, "extensions", PiHook.FileName);

            Assert.Null(PiHook.Configure(true, 18765, 30, path, PiHook.PiSource));
            Assert.True(PiHook.Installed(path));
            var text = File.ReadAllText(path);
            Assert.Contains("127.0.0.1:18765" + PiHook.Endpoint, text);
            Assert.Contains("pi.on(\"tool_call\"", text);
            Assert.Contains("PHONEBOX_SOURCE = \"Pi\"", text);
            // only the tools that change something on this computer: a read never reaches the phone
            Assert.Contains("bash: \"Bash\", write: \"Write\", edit: \"Edit\"", text);
            Assert.DoesNotContain("read:", text);
            // a name every object carries (toString, constructor) is not a dangerous tool
            Assert.Contains("Object.hasOwn(PHONEBOX_TOOLS, event.toolName)", text);
            // the answer the panel sends back is Pi's own shape ({ block: true }), not Claude Code's
            Assert.Contains("body?.block === true", text);
            Assert.DoesNotContain("hookSpecificOutput", text);
            // fail-open: no answer returns before blocking anything
            Assert.Contains("return; // no answer of any kind: the call goes on", text);

            // installing again replaces the file instead of appending a second hook
            Assert.Null(PiHook.Configure(true, 18766, 30, path, PiHook.PiSource));
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(path), "pi.on\\(\"tool_call\""));

            Assert.Null(PiHook.Configure(false, 18766, 30, path, PiHook.PiSource));
            Assert.False(PiHook.Installed(path));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AForeignFileAtTheHookPathIsLeftAlone()
    {
        var dir = TempDir("foreign");
        try
        {
            var path = Path.Combine(dir, "extensions", PiHook.FileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "export default function () { /* mine */ }\n");

            Assert.NotNull(PiHook.Configure(true, 18765, 30, path, PiHook.PiSource));
            Assert.Equal("export default function () { /* mine */ }\n", File.ReadAllText(path));
            Assert.False(PiHook.Installed(path));

            // and removing takes nothing away: it is not ours
            Assert.Null(PiHook.Configure(false, 18765, 30, path, PiHook.PiSource));
            Assert.True(File.Exists(path));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void EachAgentFolderIsListedOnceWithItsOwnLabel()
    {
        var dir = TempDir("targets");
        try
        {
            var pi = Path.Combine(dir, "pi-agent");
            Directory.CreateDirectory(pi);

            var targets = PiHook.Targets(pi, Path.Combine(dir, "missing-shell"));
            Assert.Equal(2, targets.Count);
            Assert.Equal(PiHook.PiSource, targets[0].Label);
            Assert.True(targets[0].Exists);
            Assert.False(targets[0].Installed);
            // a folder that is not there is listed but never written
            Assert.False(targets[1].Exists);
            Assert.Equal(PiHook.GentleShellSource, targets[1].Label);

            // PI_CODING_AGENT_DIR pointing at Gentle Shell's folder is one folder, and it is Pi's
            Assert.Single(PiHook.Targets(pi, pi));
        }
        finally { Directory.Delete(dir, true); }
    }
    [Fact]
    public void TargetsIgnoreTheEnvironmentOfThisProcess()
    {
        // this process inherits PI_CODING_AGENT_DIR from whatever launched it (Gentle Shell does), which says nothing
        // about the user's Pi: the folders are fixed, so the hook lands in ~/.pi/agent and in Gentle Shell's own folder
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var targets = PiHook.Targets();
        Assert.Equal(Path.Combine(home, ".pi", "agent", "extensions", PiHook.FileName), targets[0].Path);
        Assert.Equal(Path.Combine(home, ".gentle-shell", "agent", "extensions", PiHook.FileName), targets[1].Path);
    }

    [Fact]
    public async Task DenyFromThePhoneBlocksTheToolCall()
    {
        var dir = TempDir("deny");
        var (cfg, approvals, sessions, push) = Setup(dir, """{"claude":{"phoneApprovals":true,"timeoutSec":30},"pi":{"phoneApprovals":true}}""");
        try
        {
            Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

            var pending = PiHook.HandleAsync(Json("""
                {"hook_event_name":"PermissionRequest","source":"Pi","session_id":"","cwd":"/work/phonebox",
                 "tool_name":"Bash","tool_input":{"command":"rm -rf build"}}
                """), cfg, approvals, sessions, CancellationToken.None);

            var approval = Assert.Single(approvals.Snapshot());
            Assert.Equal(PiHook.PiSource, approval.Source);
            Assert.Equal("phonebox", approval.Project);
            Assert.Equal("Run a command", approval.Tool);
            Assert.Equal("rm -rf build", approval.Detail);
            Assert.True(approval.HighRisk);

            Assert.True(approvals.Decide(approval.Id, "deny"));
            var output = JsonSerializer.Serialize(await pending);
            Assert.Contains("\"block\":true", output);
            Assert.Contains("Denied from the PhoneBox panel.", output);
        }
        finally { push.Dispose(); Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task AllowAndNoAnswerLeaveTheToolCallAlone()
    {
        var dir = TempDir("allow");
        var (cfg, approvals, sessions, push) = Setup(dir, """{"claude":{"phoneApprovals":true,"timeoutSec":30},"pi":{"phoneApprovals":true}}""");
        try
        {
            Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            var asked = Json("""
                {"hook_event_name":"PermissionRequest","source":"Pi","session_id":"","cwd":"/work/phonebox",
                 "tool_name":"Write","tool_input":{"file_path":"/work/phonebox/notes.md","content":"hello"}}
                """);

            var allowed = PiHook.HandleAsync(asked, cfg, approvals, sessions, CancellationToken.None);
            Assert.True(approvals.Decide(Assert.Single(approvals.Snapshot()).Id, "allow"));
            Assert.Null(await allowed);

            // nothing typed on the phone, or the agent going away: the call is not blocked (fail-open)
            using var gone = new CancellationTokenSource();
            var unanswered = PiHook.HandleAsync(asked, cfg, approvals, sessions, gone.Token);
            gone.Cancel();
            Assert.Null(await unanswered);
        }
        finally { push.Dispose(); Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task TheSwitchOffPutsNoCardUp()
    {
        var dir = TempDir("off");
        var (cfg, approvals, sessions, push) = Setup(dir, """{"claude":{"phoneApprovals":true,"timeoutSec":30},"pi":{"phoneApprovals":false}}""");
        try
        {
            Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

            var output = await PiHook.HandleAsync(Json("""
                {"hook_event_name":"PermissionRequest","source":"Pi","session_id":"","cwd":"/work/phonebox",
                 "tool_name":"Edit","tool_input":{"file_path":"/work/phonebox/a.cs"}}
                """), cfg, approvals, sessions, CancellationToken.None);

            Assert.Null(output);
            Assert.Empty(approvals.Snapshot());
        }
        finally { push.Dispose(); Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task GentleShellsCardCarriesItsOwnLabelAndSettlesByItsOwnSwitch()
    {
        var dir = TempDir("shell");
        var (cfg, approvals, sessions, push) = Setup(dir, """
                {"claude":{"phoneApprovals":true,"timeoutSec":30},
                 "pi":{"phoneApprovals":false},"gentleShell":{"phoneApprovals":true}}
                """);
        try
        {
            Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

            var pending = PiHook.HandleAsync(Json("""
                {"hook_event_name":"PermissionRequest","source":"Gentle Shell","session_id":"","cwd":"/work/phonebox",
                 "tool_name":"Edit","tool_input":{"file_path":"/work/phonebox/a.cs","new_string":"x"}}
                """), cfg, approvals, sessions, CancellationToken.None);

            var approval = Assert.Single(approvals.Snapshot());
            Assert.Equal(PiHook.GentleShellSource, approval.Source);
            Assert.True(approvals.Decide(approval.Id, "deny"));
            Assert.Contains("\"block\":true", JsonSerializer.Serialize(await pending));
        }
        finally { push.Dispose(); Directory.Delete(dir, true); }
    }

    // the store lives as long as the test: a disposed one would swallow the card the phone is meant to see
    private static (ConfigStore, ApprovalStore, SessionMonitor, PushStore) Setup(string dir, string configJson)
    {
        var cfgPath = Path.Combine(dir, "config.json");
        File.WriteAllText(cfgPath, configJson);
        var cfg = new ConfigStore(cfgPath);
        var push = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(dir, "push.json"));
        var approvals = new ApprovalStore(push, NullLogger<ApprovalStore>.Instance);
        var sessions = new SessionMonitor(NullLogger<SessionMonitor>.Instance);
        return (cfg, approvals, sessions, push);
    }
}

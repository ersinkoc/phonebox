#if WINDOWS
using System.Diagnostics;
using System.Windows.Automation;

namespace PhoneBox.Agent;

internal static class DesktopCodex
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static string Clean(string s) => string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static async Task<(int Status, object Body)> SendAsync(AntigravityChat.PromptRequest request, CancellationToken ct)
    {
        if (request.Agent != "codex" || request.SessionId is not { } id || !id.StartsWith("codex:rollout-", StringComparison.Ordinal)
            || request.Images?.Count > 0 || request.Prompt?.Trim() is not { Length: > 0 and <= 64000 } prompt)
            return (400, new { error = "Send via PC requires a Codex session and text only." });
        if (!await Gate.WaitAsync(0, ct)) return (409, new { error = "Another desktop send is in progress." });
        try
        {
            var file = CodexChat.FindRollout(id);
            if (file == null) return (404, new { error = "Cannot find this local Codex chat." });
            var recent = CodexChat.ReadRollout(file).Messages.Where(m => m.Role == "user")
                .TakeLast(2).Select(m => Clean(m.Text)).ToArray();
            var error = await Task.Run(() => Deliver(recent, prompt, ct), ct);
            if (error != null) return (409, new { error });
            return (200, new { ok = true, desktop = true });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (502, new { error = "Desktop delivery uncertain. Check the open Codex chat before retrying." });
        }
        finally { Gate.Release(); }
    }

    private static AutomationElement[] Elements(AutomationElement root)
    {
        // A streaming response replaces transcript nodes while we inspect the window.
        var cache = new CacheRequest();
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.ClassNameProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.IsEnabledProperty);
        using var active = cache.Activate();
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                var nodes = root.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().ToArray();
                foreach (var node in nodes) _ = node.Cached.Name;
                return nodes;
            }
            catch (Exception e) when (attempt < 3 && (e is ElementNotAvailableException || e.HResult == unchecked((int)0x80040201)))
            {
                Thread.Sleep(180);
            }
        }
    }

    private static bool Matches(AutomationElement[] nodes, string[] recent)
    {
        var messages = new List<string>();
        for (var i = 0; i < nodes.Length - 1; ++i)
            if (nodes[i].Cached.Name == "You said:" && nodes[i+1].Cached.ControlType == ControlType.Text)
                messages.Add(Clean(nodes[i+1].Cached.Name));
        return recent.Length >= 1 && recent.Sum(x => x.Length) >= 16 && messages.TakeLast(recent.Length).SequenceEqual(recent);
    }

    internal static string? Deliver(string[] recent, string prompt, CancellationToken ct, bool probe = false)
    {
        const string mismatch = "Cannot verify this chat. Keep the matching Codex conversation visible on the PC with its latest messages.";
        var targets = new List<(AutomationElement Root, AutomationElement Editor)>();
        foreach (var process in Process.GetProcessesByName("ChatGPT").Concat(Process.GetProcessesByName("Codex")))
        {
            using (process)
            {
                if (process.MainWindowHandle == IntPtr.Zero || process.MainModule?.FileName is not { } path
                    || !path.StartsWith(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                        "WindowsApps", "OpenAI.Codex_"), StringComparison.OrdinalIgnoreCase)) continue;
                var root = AutomationElement.FromHandle(process.MainWindowHandle);
                var nodes = Elements(root);
                if (nodes.Length < 20) { Thread.Sleep(450); nodes = Elements(root); }
                if (!Matches(nodes, recent)) continue;
                foreach (var node in nodes.Where(n => n.Cached.ControlType == ControlType.Edit &&
                    n.Cached.ClassName.Split(' ').Contains("ProseMirror") && !n.Cached.IsOffscreen))
                    targets.Add((root, node));
            }
        }
        if (targets.Count != 1) return mismatch;
        var (window, editor) = targets.Single();
        var field = (ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern);
        if (!string.IsNullOrWhiteSpace(field.Current.Value))
            return "The PC already has a draft. Send or clear it first.";
        ct.ThrowIfCancellationRequested();
        var invoked = false;
        try
        {
            field.SetValue(prompt);
            Thread.Sleep(400);
            var nodes = Elements(window);
            if (!Matches(nodes, recent) || !Clean(field.Current.Value).Equals(Clean(prompt), StringComparison.Ordinal))
                return "The desktop chat or draft changed. Nothing was sent.";
            var buttons = nodes.SkipWhile(n => n.Cached.ControlType != ControlType.Edit || !Automation.Compare(n, editor)).Skip(1)
                .Where(n => n.Cached.ControlType == ControlType.Button && n.Cached.IsEnabled && !n.Cached.IsOffscreen &&
                    n.Cached.Name is "Send" or "Send message" or "Send prompt" or "Steer" or "Queue" or "Queue message").ToArray();
            if (buttons.Length != 1) return "No unambiguous desktop send button is available.";
            var action = (InvokePattern)buttons.Single().GetCurrentPattern(InvokePattern.Pattern);
            if (buttons[0].Current.Name != buttons[0].Cached.Name || field.Current.Value.Trim() != prompt)
                return "The PC composer changed. Nothing was sent.";
            if (probe) return null;
            ct.ThrowIfCancellationRequested();
            invoked = true;
            action.Invoke();
            for (var i = 0; i < 20; ++i)
            {
                Thread.Sleep(100);
                if (string.IsNullOrWhiteSpace(field.Current.Value)) return null;
            }
            return "Check the desktop draft before retrying. Send was not confirmed.";
        }
        finally
        {
            if (!invoked && field.Current.Value.Trim() == prompt) field.SetValue("");
        }
    }
}
#endif

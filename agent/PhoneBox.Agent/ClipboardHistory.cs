namespace PhoneBox.Agent;

public sealed record ClipItem(int Id, string Text, int Chars, long At);

/// <summary>
/// Clipboard history widget: the last <see cref="MaxItems"/> texts copied on this computer, so the phone can put one back.
/// Nothing is recorded unless a Clipboard history widget on an enabled page has "Remember what is copied" switched on
/// (off by default); turning it off, or removing or hiding the widget, forgets the list. The texts are kept in memory
/// only: never written to disk and never logged. A copy that Windows marks as private (password managers set
/// ExcludeClipboardContentFromMonitorProcessing or CanIncludeInClipboardHistory = 0) is never taken. Pasting it into the
/// window in front (Ctrl+V) is a second option of the widget, also off by default: it types on the computer.
/// Windows only for now: elsewhere the widget says so.
/// </summary>
public sealed class ClipboardHistory(ConfigStore config, ILogger<ClipboardHistory> log) : BackgroundService
{
    internal const int MaxItems = 10;
    internal const int MaxChars = 20_000;
    /// <summary>What the phone gets of each text: the start, enough to recognise it.</summary>
    internal const int ShownChars = 300;
    private readonly object _gate = new();
    private readonly List<ClipItem> _items = [];
    private int _nextId = 1;

    private IEnumerable<WidgetConfig> Widgets() =>
        config.Get().Widgets(enabledPagesOnly: true).Where(w => w.Type == "clipboard");

    /// <summary>Recording is on while a widget on an enabled page allows it.</summary>
    public bool Recording => OperatingSystem.IsWindows() && Widgets().Any(w => w.Bool("record") == true);

    /// <summary>Putting an item back also pastes it, while a widget on an enabled page allows that.</summary>
    internal bool PasteAllowed => Widgets().Any(w => w.Bool("record") == true && w.Bool("paste") == true);

    public IReadOnlyList<ClipItem> Snapshot()
    {
        lock (_gate) return _items.Select(i => i with { Text = i.Text.Length > ShownChars ? i.Text[..ShownChars] + "…" : i.Text }).ToList();
    }

    /// <summary>Adds a copy at the top; an equal text already in the list moves up instead of showing twice.</summary>
    internal static List<ClipItem> Add(List<ClipItem> items, string text, int id, long at)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxChars) return items;
        var next = items.Where(i => i.Text != text).ToList();
        next.Insert(0, new ClipItem(id, text, text.Length, at));
        if (next.Count > MaxItems) next.RemoveRange(MaxItems, next.Count - MaxItems);
        return next;
    }

    internal void Remember(string text)
    {
        lock (_gate)
        {
            var next = Add(_items, text, _nextId, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            if (ReferenceEquals(next, _items)) return;
            _nextId++;
            _items.Clear();
            _items.AddRange(next);
        }
    }

    public void Clear() { lock (_gate) _items.Clear(); }

    /// <summary>Puts an item back on the clipboard (and pastes it when the widget allows); false when it is gone.</summary>
    public bool Use(int id)
    {
        if (!Recording) return false;
        string? text;
        lock (_gate) text = _items.FirstOrDefault(i => i.Id == id)?.Text;
        if (text is null) return false;
        try { Clipboard.SetText(text); }
        catch (Exception ex) { log.LogDebug("clipboard history: {Msg}", ex.Message); return false; } // never the text itself
#if WINDOWS
        if (PasteAllowed) { Thread.Sleep(80); KeySender.SendKeys("ctrl+v"); }
#endif
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
#if WINDOWS
        uint seen = 0;
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(500, ct);
            if (!Recording) { if (seen != 0) { Clear(); seen = 0; } continue; }
            var seq = GetClipboardSequenceNumber();
            if (seq == seen) continue;
            var first = seen == 0;
            seen = seq;
            if (first) continue; // only what is copied after recording starts, not what was on the clipboard before
            if (ReadAllowedText() is { } text) Remember(text);
        }
#else
        log.LogDebug("clipboard history: Windows only");
        await Task.CompletedTask;
#endif
    }

#if WINDOWS
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

    /// <summary>The copied text, unless the app that copied it asked for it to be left out of clipboard history.</summary>
    private string? ReadAllowedText()
    {
        string? text = null;
        var thread = new Thread(() =>
        {
            // another app may hold the clipboard for a moment: a few tries, then this copy is skipped
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { text = Read(); return; }
                catch (System.Runtime.InteropServices.ExternalException) { Thread.Sleep(60); }
                catch (Exception ex) { log.LogDebug("clipboard history: {Msg}", ex.Message); return; }
            }
        });
        thread.SetApartmentState(ApartmentState.STA); // the clipboard is reached from a single-threaded apartment
        thread.IsBackground = true;
        thread.Start();
        thread.Join(2000);
        return text;
    }

    private static string? Read()
    {
        var data = System.Windows.Forms.Clipboard.GetDataObject();
        if (data is null) return null;
        if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore")) return null;
        if (data.GetDataPresent("CanIncludeInClipboardHistory") && data.GetData("CanIncludeInClipboardHistory") is MemoryStream ms
            && ms.Length >= 4 && BitConverter.ToInt32(ms.ToArray(), 0) == 0) return null;
        return data.GetDataPresent(System.Windows.Forms.DataFormats.UnicodeText)
            ? data.GetData(System.Windows.Forms.DataFormats.UnicodeText) as string : null;
    }
#endif
}

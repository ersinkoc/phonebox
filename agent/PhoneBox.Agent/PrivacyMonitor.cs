namespace PhoneBox.Agent;

/// <param name="Mic">Whether an app is using a microphone; null where this cannot be detected.</param>
public sealed record PrivacySnapshot(bool? Mic, bool? Camera, IReadOnlyList<string> MicApps, IReadOnlyList<string> CameraApps);

/// <summary>
/// Is the microphone or the camera in use, and by which app? For the "On air" widget and rules.
///  - Windows: recording sessions on the microphones (Core Audio) and the camera streams Media Foundation reports.
///    The privacy consent store (behind the taskbar's microphone and camera icons) is the fallback where those can't
///    be read: Windows 11 stopped updating it in late 2026 builds (26200 with the October updates, 26300).
///  - Linux: ALSA capture streams that are running, and processes with a /dev/video* device open.
///  - macOS: what the menu bar's microphone and camera dots show, from CoreAudio and CoreMediaIO (see Unix/MacPrivacyProbe.cs).
/// Only what something uses is read (<see cref="Wanted"/>): with no On air widget on an enabled page and no rule on the
/// microphone or camera nothing is probed, and the snapshot is null. On Linux the camera probe looks at every process's
/// open files, thousands of them, so it runs only while an On air widget or a rule needs the camera.
/// </summary>
public sealed class PrivacyMonitor(ILogger<PrivacyMonitor> log, ConfigStore? config = null) : BackgroundService
{
    /// <summary>A snapshot, which of the two it was read for and when each was, in one piece, so nobody sees one without the others.</summary>
    private sealed record Reading(PrivacySnapshot Snapshot, bool Mic, bool Camera, long MicAt, long CameraAt);
    private volatile Reading? _reading;

    public PrivacySnapshot? Snapshot() => _reading?.Snapshot;

    /// <summary>How long a condition goes by a reading when no newer one succeeds; what the phones show stays until then.</summary>
    internal const int StaleMs = 10_000;
    /// <summary>For tests: the clock, the apps instead of the computer's, and whether one read gives both.</summary>
    internal Func<long> Now = () => Environment.TickCount64;
    internal Func<bool, bool, (List<string> Mic, List<string> Camera)>? Probe;
    internal bool ReadsBoth = !OperatingSystem.IsLinux();

    /// <summary>The reads that run right now: the microphone's and the camera's, one and the same where one read gives both.</summary>
    private readonly Task<(List<string> Mic, List<string> Camera, long At)>?[] _running = new Task<(List<string>, List<string>, long)>?[2];

    /// <summary>
    /// Reads the microphone and the camera, as asked. Whoever asks while such a read still runs, the monitor or a macro,
    /// gets that one's answer: none is ever started a second time.
    /// </summary>
    private async Task<(List<string> Mic, List<string> Camera, long MicAt, long CameraAt)> ReadShared(bool mic, bool camera)
    {
        Task<(List<string> Mic, List<string> Camera, long At)>? micRead, cameraRead;
        lock (_running)
        {
            if (ReadsBoth && _running[0] is null or { IsCompleted: true }) _running[0] = _running[1] = Task.Run(() => Timed(true, true));
            if (!ReadsBoth && mic && _running[0] is null or { IsCompleted: true }) _running[0] = Task.Run(() => Timed(true, false));
            if (!ReadsBoth && camera && _running[1] is null or { IsCompleted: true }) _running[1] = Task.Run(() => Timed(false, true));
            (micRead, cameraRead) = (mic ? _running[0] : null, camera ? _running[1] : null);
        }
        var forMic = micRead is null ? ([], [], 0) : await micRead;
        var forCamera = cameraRead is null ? ([], [], 0) : await cameraRead;
        return (forMic.Mic, forCamera.Camera, forMic.At, forCamera.At);
    }

    /// <summary>One read with the time it was taken: the two can end far apart, and each ages from its own end.</summary>
    private (List<string> Mic, List<string> Camera, long At) Timed(bool mic, bool camera)
    {
        var (micApps, cameraApps) = (Probe ?? Read)(mic, camera);
        return (micApps, cameraApps, Now());
    }

    /// <summary>
    /// The apps using the microphone (or the camera), or null when that isn't known. When nothing has it read, a
    /// <paramref name="once"/> reads it now, for at most that long.
    /// </summary>
    internal IReadOnlyList<string>? Apps(bool camera, TimeSpan? once)
    {
        if (_reading is { } r && (camera ? r.Camera : r.Mic) && Now() - (camera ? r.CameraAt : r.MicAt) <= StaleMs) return camera ? r.Snapshot.CameraApps : r.Snapshot.MicApps;
        if (once is not { } limit) return null;
        var now = ReadShared(!camera, camera);
        try { return now.Wait(limit) ? camera ? now.Result.Camera : now.Result.Mic : null; }
        catch (AggregateException ex) { log.LogDebug("privacy: {Msg}", ex.GetBaseException().Message); return null; }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        string? lastLog = null;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var (wantMic, wantCamera) = WantedNow();
                if (!wantMic && !wantCamera)
                {
                    _reading = null;
                    lastLog = null;
                    await Task.Delay(2000, ct);
                    continue;
                }
                // what is no longer asked for goes at once: also when the reading below fails, and while it takes long
                KeepOnlyWanted();
                var reading = ReadShared(wantMic, wantCamera);
                while (await Task.WhenAny(reading, Task.Delay(2000, ct)) != reading)
                {
                    ct.ThrowIfCancellationRequested();
                    KeepOnlyWanted();
                }
                var (mic, cam, micAt, cameraAt) = await reading;
                // and what stopped being asked for meanwhile goes neither to the phones nor to the log
                var (stillMic, stillCamera) = WantedNow();
                (wantMic, wantCamera) = (wantMic && stillMic, wantCamera && stillCamera);
                if (!wantMic && !wantCamera) continue; // the next pass clears it, or reads what is wanted now
                if (!wantMic) mic = [];
                if (!wantCamera) cam = [];
                _reading = Only(mic, cam, wantMic, wantCamera, micAt, cameraAt);
                var line = $"mic: {(mic.Count > 0 ? string.Join(", ", mic) : "off")}, camera: {(cam.Count > 0 ? string.Join(", ", cam) : "off")}";
                if (line != lastLog) { if (lastLog is not null) log.LogInformation("{State}", line); lastLog = line; }
            }
            catch (Exception ex) { log.LogDebug("privacy: {Msg}", ex.Message); }
            await Task.Delay(2000, ct);
        }
    }

    private static Reading Only(IReadOnlyList<string> mic, IReadOnlyList<string> camera, bool hasMic, bool hasCamera, long micAt, long cameraAt)
    {
        if (!hasMic) mic = [];
        if (!hasCamera) camera = [];
        return new(new(mic.Count > 0, camera.Count > 0, mic, camera), hasMic, hasCamera, micAt, cameraAt);
    }

    private (bool Mic, bool Camera) WantedNow() => config is null ? (true, true) : Wanted(config.Get());

    private void KeepOnlyWanted()
    {
        var (mic, camera) = WantedNow();
        if (_reading is not { } r || (mic || !r.Mic) && (camera || !r.Camera)) return;
        _reading = mic && r.Mic || camera && r.Camera
            ? Only(r.Snapshot.MicApps, r.Snapshot.CameraApps, r.Mic && mic, r.Camera && camera, r.MicAt, r.CameraAt) : null;
    }

    /// <summary>
    /// What reads the microphone and camera state: an On air widget on an enabled page (or in an enabled Smart Stack
    /// child) that lights up for them, an enabled rule on mic-in-use or camera-in-use, and a macro with such an if: whose
    /// key is on an enabled page or that a rule runs.
    /// </summary>
    internal static (bool Mic, bool Camera) Wanted(AgentConfig cfg)
    {
        bool mic = false, camera = false;
        foreach (var w in cfg.Widgets(enabledPagesOnly: true))
        {
            // the Meeting status widget is drawn by the On air code and has no source option: both
            if (w.Type is not ("onair" or "meeting-status")) continue;
            var source = w.Str("source") is { Length: > 0 } set ? set : "both"; // as the phone reads it: empty is both
            mic |= source is "both" or "mic";
            camera |= source is "both" or "camera";
        }
        foreach (var r in cfg.Rules)
        {
            if (!r.Enabled) continue;
            mic |= r.Uses("mic-in-use");
            camera |= r.Uses("camera-in-use");
        }
        var (macroMic, macroCamera) = MacroFlow.Reads(cfg);
        return (mic || macroMic, camera || macroCamera);
    }

    /// <summary>The apps using the microphone and the camera. Windows and macOS read both together; Linux reads only
    /// the one asked for, since its camera probe is the expensive one.</summary>
    private static (List<string> Mic, List<string> Camera) Read(bool wantMic, bool wantCamera)
    {
#if WINDOWS
        var mic = CaptureSessions();
        var camera = CameraActivity.Streaming();
        if (mic is not null && camera is not null) return (mic, camera);
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in System.Diagnostics.Process.GetProcesses()) using (p) { try { running.Add(p.ProcessName); } catch { } }
        return (mic ?? ConsentStore("microphone", running), camera ?? ConsentStore("webcam", running));
#else
        return OperatingSystem.IsMacOS() ? MacPrivacyProbe.Read() : (wantMic ? LinuxMic() : [], wantCamera ? LinuxCamera() : []);
#endif
    }

    /// <summary>The session's own name, or the process name; "Windows" for the system's own sessions.</summary>
    internal static string SessionName(int pid, string? displayName)
    {
        if (!string.IsNullOrWhiteSpace(displayName) && !displayName.StartsWith('@')) return displayName.Trim();
        if (pid == 0) return "Windows";
        return ProcessName(pid) ?? "an app";
    }

    internal static List<string> Distinct(IEnumerable<string> apps) =>
        apps.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    internal static string? ProcessName(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return p.ProcessName; } catch { return null; }
    }

#if WINDOWS
    /// <summary>
    /// Apps with a recording session that is running (not just open) on any active microphone; null when Core Audio
    /// can't be read.
    /// </summary>
    private static List<string>? CaptureSessions()
    {
        var apps = new List<string>();
        try
        {
            using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            using var all = en.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.DeviceState.Active);
            foreach (var d in all)
            using (d)
            {
                try
                {
                    var list = d.AudioSessionManager.Sessions;
                    for (var i = 0; i < list.Count; i++)
                    using (var s = list[i])
                    {
                        try
                        {
                            if (s.State != NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive) continue;
                            apps.Add(SessionName((int)s.GetProcessID, s.DisplayName));
                        }
                        catch (System.Runtime.InteropServices.COMException) { /* the session ended meanwhile */ }
                    }
                }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or NotSupportedException) { return null; }
        return Distinct(apps);
    }

    /// <summary>
    /// Apps whose last use of the capability has started but not stopped. An app that crashed mid-call leaves such an
    /// entry behind, so desktop apps must still be running, and store apps must have started within 12 hours.
    /// </summary>
    private static List<string> ConsentStore(string capability, HashSet<string> running)
    {
        var staleBefore = DateTime.Now.AddHours(-12).ToFileTime();
        var apps = new List<string>();
        using var root = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
            $@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{capability}");
        if (root is null) return apps;
        void Scan(Microsoft.Win32.RegistryKey key, bool desktopApps)
        {
            foreach (var name in key.GetSubKeyNames())
            {
                using var sub = key.OpenSubKey(name);
                if (sub is null) continue;
                if (name == "NonPackaged") { Scan(sub, true); continue; }
                if (sub.GetValue("LastUsedTimeStop") is not long stop || stop != 0 || sub.GetValue("LastUsedTimeStart") is not long start || start <= 0) continue;
                if (desktopApps ? !running.Contains(FriendlyExe(name)) : start < staleBefore) continue;
                apps.Add(desktopApps ? FriendlyExe(name) : FriendlyPackage(name));
            }
        }
        Scan(root, false);
        return apps.Distinct().ToList();
    }

    // "C:#Program Files#Zoom#bin#Zoom.exe" -> "Zoom"
    private static string FriendlyExe(string key) => Path.GetFileNameWithoutExtension(key.Replace('#', '\\'));

    // "Microsoft.WindowsCamera_8wekyb3d8bbwe" -> "WindowsCamera"
    private static string FriendlyPackage(string key)
    {
        var name = key.Split('_')[0];
        return name.Contains('.') ? name[(name.LastIndexOf('.') + 1)..] : name;
    }
#else
    /// <summary>Running ALSA capture substreams (PipeWire / PulseAudio open them while something records).</summary>
    private static List<string> LinuxMic()
    {
        var apps = new List<string>();
        if (!Directory.Exists("/proc/asound")) return apps;
        foreach (var status in Directory.EnumerateFiles("/proc/asound", "status", SearchOption.AllDirectories))
        {
            if (!status.Contains("c/sub")) continue; // pcmNc = capture
            var text = Sh.ReadFile(status);
            if (text is null || !text.Contains("state: RUNNING")) continue;
            var pid = text.Split('\n').FirstOrDefault(l => l.StartsWith("owner_pid"))?.Split(':').LastOrDefault()?.Trim();
            apps.Add(pid is not null && Sh.ReadFile($"/proc/{pid}/comm")?.Trim() is { Length: > 0 } comm ? comm : "microphone");
        }
        return apps.Distinct().ToList();
    }

    /// <summary>Processes (of this user) with a video device open.</summary>
    private static List<string> LinuxCamera()
    {
        var apps = new List<string>();
        if (!Directory.EnumerateFiles("/dev", "video*").Any()) return apps;
        foreach (var proc in Directory.EnumerateDirectories("/proc"))
        {
            var pid = Path.GetFileName(proc);
            if (!pid.All(char.IsDigit)) continue;
            // another user's process (root's daemons, about two thirds of them): skipped without the exception that
            // listing its fd folder throws, which was hundreds of exceptions every two seconds
            if (!Sh.CanList(Path.Combine(proc, "fd"))) continue;
            try
            {
                foreach (var fd in Directory.EnumerateFiles(Path.Combine(proc, "fd")))
                {
                    if (new FileInfo(fd).LinkTarget?.StartsWith("/dev/video") != true) continue;
                    apps.Add(Sh.ReadFile(Path.Combine(proc, "comm"))?.Trim() ?? pid);
                    break;
                }
            }
            catch { /* another user's process */ }
        }
        return apps.Distinct().ToList();
    }
#endif
}

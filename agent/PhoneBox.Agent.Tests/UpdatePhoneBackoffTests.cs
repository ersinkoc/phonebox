using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The once-a-minute updater and a phone whose app install failed: it waits longer after each failure, the longest at
/// once for a refusal such as INSTALL_FAILED_USER_RESTRICTED (Xiaomi's Install via USB off), instead of installing again
/// every minute. Update now never waits, and a phone plugged in again starts afresh.
/// </summary>
[Collection("Approval request expiry")] // UpdateService.AppVersion is static, and UpdateChecksumTests sets it too
public class UpdatePhoneBackoffTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 17, 9, 29, DateTimeKind.Utc);

    private const string UserRestricted = "Performing Streamed Install\n"
        + "adb: failed to install PhoneBox-0.10.4.apk: Failure [INSTALL_FAILED_USER_RESTRICTED: Install canceled by user]\n";

    [Fact]
    public void TheWaitGrowsWithEachFailureAndStopsAt6Hours()
    {
        // a phone unplugged in the middle of the install: no refusal, so the first wait is the loop's minute
        const string gone = "adb: device 'SERA' not found";
        Assert.False(UpdateService.InstallRefused(gone));
        UpdateService.PhoneFailure? f = null;
        var waits = new List<TimeSpan>();
        for (var i = 0; i < 7; i++)
        {
            f = UpdateService.NextPhoneFailure(f, "0.10.4", gone, refused: false, T0);
            waits.Add(f.Next - T0);
        }
        Assert.Equal(new[]
        {
            TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1),
            TimeSpan.FromHours(6), TimeSpan.FromHours(6), TimeSpan.FromHours(6),
        }, waits);
        Assert.Equal(7, f!.Count);
    }

    [Fact]
    public void ARefusalByThePhoneWaitsTheLongestAtOnce()
    {
        Assert.True(UpdateService.InstallRefused(UserRestricted));
        Assert.True(UpdateService.InstallRefused("adb: failed to install x.apk: Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: signatures do not match]"));
        Assert.True(UpdateService.InstallRefused("Failure [INSTALL_PARSE_FAILED_NOT_APK]"));
        // transfer problems and a phone that did not answer are not refusals, as for the retry without streaming
        Assert.False(UpdateService.InstallRefused("adb: failed to install x.apk: failed to write; splice failed: EINVAL"));
        Assert.False(UpdateService.InstallRefused("adb timed out"));
        Assert.False(UpdateService.InstallRefused("error: device offline"));
        Assert.False(UpdateService.RetryWithoutStreaming(UserRestricted));

        var first = UpdateService.NextPhoneFailure(null, "0.10.4", "refused", refused: true, T0);
        Assert.Equal(1, first.Count);
        Assert.Equal(TimeSpan.FromHours(6), first.Next - T0);

        // what to do about it, said only for the refusal that a setting on the phone causes
        Assert.Contains("Install via USB", UpdateService.InstallHint(UserRestricted));
        Assert.Contains("Update now", UpdateService.InstallHint(UserRestricted));
        Assert.Null(UpdateService.InstallHint("Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: signatures do not match]"));
        Assert.Null(UpdateService.InstallHint("adb timed out"));
    }

    [Fact]
    public void OnlyTheLoopWaitsAndOnlyForTheReleaseThatFailed()
    {
        var f = UpdateService.NextPhoneFailure(null, "0.10.4", "refused", refused: true, T0);
        Assert.True(UpdateService.PhoneWaits(f, "0.10.4", automatic: true, T0 + TimeSpan.FromHours(5)));
        Assert.False(UpdateService.PhoneWaits(f, "0.10.4", automatic: true, T0 + TimeSpan.FromHours(6)));  // the wait is over
        Assert.False(UpdateService.PhoneWaits(f, "0.10.4", automatic: false, T0));                          // Update now
        Assert.False(UpdateService.PhoneWaits(f, "0.10.5", automatic: true, T0));                           // a new release
        Assert.False(UpdateService.PhoneWaits(null, "0.10.4", automatic: true, T0));                        // never failed
        // a new release counts its failures from the first again
        var next = UpdateService.NextPhoneFailure(f with { Count = 4 }, "0.10.5", "gone", refused: false, T0);
        Assert.Equal(1, next.Count);
        Assert.Equal(TimeSpan.FromMinutes(1), next.Next - T0);
    }

    /// <summary>
    /// A phone that refuses the app is not installed on again by the loop until its wait is over, keeps the update
    /// pending with the reason and what to do about it, holds no other phone back, and is updated by Update now at once.
    /// </summary>
    [Fact]
    public async Task APhoneThatRefusesTheAppIsNotInstalledOnEveryMinute()
    {
        using var rig = new Rig();
        var svc = rig.Svc;
        rig.Refuse("SERA");
        rig.Plug("SERA");
        await svc.CheckAsync();

        // refused: the update stays pending, with the reason and what to do about it
        await svc.ApplyAsync(automatic: true);
        Assert.Equal(["SERA"], rig.Installs());
        Assert.True(svc.Status().AppUpdate);
        Assert.Contains("INSTALL_FAILED_USER_RESTRICTED", svc.Status().Error);
        Assert.Contains("Install via USB", svc.Status().Error);

        // the rounds after it leave the phone alone, and the reason stays even after a check cleared the error
        await svc.CheckAsync();
        rig.Now += TimeSpan.FromMinutes(1);
        await svc.ApplyAsync(automatic: true);
        rig.Now += TimeSpan.FromHours(5);
        await svc.ApplyAsync(automatic: true);
        Assert.Equal(["SERA"], rig.Installs());
        Assert.True(svc.Status().AppUpdate);
        Assert.Contains("Install via USB", svc.Status().Error);

        // a phone that never failed is updated meanwhile
        rig.Plug("SERA", "SERB");
        await svc.ApplyAsync(automatic: true);
        Assert.Equal(["SERA", "SERB"], rig.Installs());
        rig.Plug("SERA");

        // the wait is over: tried again
        rig.Now += TimeSpan.FromHours(2);
        await svc.ApplyAsync(automatic: true);
        Assert.Equal(["SERA", "SERB", "SERA"], rig.Installs());

        // Install via USB turned on: the loop still waits, Update now does not
        rig.Refuse("none");
        await svc.ApplyAsync(automatic: true);
        Assert.Equal(["SERA", "SERB", "SERA"], rig.Installs());
        await svc.ApplyAsync();
        Assert.Equal(["SERA", "SERB", "SERA", "SERA"], rig.Installs());
        Assert.Null(svc.Status().Error);
        Assert.False(svc.Status().AppUpdate);
        Assert.Equal(rig.Version, UpdateService.AppVersion);

        // an update that worked ends the wait: put back on an older app and refused again, it is tried at once
        UpdateService.AppVersion = "0.0.1";
        rig.Refuse("SERA");
        await svc.ApplyAsync(automatic: true);
        Assert.Equal(["SERA", "SERB", "SERA", "SERA", "SERA"], rig.Installs());
    }

    /// <summary>
    /// A phone that goes off adb and comes back (plugged in again, perhaps after turning Install via USB on) is tried on
    /// the next round; a phone that stays plugged in keeps waiting, whatever happens to the others.
    /// </summary>
    [Fact]
    public async Task APhonePluggedInAgainIsTriedAgainAtOnce()
    {
        using var rig = new Rig();
        var svc = rig.Svc;
        rig.Refuse("all");
        rig.Plug("SERA", "SERB");
        await svc.CheckAsync();
        await svc.ApplyAsync(automatic: true);
        Assert.Equal(["SERA", "SERB"], rig.Installs());

        // both stay plugged in: both wait
        rig.Now += TimeSpan.FromMinutes(1);
        await svc.ApplyAsync(automatic: true);
        Assert.Equal(["SERA", "SERB"], rig.Installs());

        // SERB unplugged: nothing; plugged in again: tried on the next round, while SERA, plugged in all along, waits
        rig.Plug("SERA");
        rig.Now += TimeSpan.FromMinutes(1);
        await svc.ApplyAsync(automatic: true);
        Assert.Equal(["SERA", "SERB"], rig.Installs());
        rig.Plug("SERA", "SERB");
        await svc.ApplyAsync(automatic: true);
        Assert.Equal(["SERA", "SERB", "SERB"], rig.Installs());
        Assert.True(svc.Status().AppUpdate);
        Assert.Contains("Install via USB", svc.Status().Error);

        // refused again, SERB waits again; SERA coming back does not end SERB's wait
        rig.Now += TimeSpan.FromMinutes(1);
        await svc.ApplyAsync(automatic: true);
        Assert.Equal(["SERA", "SERB", "SERB"], rig.Installs());
        rig.Plug("SERB");
        rig.Plug("SERA", "SERB");
        await svc.ApplyAsync(automatic: true);
        Assert.Equal(["SERA", "SERB", "SERB", "SERA"], rig.Installs());
    }

    /// <summary>
    /// An updater with a fake adb in a folder of its own: installs are listed in installs.txt, and the phone named in
    /// mode.txt ("all" for every phone) refuses them as MIUI does with Install via USB off. The release is this agent's
    /// version, so only the phone app is updated.
    /// </summary>
    private sealed class Rig : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "pb-upd-backoff-" + Guid.NewGuid().ToString("N"));
        private readonly string? _prevAppVer = UpdateService.AppVersion;
        public readonly string Version = AppPaths.Version;
        public readonly AdbReverse Adb;
        public readonly UpdateService Svc;
        public DateTime Now = T0;

        public Rig()
        {
            Directory.CreateDirectory(_dir);
            Refuse("none");
            string fakeAdb;
            if (OperatingSystem.IsWindows())
            {
                fakeAdb = Path.Combine(_dir, "adb.cmd");
                File.WriteAllText(fakeAdb, """
                    @echo off
                    set /p MODE=<"%~dp0mode.txt"
                    if "%4"=="dumpsys" ( echo     versionName=0.0.1& exit /b 0 )
                    if "%4"=="am" ( echo 0& exit /b 0 )
                    if not "%3"=="install" ( echo ok& exit /b 0 )
                    echo %2>>"%~dp0installs.txt"
                    if "%MODE%"=="all" set MODE=%2
                    if "%MODE%"=="%2" (
                      echo adb: failed to install PhoneBox.apk: Failure [INSTALL_FAILED_USER_RESTRICTED: Install canceled by user]
                      exit /b 1
                    )
                    echo Success
                    """.ReplaceLineEndings("\r\n"));
            }
            else
            {
                fakeAdb = Path.Combine(_dir, "adb");
                File.WriteAllText(fakeAdb, string.Join("\n",
                    "#!/bin/sh",
                    "D=$(dirname \"$0\"); MODE=$(cat \"$D/mode.txt\")",
                    "if [ \"$4\" = dumpsys ]; then echo '    versionName=0.0.1'; exit 0; fi",
                    "if [ \"$4\" = am ]; then echo 0; exit 0; fi",
                    "if [ \"$3\" != install ]; then echo ok; exit 0; fi",
                    "echo \"$2\" >> \"$D/installs.txt\"",
                    "if [ \"$MODE\" = \"$2\" ] || [ \"$MODE\" = all ]; then echo 'adb: failed to install PhoneBox.apk: Failure [INSTALL_FAILED_USER_RESTRICTED: Install canceled by user]'; exit 1; fi",
                    "echo Success", ""));
                File.SetUnixFileMode(fakeAdb, (UnixFileMode)0b111_101_101);
            }
            var cfgPath = Path.Combine(_dir, "config.json");
            File.WriteAllText(cfgPath, JsonSerializer.Serialize(new { adbPath = fakeAdb, updates = new { auto = false } }));
            var cfg = new ConfigStore(cfgPath);
            Adb = new AdbReverse(cfg, NullLogger<AdbReverse>.Instance);

            var apkBytes = "apk-v-test"u8.ToArray();
            var sums = $"{Convert.ToHexStringLower(SHA256.HashData(apkBytes))}  PhoneBox-{Version}.apk\n";
            var relJson = $$"""
                {
                  "tag_name": "v{{Version}}",
                  "html_url": "https://example.invalid/release",
                  "assets": [
                    { "name": "PhoneBox-{{Version}}.apk", "browser_download_url": "https://example.invalid/PhoneBox-{{Version}}.apk" },
                    { "name": "SHA256SUMS-{{Version}}.txt", "browser_download_url": "https://example.invalid/SHA256SUMS-{{Version}}.txt" }
                  ]
                }
                """;
            Svc = new UpdateService(cfg, Adb, new UpdateChecksumTests.NoopLifetime(), NullLogger<UpdateService>.Instance)
            {
                DownloadsDir = Path.Combine(_dir, "dl"),
                Clock = () => Now,
            };
            typeof(UpdateService).GetField("_http", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(Svc, new HttpClient(new UpdateChecksumTests.FakeReleaseHandler(relJson, apkBytes, sums)));
            UpdateService.AppVersion = "0.0.1";
        }

        /// <summary>The phone that refuses installs from now on: a serial, "all" or "none".</summary>
        public void Refuse(string who) => File.WriteAllText(Path.Combine(_dir, "mode.txt"), who);

        /// <summary>Sets adb's phone list the way its loop does, change event included: a phone not listed before is back.</summary>
        public void Plug(params string[] serials) =>
            typeof(AdbReverse).GetMethod("SetDevices", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Adb, [serials]);

        public string[] Installs()
        {
            var installs = Path.Combine(_dir, "installs.txt");
            return File.Exists(installs) ? File.ReadAllLines(installs).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray() : [];
        }

        public void Dispose()
        {
            UpdateService.AppVersion = _prevAppVer;
            try { Directory.Delete(_dir, true); } catch { }
        }
    }
}

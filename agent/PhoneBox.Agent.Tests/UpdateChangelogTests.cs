using Microsoft.AspNetCore.Http;
using PhoneBox.Agent;
using Xunit;

/// <summary>Settings › Updates › See changelog: the CHANGELOG.md sections between the installed version and the latest one.</summary>
public class UpdateChangelogTests
{
    private const string Repo = "ersinkoc/phonebox";

    private const string Text = """
# Changelog

## Unreleased

- not out yet

## 0.10.8 — 2026-12-02

- eight

## 0.10.7

- seven

## Notes on versions

- not a version

## 0.10.6 — 2026-12-01
- six
  - nested

## 0.10.5 — 2026-11-30

- five
""";

    private static UpdateService.Changelog Between(string from, string latest, string text = Text, string repo = Repo) =>
        UpdateService.ChangelogBetween(text, repo, from, latest);

    [Fact]
    public void ReadsTheVersionSectionsAndSkipsTheOthers()
    {
        var log = Between("0.10.0", "0.10.8");
        Assert.Equal(["0.10.8", "0.10.7", "0.10.6", "0.10.5"], log.Releases.Select(r => r.Version));
        var eight = log.Releases[0];
        Assert.Equal("2026-12-02", eight.Date);
        Assert.Equal("https://github.com/ersinkoc/phonebox/releases/tag/v0.10.8", eight.Url);
        Assert.Equal("- eight", eight.Notes); // blank lines around it trimmed, Unreleased not in it
        Assert.Null(log.Releases[1].Date);    // a heading without a date
        Assert.Equal("- seven", log.Releases[1].Notes); // a heading that is no version ends the section
        Assert.Equal("- six\n  - nested", log.Releases[2].Notes);
    }

    [Fact]
    public void KeepsTheVersionsAfterFromUpToLatestNewestFirst()
    {
        var log = Between("0.10.5", "0.10.7");
        Assert.Equal("0.10.5", log.From);
        Assert.Equal("0.10.7", log.Latest);
        Assert.Equal(["0.10.7", "0.10.6"], log.Releases.Select(r => r.Version));
    }

    [Fact]
    public void UpToDateGivesOnlyTheLatestSection()
    {
        Assert.Equal(["0.10.8"], Between("0.10.8", "0.10.8").Releases.Select(r => r.Version));
        Assert.Empty(Between("0.10.9", "0.10.9").Releases); // no section for the latest one
    }

    [Theory]
    [InlineData("ersinkoc/phonebox", true)]
    [InlineData("some-user/my.fork_2", true)]
    [InlineData("ersinkoc/phonebox/../x", false)]
    [InlineData("evil.com?/x", false)]
    [InlineData("phonebox", false)]
    public void TheLinkIsMadeOnlyFromAPlainRepo(string repo, bool link) =>
        Assert.Equal(link, Between("0.10.7", "0.10.8", repo: repo).Releases[0].Url is not null);

    [Theory]
    [InlineData("0.10.8", "0.10.4", "0.10.4")] // the phone app is older: its versions count too
    [InlineData("0.10.4", "0.10.8", "0.10.4")]
    [InlineData("0.10.8", null, "0.10.8")]     // no phone app known (or an iOS request)
    [InlineData("0.10.8-dev", "0.10.4", "0.10.4")]
    public void FromIsTheOlderOfAgentAndApp(string agent, string? app, string from) =>
        Assert.Equal(from, UpdateService.ChangelogFrom(agent, app));

    [Fact]
    public void LongNotesAreCutWithoutSplittingACharacter()
    {
        var max = UpdateService.MaxNotes;
        var body = new string('a', max - 1) + "😀" + "tail"; // the emoji is two chars across the limit
        var notes = Between("0.10.7", "0.10.8", $"## 0.10.8 — 2026-12-02\n{body}\n").Releases[0].Notes;
        Assert.True(notes.Length <= max + 1);
        Assert.StartsWith(new string('a', max - 1), notes);
        Assert.DoesNotContain("tail", notes);
        Assert.False(char.IsHighSurrogate(notes[^2]));
    }

    [Fact]
    public void KeepsAtMostThirtySections()
    {
        var many = string.Concat(Enumerable.Range(1, 40).Select(i => $"## 1.0.{i} — 2026-01-01\n- n\n"));
        Assert.Equal(30, Between("0.9.0", "1.0.40", many).Releases.Length);
    }

    [Fact]
    public void ThePhoneCannotReachTheChangelog()
    {
        Assert.False(Lan.AllowedOverLan(new PathString("/api/update/changelog")));
        Assert.False(UsbLink.Allowed("GET", new PathString("/api/update/changelog")));
    }
}

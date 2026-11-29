using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

// The GitHub widget lists the unread notifications themselves, not only their count.
public sealed class GitHubNotificationTests
{
    [Fact]
    public void NotificationsBecomeRows()
    {
        using var doc = JsonDocument.Parse("""
            [
              {"reason":"review_requested","updated_at":"2026-11-29T12:00:00Z","repository":{"full_name":"me/app"},
               "subject":{"title":"Fix login","url":"https://api.github.com/repos/me/app/pulls/42","type":"PullRequest"}},
              {"reason":"subscribed","updated_at":"2026-11-28T08:00:00Z","repository":{"full_name":"org/lib"},
               "subject":{"title":"v2.0","url":"https://api.github.com/repos/org/lib/releases/123","type":"Release"}},
              {"reason":"mention","repository":{"full_name":"org/lib"}},
              {"reason":"mention","repository":{"full_name":"org/lib"},
               "subject":{"title":"Crash on start","url":"https://api.github.com/repos/org/lib/issues/7","type":"Issue"}}
            ]
            """);
        var rows = GitHubMonitor.ParseNotifications(doc.RootElement, 12);
        Assert.Equal(3, rows.Count);
        Assert.Equal(new GhNote("me/app", "Fix login", "PullRequest", "review_requested", 42,
            DateTimeOffset.Parse("2026-11-29T12:00:00Z").ToUnixTimeMilliseconds()), rows[0]);
        Assert.Equal(0, rows[1].Number); // a release has no issue number
        Assert.Equal(("Issue", 7), (rows[2].Type, rows[2].Number));
        Assert.Single(GitHubMonitor.ParseNotifications(doc.RootElement, 1));
    }
}

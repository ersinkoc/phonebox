using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// What Claude Code is doing, for the Pet widget: each hook event becomes an activity (reading, searching, working,
/// testing, a test result, a failed tool), kept in the push store as "ai-activity".
/// </summary>
public sealed class AiActivityTests
{
    [Theory]
    [InlineData("""{"hook_event_name":"PreToolUse","tool_name":"Read"}""", "reading")]
    [InlineData("""{"hook_event_name":"PreToolUse","tool_name":"WebFetch"}""", "searching")]
    [InlineData("""{"hook_event_name":"PreToolUse","tool_name":"Edit"}""", "working")]
    [InlineData("""{"hook_event_name":"PreToolUse","tool_name":"Bash","tool_input":{"command":"npm test"}}""", "testing")]
    [InlineData("""{"hook_event_name":"PostToolUse","tool_name":"Bash","tool_input":{"command":"pytest -q"},"tool_response":{"stdout":"3 passed"}}""", "tests_ok")]
    [InlineData("""{"hook_event_name":"PostToolUse","tool_name":"Bash","tool_input":{"command":"pytest -q"},"tool_response":{"stdout":"1 failed, 2 passed"}}""", "tests_fail")]
    [InlineData("""{"hook_event_name":"PostToolUseFailure","tool_name":"Edit"}""", "error")]
    [InlineData("""{"hook_event_name":"PostToolUse","tool_name":"Edit"}""", "thinking")]
    [InlineData("""{"hook_event_name":"UserPromptSubmit"}""", "thinking")]
    [InlineData("""{"hook_event_name":"Stop"}""", "done")]
    [InlineData("""{"hook_event_name":"SessionStart"}""", null)]
    public void Claude_hook_events_become_activities(string json, string? expected)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(expected, AiActivity.Decide(doc.RootElement));
    }
}

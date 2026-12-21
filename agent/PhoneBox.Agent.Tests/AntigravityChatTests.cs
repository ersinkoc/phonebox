using PhoneBox.Agent;
using Xunit;

public class AntigravityChatTests
{
    [Fact]
    public void ParseTranscriptExtractsUserAssistantAndSteps()
    {
        string[] lines =
        [
            """{"type":"USER_INPUT","source":"USER_EXPLICIT","status":"DONE","created_at":"2026-12-21T14:47:56Z","content":"<USER_REQUEST>\nاعمل اختبار سريع\n</USER_REQUEST>\n<ADDITIONAL_METADATA>x</ADDITIONAL_METADATA>"}""",
            """{"type":"USER_INPUT","source":"SYSTEM","status":"DONE","created_at":"2026-12-21T14:48:00Z","content":"<SYSTEM_MESSAGE>ignored</SYSTEM_MESSAGE>"}""",
            """{"type":"PLANNER_RESPONSE","source":"MODEL","status":"RUNNING","created_at":"2026-12-21T14:48:05Z","tool_calls":[{"name":"run_command","args":{"toolSummary":"\"Run unit tests\""}},{"name":"edit_file","args":{"Path":"\"D:\\\\Projects\\\\MobilePower.cs\""}}]}""",
            """{"type":"PLANNER_RESPONSE","source":"MODEL","status":"DONE","created_at":"2026-12-21T14:48:10Z","content":"Done! All tests passed."}""",
        ];

        var view = AntigravityChat.ParseTranscript(lines);
        Assert.Equal(2, view.Messages.Count);
        Assert.Equal("user", view.Messages[0].Role);
        Assert.Equal("اعمل اختبار سريع", view.Messages[0].Text);
        Assert.Equal("assistant", view.Messages[1].Role);
        Assert.Equal("Done! All tests passed.", view.Messages[1].Text);

        Assert.Equal(2, view.Steps.Count);
        Assert.Equal("run_command", view.Steps[0].Tool);
        Assert.Equal("Run unit tests", view.Steps[0].Detail);
        Assert.True(view.Steps[0].Running);
        Assert.Equal("edit_file", view.Steps[1].Tool);
        Assert.Equal("MobilePower.cs", view.Steps[1].Detail);
    }
}

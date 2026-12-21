using PhoneBox.Agent;
using Xunit;

public class CodexChatTests
{
    [Fact]
    public async Task LongPromptRoundTripsAndExcessIsRejected()
    {
        var text = new string('x', 64000);
        var line = System.Text.Json.JsonSerializer.Serialize(new {
            type = "response_item", payload = new { type = "message", role = "user",
                content = new[] { new { type = "input_text", text } } }
        });
        Assert.Equal(text, Assert.Single(CodexChat.ParseRollout([line]).Messages).Text);
        var request = new AntigravityChat.PromptRequest("codex", text + "x", null, null, null);
        var (status, _) = await AntigravityChat.SendPromptAsync(request, CancellationToken.None);
        Assert.Equal(400, status);
    }

    [Fact]
    public void CodexStdinHasNoByteOrderMark()
    {
        Assert.Empty(CodexChat.RpcEncoding.GetPreamble());
        Assert.Equal("مرحبا", System.Text.Encoding.UTF8.GetString(CodexChat.RpcEncoding.GetBytes("مرحبا")));
    }

    [Theory]
    [InlineData("# Files mentioned by the user:\nphoto.png\n## My request:\nDescribe this", "Describe this")]
    [InlineData("Keep ## My request: in this example", "Keep ## My request: in this example")]
    [InlineData("""<send_user_message_question_reply>[{"answer":"Yes"},{"answer":"Later"}]</send_user_message_question_reply>""", "Yes\nLater")]
    public void ReadableUserMessages(string raw, string expected) =>
        Assert.Equal(expected, CodexChat.CleanHumanText("user", raw));

    [Fact]
    public void ParseRolloutExtractsHumanReadableMessagesAndSteps()
    {
        string[] lines =
        [
            """{"type":"session_meta","timestamp":"2026-12-21T15:00:00Z","payload":{"cwd":"D:\\Projects\\PhoneBox"}}""",
            """{"type":"response_item","timestamp":"2026-12-21T15:00:01Z","payload":{"type":"message","role":"developer","content":[{"type":"input_text","text":"You are Codex, secret system prompt"}]}}""",
            """{"type":"response_item","timestamp":"2026-12-21T15:00:02Z","payload":{"type":"message","role":"user","content":[{"type":"input_text","text":"<environment_context>\n<cwd>D:\\Projects\\PhoneBox</cwd>\n</environment_context>"}]}}""",
            """{"type":"event_msg","timestamp":"2026-12-21T15:00:03Z","payload":{"type":"task_started","turn_id":"t1"}}""",
            """{"type":"response_item","timestamp":"2026-12-21T15:00:04Z","payload":{"type":"message","role":"user","content":[{"type":"input_text","text":"<user_instructions>ignored</user_instructions>\n## My request for Codex:\nFix the chat layout"}]}}""",
            """{"type":"response_item","timestamp":"2026-12-21T15:00:05Z","payload":{"type":"message","role":"assistant","phase":"analysis","content":[{"type":"output_text","text":"internal thought"}]}}""",
            """{"type":"response_item","timestamp":"2026-12-21T15:00:06Z","payload":{"type":"message","role":"assistant","phase":"commentary","content":[{"type":"output_text","text":"I will update the layout now."}]}}""",
            """{"type":"response_item","timestamp":"2026-12-21T15:00:07Z","payload":{"type":"custom_tool_call","name":"apply_patch","input":"*** Begin Patch\n*** Update File: D:\\Projects\\PhoneBox\\basic.js\n@@\n*** End Patch"}}""",
            """{"type":"response_item","timestamp":"2026-12-21T15:00:08Z","payload":{"type":"message","role":"assistant","phase":"final_answer","content":[{"type":"output_text","text":"Updated the chat layout."}]}}""",
            """{"type":"event_msg","timestamp":"2026-12-21T15:00:09Z","payload":{"type":"task_complete","turn_id":"t1"}}""",
            """{"type":"event_msg","timestamp":"2026-12-21T15:00:10Z","payload":{"type":"task_started","turn_id":"t2"}}""",
            """{"type":"response_item","timestamp":"2026-12-21T15:00:11Z","payload":{"type":"custom_tool_call","name":"exec","input":"await eval(load('bg'))(load('test'),\"Run unit tests\")"}}""",
        ];

        var view = CodexChat.ParseRollout(lines);
        Assert.Equal(3, view.Messages.Count);
        Assert.Equal("user", view.Messages[0].Role);
        Assert.Equal("Fix the chat layout", view.Messages[0].Text);
        Assert.Equal("assistant", view.Messages[1].Role);
        Assert.Equal("I will update the layout now.", view.Messages[1].Text);
        Assert.Equal("assistant", view.Messages[2].Role);
        Assert.Equal("Updated the chat layout.", view.Messages[2].Text);

        Assert.Equal(2, view.Steps.Count);
        Assert.Equal("Edit file", view.Steps[0].Tool);
        Assert.Equal("basic.js", view.Steps[0].Detail);
        Assert.False(view.Steps[0].Running);
        Assert.Equal("Run command", view.Steps[1].Tool);
        Assert.Equal("Run unit tests", view.Steps[1].Detail);
        Assert.True(view.Steps[1].Running);
    }

    [Fact]
    public void FindRolloutRejectsTraversalAndFindsMatchingSession()
    {
        var root = Path.Combine(Path.GetTempPath(), "pb-codex-chat-" + Guid.NewGuid());
        try
        {
            var dir = Path.Combine(root, "sessions", "2026", "12", "21");
            Directory.CreateDirectory(dir);
            var fileName = "rollout-2026-12-21T15-00-00-01a285dc-ac0a-7cf1-bf70-0d70ec4f58f0.jsonl";
            var path = Path.Combine(dir, fileName);
            File.WriteAllText(path, """{"type":"response_item","timestamp":"2026-12-21T15:00:00Z","payload":{"type":"message","role":"user","content":[{"type":"input_text","text":"hello"}]}}""" + "\n");

            Assert.Null(CodexChat.FindRollout("codex:..\\..\\secret.jsonl", null, root));
            Assert.Equal(path, CodexChat.FindRollout("codex:" + fileName, null, root));
            Assert.Equal(path, CodexChat.FindRollout("codex:01a285dc-ac0a-7cf1-bf70-0d70ec4f58f0", null, root));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}

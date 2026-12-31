using System.Text.Json.Nodes;
using Tenet.Core.Hooks;
using Tenet.Hooks.ClaudeCode;

namespace Tenet.Hooks.Tests.ClaudeCode;

/// <summary>
/// The edit a Claude Code PostToolUse payload reports (SPEC.md §3.2, §7.8 step 3; DECISIONS W4-d T4.6 (1)), against the
/// live payloads of Claude Code 2.1.347 captured in T4.6 (<c>tests/fixtures/claude-code-hooks/PostToolUse-*.json</c>):
/// <c>structuredPatch</c> hunks carry context lines, so the changed lines are the <c>+</c> lines, counted on the new side
/// from <c>newStart</c>. A <c>Write</c> that creates a file wrote all of it. A missing or malformed patch is unreadable,
/// never the whole file.
/// </summary>
public sealed class ClaudeCodeEditTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string FilePath => Path.Combine(ClaudeCodePayloads.Cwd, "src", "a.ts");

    // Live capture: `const c = 3;` (line 3 of 6) replaced by two lines; the hunk covers lines 1-7 with context.
    [Fact]
    public async Task FR10_AnEdit_WroteOnlyItsPlusLines()
    {
        var edit = await EditOfFixtureAsync("PostToolUse-Edit.json");

        Assert.Equal([3, 4], edit.ChangedLines);
    }

    // Live capture: replace_all changed every line; one hunk of seven `-` lines and seven `+` lines.
    [Fact]
    public async Task FR10_AReplaceAllEdit_WroteEveryReplacedLine()
    {
        var edit = await EditOfFixtureAsync("PostToolUse-Edit-replace-all.json");

        Assert.Equal([1, 2, 3, 4, 5, 6, 7], edit.ChangedLines);
    }

    // Live capture: a Write over an existing file has `type: update` and a patch like an Edit's.
    [Fact]
    public async Task FR10_AWriteThatUpdatesAFile_WroteItsPlusLines()
    {
        var edit = await EditOfFixtureAsync("PostToolUse-Write-update.json");

        Assert.Equal([1], edit.ChangedLines);
    }

    // T0.8 capture: a Write that creates a file has `type: create` and an empty patch; it wrote the whole file.
    [Fact]
    public async Task FR10_AWriteThatCreatesAFile_WroteTheWholeFile()
    {
        var edit = await EditOfFixtureAsync("PostToolUse.json");

        Assert.True(edit.IsReadable);
        Assert.Null(edit.ChangedLines);
    }

    [Fact]
    public async Task FR10_TheEditedFile_IsTheFullPathFromToolInput()
    {
        var edit = await EditAsync("Edit", Patch(Hunk(1, 1, "+x")), FilePath);

        Assert.Equal(Path.GetFullPath(FilePath), edit!.FilePath);
    }

    // Several hunks: each counts its own new-side lines from its own newStart; `\ No newline at end of file` is no line.
    [Fact]
    public async Task FR10_SeveralHunks_EachCountFromTheirOwnStart()
    {
        var edit = await EditAsync(
            "Edit",
            Patch(Hunk(2, 3, " a", "-b", "+B", " c"), Hunk(20, 2, "+y", " z", "\\ No newline at end of file")),
            FilePath);

        Assert.Equal([3, 20], edit!.ChangedLines);
    }

    // A hunk that only removes lines wrote none.
    [Fact]
    public async Task FR10_ARemovalOnlyEdit_WroteNoLine()
    {
        var edit = await EditAsync("Edit", Patch(Hunk(4, 2, " a", "-b", " c")), FilePath);

        Assert.True(edit!.IsReadable);
        Assert.Empty(edit.ChangedLines!);
    }

    // Only the Edit and Write tools edit files (SPEC.md §3.1 matcher Edit|Write); any other tool reports no edit.
    [Theory]
    [InlineData("Bash")]
    [InlineData("NotebookEdit")]
    [InlineData("MultiEdit")]
    public async Task FR10_AnotherTool_ReportsNoEdit(string tool)
    {
        Assert.Null(await EditAsync(tool, Patch(Hunk(1, 1, "+x")), FilePath));
    }

    [Fact]
    public async Task FR10_APayloadWithoutAToolName_ReportsNoEdit()
    {
        using var payload = ClaudeCodePayloads.Minimal();

        var request = await ReadAsync("post-tool-use", payload);

        Assert.Null(request.Edit);
    }

    // DECISIONS W4-d T4.6 (1): a missing or malformed patch runs no check and never falls back to the whole file.
    public static TheoryData<string, string> MalformedEdits => new()
    {
        { "Edit", """{"tool_input":{"file_path":{path}},"tool_response":{}}""" },
        { "Edit", """{"tool_input":{"file_path":{path}},"tool_response":{"structuredPatch":{}}}""" },
        { "Edit", """{"tool_input":{"file_path":{path}}}""" },
        { "Edit", """{"tool_input":{},"tool_response":{"structuredPatch":[]}}""" },
        { "Edit", """{"tool_input":{"file_path":"relative/a.ts"},"tool_response":{"structuredPatch":[]}}""" },
        { "Edit", """{"tool_input":{"file_path":7},"tool_response":{"structuredPatch":[]}}""" },
        { "Edit", """{"tool_input":"x","tool_response":{"structuredPatch":[]}}""" },
        { "Edit", """{"tool_input":{"file_path":{path}},"tool_response":{"structuredPatch":[{"newStart":1,"newLines":1}]}}""" },
        { "Edit", """{"tool_input":{"file_path":{path}},"tool_response":{"structuredPatch":[{"newStart":"1","newLines":1,"lines":["+x"]}]}}""" },
        { "Edit", """{"tool_input":{"file_path":{path}},"tool_response":{"structuredPatch":[{"newStart":-1,"newLines":1,"lines":["+x"]}]}}""" },
        { "Edit", """{"tool_input":{"file_path":{path}},"tool_response":{"structuredPatch":[{"newStart":1,"newLines":2,"lines":["+x"]}]}}""" },
        { "Edit", """{"tool_input":{"file_path":{path}},"tool_response":{"structuredPatch":[{"newStart":1,"newLines":1,"lines":["x"]}]}}""" },
        { "Edit", """{"tool_input":{"file_path":{path}},"tool_response":{"structuredPatch":[{"newStart":1,"newLines":1,"lines":[""]}]}}""" },
        { "Edit", """{"tool_input":{"file_path":{path}},"tool_response":{"structuredPatch":[{"newStart":1,"newLines":1,"lines":[7]}]}}""" },
        { "Edit", """{"tool_input":{"file_path":{path}},"tool_response":{"structuredPatch":[7]}}""" },
        { "Edit", """{"tool_input":{"file_path":{path}},"tool_response":{"structuredPatch":[{"newStart":0,"newLines":1,"lines":["+x"]}]}}""" },
        { "Write", """{"tool_input":{"file_path":{path}},"tool_response":{"structuredPatch":[]}}""" },
        { "Write", """{"tool_input":{"file_path":{path}},"tool_response":{"type":"other","structuredPatch":[]}}""" },
        { "Write", """{"tool_input":{"file_path":{path}},"tool_response":{"type":"update"}}""" },
    };

    [Theory]
    [MemberData(nameof(MalformedEdits))]
    public async Task FR10_AMissingOrMalformedPatch_IsUnreadable(string tool, string fields)
    {
        using var payload = ClaudeCodePayloads.FromText(
            ClaudeCodePayloads.MinimalJson[..^1] + ",\"tool_name\":\"" + tool + "\","
            + fields.Replace("{path}", Tenet.Tests.Shared.ClaudeCodeHookFixtures.JsonString(FilePath), StringComparison.Ordinal)[1..]);

        var request = await ReadAsync("post-tool-use", payload);

        Assert.Same(HookEdit.Unreadable, request.Edit);
    }

    // Review F2 (DECISIONS T4.6-d): a NUL character makes the path unusable; the edit is unreadable, nothing throws.
    [Fact]
    public async Task FR10_APathWithANulCharacter_IsUnreadable()
    {
        using var payload = ClaudeCodePayloads.FromText(
            ClaudeCodePayloads.MinimalJson[..^1] + ",\"tool_name\":\"Edit\",\"tool_input\":{\"file_path\":"
            + Tenet.Tests.Shared.ClaudeCodeHookFixtures.JsonString(FilePath + "\0x.ts")
            + "},\"tool_response\":{\"structuredPatch\":[]}}");

        var request = await ReadAsync("post-tool-use", payload);

        Assert.Same(HookEdit.Unreadable, request.Edit);
    }

    // Only post-tool-use reads the edit; the other events never carry one.
    [Theory]
    [InlineData("session-start")]
    [InlineData("stop")]
    [InlineData("model-switch")]
    public async Task FR10_OtherEvents_CarryNoEdit(string hookEvent)
    {
        using var payload = ClaudeCodePayloads.FromText(Payload("Edit", Patch(Hunk(1, 1, "+x")), FilePath));

        var request = await ReadAsync(hookEvent, payload);

        Assert.Null(request.Edit);
    }

    // The recorded file path is a Windows path, fully qualified only on Windows; elsewhere it is moved like the cwd.
    private static async Task<HookEdit> EditOfFixtureAsync(string fixture)
    {
        var json = JsonNode.Parse(Tenet.Tests.Shared.ClaudeCodeHookFixtures.Read(fixture))!.AsObject();
        json["tool_input"]!["file_path"] = FilePath;
        using var payload = ClaudeCodePayloads.FromText(json.ToJsonString());
        var request = await ReadAsync("post-tool-use", payload);
        return Assert.IsType<HookEdit>(request.Edit);
    }

    private static async Task<HookEdit?> EditAsync(string tool, JsonArray patch, string filePath)
    {
        using var payload = ClaudeCodePayloads.FromText(Payload(tool, patch, filePath));
        return (await ReadAsync("post-tool-use", payload)).Edit;
    }

    private static string Payload(string tool, JsonArray patch, string filePath)
    {
        var json = JsonNode.Parse(ClaudeCodePayloads.MinimalJson)!.AsObject();
        json["tool_name"] = tool;
        json["tool_input"] = new JsonObject { ["file_path"] = filePath };
        json["tool_response"] = new JsonObject { ["filePath"] = filePath, ["structuredPatch"] = patch };
        return json.ToJsonString();
    }

    private static JsonArray Patch(params JsonObject[] hunks) => [.. hunks];

    private static JsonObject Hunk(int newStart, int newLines, params string[] lines) => new()
    {
        ["oldStart"] = newStart,
        ["oldLines"] = lines.Count(line => line[0] is ' ' or '-'),
        ["newStart"] = newStart,
        ["newLines"] = newLines,
        ["lines"] = new JsonArray([.. lines.Select(line => (JsonNode)line)]),
    };

    private static async Task<AgentHookRequest> ReadAsync(string hookEvent, Stream payload)
    {
        var result = await new ClaudeCodeHookAdapter().ReadRequestAsync(hookEvent, payload, "/not/the/session/folder", Token);
        Assert.True(result.IsSuccess, result.IsSuccess ? "" : result.Error.Message);
        return Assert.IsType<AgentHookRequest>(result.Value);
    }
}

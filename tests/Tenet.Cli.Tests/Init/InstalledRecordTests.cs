using Tenet.Cli.Init;
using Tenet.Core.Results;
using YamlDotNet.RepresentationModel;

namespace Tenet.Cli.Tests.Init;

// SPEC.md §7.11 (owner decision 2026-11-26, T1.15-j): init records what it created in .tenet/installed.yml as yes/no
// flags for a fixed list, never paths; a flag once set is never cleared; the user config is never listed.
[Trait("Category", "Integration")]
public sealed class InstalledRecordTests : IAsyncLifetime
{
    private const string RecordPath = ".tenet/installed.yml";

    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR16_FreshRepository_RecordsEveryCreatedFileAsAFlag()
    {
        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["version"] = "1",
                ["claude_settings_file"] = "true",
                ["claude_folder"] = "true",
                ["git_pre_commit"] = "true",
                ["git_post_commit"] = "true",
                ["husky_pre_commit"] = "false",
                ["husky_post_commit"] = "false",
                ["claude_hooks_object"] = "true",
                ["claude_session_start_list"] = "true",
                ["claude_post_model_switch_list"] = "true",
                ["claude_pre_tool_use_list"] = "true",
                ["claude_post_tool_use_list"] = "true",
                ["claude_stop_list"] = "true",
            },
            Flags());
        Assert.DoesNotContain(repository.ConfigHome.Replace('\\', '/'), repository.Read(RecordPath).Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(".tenet/installed.yml", repository.Read(".gitignore").Split('\n'));
    }

    [Fact]
    public async Task FR16_FilesThatWereThereBefore_AreNotRecordedAsCreated()
    {
        repository.Write(".claude/settings.json", "{}\n");
        repository.Write(".git/hooks/pre-commit", "#!/bin/sh\necho hi\n");

        await InitRun.RunAsync(repository);

        var flags = Flags();
        Assert.Equal("false", flags["claude_settings_file"]);
        Assert.Equal("false", flags["claude_folder"]);
        Assert.Equal("false", flags["git_pre_commit"]);
        Assert.Equal("true", flags["git_post_commit"]);
    }

    [Fact]
    public async Task FR16_ExistingClaudeFolderWithoutSettings_OnlyTheFileIsRecorded()
    {
        Directory.CreateDirectory(repository.PathOf(".claude"));

        await InitRun.RunAsync(repository);

        Assert.Equal("true", Flags()["claude_settings_file"]);
        Assert.Equal("false", Flags()["claude_folder"]);
    }

    [Fact]
    public async Task FR16_HuskyScripts_AreRecordedAsHuskyFlags()
    {
        await repository.GitAsync("config", "core.hooksPath", ".husky/_");
        Directory.CreateDirectory(repository.PathOf(".husky"));

        await InitRun.RunAsync(repository);

        Assert.Equal("true", Flags()["husky_pre_commit"]);
        Assert.Equal("true", Flags()["husky_post_commit"]);
        Assert.Equal("false", Flags()["git_pre_commit"]);
    }

    // Each flag maps to one fixed path (SPEC.md §7.15): a script init creates in a core.hooksPath folder is not recorded,
    // so uninstall never deletes a file there (T1.17 security review).
    [Fact]
    public async Task FR16_ScriptCreatedInCoreHooksPath_IsNotRecorded()
    {
        await repository.GitAsync("config", "core.hooksPath", "tools/githooks");
        repository.Write("tools/githooks/pre-commit", "#!/bin/sh\necho hi\n");

        await InitRun.RunAsync(repository);

        Assert.Equal("false", Flags()["git_pre_commit"]);
        Assert.Equal("false", Flags()["git_post_commit"]);
    }

    // T1.17-i: the hooks object and each event list are recorded only when init created them.
    [Fact]
    public async Task FR16_ExistingHooksObjectAndEventList_AreNotRecordedAsCreated()
    {
        repository.Write(".claude/settings.json", "{\n  \"hooks\": {\n    \"Stop\": []\n  }\n}\n");

        await InitRun.RunAsync(repository);

        var flags = Flags();
        Assert.Equal("false", flags["claude_hooks_object"]);
        Assert.Equal("false", flags["claude_stop_list"]);
        Assert.Equal("true", flags["claude_session_start_list"]);
        Assert.Equal("true", flags["claude_post_model_switch_list"]);
        Assert.Equal("true", flags["claude_post_tool_use_list"]);
    }

    [Fact]
    public async Task FR16_AFlagAlreadySet_IsNeverCleared()
    {
        repository.Write(".git/hooks/pre-commit", "#!/bin/sh\necho hi\n");
        repository.Write(RecordPath, "version: 1\ngit_pre_commit: true\nhusky_post_commit: true\n");

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("true", Flags()["git_pre_commit"]);
        Assert.Equal("true", Flags()["husky_post_commit"]);
        Assert.Equal("true", Flags()["git_post_commit"]);
    }

    [Theory]
    [InlineData("version: 1\npath: /etc/passwd\n")]
    [InlineData("version: 2\n")]
    [InlineData("version: 1\ngit_pre_commit: maybe\n")]
    [InlineData("- not a mapping\n")]
    public async Task FR16_RecordTenetCannotRead_IsLeftAloneAndReported(string record)
    {
        repository.Write(RecordPath, record);

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal(record, repository.Read(RecordPath));
        Assert.Contains("installed.yml", run.Error, StringComparison.Ordinal);
    }

    // DECISIONS YAML-1: an anchor or alias is refused before the record is loaded, by position and without its name. The
    // first case, an alias to the root, was an InvalidCastException from the deserializer.
    [Theory]
    [InlineData("&secret\nversion: *secret\n", "line 1, column 1: an anchor is not allowed")]
    [InlineData("version: 1\ngit_pre_commit: &secret true\n", "line 2, column 17: an anchor is not allowed")]
    [InlineData("version: 1\ngit_pre_commit: *secret\n", "line 2, column 17: an alias is not allowed")]
    [InlineData("version: 1\n? *secret\n: x\n", "line 2, column 3: an alias is not allowed")]
    public async Task FR16_RecordWithAnAnchorOrAlias_IsLeftAloneAndReported(string record, string problem)
    {
        repository.Write(RecordPath, record);

        var read = new InstalledRecord(new GuardedFiles()).Read(repository.Root);
        var run = await InitRun.RunAsync(repository);

        Assert.Equal(ErrorCode.FileNotEditable, read.Error.Code);
        Assert.Contains(problem, read.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", read.Error.Message, StringComparison.Ordinal);
        Assert.Equal(1, run.ExitCode);
        Assert.Contains(problem, run.Error, StringComparison.Ordinal);
        Assert.Equal(record, repository.Read(RecordPath));
    }

    [Fact]
    public void FR16_AnchorAndAliasSignsInAComment_AreNoAnchorOrAlias()
    {
        repository.Write(RecordPath, "version: 1 # &x\ngit_pre_commit: true # *x\n");

        var read = new InstalledRecord(new GuardedFiles()).Read(repository.Root);

        Assert.True(read.IsSuccess, read.IsSuccess ? null : read.Error.Message);
    }

    private Dictionary<string, string> Flags()
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(repository.Read(RecordPath)));
        return ((YamlMappingNode)stream.Documents.Single().RootNode).Children
            .ToDictionary(pair => ((YamlScalarNode)pair.Key).Value!, pair => ((YamlScalarNode)pair.Value).Value!);
    }
}

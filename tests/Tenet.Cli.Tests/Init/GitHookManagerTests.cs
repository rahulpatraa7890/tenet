using YamlDotNet.RepresentationModel;

namespace Tenet.Cli.Tests.Init;

// SPEC.md §7.11 and the FR-16 acceptance row: on a repository with husky, lefthook, the pre-commit framework or a
// core.hooksPath, init adds Tenet's call to that setup, keeps what was there, and a second run changes nothing.
[Trait("Category", "Integration")]
public sealed class GitHookManagerTests : IAsyncLifetime
{
    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(".husky/_")]
    [InlineData(".husky")]
    public async Task FR16_Husky_TenetIsAddedToTheHuskyScripts(string hooksPath)
    {
        await repository.GitAsync("config", "core.hooksPath", hooksPath);
        const string existing = "npx lint-staged\n";
        repository.Write(".husky/pre-commit", existing);

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("tenet hook git pre-commit || exit $? # tenet\n" + existing, repository.Read(".husky/pre-commit"));
        Assert.Equal("#!/bin/sh\ntenet hook git post-commit # tenet\n", repository.Read(".husky/post-commit"));
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
        Assert.False(repository.Exists(".husky/_/pre-commit"));
        await AssertSecondRunChangesNothingAsync();
    }

    // husky 8 re-runs the script from its loader line, so Tenet's line goes after the loader, not after #!.
    [Theory]
    [InlineData("#!/usr/bin/env sh\n. \"$(dirname -- \"$0\")/_/husky.sh\"\n\nnpx lint-staged\n",
                "#!/usr/bin/env sh\n. \"$(dirname -- \"$0\")/_/husky.sh\"\ntenet hook git pre-commit || exit $? # tenet\n\nnpx lint-staged\n")]
    [InlineData("#!/bin/sh\n. \"$(dirname \"$0\")/_/husky.sh\"",
                "#!/bin/sh\n. \"$(dirname \"$0\")/_/husky.sh\"\ntenet hook git pre-commit || exit $? # tenet")]
    [InlineData("npx lint-staged\n", "tenet hook git pre-commit || exit $? # tenet\nnpx lint-staged\n")]
    public async Task FR16_Husky8LoaderLine_TenetGoesRightAfterIt(string existing, string expected)
    {
        await repository.GitAsync("config", "core.hooksPath", ".husky");
        repository.Write(".husky/pre-commit", existing);

        await InitRun.RunAsync(repository);

        Assert.Equal(expected, repository.Read(".husky/pre-commit"));
        Assert.Equal(existing, TextAssert.RemoveMarkedLines(repository.Read(".husky/pre-commit")));
    }

    [Fact]
    public async Task FR16_HuskyFolderWithoutHooksPathYet_IsUsed()
    {
        repository.Write(".husky/pre-commit", "npm test");

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("tenet hook git pre-commit || exit $? # tenet\nnpm test", repository.Read(".husky/pre-commit"));
        Assert.Equal("npm test", TextAssert.RemoveMarkedLines(repository.Read(".husky/pre-commit")));
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
        Assert.Contains("husky is not installed in this clone", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR16_AbsoluteHuskyHooksPath_TenetWritesTheHuskyScriptsNotTheGeneratedFolder()
    {
        repository.Write(".husky/_/pre-commit", "#!/usr/bin/env sh\n. \"$(dirname \"$0\")/h\"\n");
        await repository.GitAsync("config", "core.hooksPath", repository.PathOf(Path.Combine(".husky", "_")).Replace('\\', '/'));

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("#!/usr/bin/env sh\n. \"$(dirname \"$0\")/h\"\n", repository.Read(".husky/_/pre-commit"));
        Assert.Equal("#!/bin/sh\ntenet hook git pre-commit || exit $? # tenet\n", repository.Read(".husky/pre-commit"));
        Assert.DoesNotContain("husky is not installed", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR16_Lefthook_TenetCommandIsAddedAndTheRestKept()
    {
        const string config =
            "# team hooks\n" +
            "pre-commit:\n" +
            "  parallel: true\n" +
            "  commands:\n" +
            "    lint:\n" +
            "      glob: \"*.{js,ts}\"\n" +
            "      run: npx eslint {staged_files}\n" +
            "\n" +
            "pre-push:\n" +
            "  commands:\n" +
            "    test:\n" +
            "      run: npm test\n";
        repository.Write("lefthook.yml", config);

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        var updated = repository.Read("lefthook.yml");
        Assert.Equal(config, TextAssert.RemoveMarkedLines(updated));
        var root = (YamlMappingNode)LoadYaml(updated);
        Assert.Equal("tenet hook git pre-commit", Scalar(root, "pre-commit", "commands", "tenet", "run"));
        Assert.Equal("npx eslint {staged_files}", Scalar(root, "pre-commit", "commands", "lint", "run"));
        Assert.Equal("tenet hook git post-commit", Scalar(root, "post-commit", "commands", "tenet", "run"));
        Assert.Equal("npm test", Scalar(root, "pre-push", "commands", "test", "run"));
        Assert.Contains("lefthook install", run.Output, StringComparison.Ordinal);
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
        await AssertSecondRunChangesNothingAsync();
    }

    [Fact]
    public async Task FR16_LefthookHookWithoutCommands_GetsACommandsSection()
    {
        const string config = "post-commit:\n    parallel: true\npre-commit:\n    piped: true";
        repository.Write(".lefthook.yml", config);

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        var updated = repository.Read(".lefthook.yml");
        Assert.Equal(config, TextAssert.RemoveMarkedLines(updated));
        var root = (YamlMappingNode)LoadYaml(updated);
        Assert.Equal("tenet hook git pre-commit", Scalar(root, "pre-commit", "commands", "tenet", "run"));
        Assert.Equal("tenet hook git post-commit", Scalar(root, "post-commit", "commands", "tenet", "run"));
    }

    [Theory]
    [InlineData("base: &base\n  commands:\n    lint:\n      run: npm run lint\npre-commit:\n  <<: *base\n  parallel: true\n")]
    [InlineData("pre-commit:\n  <<: *base\n  commands:\n    lint:\n      run: x\n")]
    [InlineData("lint: &lint\n  run: x\npre-commit:\n  commands:\n    <<: *lint\n    test:\n      run: y\n")]
    [InlineData("pre-commit:\n  commands:\n    lint: *lint\n")]
    [InlineData("pre-commit: &hook\n  commands:\n    lint:\n      run: x\npost-commit: *hook\n")]
    [InlineData("defaults: &defaults\n  post-commit:\n    commands:\n      log:\n        run: x\n<<: *defaults\npre-commit:\n  commands:\n    lint:\n      run: x\n")]
    [InlineData("pre-commit:\n  commands:\n    lint:\n      run: x\n...\n")]
    [InlineData("a: &a\n  parallel: true\nb: &b\n  piped: true\npre-commit:\n  <<: [*a, *b]\n  commands:\n    lint:\n      run: x\n")]
    [InlineData("pre-commit:\n  commands:\n    lint:\n      run: x\npre-commit:\n  commands:\n    test:\n      run: y\n")]
    [InlineData("pre-commit:\n  commands:\n    lint:\n      run: x\n    lint:\n      run: y\n")]
    [InlineData("pre-commit: {commands: {lint: {run: x}}}\n")]
    [InlineData("pre-commit:\n  commands:\n    tenet:\n      run: something else\n")]
    [InlineData("- not a mapping\n")]
    [InlineData("pre-commit:\n  commands: [\n")]
    public async Task FR16_LefthookConfigTenetCannotEditSafely_IsLeftAloneAndReported(string config)
    {
        repository.Write("lefthook.yml", config);

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal(config, repository.Read("lefthook.yml"));
        Assert.Contains("tenet hook git pre-commit", run.Error, StringComparison.Ordinal);
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
    }

    [Fact]
    public async Task FR16_LefthookTomlConfig_IsReportedNotEdited()
    {
        const string config = "[pre-commit.commands.lint]\nrun = \"x\"\n";
        repository.Write("lefthook.toml", config);

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal(config, repository.Read("lefthook.toml"));
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
    }

    [Theory]
    [InlineData("repos:\n-   repo: https://example.invalid/hooks\n    rev: v1.0.0\n    hooks:\n    -   id: trailing-whitespace\n")]
    [InlineData("default_stages: [pre-commit]\nrepos:\n  - repo: https://example.invalid/hooks\n    rev: v1.0.0\n    hooks:\n      - id: end-of-file-fixer\nci:\n  autofix: false\n")]
    [InlineData("repos:\n  - repo: local\n    hooks:\n      - id: x\n        name: x\n        entry: x\n        language: system")]
    [InlineData("")]
    [InlineData("minimum_pre_commit_version: '3.2.0'\n")]
    public async Task FR16_PreCommitFramework_LocalTenetHooksAreAddedAndTheRestKept(string config)
    {
        repository.Write(".pre-commit-config.yaml", config);

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        var updated = repository.Read(".pre-commit-config.yaml");
        Assert.Equal(config, TextAssert.RemoveMarkedLines(updated));
        var repos = (YamlSequenceNode)((YamlMappingNode)LoadYaml(updated)).Children[new YamlScalarNode("repos")];
        var local = (YamlMappingNode)repos.Children[^1];
        Assert.Equal("local", ((YamlScalarNode)local.Children[new YamlScalarNode("repo")]).Value);
        var hooks = ((YamlSequenceNode)local.Children[new YamlScalarNode("hooks")]).Children.Cast<YamlMappingNode>().ToList();
        Assert.Equal(["tenet hook git pre-commit", "tenet hook git post-commit"], hooks.Select(hook => ((YamlScalarNode)hook.Children[new YamlScalarNode("entry")]).Value));
        Assert.All(hooks, hook => Assert.Equal("system", ((YamlScalarNode)hook.Children[new YamlScalarNode("language")]).Value));
        Assert.Contains("pre-commit install --hook-type pre-commit --hook-type post-commit", run.Output, StringComparison.Ordinal);
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
        await AssertSecondRunChangesNothingAsync();
    }

    [Theory]
    [InlineData("repos: []\n")]
    [InlineData("common: &repos\n  - repo: local\n    hooks: []\nrepos: *repos\n")]
    [InlineData("repos: &repos\n  - repo: https://example.invalid/x\n    rev: v1\n    hooks:\n      - id: y\nother: *repos\n")]
    [InlineData("repos:\n  - *shared\n")]
    [InlineData("<<: *defaults\nrepos:\n  - repo: https://example.invalid/x\n    rev: v1\n    hooks:\n      - id: y\n")]
    [InlineData("repos:\n  - repo: https://example.invalid/x\n    rev: v1\n    hooks:\n      - id: y\n...\n")]
    [InlineData("repos:\n  - repo: https://example.invalid/x\n    rev: v1\n    hooks:\n      - id: y\nrepos:\n  - repo: https://example.invalid/z\n    rev: v1\n    hooks:\n      - id: w\n")]
    public async Task FR16_PreCommitFrameworkConfigTenetCannotEditSafely_IsLeftAloneAndReported(string config)
    {
        repository.Write(".pre-commit-config.yaml", config);

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal(config, repository.Read(".pre-commit-config.yaml"));
    }

    [Fact]
    public async Task FR16_CoreHooksPathInsideTheRepository_ScriptsThereAreAddedTo()
    {
        await repository.GitAsync("config", "core.hooksPath", "tools/githooks");
        const string existing = "#!/usr/bin/env bash\nset -e\n./tools/check.sh\n";
        repository.Write("tools/githooks/pre-commit", existing);

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("#!/usr/bin/env bash\ntenet hook git pre-commit || exit $? # tenet\nset -e\n./tools/check.sh\n", repository.Read("tools/githooks/pre-commit"));
        Assert.Equal("#!/bin/sh\ntenet hook git post-commit # tenet\n", repository.Read("tools/githooks/post-commit"));
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
        await AssertSecondRunChangesNothingAsync();
    }

    [Fact]
    public async Task FR16_CoreHooksPathOutsideTheRepository_IsNotWrittenAndIsReported()
    {
        var shared = Directory.CreateDirectory(Path.Combine(repository.Outside, "shared-hooks")).FullName;
        File.WriteAllText(Path.Combine(shared, "pre-commit"), "#!/bin/sh\necho shared\n");
        await repository.GitAsync("config", "core.hooksPath", shared.Replace('\\', '/'));

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("outside this repository", run.Error, StringComparison.Ordinal);
        Assert.Equal("#!/bin/sh\necho shared\n", File.ReadAllText(Path.Combine(shared, "pre-commit")));
        Assert.False(File.Exists(Path.Combine(shared, "post-commit")));
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
    }

    [Fact]
    public async Task FR16_HooksFolderIsALink_NothingIsWrittenThroughIt()
    {
        var elsewhere = Directory.CreateDirectory(Path.Combine(repository.Outside, "elsewhere")).FullName;
        Directory.CreateDirectory(repository.PathOf("tools"));
        TestLinks.Directory(repository.PathOf(Path.Combine("tools", "githooks")), elsewhere);
        await repository.GitAsync("config", "core.hooksPath", "tools/githooks");

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
    }

    private async Task AssertSecondRunChangesNothingAsync()
    {
        var before = repository.Snapshot();

        var second = await InitRun.RunAsync(repository);

        Assert.True(second.ExitCode == 0, second.ToString());
        Assert.Equal(before, repository.Snapshot());
        Assert.DoesNotContain("tenet init: added:", second.Output, StringComparison.Ordinal);
    }

    private static YamlNode LoadYaml(string text)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(text));
        return stream.Documents.Single().RootNode;
    }

    private static string? Scalar(YamlMappingNode root, params string[] keys)
    {
        YamlNode node = root;
        foreach (var key in keys)
        {
            node = ((YamlMappingNode)node).Children[new YamlScalarNode(key)];
        }

        return ((YamlScalarNode)node).Value;
    }
}

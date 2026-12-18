using System.Globalization;

namespace Tenet.Cli.Tests.Benchmark;

/// <summary>
/// The benchmark fixture of SPEC.md §7.23 (DECISIONS W4-f T4.12-1), made by a seeded generator at test time and never
/// committed: 5,000 TypeScript files under <c>src/</c>, 50 approved rules of the shapes of ARCHITECTURE.md §8, each with its
/// test file, and 20 of the files changed with three hunks each, one of which breaks a rule that applies to the file.
/// The same seed always gives the same files.
/// </summary>
internal sealed class BenchmarkFixture
{
    /// <summary>The seed the benchmark runs with.</summary>
    public const int Seed = 412;

    private const int SourceFileCount = 5_000;
    private const int RuleCount = 50;
    private const int ChangedFileCount = 20;

    private static readonly string[] Areas = ["api", "auth", "billing", "core", "db", "jobs", "models", "routes", "services", "ui"];

    private BenchmarkFixture(
        IReadOnlyList<FixtureFile> sourceFiles, IReadOnlyList<BenchmarkRule> rules, IReadOnlyList<FixtureFile> changedFiles)
    {
        SourceFiles = sourceFiles;
        Rules = rules;
        RuleFiles = [.. rules.SelectMany(rule => new[]
        {
            new FixtureFile($".tenet/rules/{rule.Id}.yml", rule.RuleFileText()),
            new FixtureFile($".tenet/rules/tests/{rule.Id}.test.yml", rule.TestFileText()),
        })];
        ChangedFiles = changedFiles;
    }

    /// <summary>The committed source files.</summary>
    public IReadOnlyList<FixtureFile> SourceFiles { get; }

    /// <summary>The 50 rules.</summary>
    public IReadOnlyList<BenchmarkRule> Rules { get; }

    /// <summary>The rule files and their test files, committed with the sources.</summary>
    public IReadOnlyList<FixtureFile> RuleFiles { get; }

    /// <summary>The 20 changed files, with their new content, written over the committed ones.</summary>
    public IReadOnlyList<FixtureFile> ChangedFiles { get; }

    /// <summary>The changed file the <c>post-tool-use</c> hook is called for.</summary>
    public string EditedFile => ChangedFiles[0].Path;

    /// <summary>Generates the fixture for <paramref name="seed"/>.</summary>
    public static BenchmarkFixture Generate(int seed)
    {
        var random = new Random(seed);
        var rules = Enumerable.Range(1, RuleCount).Select(NewRule).ToList();
        var sources = Enumerable.Range(0, SourceFileCount).Select(index => NewSourceFile(index, random)).ToList();
        var chosen = Enumerable.Range(0, SourceFileCount).OrderBy(_ => random.Next()).Take(ChangedFileCount).ToList();
        var changed = chosen.Select(index => Change(sources[index], rules, random)).ToList();
        return new BenchmarkFixture(sources, rules, changed);
    }

    private static BenchmarkRule NewRule(int number)
    {
        var n = number.ToString("D2", CultureInfo.InvariantCulture);
        var folder = number % 5 == 0 ? "src/" : $"src/{Areas[number % Areas.Length]}/";
        var shape = (BenchmarkRuleShape)((number - 1) % 4);
        return shape switch
        {
            BenchmarkRuleShape.Pattern => new BenchmarkRule(
                $"pattern-{n}", shape, folder, "    pattern: legacyClient" + n + ".$METHOD($$$)",
                $"legacyClient{n}.send(payload);", $"client{n}.send(payload);"),
            BenchmarkRuleShape.KindHas => new BenchmarkRule(
                $"kind-has-{n}", shape, folder, $"    kind: new_expression\n    has:\n      field: constructor\n      regex: ^LegacyStore{n}$",
                $"const store = new LegacyStore{n}(options);", $"const store = createStore{n}(options);"),
            BenchmarkRuleShape.Regex => new BenchmarkRule(
                $"regex-{n}", shape, folder, $"    kind: string\n    regex: 'legacy-host-{n}\\.example'",
                $"const endpoint = \"https://legacy-host-{n}.example/api\";", $"const endpoint = \"https://host-{n}.example/api\";"),
            _ => new BenchmarkRule(
                $"import-{n}", shape, folder, $"    kind: import_statement\n    has:\n      field: source\n      regex: ^.legacy-lib-{n}.$",
                $"import {{ helper{n} }} from \"legacy-lib-{n}\";", $"import {{ helper{n} }} from \"lib-{n}\";"),
        };
    }

    // Top-level blocks separated by one blank line: imports, an interface, three to seven functions and a class, with no blank line inside a block. Only the
    // valid forms of the rules appear, so the committed files break no rule.
    private static FixtureFile NewSourceFile(int index, Random random)
    {
        var area = Areas[index % Areas.Length];
        var path = $"src/{area}/mod{index / Areas.Length % 25:D2}/file{index:D4}.ts";
        var blocks = new List<string>
        {
            string.Join('\n', Enumerable.Range(0, random.Next(1, 4)).Select(_ => $"import {{ helper{Number(random)} }} from \"lib-{Number(random)}\";")),
            $"export interface Record{index} {{\n  id: string;\n  count: number;\n  label: string;\n}}",
        };
        var functions = random.Next(3, 8);
        for (var f = 0; f < functions; f++)
        {
            var n = Number(random);
            blocks.Add(
                $"export function compute{f}(input: Record{index}): number {{\n"
                + $"  const total = input.count * {random.Next(2, 100)};\n"
                + $"  const endpoint = \"https://host-{n}.example/api\";\n"
                + $"  client{n}.send({{ endpoint, total }});\n"
                + "  if (total > input.label.length) {\n"
                + $"    return total - {random.Next(1, 50)};\n"
                + "  }\n"
                + $"  return total + {f};\n"
                + "}");
        }

        blocks.Add(
            $"export class Service{index} {{\n"
            + $"  private readonly store = createStore{Number(random)}({{}});\n"
            + $"  run(input: Record{index}): number {{\n"
            + "    return compute0(input);\n"
            + "  }\n"
            + "}");
        return new FixtureFile(path, string.Join("\n\n", blocks) + "\n");
    }

    // Three new blocks, each before a different top-level block: one breaks a rule that applies to the file, two do not.
    private static FixtureFile Change(FixtureFile source, IReadOnlyList<BenchmarkRule> rules, Random random)
    {
        var applicable = rules.Where(rule => rule.AppliesTo(source.Path)).ToList();
        var broken = applicable[random.Next(applicable.Count)];
        var blocks = source.Content.TrimEnd('\n').Split("\n\n").ToList();
        var positions = Enumerable.Range(1, blocks.Count - 1).OrderBy(_ => random.Next()).Take(3).OrderByDescending(p => p).ToList();
        var added = new[]
        {
            broken.Shape == BenchmarkRuleShape.ImportSource
                ? broken.Invalid
                : $"export function changed{broken.Id.Replace('-', '_')}(payload: unknown, options: unknown): void {{\n  {broken.Invalid}\n}}",
            $"export const addedLimit = {random.Next(10, 1000)};",
            $"export function addedCheck(value: number): boolean {{\n  return value < addedLimit * {random.Next(2, 9)};\n}}",
        };
        for (var i = 0; i < positions.Count; i++)
        {
            blocks.Insert(positions[i], added[i]);
        }

        return source with { Content = string.Join("\n\n", blocks) + "\n" };
    }

    private static string Number(Random random) => random.Next(1, RuleCount + 1).ToString("D2", CultureInfo.InvariantCulture);
}

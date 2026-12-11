namespace Tenet.Core.Checks;

/// <summary>
/// The built-in languages of the pinned ast-grep (0.51.3, <c>crates/language/src/registry.rs</c>): their canonical names,
/// the only ones a rule file may use (SPEC.md §5.3; DECISIONS P3-1), and the language of a file from its extension, by the
/// default extensions compared exactly (SPEC.md §7.2 "Stored values"; DECISIONS P2-29).
/// </summary>
public static class AstGrepLanguages
{
    private static readonly (string Name, string[] Extensions)[] Table =
    [
        ("bash", ["bash", "bats", "cgi", "command", "env", "fcgi", "ksh", "sh", "tmux", "tool", "zsh"]),
        ("c", ["c", "h"]),
        ("cpp", ["cc", "hpp", "cpp", "c++", "hh", "cxx", "cu", "ino"]),
        ("csharp", ["cs"]),
        ("css", ["css", "scss"]),
        ("dart", ["dart"]),
        ("elixir", ["ex", "exs"]),
        ("go", ["go"]),
        ("haskell", ["hs"]),
        ("hcl", ["hcl", "nomad", "tf", "tfvars", "workflow"]),
        ("html", ["html", "htm", "xhtml"]),
        ("java", ["java"]),
        ("javascript", ["cjs", "js", "mjs", "jsx"]),
        ("json", ["json"]),
        ("kotlin", ["kt", "ktm", "kts"]),
        ("lua", ["lua"]),
        ("markdown", ["markdown", "md"]),
        ("nix", ["nix"]),
        ("php", ["php"]),
        ("python", ["py", "py3", "pyi", "bzl", "bazel"]),
        ("ruby", ["rb", "rbw", "gemspec"]),
        ("rust", ["rs"]),
        ("scala", ["scala", "sc", "sbt"]),
        ("solidity", ["sol"]),
        ("swift", ["swift"]),
        ("tsx", ["tsx"]),
        ("typescript", ["ts", "cts", "mts"]),
        ("yaml", ["yaml", "yml"]),
        ("zig", ["zig"]),
    ];

    private static readonly Dictionary<string, string> ByExtension = Table
        .SelectMany(language => language.Extensions.Select(extension => (Extension: "." + extension, language.Name)))
        .ToDictionary(entry => entry.Extension, entry => entry.Name, StringComparer.Ordinal);

    /// <summary>The language names, in the table's order.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. Table.Select(language => language.Name)];

    /// <summary>The language of the repo-relative <paramref name="file"/>, or null when its extension has none.</summary>
    public static string? ForFile(string file) => ByExtension.GetValueOrDefault(Path.GetExtension(file));
}

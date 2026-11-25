using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Tenet.Core.Redaction;

/// <summary>
/// The built-in kinds found by a secret-sounding name rather than by the shape of the secret: <c>.env</c> lines and
/// <c>password = value</c> / <c>password: value</c> assignments (SPEC.md §8; owner decisions of 2026-11-25). Code that
/// only names a secret (a call, a member, a type, a placeholder) is kept, so corrections stay readable. Like every
/// built-in pattern these are linear: they start only at a line or name start and scan with atomic groups.
/// </summary>
internal static partial class AssignmentSecretPatterns
{
    private const string Marker = RedactionMarker.Pattern;

    // A name with a secret word anywhere in it: password, db_password, SECRET_KEY, aws_secret_access_key.
    private const string SecretName =
        @"(?=[\w-]*?(?:password|passwd|pwd|secret|token|api[_-]?key|private[_-]?key|access[_-]?key|credentials?))" +
        @"(?>[\w-]+)";

    // An .env key with a secret word as one of its '_'-separated parts: DB_PASS, API_KEY, but not KEYBOARD_LAYOUT.
    private const string EnvSecretKey =
        @"(?=(?:[A-Z0-9]*_)*(?:KEY|SECRET|TOKEN|PASSWORD|PASSWD|PASS|PWD|CREDENTIALS?|AUTH|PRIVATE|CERT|SIGNATURE|SALT)(?![A-Z0-9]))" +
        @"(?>[A-Z_][A-Z0-9_]*)";

    // A line start: indentation, then an optional '+' or '-' diff marker.
    private const string LineStart = @"^(?>[ \t]*)(?:[+-](?>[ \t]*))?";

    private const string Quoted =
        @"""(?<secret>(?!" + Marker + @""")(?>[^""\r\n]{1,1024}))""" +
        @"|'(?<secret>(?!" + Marker + @"')(?>[^'\r\n]{1,1024}))'";

    private const string Call = @"(?![A-Za-z_$][\w$]*(?:(?:\.|::|\?\.)[A-Za-z_$][\w$]*)*[ \t]*[(\[])";

    // The rest of a line, without trailing blanks.
    private const string RestOfLine = @"(?>[^\s]+(?:[ \t]+[^\s]+)*)";

    // Characters of an unquoted '=' value. '=' ends it (trailing '=' padding is added back), so a run of
    // "password=password=..." never makes every start rescan the rest of the line.
    private const string ValueChar = @"[^\s""'`;,(){}<>=]";

    // An unquoted '=' value is a secret only when it does not read as code: not a keyword, a member access, a call or
    // index, or a short plain identifier; and it is at least 8 characters long.
    private const string AssignmentValue =
        @"(?:" + Quoted +
        @"|(?<secret>" +
        @"(?!" + Marker + @"(?!" + ValueChar + @"))" +
        @"(?!(?:null|nil|none|true|false|undefined|await|new|this|self)(?![\w$]))" +
        @"(?![A-Za-z_$@][\w$@]*(?:(?:\.|::|\?\.)[A-Za-z_$][\w$]*)+(?!" + ValueChar + @"))" +
        Call +
        @"(?![A-Za-z_$]{1,15}(?!" + ValueChar + @"))" +
        @"(?>" + ValueChar + @"{8,})=*))";

    /// <summary>The kinds in the order they are applied: .env lines first, so they keep their own kind.</summary>
    public static ImmutableArray<SecretPattern> All { get; } =
    [
        new(RedactionKind.EnvValue, EnvValue()),
        new(RedactionKind.Assignment, Assignment()),
        new(RedactionKind.Assignment, ColonWithQuotedValue()),
        new(RedactionKind.Assignment, ColonAtLineStart()),
    ];

    // KEY=value, with optional export, spaces around '=', quotes and a diff marker. A call, an index or a ${VAR}
    // placeholder is not a value.
    [GeneratedRegex(
        LineStart + @"(?:export[ \t]+)?" + EnvSecretKey + @"[ \t]*=(?![=~])[ \t]*" +
        @"(?:" + Quoted +
        @"|(?<secret>(?!" + Marker + @"[ \t]*\r?$)(?!\$\{[^}\s]*\}[ \t]*\r?$)(?!(?:null|nil|None|undefined)[ \t]*\r?$)" +
        Call + RestOfLine + "))",
        RegexOptions.Multiline)]
    private static partial Regex EnvValue();

    // <name> = <value> or <name> := <value>. '==', '=>' and '=~' are not assignments.
    [GeneratedRegex(
        @"(?<![\w-])" + SecretName + @"[ \t]*(?::=|=(?![=>~]))[ \t]*" + AssignmentValue,
        RegexOptions.IgnoreCase)]
    private static partial Regex Assignment();

    // <name>: "<value>" anywhere (JSON, YAML, object literals). An identifier or type after the colon is code.
    [GeneratedRegex(
        @"(?<![\w-])" + SecretName + @"[""']?[ \t]*:(?![:=])[ \t]*(?:" + Quoted + ")",
        RegexOptions.IgnoreCase)]
    private static partial Regex ColonWithQuotedValue();

    // A YAML line: <name>: <value>, optionally as a '- ' list item. A TypeScript member keeps its type: a value ending
    // in ';' or ',', a type keyword, a call or a ${VAR} placeholder is not redacted.
    [GeneratedRegex(
        LineStart + @"(?:-(?>[ \t]+))?[""']?" + SecretName + @"[""']?[ \t]*:(?![:=])(?>[ \t]*)" +
        @"(?<secret>(?![""'])(?!" + Marker + @"[ \t]*\r?$)(?!\$\{)(?![|>&*!\[{])" +
        @"(?!(?:string|number|boolean|bigint|any|unknown|never|object|symbol|void|null|nil|none|undefined|true|false|~)(?![\w$]))" +
        Call + RestOfLine + @")(?<![;,])(?=[ \t]*\r?$)",
        RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex ColonAtLineStart();
}

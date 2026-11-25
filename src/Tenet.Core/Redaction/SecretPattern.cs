using System.Text.RegularExpressions;

namespace Tenet.Core.Redaction;

/// <summary>
/// One kind of secret and the regex that finds it. When the regex has a group named <c>secret</c>, only that group is
/// replaced, so context such as <c>Bearer </c> or <c>password = "</c> stays readable; otherwise the whole match is.
/// </summary>
internal sealed record SecretPattern(string Kind, Regex Regex)
{
    /// <summary>The name of the optional group that marks the secret part of a match.</summary>
    public const string SecretGroup = "secret";
}

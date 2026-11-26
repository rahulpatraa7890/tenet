namespace Tenet.Profiles.Models;

/// <summary>A source value that names a model: null, empty and white space name none (SPEC.md §7.9).</summary>
internal static class NamedModel
{
    public static string? Of(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

namespace Tenet.Core.Tests.Architecture;

/// <summary>The references declared by one <c>.csproj</c> file.</summary>
internal sealed record ProjectFile(
    string Name,
    IReadOnlyList<string> ProjectReferences,
    IReadOnlyList<string> PackageReferences);

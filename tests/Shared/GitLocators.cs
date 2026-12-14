using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Tests.Shared;

/// <summary>Where tests' hardened git clients find git (DECISIONS G4-b).</summary>
internal static class GitLocators
{
    /// <summary>The full path a <see cref="Fixed"/> locator answers, for runners that only record or script.</summary>
    public const string FixedPath = "/fixed/bin/git";

    /// <summary>The real git, found in PATH the way Tenet finds it.</summary>
    public static IExecutableLocator OnPath() => new PathExecutableLocator(new ProcessEnvironmentVariables());

    /// <summary>Answers <see cref="FixedPath"/> for every name: for runners that start no real process.</summary>
    public static IExecutableLocator Fixed() => new FixedLocator();

    private sealed class FixedLocator : IExecutableLocator
    {
        public Result<string> Locate(string name) => Result<string>.Success(FixedPath);
    }
}

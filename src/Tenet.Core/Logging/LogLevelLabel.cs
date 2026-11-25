using System.Collections.Frozen;
using Microsoft.Extensions.Logging;

namespace Tenet.Core.Logging;

/// <summary>The three-letter level written into each log line (SPEC.md §5.9), defined once (R-CODE-5); only levels that are logged.</summary>
internal static class LogLevelLabel
{
    private static readonly FrozenDictionary<LogLevel, string> Labels = new Dictionary<LogLevel, string>
    {
        [LogLevel.Information] = "INF",
        [LogLevel.Warning] = "WRN",
        [LogLevel.Error] = "ERR",
        [LogLevel.Critical] = "CRT",
    }.ToFrozenDictionary();

    public static string For(LogLevel level) => Labels[level];
}

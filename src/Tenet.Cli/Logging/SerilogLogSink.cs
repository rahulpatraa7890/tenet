using System.Globalization;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Tenet.Core.Logging;
using Tenet.Core.Redaction;

namespace Tenet.Cli.Logging;

/// <summary>
/// Appends finished lines to the shared rolling file <c>.tenet/logs/tenet-&lt;yyyyMMdd&gt;.log</c> (SPEC.md §5.9), one
/// line per write, through Serilog's file sink (R-PAT-2). The file sink is created on the first write, so building the
/// object graph touches no file.
/// </summary>
internal sealed class SerilogLogSink : ILogSink
{
    private const long SizeLimitBytes = 1_048_576;
    private const int RetainedFileCount = 7;
    private const string LineProperty = "Line";

    // The line is already timestamped, levelled and redacted by Tenet's logger; Serilog only writes it as it is.
    private const string OutputTemplate = "{" + LineProperty + ":l}{NewLine}";
    private const string MessageTemplate = "{" + LineProperty + ":l}";

    private readonly Lazy<Logger> logger;

    public SerilogLogSink(string repoRoot) =>
        logger = new Lazy<Logger>(() => new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(LogFiles.LogsPath(repoRoot), LogFiles.BaseFileName),
                outputTemplate: OutputTemplate,
                formatProvider: CultureInfo.InvariantCulture,
                fileSizeLimitBytes: SizeLimitBytes,
                shared: true,
                rollingInterval: RollingInterval.Day,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: RetainedFileCount)
            .CreateLogger());

    public void Write(Redacted<string> line) => logger.Value.Write(LogEventLevel.Information, MessageTemplate, line.Value);

    public void Dispose()
    {
        if (logger.IsValueCreated)
        {
            logger.Value.Dispose();
        }
    }
}

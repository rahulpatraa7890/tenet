using Microsoft.Extensions.Logging;
using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Core.Results;

namespace Tenet.Hooks.Checks;

/// <summary>
/// Pre-commit's attribution (SPEC.md §4.2, §7.9; DECISIONS T5.1-b, decided for pre-commit in T4.6; Decorator): the inner
/// attributor's model, or <c>unknown</c> with a logged warning when it fails (a busy database), so attribution never
/// fails the check or blocks a commit by itself.
/// </summary>
public sealed partial class FallbackModelAttributor : IModelAttributor
{
    private readonly IModelAttributor inner;
    private readonly ILogger logger;

    /// <summary>Asks <paramref name="inner"/> and logs its failures to <paramref name="logger"/>.</summary>
    public FallbackModelAttributor(IModelAttributor inner, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(logger);
        this.inner = inner;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task<Result<string>> AttributeAsync(ModelAttributionInput input, CancellationToken cancellationToken)
    {
        var model = await inner.AttributeAsync(input, cancellationToken).ConfigureAwait(false);
        if (model.IsSuccess)
        {
            return model;
        }

        AttributionFailed(logger, model.Error.Message);
        return Result<string>.Success(ModelName.Unknown);
    }

    [LoggerMessage(EventId = 149, Level = LogLevel.Warning, Message = "pre-commit: the model of a violation could not be found ({Reason}); it is stored as unknown")]
    private static partial void AttributionFailed(ILogger logger, string reason);
}

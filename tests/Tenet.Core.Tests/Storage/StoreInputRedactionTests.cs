using System.Reflection;
using Tenet.Core.Domain;
using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

/// <summary>
/// R-SEC-1 and SPEC.md §6: stores accept only records whose free-text fields are <see cref="Redacted{T}"/>, so a write
/// that skips the redactor does not compile. Keys and hashes are the only plain strings, and the stores check their
/// format. Guards the capture, correction and cluster stores against a plain <c>string</c> slipping in later.
/// </summary>
public sealed class StoreInputRedactionTests
{
    private static readonly Type[] InputRecords =
        [typeof(NewSession), typeof(NewEvent), typeof(NewAiEdit), typeof(NewCommit), typeof(CaptureBatch), typeof(NewCorrection), typeof(NewCluster), typeof(HandoffState),
         typeof(NewViolation), typeof(RuleLocalDemotion)];

    // SPEC.md §6 (IRedactor row): commit sha, patch id, session id and content hashes, plus the transcript path, which
    // tenet sync reopens (owner decision); all checked by format.
    private static readonly string[] PlainKeys =
    [
        "NewSession.Id",
        "NewSession.TranscriptPath",
        "NewEvent.SessionId",
        "NewAiEdit.SessionId",
        "NewAiEdit.BeforeHash",
        "NewCommit.Sha",
        "NewCommit.PatchId",
        "CaptureBatch.SessionId",
        "EvidenceRef.SessionId",
        "EvidenceRef.CommitSha",
        "EvidenceRef.Value",
        "HandoffState.SessionId",
        "NewViolation.RuleId",
        "NewViolation.SessionId",
        "NewViolation.ContentHash",
        "RuleLocalDemotion.RuleId",
    ];

    [Fact]
    public void FR15_StoreInputRecords_HaveNoPlainTextPropertyButTheirKeys()
    {
        PropertyInfo[] properties =
        [
            .. typeof(NewSession).GetProperties(),
            .. typeof(NewEvent).GetProperties(),
            .. typeof(NewAiEdit).GetProperties(),
            .. typeof(NewCommit).GetProperties(),
            .. typeof(CaptureBatch).GetProperties(),
            .. typeof(NewCorrection).GetProperties(),
            .. typeof(NewCluster).GetProperties(),
            .. typeof(EvidenceRef).GetProperties(),
            .. typeof(HandoffState).GetProperties(),
            .. typeof(NewViolation).GetProperties(),
            .. typeof(RuleLocalDemotion).GetProperties(),
        ];

        Assert.Equal(72, properties.Length);
        Assert.Equal(
            PlainKeys.Order(StringComparer.Ordinal),
            properties
                .Where(property => CarriesPlainText(property.PropertyType))
                .Select(property => $"{property.DeclaringType!.Name}.{property.Name}")
                .Order(StringComparer.Ordinal));
    }

    // Write parameters that are a bare key rather than a record; the store checks each by format (SPEC.md §6).
    private static readonly string[] PlainKeyParameters =
    [
        "ISessionStore.NoteTranscriptMissingAsync(sessionId)",
        "ISessionStore.UpdateStateAsync(sessionId)",
        "IRuleHealthStore.ClearDemotionAsync(ruleId)",
    ];

    // Reviewer finding 7: every method that is not a read (Get/List) is a write, whatever its name, and takes only an
    // input record or values that carry no text.
    [Fact]
    public void FR15_StoreWriteMethods_TakeOnlyInputRecordsOrNonTextValues()
    {
        MethodInfo[] methods =
        [
            .. typeof(ISessionStore).GetMethods(),
            .. typeof(IEventStore).GetMethods(),
            .. typeof(IAiEditStore).GetMethods(),
            .. typeof(ICommitStore).GetMethods(),
            .. typeof(ICaptureBatchStore).GetMethods(),
            .. typeof(ICorrectionStore).GetMethods(),
            .. typeof(IClusterStore).GetMethods(),
            .. typeof(IHandoffStore).GetMethods(),
            .. typeof(IViolationStore).GetMethods(),
            .. typeof(IRuleHealthStore).GetMethods(),
        ];
        var writes = methods
            .Where(method => !method.Name.StartsWith("Get", StringComparison.Ordinal)
                && !method.Name.StartsWith("List", StringComparison.Ordinal))
            .ToList();

        // T3.5 added IClusterStore.CloseNotExpressibleAsync(clusterId), which takes no text.
        // T5.3 added IHandoffStore.SaveAsync(state, updatedAt).
        // T4.1 added IViolationStore.RecordAsync and TransitionAsync, IRuleHealthStore.DemoteAsync and ClearDemotionAsync.
        Assert.Equal(16, writes.Count);
        Assert.All(
            writes.SelectMany(method => method.GetParameters()),
            parameter => Assert.True(
                InputRecords.Contains(parameter.ParameterType)
                    || !CarriesPlainText(parameter.ParameterType)
                    || PlainKeyParameters.Contains($"{parameter.Member.DeclaringType!.Name}.{parameter.Member.Name}({parameter.Name})"),
                $"{parameter.Member.DeclaringType!.Name}.{parameter.Member.Name}({parameter.Name}) takes plain text."));
    }

    [Theory]
    [InlineData(typeof(string), true)]
    [InlineData(typeof(string[]), true)]
    [InlineData(typeof(IReadOnlyList<string>), true)]
    [InlineData(typeof(Redacted<string>), false)]
    [InlineData(typeof(IReadOnlyList<Redacted<string>>), false)]
    [InlineData(typeof(DateTimeOffset), false)]
    public void CarriesPlainText_SeesStringsInsideArraysAndGenerics(Type type, bool expected)
    {
        Assert.Equal(expected, CarriesPlainText(type));
    }

    private static bool CarriesPlainText(Type type) =>
        type == typeof(string)
        || (type.IsArray && CarriesPlainText(type.GetElementType()!))
        || (type.IsGenericType
            && type.GetGenericTypeDefinition() != typeof(Redacted<>)
            && type.GetGenericArguments().Any(CarriesPlainText));
}

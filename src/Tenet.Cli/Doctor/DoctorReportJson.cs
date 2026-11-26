using System.Text.Json.Serialization;

namespace Tenet.Cli.Doctor;

/// <summary>The JSON report of <c>tenet doctor --format json</c> (SPEC.md §2: a stable, source-generated schema).</summary>
/// <param name="Checks">One entry per check, in the order they ran.</param>
internal sealed record DoctorReportJson(IReadOnlyList<DoctorCheckJson> Checks);

/// <summary>One check in the JSON report.</summary>
/// <param name="Name">The check's fixed name, for example <c>git</c>.</param>
/// <param name="Status"><c>ok</c>, <c>warn</c> or <c>fail</c>.</param>
/// <param name="Message">What the check found.</param>
/// <param name="Fix">The fix hint; null when the status is <c>ok</c>.</param>
internal sealed record DoctorCheckJson(string Name, string Status, string Message, string? Fix);

/// <summary>Source-generated serialisation of the doctor report (R-AOT-3).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true)]
[JsonSerializable(typeof(DoctorReportJson))]
internal sealed partial class DoctorJsonContext : JsonSerializerContext;

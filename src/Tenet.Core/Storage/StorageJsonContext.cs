using System.Text.Json.Serialization;

namespace Tenet.Core.Storage;

/// <summary>Source-generated JSON for the JSON columns Tenet owns (R-AOT-3), such as <c>commits.files_json</c>.</summary>
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(StoredCandidateExample[]))]
internal sealed partial class StorageJsonContext : JsonSerializerContext;

namespace Tenet.Core.Tests.Storage;

/// <summary>Well-formed keys and hashes for store tests (SPEC.md §6: keys are plain strings checked by format).</summary>
internal static class TestKeys
{
    public const string Session1 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a01";
    public const string Session2 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a02";
    public const string Sha = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    public const string OtherSha = "ffffffffffffffffffffffffffffffffffffffff";
    public const string PatchId = "0f1e2d3c4b5a69788796a5b4c3d2e1f001234567";
    public const string ContentHash = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";
}

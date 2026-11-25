namespace Tenet.Core.Storage;

/// <summary>One numbered database migration: its number, a short name and the SQL that applies it.</summary>
public sealed record Migration(int Version, string Name, string Sql);

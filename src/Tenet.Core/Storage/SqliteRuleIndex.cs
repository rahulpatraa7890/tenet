using System.Globalization;
using System.Text.RegularExpressions;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>rules</c> table behind <see cref="IRuleIndex"/> (R-PAT-4; ARCHITECTURE.md §5; DECISIONS P3-1 k).</summary>
public sealed partial class SqliteRuleIndex : IRuleIndex
{
    private const string DeleteAll = "DELETE FROM rules;";

    private const string Insert =
        """
        INSERT INTO rules (id, summary, check_path, created_from, approved_by, approved_at, mode)
        VALUES ($id, $summary, $check_path, $created_from, $approved_by, $approved_at, $mode);
        """;

    private const string SelectAll =
        "SELECT id, summary, check_path, created_from, approved_by, approved_at, mode FROM rules ORDER BY id;";

    private const string DateFormat = "yyyy-MM-dd";

    private static readonly EnumColumn<RuleMode> Modes = new(
        (RuleMode.Off, RuleModes.ToText(RuleMode.Off)),
        (RuleMode.Shadow, RuleModes.ToText(RuleMode.Shadow)),
        (RuleMode.Warn, RuleModes.ToText(RuleMode.Warn)),
        (RuleMode.Block, RuleModes.ToText(RuleMode.Block)));

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates an index over the database that <paramref name="connections"/> opens.</summary>
    public SqliteRuleIndex(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public async Task<Result> ReplaceAllAsync(IReadOnlyList<NewRuleIndexEntry> rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.Select(CheckKeys).OfType<Error>().FirstOrDefault() is { } invalid)
        {
            return Result.Failure(invalid);
        }

        var replaced = await SqliteStatements.InTransactionAsync(
            connections,
            async transaction =>
            {
                await SqliteStatements.ExecuteAsync(transaction, DeleteAll, [], cancellationToken).ConfigureAwait(false);
                foreach (var rule in rules)
                {
                    await SqliteStatements.ExecuteAsync(transaction, Insert, Parameters(rule), cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return Result<bool>.Success(true);
            },
            cancellationToken).ConfigureAwait(false);
        return replaced.IsSuccess ? Result.Success() : Result.Failure(replaced.Error);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Rule>>> ListAsync(CancellationToken cancellationToken) =>
        SqliteStatements.ReadAsync(
            connections,
            SelectAll,
            [],
            reader => new Rule(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                DateOnly.ParseExact(reader.GetString(5), DateFormat, CultureInfo.InvariantCulture),
                Modes.FromText(reader.GetString(6))),
            cancellationToken);

    // The rule file lives at a fixed place below the repository root, named by its id (SPEC.md §5.3).
    private static string CheckPath(string id) => $".tenet/rules/{id}.yml";

    // The plain keys are checked by format and never echoed (SPEC.md §6, R-ERR-5).
    private static Error? CheckKeys(NewRuleIndexEntry rule) =>
        !RuleId.IsValid(rule.Id) ? new Error(ErrorCode.KeyFormatInvalid, "A rule id is not a slug of at most 64 characters, or is only digits.")
        : !CreatedFromPattern().IsMatch(rule.CreatedFrom)
            ? new Error(ErrorCode.KeyFormatInvalid, "A rule's origin kinds are not a comma-joined list of silent_git, chat, words and imported.")
            : null;

    private static (string Name, object? Value)[] Parameters(NewRuleIndexEntry rule) =>
    [
        ("$id", rule.Id),
        ("$summary", rule.Summary.Value),
        ("$check_path", CheckPath(rule.Id)),
        ("$created_from", rule.CreatedFrom),
        ("$approved_by", rule.ApprovedBy.Value),
        ("$approved_at", rule.ApprovedAt.ToString(DateFormat, CultureInfo.InvariantCulture)),
        ("$mode", Modes.ToText(rule.Mode)),
    ];

    [GeneratedRegex(@"\A(silent_git|chat|words|imported)(,(silent_git|chat|words|imported))*\z", RegexOptions.CultureInvariant)]
    private static partial Regex CreatedFromPattern();
}

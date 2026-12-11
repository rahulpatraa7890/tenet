using Tenet.Checks.AstGrep;
using Tenet.Core.Checks;
using Tenet.Core.Processes;

namespace Tenet.Checks.Tests.AstGrep;

/// <summary>The engine contract, run against the real pinned ast-grep.</summary>
[Trait("Category", "Integration")]
public sealed class AstGrepCheckEngineContractTests : ICheckEngineContractTests
{
    protected override string MatchedCode => "console.log(order);";

    protected override string UnmatchedCode => "logger.info(order);";

    protected override string Extension => ".ts";

    protected override ICheckEngine CreateEngine() =>
        new AstGrepCheckEngine(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60)), PinnedAstGrep.Paths);

    protected override RuleCheck MatchingRule(string id, IReadOnlyList<string> files) =>
        PinnedAstGrep.Rule(id, """{"pattern": "console.log($$$)"}""", files);

    protected override RuleCheck InvalidRule(string id) => PinnedAstGrep.Rule(id, """{"patern": "console.log($$$)"}""");
}

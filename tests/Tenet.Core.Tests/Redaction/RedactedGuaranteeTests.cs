using System.Reflection;
using Tenet.Core.Redaction;

namespace Tenet.Core.Tests.Redaction;

/// <summary>
/// R-SEC-1: only Tenet.Core's redactor may create a <see cref="Redacted{T}"/>. If its constructor ever becomes reachable
/// from another project, or Tenet.Core starts sharing its internals, skipping redaction would compile again.
/// </summary>
public sealed class RedactedGuaranteeTests
{
    [Fact]
    public void FR15_Redacted_HasNoConstructorReachableFromOtherProjects()
    {
        var reachable = typeof(Redacted<string>)
            .GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(constructor => constructor.IsPublic || constructor.IsFamily || constructor.IsFamilyOrAssembly);

        Assert.Empty(reachable);
    }

    [Fact]
    public void FR15_Redacted_IsSealed()
    {
        Assert.True(typeof(Redacted<string>).IsSealed);
    }

    [Fact]
    public void FR15_TenetCore_SharesItsInternalsWithNoOtherAssembly()
    {
        var friends = typeof(Redacted<string>).Assembly.GetCustomAttributes<System.Runtime.CompilerServices.InternalsVisibleToAttribute>();

        Assert.Empty(friends);
    }
}

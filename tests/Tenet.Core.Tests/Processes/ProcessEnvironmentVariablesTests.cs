using Tenet.Core.Processes;

namespace Tenet.Core.Tests.Processes;

public sealed class ProcessEnvironmentVariablesTests
{
    [Fact]
    public void Get_ReadsThisProcessesVariable_AndNullWhenUnset()
    {
        var variables = new ProcessEnvironmentVariables();

        Assert.Equal(Environment.GetEnvironmentVariable("PATH"), variables.Get("PATH"));
        Assert.Null(variables.Get("TENET_TEST_VARIABLE_THAT_IS_NEVER_SET_" + Guid.NewGuid().ToString("N")));
    }
}

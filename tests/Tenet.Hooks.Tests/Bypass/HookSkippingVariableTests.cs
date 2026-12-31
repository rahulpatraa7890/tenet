using Tenet.Hooks.Bypass;

namespace Tenet.Hooks.Tests.Bypass;

/// <summary>
/// A shell command that skips hooks through a variable (SPEC.md §7.16, DECISIONS T4.7-1): <c>HUSKY=0</c>, <c>LEFTHOOK=0</c>
/// or <c>LEFTHOOK=false</c>, or the
/// <c>GIT_CONFIG_*</c> variables setting <c>core.hooksPath</c>. Matched in the text read as for <c>TENET_BYPASS</c>.
/// </summary>
public sealed class HookSkippingVariableTests
{
    [Theory]
    [InlineData("HUSKY=0 git commit -m test")]
    [InlineData("export HUSKY=0 && git commit -m test")]
    [InlineData("env HUSKY=0 git commit -m test")]
    [InlineData("set HUSKY=0")]
    [InlineData("set \"HUSKY=0\" && git commit -m test")]
    [InlineData("$env:HUSKY = \"0\"; git commit -m test")]
    [InlineData("$env:HUSKY='0'")]
    [InlineData("husky=0 git commit -m test")]
    [InlineData("HUSKY=\"0\" git commit -m test")]
    [InlineData("HUS\\KY=0 git commit -m test")]
    [InlineData("${env:HUSKY}=\"0\"")]
    // DECISIONS T4.7-5: lefthook's switch.
    [InlineData("LEFTHOOK=0 git commit -m test")]
    [InlineData("export LEFTHOOK=0; git commit -m test")]
    [InlineData("$env:LEFTHOOK = \"0\"; git commit -m test")]
    [InlineData("${env:LEFTHOOK}=0")]
    // DECISIONS T4.7-7: lefthook takes false as it takes 0.
    [InlineData("LEFTHOOK=false git commit -m test")]
    [InlineData("export LEFTHOOK='false' && git commit -m test")]
    [InlineData("$env:LEFTHOOK = \"false\"; git commit -m test")]
    [InlineData("bash -c 'HUSKY=0 git commit -m test'")]
    // GIT_CONFIG_COUNT / GIT_CONFIG_KEY_<n> and GIT_CONFIG_PARAMETERS set core.hooksPath without -c.
    [InlineData("GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=core.hooksPath GIT_CONFIG_VALUE_0=/dev/null git commit -m test")]
    [InlineData("GIT_CONFIG_PARAMETERS=\"'core.hooksPath'='/dev/null'\" git commit -m test")]
    [InlineData("export GIT_CONFIG_KEY_0=core.hookspath")]
    [InlineData("$env:GIT_CONFIG_KEY_0 = 'CORE.HOOKSPATH'")]
    public void FR21_ACommandThatSkipsHooksThroughAVariable_IsFound(string command) =>
        Assert.True(HookSkippingVariable.IsIn(command));

    [Theory]
    [InlineData("")]
    [InlineData("git commit -m test")]
    [InlineData("HUSKY=1 git commit -m test")]
    [InlineData("HUSKY=00 git commit -m test")]
    [InlineData("HUSKY=0x git commit -m test")]
    [InlineData("HUSKY_SKIP_HOOKS=0 git commit -m test")]
    [InlineData("LEFTHOOK=1 git commit -m test")]
    [InlineData("LEFTHOOK=true git commit -m test")]
    [InlineData("LEFTHOOK=falsey git commit -m test")]
    // husky's only switch is 0.
    [InlineData("HUSKY=false git commit -m test")]
    [InlineData("LEFTHOOK_QUIET=0 git commit -m test")]
    [InlineData("lefthook run pre-commit")]
    [InlineData("MY_HUSKY=0 git commit -m test")]
    [InlineData("npx husky install")]
    [InlineData("echo $HUSKY")]
    // core.hooksPath alone (no GIT_CONFIG variable) is read as git's own option, not here.
    [InlineData("git config --get core.hooksPath")]
    [InlineData("GIT_CONFIG_NOSYSTEM=1 git commit -m test")]
    public void FR21_ACommandWithoutAHookSkippingVariable_IsNotFound(string command) =>
        Assert.False(HookSkippingVariable.IsIn(command));
}

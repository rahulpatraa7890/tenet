namespace Tenet.Cli.Tests.Network;

/// <summary>
/// The network test's own detector (SPEC.md §7.23): which strace lines count as an internet connect. The same detector on
/// a real trace is <see cref="ConnectTraceProcessTests"/>.
/// </summary>
public sealed class ConnectTraceTests
{
    // strace -f -o writes each line after the process id; the address family decides.
    [Theory]
    [InlineData("4242  connect(3, {sa_family=AF_INET, sin_port=htons(443), sin_addr=inet_addr(\"140.82.112.3\")}, 16) = -1 EINPROGRESS (Operation now in progress)", true)]
    [InlineData("4242 connect(5, {sa_family=AF_INET6, sin6_port=htons(443), sin6_flowinfo=htonl(0), inet_pton(AF_INET6, \"::1\", &sin6_addr), sin6_scope_id=0}, 28) = 0", true)]
    [InlineData("4242 connect(3, {sa_family=AF_INET, sin_port=htons(53), sin_addr=inet_addr(\"127.0.0.53\")}, 16 <unfinished ...>", true)]
    [InlineData("connect(7, {sa_family=AF_INET, sin_port=htons(80), sin_addr=inet_addr(\"10.0.0.1\")}, 16) = -1 ECONNREFUSED (Connection refused)", true)]
    [InlineData("4242 <... connect resumed>) = 0", false)]
    [InlineData("4242 connect(3, {sa_family=AF_UNIX, sun_path=\"/var/run/nscd/socket\"}, 110) = -1 ENOENT (No such file or directory)", false)]
    [InlineData("4242 connect(3, {sa_family=AF_NETLINK, nl_pid=0, nl_groups=00000000}, 12) = 0", false)]
    [InlineData("4242 connect(3, {sa_family=AF_UNSPEC}, 16) = 0", false)]
    [InlineData("4242 +++ exited with 0 +++", false)]
    [InlineData("4242 --- SIGCHLD {si_signo=SIGCHLD, si_code=CLD_EXITED, si_pid=4243, si_status=0} ---", false)]
    public void AnInternetConnect_IsAConnectToAnIPv4OrIPv6Address(string line, bool counted)
    {
        Assert.Equal(counted, ConnectTrace.InternetConnects([line]).Any());
    }
}

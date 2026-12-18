namespace Tenet.Cli.Tests.Network;

/// <summary>
/// The network test's own detector (SPEC.md §7.23; DECISIONS W4-f T4.14-3): which strace lines count as a network use.
/// The same detector on a real trace is <see cref="ConnectTraceProcessTests"/>.
/// </summary>
public sealed class ConnectTraceTests
{
    // strace -f -o writes each line after the process id; the call and the address family decide.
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
    public void AConnect_CountsWhenItNamesAnIPv4OrIPv6Address(string line, bool counted)
    {
        Assert.Equal(counted, ConnectTrace.NetworkUses([line]).Any());
    }

    // An unconnected UDP datagram, TCP Fast Open (sendto with MSG_FASTOPEN) and a sendmsg or sendmmsg with a destination
    // open no connection first, so the send itself is the network use. A send with no address goes to a connected socket,
    // whose connect is counted; a send to a local socket stays on the machine.
    [Theory]
    [InlineData("4242 sendto(3, \"x\", 1, 0, {sa_family=AF_INET, sin_port=htons(53), sin_addr=inet_addr(\"8.8.8.8\")}, 16) = 1", true)]
    [InlineData("4242 sendto(4, \"GET / HTTP/1.1\\r\\n\"..., 64, MSG_FASTOPEN, {sa_family=AF_INET, sin_port=htons(80), sin_addr=inet_addr(\"93.184.216.34\")}, 16) = 64", true)]
    [InlineData("4242 sendto(5, \"x\", 1, 0, {sa_family=AF_INET6, sin6_port=htons(53), sin6_flowinfo=htonl(0), inet_pton(AF_INET6, \"2001:4860:4860::8888\", &sin6_addr), sin6_scope_id=0}, 28) = 1", true)]
    [InlineData("4242 sendto(3, \"x\", 1, 0, {sa_family=AF_INET, sin_port=htons(53), sin_addr=inet_addr(\"8.8.8.8\")}, 16 <unfinished ...>", true)]
    [InlineData("4242 sendmsg(3, {msg_name={sa_family=AF_INET, sin_port=htons(123), sin_addr=inet_addr(\"10.0.0.1\")}, msg_namelen=16, msg_iov=[{iov_base=\"x\", iov_len=1}], msg_iovlen=1, msg_controllen=0, msg_flags=0}, 0) = 1", true)]
    [InlineData("4242 sendmmsg(3, [{msg_hdr={msg_name={sa_family=AF_INET6, sin6_port=htons(53), sin6_flowinfo=htonl(0), inet_pton(AF_INET6, \"::1\", &sin6_addr), sin6_scope_id=0}, msg_namelen=28, msg_iov=[{iov_base=\"x\", iov_len=1}], msg_iovlen=1, msg_controllen=0, msg_flags=0}, msg_len=1}], 1, 0) = 1", true)]
    [InlineData("4242 sendto(3, \"x\", 1, MSG_NOSIGNAL, NULL, 0) = 1", false)]
    [InlineData("4242 sendmsg(3, {msg_name=NULL, msg_namelen=0, msg_iov=[{iov_base=\"x\", iov_len=1}], msg_iovlen=1, msg_controllen=0, msg_flags=0}, 0) = 1", false)]
    [InlineData("4242 sendmmsg(3, [{msg_hdr={msg_name=NULL, msg_namelen=0, msg_iov=[{iov_base=\"x\", iov_len=1}], msg_iovlen=1, msg_controllen=0, msg_flags=0}, msg_len=1}], 1, 0) = 1", false)]
    [InlineData("4242 sendto(3, [{nlmsg_len=20, nlmsg_type=RTM_GETADDR, nlmsg_flags=NLM_F_REQUEST|NLM_F_DUMP, nlmsg_seq=1, nlmsg_pid=0}, {ifa_family=AF_UNSPEC}], 20, 0, {sa_family=AF_NETLINK, nl_pid=0, nl_groups=00000000}, 12) = 20", false)]
    [InlineData("4242 sendto(3, \"x\", 1, 0, {sa_family=AF_UNIX, sun_path=\"/run/systemd/journal/socket\"}, 30) = 1", false)]
    [InlineData("4242 <... sendto resumed>) = 1", false)]
    [InlineData("4242 <... sendmsg resumed>) = 1", false)]
    public void ASend_CountsWhenItNamesAnIPv4OrIPv6Address(string line, bool counted)
    {
        Assert.Equal(counted, ConnectTrace.NetworkUses([line]).Any());
    }

    // A ring could send without a traced call, so any io_uring_setup counts, even a refused one.
    [Theory]
    [InlineData("4242 io_uring_setup(256, {flags=0, sq_thread_cpu=0, sq_thread_idle=0}) = 3", true)]
    [InlineData("io_uring_setup(8, 0x7ffd5a0) = -1 ENOSYS (Function not implemented)", true)]
    [InlineData("4242 io_uring_setup(256, 0x7ffd5a0 <unfinished ...>", true)]
    [InlineData("4242 <... io_uring_setup resumed>) = 3", false)]
    public void AnIoUringSetup_AlwaysCounts(string line, bool counted)
    {
        Assert.Equal(counted, ConnectTrace.NetworkUses([line]).Any());
    }
}

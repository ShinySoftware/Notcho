using System.Net;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The Ports chip's arithmetic: Linux's <c>/proc/net/tcp</c> read into listening sockets, the walk from a server's working
/// directory up to its project, and the rows the tab lists (one per process and port, only what localhost can reach, the
/// user's own servers first).
/// </summary>
public sealed class PortsTests
{
    /// <summary>A server on 127.0.0.1:5173, one on every interface at 8080, a connection made, and another user's sshd.</summary>
    const string Tcp = """
          sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode
           0: 0100007F:1435 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 41234 1 0000000000000000 100 0 0 10 0
           1: 00000000:1F90 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 41235 1 0000000000000000 100 0 0 10 0
           2: 0100007F:1435 0100007F:D2F0 01 00000000:00000000 00:00000000 00000000  1000        0 41236 1 0000000000000000 20 4 30 10 -1
           3: 00000000:0016 00000000:0000 0A 00000000:00000000 00:00000000 00000000     0        0 18000 1 0000000000000000 100 0 0 10 0
        """;

    const string Tcp6 = """
          sl  local_address                         remote_address                        st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode
           0: 00000000000000000000000001000000:0BB8 00000000000000000000000000000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 52000 1 0000000000000000 100 0 0 10 0
           1: 00000000000000000000000000000000:1F90 00000000000000000000000000000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 52001 1 0000000000000000 100 0 0 10 0
        """;

    [Fact]
    public void ProcNetTcpKeepsOnlyListeners()
    {
        var sockets = ProcNetTcp.Parse(Tcp);

        Assert.Equal(3, sockets.Count);
        Assert.Equal(new ProcNetTcpListener(IPAddress.Loopback, 5173, 1000, 41234), sockets[0]);
        Assert.Equal(new ProcNetTcpListener(IPAddress.Any, 8080, 1000, 41235), sockets[1]);
        Assert.Equal(new ProcNetTcpListener(IPAddress.Any, 22, 0, 18000), sockets[2]);
    }

    [Fact]
    public void ProcNetTcp6ReadsItsWords()
    {
        var sockets = ProcNetTcp.Parse(Tcp6);

        Assert.Equal(2, sockets.Count);
        Assert.Equal(IPAddress.IPv6Loopback, sockets[0].Address);
        Assert.Equal(3000, sockets[0].Port);
        Assert.Equal(IPAddress.IPv6Any, sockets[1].Address);
        Assert.Equal(52001, sockets[1].Inode);
    }

    [Fact]
    public void ProcNetTcpPassesOverWhatDoesntRead()
    {
        Assert.Empty(ProcNetTcp.Parse(""));
        Assert.Empty(ProcNetTcp.Parse("   0: 0100007F 00000000:0000 0A 0:0 0:0 0 1000 0 1"));
        Assert.Empty(ProcNetTcp.Parse("   0: XYZ:1435 00000000:0000 0A 0:0 0:0 0 1000 0 1"));
        Assert.Null(ProcNetTcp.Address("0100007"));
    }

    [Fact]
    public void SocketLinksAndUidRead()
    {
        Assert.Equal(41234, ProcNetTcp.SocketInode("socket:[41234]"));
        Assert.Null(ProcNetTcp.SocketInode("pipe:[41234]"));
        Assert.Null(ProcNetTcp.SocketInode("/dev/null"));
        Assert.Null(ProcNetTcp.SocketInode(null));
        Assert.Equal(1000, ProcNetTcp.Uid("Name:\tnode\nUmask:\t0022\nUid:\t1000\t1000\t1000\t1000\nGid:\t1000\n"));
        Assert.Null(ProcNetTcp.Uid("Name:\tnode\n"));
    }

    // ---------------------------------------------------------------------------------------------
    // The project folder
    // ---------------------------------------------------------------------------------------------

    /// <summary>A pretend disk: each folder and the names in it.</summary>
    static Func<string, IEnumerable<string>> Disk(params (string Folder, string[] Names)[] folders)
    {
        var map = folders.ToDictionary(f => f.Folder, f => f.Names);
        return folder => map.TryGetValue(folder, out var names) ? names : [];
    }

    [Fact]
    public void TheNearestMarkerWins()
    {
        // Paths as the system running the test writes them, as the real walk gets them.
        var home = Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, "Users", "me");
        var shop = Path.Combine(home, "code", "shop");
        var disk = Disk(
            (shop, [".git", "README.md"]),
            (Path.Combine(shop, "web"), ["package.json", "src"]),
            (Path.Combine(shop, "api"), ["Shop.Api.csproj"]));

        Assert.Equal(Path.Combine(shop, "web"), ProjectFolder.Find(Path.Combine(shop, "web", "src"), home, disk));
        Assert.Equal(Path.Combine(shop, "api"), ProjectFolder.Find(Path.Combine(shop, "api") + Path.DirectorySeparatorChar, home, disk));
        Assert.Equal(shop, ProjectFolder.Find(Path.Combine(shop, "docs"), home, disk));
    }

    [Fact]
    public void TheWalkStopsShortOfHomeAndTheRoot()
    {
        var disk = Disk(("/Users/me", [".git", "package.json"]), ("/", ["Makefile"]));

        Assert.Null(ProjectFolder.Find("/Users/me/Downloads", "/Users/me", disk));
        Assert.Null(ProjectFolder.Find("/Users/me", "/Users/me", disk));
        Assert.Null(ProjectFolder.Find("/", "/Users/me", disk));
        Assert.Null(ProjectFolder.Find("/Applications/Notcho.app", "/Users/me", disk));
        Assert.Null(ProjectFolder.Find(null, "/Users/me", disk));
        Assert.Null(ProjectFolder.Find("", "/Users/me", disk));
    }

    [Theory]
    [InlineData(".git", true)]
    [InlineData("Cargo.toml", true)]
    [InlineData("go.mod", true)]
    [InlineData("pyproject.toml", true)]
    [InlineData("Notcho.slnx", true)]
    [InlineData("App.FSPROJ", true)]
    [InlineData("README.md", false)]
    [InlineData("csproj", false)]
    public void Markers(string name, bool marks) => Assert.Equal(marks, ProjectFolder.IsMarker(name));

    // ---------------------------------------------------------------------------------------------
    // The rows
    // ---------------------------------------------------------------------------------------------

    const int Notcho = 500;

    static string? Projects(string? folder) => folder?.StartsWith("/Users/me/code/", StringComparison.Ordinal) == true ? folder : null;

    [Fact]
    public void OneRowPerProcessAndPortOnLocalAddressesOnly()
    {
        PortListener[] listeners =
        [
            new(IPAddress.Any, 5173, 10, "node", "/Users/me/code/web", true),
            new(IPAddress.IPv6Any, 5173, 10, "node", "/Users/me/code/web", true),
            new(IPAddress.Loopback, 3000, 11, "ruby", "/Users/me/code/api", true),
            new(IPAddress.Parse("::ffff:127.0.0.1"), 3001, 12, "python3", "/Users/me/code/ml", true),
            new(IPAddress.Parse("192.168.1.20"), 9000, 13, "thing", "/", true)
        ];

        var rows = PortList.Arrange(listeners, Projects, Notcho);

        Assert.Equal([3000, 3001, 5173], rows.Select(r => r.Port));
        Assert.True(rows.Single(r => r.Port == 5173).OnNetwork);
        Assert.False(rows.Single(r => r.Port == 3000).OnNetwork);
        Assert.Equal("/Users/me/code/api", rows.Single(r => r.Port == 3000).Project);
    }

    [Fact]
    public void TheUsersServersComeFirst()
    {
        PortListener[] listeners =
        [
            new(IPAddress.Loopback, 5173, 10, "node", "/Users/me/code/web", true),
            new(IPAddress.Loopback, 8000, 11, "python3", "/Users/me/Downloads", true),
            new(IPAddress.Loopback, 52939, 12, "helper", "/Users/me/code/tool", true),
            new(IPAddress.Loopback, 49185, 13, "sync-daemon", "/", true),
            new(IPAddress.Any, 631, 14, "cupsd", "/", false),
            new(IPAddress.Any, 5432, 15, "postgres", "/usr/local/var", false),
            new(IPAddress.Loopback, 1024, 16, "low", "/Users/me/code/low", true),
            new(IPAddress.Any, 47950, Notcho, "Notcho", "/Applications/Notcho.app", true),
            new(IPAddress.Any, 22, 0, null, null, false)
        ];

        var rows = PortList.Arrange(listeners, Projects, Notcho);

        // In a project first (5173, 52939), then the rest (8000), each by port.
        Assert.Equal([5173, 52939, 8000], rows.Where(r => r.IsDevServer).Select(r => r.Port));
        Assert.Equal([1024, 22, 631, 5432, 47950, 49185], rows.Where(r => !r.IsDevServer).Select(r => r.Port));
        Assert.True(rows.Single(r => r.Port == 47950).IsNotcho);
        Assert.Equal(0, rows.Single(r => r.Port == 22).Pid);
    }

    [Fact]
    public void TheSameReadingMakesTheSameRows()
    {
        PortListener[] listeners = [new(IPAddress.Loopback, 5173, 10, "node", "/Users/me/code/web", true)];

        Assert.Equal(PortList.Arrange(listeners, Projects, Notcho), PortList.Arrange(listeners, Projects, Notcho));
    }
}

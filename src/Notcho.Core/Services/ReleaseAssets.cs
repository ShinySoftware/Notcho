using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Notcho.Services;

/// <summary>How a Linux copy of Notcho was installed, which decides the package an update downloads.</summary>
public enum LinuxPackageKind
{
    /// <summary>Not by a package manager (run from a build, copied by hand): it can't update itself.</summary>
    None,
    /// <summary>By dpkg, from the release's .deb.</summary>
    Deb,
    /// <summary>By rpm, from the release's .rpm.</summary>
    Rpm
}

/// <summary>
/// The names of a release's downloads, as the release workflow (.github/workflows/release.yml) publishes them, kept here
/// so every head's updater asks for the file that's really there and the names are tested against a real release.
/// </summary>
public static class ReleaseAssets
{
    /// <summary>The checksum of every download, one "hash  name" line each, as sha256sum writes them.</summary>
    public const string ChecksumsName = "SHA256SUMS.txt";

    /// <summary>
    /// Passed to the Windows installer by the updater only, so that a silent install it started opens Notcho again when
    /// it's done, while a silent install someone deploys still leaves starting it to them (Notcho.iss checks for it).
    /// </summary>
    public const string RelaunchFlag = "/RELAUNCH";

    /// <summary>The architecture as the release names it (x64, arm64), or null for one no release is built for.</summary>
    public static string? ArchName(Architecture architecture) => architecture switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "arm64",
        _ => null
    };

    /// <summary>The Windows installer for a version and architecture (Notcho-1.2.0-windows-x64-setup.exe), or null for none.</summary>
    public static string? WindowsInstaller(string version, Architecture architecture)
        => ArchName(architecture) is { } arch ? $"Notcho-{version}-windows-{arch}-setup.exe" : null;

    /// <summary>The Linux package for a version, architecture and kind (Notcho-1.2.0-linux-arm64.rpm), or null for none.</summary>
    public static string? LinuxPackage(string version, Architecture architecture, LinuxPackageKind kind)
    {
        var extension = kind switch
        {
            LinuxPackageKind.Deb => "deb",
            LinuxPackageKind.Rpm => "rpm",
            _ => null
        };
        var arch = ArchName(architecture);
        return extension != null && arch != null ? $"Notcho-{version}-linux-{arch}.{extension}" : null;
    }

    /// <summary>
    /// What the Windows updater runs the installer with: no wizard and no message boxes (an update the person already
    /// said yes to), the running Notcho closed for it, never a restart of the computer, Notcho opened again afterwards,
    /// and a log of the install beside the download to say what happened if it didn't.
    /// </summary>
    public static IReadOnlyList<string> WindowsInstallerArguments(string logPath)
        => ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CLOSEAPPLICATIONS", RelaunchFlag, $"/LOG={logPath}"];

    /// <summary>
    /// Who installed this copy, from what dpkg and rpm say owns the running program: <paramref name="dpkgOwner"/> is
    /// dpkg-query -S's answer ("notcho: /opt/notcho/Notcho.Linux", or "notcho:amd64: ..."), <paramref name="rpmOwner"/>
    /// rpm -qf --qf %{NAME}'s ("notcho"); null for a tool that's missing or said no. dpkg comes first: a Debian system
    /// may have rpm installed too, but then rpm owns nothing of it.
    /// </summary>
    public static LinuxPackageKind LinuxKind(string? dpkgOwner, string? rpmOwner)
    {
        var dpkgPackage = dpkgOwner?.Split(": ", 2)[0].Split(':')[0].Trim();
        if (dpkgPackage == PackageName)
            return LinuxPackageKind.Deb;
        return rpmOwner?.Trim() == PackageName ? LinuxPackageKind.Rpm : LinuxPackageKind.None;
    }

    /// <summary>The Linux packages' name (installers/linux/nfpm.yaml).</summary>
    public const string PackageName = "notcho";
}

/// <summary>A release's SHA256SUMS.txt, read and checked against a download.</summary>
public static class ReleaseChecksums
{
    /// <summary>
    /// Every file's checksum, by its name, from sha256sum's output: "hash  name", or "hash *name" in binary mode; the
    /// hashes in lower case. Lines that aren't one are passed over.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Parse(string text)
        => text.ReplaceLineEndings("\n").Split('\n')
            .Select(line => line.Trim())
            .Select(line => (Line: line, Space: line.IndexOf(' ')))
            .Where(l => l.Space == 64 && IsHex(l.Line[..64]))
            .Select(l => (Hash: l.Line[..64].ToLowerInvariant(), Name: l.Line[64..].TrimStart(' ').TrimStart('*')))
            .Where(l => l.Name.Length > 0)
            .GroupBy(l => l.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Hash, StringComparer.Ordinal);

    /// <summary>The checksum of <paramref name="name"/> in the file, or null when it isn't listed.</summary>
    public static string? Find(string text, string name) => Parse(text).GetValueOrDefault(name);

    /// <summary>A file's SHA-256, in lower case hex as sha256sum writes it.</summary>
    public static async Task<string> HashAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var file = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    static bool IsHex(string text) => text.All(Uri.IsHexDigit);
}

/// <summary>
/// The command that installs a downloaded Linux package as root: pkexec (polkit asks for the password in a window of
/// its own) running the system's own package manager on the file, so its dependencies are fetched as they would be
/// from the store. The SHA-256 is checked before this, which is why the unsigned .rpm is let through.
/// </summary>
public static class LinuxPackageInstall
{
    /// <summary>
    /// pkexec and what it runs, each by its full path (polkit's rules name programs by path), or null when there's no
    /// pkexec or no tool for the package. <paramref name="find"/> gives a program's full path, or null when it isn't
    /// installed.
    /// </summary>
    public static (string Program, IReadOnlyList<string> Arguments)? Command(LinuxPackageKind kind, string package, Func<string, string?> find)
    {
        if (find("pkexec") is not { } pkexec)
            return null;

        var tool = Tool(kind, package, find);
        return tool == null ? null : (pkexec, [tool.Value.Path, .. tool.Value.Arguments]);
    }

    /// <summary>
    /// The package manager for the kind: apt-get on a .deb (it brings what the package depends on), dpkg where there's
    /// no apt; dnf, zypper or plain rpm on a .rpm.
    /// </summary>
    static (string Path, string[] Arguments)? Tool(LinuxPackageKind kind, string package, Func<string, string?> find)
    {
        if (kind == LinuxPackageKind.Deb)
        {
            if (find("apt-get") is { } apt)
                return (apt, ["install", "-y", package]);
            if (find("dpkg") is { } dpkg)
                return (dpkg, ["-i", package]);
        }
        if (kind == LinuxPackageKind.Rpm)
        {
            if (find("dnf") is { } dnf)
                return (dnf, ["install", "-y", "--nogpgcheck", package]);
            if (find("zypper") is { } zypper)
                return (zypper, ["--non-interactive", "install", "--allow-unsigned-rpm", package]);
            if (find("rpm") is { } rpm)
                return (rpm, ["-U", package]);
        }
        return null;
    }

    /// <summary>
    /// pkexec's exit codes for the password not being given: 126 when the person closed the window, 127 when it wasn't
    /// right or there was no way to ask (no polkit agent running).
    /// </summary>
    public static bool WasRefused(int exitCode) => exitCode is 126 or 127;

    /// <summary>A program's full path from the folders in PATH (and the usual system ones), or null when it's in none.</summary>
    public static string? FindOnPath(string program, string? path)
        => (path ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Concat(["/usr/bin", "/bin", "/usr/sbin", "/sbin"])
            .Select(folder => Path.Combine(folder, program))
            .FirstOrDefault(File.Exists);
}

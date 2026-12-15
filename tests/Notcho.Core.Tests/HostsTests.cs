using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The Hosts chip's file handling: a hosts file read and written back byte for byte, only the lines changed here written
/// anew, entries turned off as people do it by hand, addresses and names checked as hosts files take them, and the
/// script that writes the file with administrator rights tried against files in a temp folder (never the real one).
/// </summary>
public sealed class HostsTests : IDisposable
{
    /// <summary>A Mac's file as it comes, with a few entries of someone's own, one off, and things it can't read.</summary>
    const string MacFile = """
        ##
        # Host Database
        #
        # localhost is used to configure the loopback interface
        # when the system is booting.  Do not change this entry.
        ##
        127.0.0.1	localhost
        255.255.255.255	broadcasthost
        ::1             localhost

        # Development
        127.0.0.1   app.test  www.app.test   # the shop
        #10.0.0.5 staging.app.test
          192.168.1.20	nas.local
        this line means nothing
        # 1.2 is not an entry
        fe80::1%lo0	localhost

        """;

    readonly DirectoryInfo root = Directory.CreateTempSubdirectory("notcho-hosts-tests-");

    public void Dispose() => this.root.Delete(true);

    static HostsLine Find(HostsDocument document, string name)
        => document.Entries.First(l => l.Entry!.Names.Contains(name));

    [Fact]
    public void ARealLookingFileGoesBackByteForByte()
    {
        var bytes = Encoding.UTF8.GetBytes(MacFile);
        var document = HostsDocument.Parse(bytes);
        Assert.Equal(bytes, document.ToBytes());
        Assert.Equal(MacFile, document.ToText());
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("127.0.0.1 localhost")]
    [InlineData("127.0.0.1 localhost\n\n\n")]
    [InlineData("# only a comment\r\n\r\n10.0.0.1 a.test\r\n")]
    [InlineData("10.0.0.1 a.test\r\n10.0.0.2 b.test\n# mixed endings\r")]
    [InlineData("\t \n  # indented\n\t10.0.0.1\ta.test\t# tabbed\n")]
    public void AnyFileGoesBackAsItWas(string text)
    {
        var document = HostsDocument.Parse(Encoding.UTF8.GetBytes(text));
        Assert.Equal(text, document.ToText());
    }

    [Fact]
    public void ByteOrderMarksAndOddBytesAreKept()
    {
        byte[] bom = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("10.0.0.1 a.test\n")];
        Assert.Equal(bom, HostsDocument.Parse(bom).ToBytes());

        // Latin-1 in a comment (not valid UTF-8) still goes back as the same bytes.
        byte[] latin = [.. Encoding.ASCII.GetBytes("# caf"), 0xE9, .. Encoding.ASCII.GetBytes("\n10.0.0.1 a.test\n")];
        Assert.Equal(latin, HostsDocument.Parse(latin).ToBytes());

        byte[] utf16 = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("10.0.0.1 a.test\r\n")];
        var document = HostsDocument.Parse(utf16);
        Assert.Equal(utf16, document.ToBytes());
        Assert.Single(document.Entries);
    }

    [Fact]
    public void EntriesAreReadWithTheirNamesCommentsAndState()
    {
        var document = HostsDocument.Parse(MacFile);
        var shop = Find(document, "app.test").Entry!;
        Assert.Equal("127.0.0.1", shop.Address);
        Assert.Equal(["app.test", "www.app.test"], shop.Names);
        Assert.Equal("the shop", shop.Comment);
        Assert.True(shop.Enabled);

        var staging = Find(document, "staging.app.test").Entry!;
        Assert.False(staging.Enabled);
        Assert.Equal("10.0.0.5", staging.Address);

        Assert.True(Find(document, "nas.local").Entry!.Enabled);
        // An active line that isn't valid is still an entry, so it can be shown and fixed; a comment that isn't an entry isn't.
        Assert.Contains(document.Entries, l => l.Entry!.Address == "this");
        Assert.DoesNotContain(document.Entries, l => l.Entry!.Address == "1.2");
        Assert.Equal(8, document.Entries.Count());
    }

    [Fact]
    public void TheSystemsEntriesAreLocked()
    {
        var document = HostsDocument.Parse(MacFile);
        var system = document.Entries.Where(l => l.Entry!.IsSystem).Select(l => l.Entry!.Address).ToList();
        Assert.Equal(["127.0.0.1", "255.255.255.255", "::1", "fe80::1%lo0"], system);
        Assert.True(HostsDocument.Read("127.0.1.1 my-laptop")!.IsSystem);
        Assert.True(HostsDocument.Read("ff02::1 ip6-allnodes")!.IsSystem);

        var localhost = document.Entries.First().Id;
        Assert.Same(document, document.Toggle(localhost));
        Assert.Same(document, document.Remove(localhost));
        Assert.Same(document, document.Replace(localhost, new HostsEntry("127.0.0.1", ["other.test"])));
        Assert.Same(document, document.Add(new HostsEntry("127.0.0.1", ["localhost"])));
    }

    [Fact]
    public void TogglingCommentsTheLineOutAndBackExactly()
    {
        var document = HostsDocument.Parse(MacFile);
        var nas = Find(document, "nas.local");

        var off = document.Toggle(nas.Id);
        Assert.Equal("  # 192.168.1.20\tnas.local", off.Line(nas.Id)!.Text);
        Assert.False(off.Line(nas.Id)!.Entry!.Enabled);
        Assert.True(off.Line(nas.Id)!.Edited);
        // Read again from the text, it's the same entry, off.
        Assert.False(HostsDocument.Parse(off.ToText()).Line(nas.Id)!.Entry!.Enabled);

        var on = off.Toggle(nas.Id);
        Assert.Equal(MacFile, on.ToText());

        var staging = Find(document, "staging.app.test");
        var stagingOn = document.Toggle(staging.Id);
        Assert.Equal("10.0.0.5 staging.app.test", stagingOn.Line(staging.Id)!.Text);

        // Only the toggled line changed.
        var before = document.ToText().Split('\n');
        var after = stagingOn.ToText().Split('\n');
        Assert.Single(before.Zip(after), p => p.First != p.Second);
    }

    [Fact]
    public void AnInvalidActiveLineIsNeverTurnedOff()
    {
        var document = HostsDocument.Parse(MacFile);
        var nonsense = document.Entries.First(l => l.Entry!.Address == "this");
        Assert.Same(document, document.Toggle(nonsense.Id));
    }

    [Fact]
    public void AddingAppendsWithTheFilesLineEnding()
    {
        var windows = HostsDocument.Parse("# Copyright (c) Microsoft\r\n127.0.0.1 localhost\r\n");
        var added = windows.Add(new HostsEntry("10.0.0.9", ["api.test", "admin.test"], "local API"));
        Assert.Equal("# Copyright (c) Microsoft\r\n127.0.0.1 localhost\r\n10.0.0.9\tapi.test admin.test # local API\r\n", added.ToText());
        Assert.True(added.Lines[^1].Edited);
        Assert.False(added.Lines[0].Edited);

        // A last line without an ending gets one first.
        var unended = HostsDocument.Parse("10.0.0.1 a.test").Add(new HostsEntry("10.0.0.2", ["b.test"], Enabled: false));
        Assert.Equal("10.0.0.1 a.test\n# 10.0.0.2\tb.test\n", unended.ToText());

        // A new file takes the system's ending it's given.
        Assert.Equal("10.0.0.1\ta.test\r\n", HostsDocument.Parse([], "\r\n").Add(new HostsEntry("10.0.0.1", ["a.test"])).ToText());
    }

    [Fact]
    public void EditingRewritesOnlyThatLine()
    {
        var document = HostsDocument.Parse(MacFile.ReplaceLineEndings("\r\n"));
        var shop = Find(document, "app.test");
        var edited = document.Replace(shop.Id, new HostsEntry("10.1.1.1", ["shop.test"], null, true));

        var expected = MacFile.ReplaceLineEndings("\r\n").Replace("127.0.0.1   app.test  www.app.test   # the shop", "10.1.1.1\tshop.test");
        Assert.Equal(expected, edited.ToText());
        Assert.Equal("\r\n", edited.Line(shop.Id)!.Ending);
    }

    [Fact]
    public void RemovingDropsOnlyThatLine()
    {
        var document = HostsDocument.Parse(MacFile);
        var removed = document.Remove(Find(document, "staging.app.test").Id);
        Assert.Equal(MacFile.Replace("#10.0.0.5 staging.app.test\n", ""), removed.ToText());
        // Ids aren't reused: a new line after a removal gets its own.
        Assert.DoesNotContain(removed.Lines, l => l.Id == removed.NextId);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("255.255.255.255", true)]
    [InlineData("10.0.0.256", false)]
    [InlineData("127.1", false)]
    [InlineData("1", false)]
    [InlineData("0x7f.0.0.1", false)]
    [InlineData("010.0.0.1", false)]
    [InlineData("1.2.3.4.5", false)]
    [InlineData("1.2.3.", false)]
    [InlineData(" 1.2.3.4", false)]
    [InlineData("::1", true)]
    [InlineData("::", true)]
    [InlineData("fe80::1%lo0", true)]
    [InlineData("fe80::1%", false)]
    [InlineData("2001:db8::8a2e:370:7334", true)]
    [InlineData("::ffff:192.168.1.1", true)]
    [InlineData("[::1]", false)]
    [InlineData("2001:db8::g", false)]
    [InlineData("1:2:3:4:5:6:7:8:9", false)]
    [InlineData("localhost", false)]
    [InlineData("", false)]
    public void AddressesAreCheckedAsHostsFilesTakeThem(string address, bool valid)
        => Assert.Equal(valid, HostsValidation.IsAddress(address));

    [Theory]
    [InlineData("localhost", null)]
    [InlineData("app.test", null)]
    [InlineData("a-b.c-d.example", null)]
    [InlineData("1password.com", null)]
    [InlineData("-app.test", HostsProblemKind.NameHyphen)]
    [InlineData("app-.test", HostsProblemKind.NameHyphen)]
    [InlineData("app_test.local", HostsProblemKind.NameCharacters)]
    [InlineData("*.app.test", HostsProblemKind.NameCharacters)]
    [InlineData("app#test", HostsProblemKind.NameCharacters)]
    [InlineData("café.test", HostsProblemKind.NameCharacters)]
    [InlineData("app..test", HostsProblemKind.LabelLength)]
    [InlineData("app.test.", HostsProblemKind.LabelLength)]
    [InlineData("", HostsProblemKind.LabelLength)]
    public void NamesAreCheckedByRfc1123(string name, HostsProblemKind? problem)
        => Assert.Equal(problem, HostsValidation.CheckName(name));

    [Fact]
    public void NamesAndLabelsHaveTheirLengths()
    {
        var label63 = new string('a', 63);
        Assert.Null(HostsValidation.CheckName(label63 + ".test"));
        Assert.Equal(HostsProblemKind.LabelLength, HostsValidation.CheckName(label63 + "a.test"));

        var name253 = String.Join('.', Enumerable.Repeat(label63, 3)) + "." + new string('b', 61);
        Assert.Equal(253, name253.Length);
        Assert.Null(HostsValidation.CheckName(name253));
        Assert.Equal(HostsProblemKind.NameTooLong, HostsValidation.CheckName(name253 + "b"));
    }

    [Fact]
    public void AnEntrysProblemsAreAllFound()
    {
        var problems = HostsValidation.Check(new HostsEntry("127.1", ["ok.test", "bad_name", "-x"], "two\nlines"), 4);
        Assert.Equal(
            [HostsProblemKind.Address, HostsProblemKind.NameCharacters, HostsProblemKind.NameHyphen, HostsProblemKind.Comment],
            problems.Select(p => p.Kind));
        Assert.All(problems, p => Assert.Equal(4, p.LineId));
        Assert.Equal("bad_name", problems[1].Detail);
        Assert.Equal([HostsProblemKind.NoNames], HostsValidation.Check(new HostsEntry("10.0.0.1", []), 0).Select(p => p.Kind));
        Assert.Equal(["a.test", "b.test", "c.test"], HostsValidation.SplitNames(" a.test,b.test\tc.test "));
    }

    [Fact]
    public void ANameOnTwoAddressesIsWarnedAbout()
    {
        var document = HostsDocument.Parse("""
            127.0.0.1 localhost
            ::1 localhost
            10.0.0.1 api.test
            10.0.0.2 API.test
            10.0.0.3 web.test
            10.0.0.3 web.test
            # 10.0.0.4 web.test
            ::1 web.test

            """);
        var duplicates = HostsValidation.Check(document).Where(p => p.Kind == HostsProblemKind.Duplicate).ToList();
        // localhost on IPv4 and IPv6 is as it should be; the same address twice is harmless; an entry that's off isn't used.
        Assert.Equal(2, duplicates.Count);
        Assert.All(duplicates, p => Assert.Equal("api.test", p.Detail));
        Assert.All(duplicates, p => Assert.True(p.IsWarning));
        Assert.True(HostsValidation.CanSave(document.Add(new HostsEntry("10.0.0.5", ["new.test"])), HostsValidation.Check(document)));
    }

    [Fact]
    public void OnlyAProblemOnAChangedLineStopsASave()
    {
        var document = HostsDocument.Parse(MacFile);
        // The file's own nonsense line is kept as it was, so it doesn't stop a save.
        Assert.True(HostsValidation.CanSave(document, HostsValidation.Check(document)));

        var bad = document.Add(new HostsEntry("10.0.0.300", ["new.test"]));
        Assert.False(HostsValidation.CanSave(bad, HostsValidation.Check(bad)));

        var shop = Find(document, "app.test");
        var badEdit = document.Replace(shop.Id, new HostsEntry("10.0.0.1", ["bad name"]));
        Assert.False(HostsValidation.CanSave(badEdit, HostsValidation.Check(badEdit)));
    }

    [Fact]
    public void AppleScriptErrorsAreRead()
    {
        Assert.Equal(-128, HostsScripts.AppleScriptStatus("0:312: execution error: User canceled. (-128)\n"));
        Assert.Equal(6, HostsScripts.AppleScriptStatus("0:312: execution error: The command exited with a non-zero status. (6)"));
        Assert.Null(HostsScripts.AppleScriptStatus("nothing here"));

        Assert.Equal(HostsWriteOutcome.Written, HostsScripts.FromAppleScript(0, "").Outcome);
        Assert.Equal(HostsWriteOutcome.Cancelled, HostsScripts.FromAppleScript(1, "execution error: User canceled. (-128)").Outcome);
        Assert.Equal(HostsWriteOutcome.ChangedOnDisk, HostsScripts.FromAppleScript(1, "execution error: (6)").Outcome);
        var failed = HostsScripts.FromAppleScript(1, "execution error: cp: /etc/hosts: Operation not permitted (5)");
        Assert.Equal(HostsWriteOutcome.Failed, failed.Outcome);
        Assert.Contains("Operation not permitted", failed.Detail);
    }

    // The script the Mac and Linux heads run as root, run here as this user against a temp folder.

    string PathOf(string name) => Path.Combine(this.root.FullName, name);

    int RunScript(string newFile, string readFile, string hosts, string backup)
    {
        var info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var arg in new[] { "-c", HostsScripts.Unix("echo flushed > \"$(dirname \"$3\")/flushed\""), "sh", newFile, readFile, hosts, backup, "1" })
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        process.WaitForExit();
        return process.ExitCode;
    }

    [Fact]
    public void TheScriptBacksUpThenWrites()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A POSIX shell script");
        File.WriteAllText(this.PathOf("hosts"), "old\n");
        File.WriteAllText(this.PathOf("read"), "old\n");
        File.WriteAllText(this.PathOf("new"), "new\n");

        Assert.Equal(HostsScripts.Done, this.RunScript(this.PathOf("new"), this.PathOf("read"), this.PathOf("hosts"), this.PathOf("backup")));
        Assert.Equal("new\n", File.ReadAllText(this.PathOf("hosts")));
        Assert.Equal("old\n", File.ReadAllText(this.PathOf("backup")));
        Assert.True(File.Exists(this.PathOf("flushed")));
    }

    [Fact]
    public void TheScriptNeverWritesOverAnotherEditorsChange()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A POSIX shell script");
        File.WriteAllText(this.PathOf("hosts"), "changed by vim\n");
        File.WriteAllText(this.PathOf("read"), "old\n");
        File.WriteAllText(this.PathOf("new"), "new\n");

        Assert.Equal(HostsScripts.Changed, this.RunScript(this.PathOf("new"), this.PathOf("read"), this.PathOf("hosts"), this.PathOf("backup")));
        Assert.Equal("changed by vim\n", File.ReadAllText(this.PathOf("hosts")));
        Assert.False(File.Exists(this.PathOf("backup")));
        Assert.False(File.Exists(this.PathOf("flushed")));

        // Nor one that appeared where there was none.
        Assert.Equal(HostsScripts.Changed, this.RunScript(this.PathOf("new"), this.PathOf("none"), this.PathOf("hosts"), this.PathOf("backup")));
        // Without the new file, nothing happens.
        Assert.Equal(HostsScripts.NoNewFile, this.RunScript(this.PathOf("gone"), this.PathOf("read"), this.PathOf("hosts"), this.PathOf("backup")));
    }

    [Fact]
    public void TheScriptMakesAFileThatWasntThere()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A POSIX shell script");
        File.WriteAllText(this.PathOf("new"), "new\n");
        Assert.Equal(HostsScripts.Done, this.RunScript(this.PathOf("new"), this.PathOf("none"), this.PathOf("hosts"), this.PathOf("backup")));
        Assert.Equal("new\n", File.ReadAllText(this.PathOf("hosts")));
        Assert.False(File.Exists(this.PathOf("backup")));
    }

    // The service, with a writer that runs the same script on a temp hosts file.

    HostsService Service(out ScriptWriter writer)
    {
        writer = new ScriptWriter(this.PathOf("hosts"), this.PathOf("hosts.notcho-backup"));
        var settings = new HostsSettings();
        settings.Bind(new DrawTests.MemorySettings());
        return new HostsService(settings, [writer], new Inline(), new HostsServiceLocalized(Strings.For<HostsService>()), NullLogger<HostsService>.Instance);
    }

    [Fact]
    public async Task SavingWritesTheEditsAndKeepsABackup()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A POSIX shell script");
        File.WriteAllText(this.PathOf("hosts"), MacFile);
        using var hosts = this.Service(out var writer);
        hosts.Reload();
        Assert.False(hosts.IsDirty);

        hosts.Toggle(Find(hosts.Document, "nas.local").Id);
        hosts.Add(new HostsEntry("10.0.0.9", ["api.test"]));
        Assert.True(hosts.CanSave);
        await hosts.SaveAsync();

        Assert.Equal(HostsWriteOutcome.Written, hosts.LastWrite!.Outcome);
        Assert.True(writer.Flushed);
        Assert.False(hosts.IsDirty);
        Assert.Equal(MacFile, File.ReadAllText(this.PathOf("hosts.notcho-backup")));
        var written = File.ReadAllText(this.PathOf("hosts"));
        Assert.Contains("  # 192.168.1.20\tnas.local\n", written);
        Assert.EndsWith("10.0.0.9\tapi.test\n", written);

        // And back again.
        await hosts.RestoreBackupAsync();
        Assert.Equal(MacFile, File.ReadAllText(this.PathOf("hosts")));
        Assert.True(hosts.LastWasRestore);
    }

    [Fact]
    public async Task AChangeUnderneathIsReadNotWrittenOver()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A POSIX shell script");
        File.WriteAllText(this.PathOf("hosts"), MacFile);
        using var hosts = this.Service(out var writer);
        hosts.Reload();
        hosts.Add(new HostsEntry("10.0.0.9", ["api.test"]));

        File.AppendAllText(this.PathOf("hosts"), "10.9.9.9 vim.test\n");
        await hosts.SaveAsync();

        Assert.True(hosts.ChangedOnDisk);
        Assert.False(hosts.CanSave);
        Assert.Equal(0, writer.Writes);
        Assert.EndsWith("vim.test\n", File.ReadAllText(this.PathOf("hosts")));

        hosts.Revert();
        Assert.False(hosts.ChangedOnDisk);
        Assert.Contains(hosts.Document.Entries, l => l.Entry!.Names.Contains("vim.test"));
    }

    [Fact]
    public async Task AnInvalidEditIsNeverWritten()
    {
        File.WriteAllText(this.PathOf("hosts"), MacFile);
        using var hosts = this.Service(out var writer);
        hosts.Reload();
        hosts.Add(new HostsEntry("999.0.0.1", ["api.test"]));
        Assert.False(hosts.CanSave);
        await hosts.SaveAsync();
        Assert.Equal(0, writer.Writes);
        Assert.Equal(MacFile, File.ReadAllText(this.PathOf("hosts")));
    }

    /// <summary>Runs the heads' script as this user, on files in the test's temp folder.</summary>
    sealed class ScriptWriter(string hosts, string backup) : IHostsWriter
    {
        public string HostsPath => hosts;
        public string BackupPath => backup;
        public int Writes { get; private set; }
        public bool Flushed { get; private set; }

        public async Task<HostsWriteResult> WriteAsync(HostsWriteRequest request)
        {
            this.Writes++;
            this.Flushed = request.FlushDns;
            var info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
            foreach (var arg in new[] { "-c", HostsScripts.Unix("true"), "sh", request.NewFile, request.ReadFile, hosts, backup, request.FlushDns ? "1" : "0" })
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info)!;
            await process.WaitForExitAsync();
            return HostsScripts.Outcome(process.ExitCode);
        }
    }

    sealed class Inline : IDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool Dispatch(Action action)
        {
            action();
            return true;
        }
        public bool DispatchDelayed(TimeSpan delay, Action action) => true;
        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }
}

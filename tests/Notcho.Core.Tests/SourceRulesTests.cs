using System.Text.RegularExpressions;

namespace Notcho.Core.Tests;

/// <summary>
/// AGENTS.md's rules that nothing else checks, read from the source itself: a phone page lays out by the room it's given,
/// never the screen's, and Notcho's code never asks an assembly where it is (empty under NativeAOT).
/// </summary>
public sealed partial class SourceRulesTests
{
    /// <summary>
    /// A phone page's styles never go by the screen: no <c>@media</c> on its size or orientation, and no <c>vw</c>,
    /// <c>vh</c>, <c>dvh</c>, <c>svh</c> or <c>lvh</c>, so the same page is right in split view, on one side of a fold or
    /// as a second page. A media query on a preference (reduced motion, hover) is allowed: it says nothing about the room.
    /// The phone app's shell (app.css) is exempt, since its bar spans the screen.
    /// </summary>
    [Fact]
    public void PhonePagesLayOutByTheirRoom()
    {
        var pages = Path.Combine(RepoRoot(), "src", "DeckPages");
        var found = SourceFiles(pages, "*.css")
            .Concat(SourceFiles(pages, "*.razor"))
            .SelectMany(path => File.ReadLines(path).Select((line, index) => (path, line, index)))
            .Where(l => ScreenMedia().IsMatch(l.line) || ScreenUnit().IsMatch(l.line))
            .Select(l => $"{Path.GetRelativePath(pages, l.path)}:{l.index + 1}: {l.line.Trim()}")
            .ToList();

        Assert.True(found.Count == 0, "Phone pages go by @container page and cqw/cqh, never the screen:\n" + String.Join("\n", found));
    }

    /// <summary>
    /// <c>Assembly.Location</c> is always empty under NativeAOT, so a file shipped beside the code is found through
    /// <c>AppContext.BaseDirectory</c>, which <c>Program.Main</c> points at the bundle's resources.
    /// </summary>
    [Fact]
    public void NoCodeAsksAnAssemblyWhereItIs()
    {
        var src = Path.Combine(RepoRoot(), "src");
        var found = SourceFiles(src, "*.cs")
            .SelectMany(path => File.ReadLines(path).Select((line, index) => (path, line, index)))
            .Where(l => AssemblyLocation().IsMatch(l.line) && !l.line.TrimStart().StartsWith("//", StringComparison.Ordinal))
            .Select(l => $"{Path.GetRelativePath(src, l.path)}:{l.index + 1}: {l.line.Trim()}")
            .ToList();

        Assert.True(found.Count == 0, "Use AppContext.BaseDirectory, never Assembly.Location:\n" + String.Join("\n", found));
    }

    /// <summary>A size or orientation media query: one that goes by the screen.</summary>
    [GeneratedRegex(@"@media[^{]*\b(min-|max-)?(width|height|aspect-ratio|orientation|viewport-segments)\b")]
    private static partial Regex ScreenMedia();

    /// <summary>A length in the screen's units (a number then vw, vh, dvh, svh or lvh, and their inline and block forms).</summary>
    [GeneratedRegex(@"\b\d+(\.\d+)?(vw|vh|dvh|svh|lvh|dvw|svw|lvw|vi|vb|vmin|vmax)\b")]
    private static partial Regex ScreenUnit();

    /// <summary>An assembly's Location: <c>Assembly.Location</c>, or <c>.Assembly.Location</c> on a type.</summary>
    [GeneratedRegex(@"\bAssembly\s*\)?\s*\.Location\b|GetExecutingAssembly\(\)\.Location|GetEntryAssembly\(\)\??\.Location|\.Assembly\.Location\b")]
    private static partial Regex AssemblyLocation();

    /// <summary>The source files under a folder, leaving out build output and third-party libraries served as they are.</summary>
    static IEnumerable<string> SourceFiles(string folder, string pattern)
    {
        var sep = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}bin{sep}") && !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}lib{sep}"));
    }

    static string RepoRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Notcho.slnx")))
            folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("Notcho.slnx not found above the test's folder.");
    }
}

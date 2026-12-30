namespace Notcho.Core.Tests;

/// <summary>
/// Symbolic links for tests that check a link is never followed. Windows lets only an administrator or a computer in
/// Developer Mode make one, so such a test is skipped where the system refuses, rather than failing on how the computer
/// running it is set up; where links can be made (a Mac, Linux, a Windows PC in Developer Mode), it runs.
/// </summary>
static class Links
{
    /// <summary>Skips the test unless a symbolic link can be made in <paramref name="folder"/>.</summary>
    public static void SkipUnlessAllowed(string folder)
    {
        Directory.CreateDirectory(folder);
        var probe = Path.Combine(folder, $".link-probe-{Guid.NewGuid():N}");
        var allowed = true;
        try
        {
            File.CreateSymbolicLink(probe, folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            allowed = false;
        }
        finally
        {
            File.Delete(probe);
        }
        Assert.SkipUnless(allowed, "This system won't make a symbolic link for this user (on Windows, without Developer Mode).");
    }
}

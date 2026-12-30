using Microsoft.Extensions.Time.Testing;

namespace Notcho.Core.Tests;

/// <summary>
/// The clocks tests hand to what they test, so nothing under test reads the computer's own time and a test says when it is.
/// </summary>
static class TestClock
{
    /// <summary>A fixed moment, for a test that makes no files and so has nothing that must agree with the computer's clock.</summary>
    public static FakeTimeProvider Fixed() => new(new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero));

    /// <summary>
    /// For a test that makes real files: the file system stamps a file it makes with the computer's clock, so the test's
    /// clock starts there, and moves only as the test moves it.
    /// </summary>
    public static FakeTimeProvider FromFiles() => new(TimeProvider.System.GetUtcNow());
}

using MirrorsEdgeTweaks.Helpers;

[assembly: AssemblyFixture(typeof(MirrorsEdgeTweaks.Tests.TestSupport.CrashLogRedirect))]

namespace MirrorsEdgeTweaks.Tests.TestSupport
{
    // Sends the log entries that tests cause to a temporary folder for the whole run, instead of the player's own crash log.
    public sealed class CrashLogRedirect : IDisposable
    {
        private readonly TempDirectory _temp = new();

        public CrashLogRedirect() => CrashLog.LogDirectoryOverrideForTests = _temp.Path;

        // Points the crash log at the directory until the returned scope is disposed.
        // The override is process-wide, so a test that calls this must not run alongside tests that log.
        public static IDisposable To(string directory)
        {
            string? previous = CrashLog.LogDirectoryOverrideForTests;
            CrashLog.LogDirectoryOverrideForTests = directory;
            return new Scope(previous);
        }

        public void Dispose()
        {
            CrashLog.LogDirectoryOverrideForTests = null;
            _temp.Dispose();
        }

        private sealed class Scope(string? previous) : IDisposable
        {
            public void Dispose() => CrashLog.LogDirectoryOverrideForTests = previous;
        }
    }
}

using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.Tests.TestSupport;

namespace MirrorsEdgeTweaks.Tests
{
    // The test points the crash log at its own folder, so it runs apart from the others.
    [Collection("BackupRoot")]
    public sealed class CursorScalePatcherTests : IDisposable
    {
        private readonly TempDirectory _temp = new();

        public void Dispose() => _temp.Dispose();

        [Fact]
        public void Remove_SkipsACompressedStartupPackage_WithoutLoggingIt()
        {
            var (compressed, _) = SyntheticPackage.Build(new byte[4096]);
            string path = Path.Combine(_temp.Path, "Startup_INT.upk");
            File.WriteAllBytes(path, compressed);
            string logDirectory = Path.Combine(_temp.Path, "logs");

            using (CrashLogRedirect.To(logDirectory))
                CursorScalePatcher.Remove(_temp.Path);

            Assert.Equal(compressed, File.ReadAllBytes(path));
            Assert.False(Directory.Exists(logDirectory));
        }
    }
}

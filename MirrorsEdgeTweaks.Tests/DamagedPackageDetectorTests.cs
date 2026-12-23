using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.Tests.TestSupport;

namespace MirrorsEdgeTweaks.Tests
{
    // The logging test points the crash log at its own folder, so these tests run apart from the others.
    [Collection("BackupRoot")]
    public sealed class DamagedPackageDetectorTests : IDisposable
    {
        private static readonly (string Package, Exception Error)[] NoFailures = [];

        private readonly TempDirectory _temp = new();

        public DamagedPackageDetectorTests()
        {
            File.WriteAllBytes(PathOf("Engine.u"), BuildPackage());
            File.WriteAllBytes(PathOf("TdGame.u"), BuildPackage());
        }

        public void Dispose() => _temp.Dispose();

        [Fact]
        public void Detect_ReportsNothing_ForSoundPackages()
        {
            Assert.Empty(DamagedPackageDetector.Detect(_temp.Path, NoFailures));
        }

        [Fact]
        public void Detect_ReportsAPackageThatFailsThePackageCheck()
        {
            byte[] package = BuildPackage();
            int exportTable = BitConverter.ToInt32(package, SyntheticTablesPackage.ExportOffsetField);
            BitConverter.GetBytes(0x7FFFFFF0).CopyTo(package, exportTable + 40);
            File.WriteAllBytes(PathOf("TdGame.u"), package);

            Assert.Equal(new[] { LegacyFile.TdGame }, DamagedPackageDetector.Detect(_temp.Path, NoFailures));
        }

        [Theory]
        [InlineData(typeof(InvalidDataException))]
        [InlineData(typeof(EndOfStreamException))]
        [InlineData(typeof(NotSupportedException))]
        public void Detect_ReportsAPackageWhoseCompressedDataIsCorrupt(Type error)
        {
            File.WriteAllBytes(PathOf("Engine.u"), SyntheticPackage.Build(new byte[4096]).Compressed);
            var failures = new (string, Exception)[] { ("Engine.u", (Exception)Activator.CreateInstance(error)!) };

            Assert.Equal(new[] { LegacyFile.Engine }, DamagedPackageDetector.Detect(_temp.Path, failures));
        }

        [Fact]
        public void Detect_LogsWhyACompressedPackageIsDamaged()
        {
            File.WriteAllBytes(PathOf("Engine.u"), SyntheticPackage.Build(new byte[4096]).Compressed);
            var failures = new (string, Exception)[] { ("Engine.u", new InvalidDataException("Encountered invalid chunk boundaries while decompressing.")) };
            string logDirectory = Path.Combine(_temp.Path, "logs");

            using (CrashLogRedirect.To(logDirectory))
                DamagedPackageDetector.Detect(_temp.Path, failures);

            Assert.Contains($"{PathOf("Engine.u")} could not be decompressed. Encountered invalid chunk boundaries while decompressing.",
                File.ReadAllText(Path.Combine(logDirectory, "crash.log")));
        }

        [Fact]
        public void Detect_IgnoresAPackageThatCouldNotBeDecompressedBecauseItWasLocked()
        {
            File.WriteAllBytes(PathOf("Engine.u"), SyntheticPackage.Build(new byte[4096]).Compressed);
            var failures = new (string, Exception)[] { ("Engine.u", new IOException("The file is in use.")) };

            Assert.Empty(DamagedPackageDetector.Detect(_temp.Path, failures));
        }

        [Fact]
        public void Detect_IgnoresACompressedPackageWithoutADecompressionFailure()
        {
            File.WriteAllBytes(PathOf("TdGame.u"), SyntheticPackage.Build(new byte[4096]).Compressed);

            Assert.Empty(DamagedPackageDetector.Detect(_temp.Path, NoFailures));
        }

        [Fact]
        public void Detect_IgnoresAPackageThatAnotherProgramHoldsOpen()
        {
            using var held = new FileStream(PathOf("TdGame.u"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            Assert.Empty(DamagedPackageDetector.Detect(_temp.Path, NoFailures));
        }

        private static byte[] BuildPackage()
        {
            var builder = new SyntheticTablesPackage();
            builder.Import("Core", "Package", 0, "Core");
            builder.Export(0, 0, "First", new byte[100]);
            return builder.Build();
        }

        private string PathOf(string package) => Path.Combine(_temp.Path, package);
    }
}

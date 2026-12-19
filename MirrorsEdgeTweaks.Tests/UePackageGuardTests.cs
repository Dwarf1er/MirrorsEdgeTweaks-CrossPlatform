using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.Services;
using MirrorsEdgeTweaks.Tests.TestSupport;
using System.Text.RegularExpressions;

namespace MirrorsEdgeTweaks.Tests
{
    // The logging test points the crash log at its own folder, so these tests run apart from the others.
    [Collection("BackupRoot")]
    public sealed class UePackageGuardTests : IDisposable
    {
        // UELib would allocate an array of this many elements from a count, which is several gigabytes.
        private const int Huge = 0x7FFFFFF0;

        public enum Field
        {
            HeaderSize,
            FolderName,
            GenerationCount,
            AdditionalPackages,
            NameCount,
            NameOffset,
            FirstName,
            ImportCount,
            ExportCount,
            FirstComponentMap,
            FirstNetObjects,
            SecondSerialOffset,
            FirstDependencies,
        }

        private readonly TempDirectory _temp = new();

        public void Dispose() => _temp.Dispose();

        [Fact]
        public void RequireReadable_AcceptsASoundPackage()
        {
            UePackageGuard.RequireReadable(Write(BuildPackage()));
        }

        [Theory]
        [InlineData(Field.HeaderSize, Huge, "The header size (2147483632) does not fit in the file.")]
        [InlineData(Field.FolderName, Huge, "The folder name length (2147483632) does not fit in the file.")]
        [InlineData(Field.GenerationCount, Huge, "The generation count (2147483632) does not fit in the file.")]
        [InlineData(Field.AdditionalPackages, Huge, "The additional package count (2147483632) does not fit in the file.")]
        [InlineData(Field.NameCount, Huge, "The name table runs past the end of the file.")]
        [InlineData(Field.NameOffset, Huge, "The name table starts outside the file.")]
        [InlineData(Field.FirstName, Huge, "The name length (2147483632) does not fit in the file.")]
        [InlineData(Field.ImportCount, 0x10000000, "The import table runs past the end of the file.")]
        [InlineData(Field.ExportCount, Huge, "The export table runs past the end of the file.")]
        [InlineData(Field.FirstComponentMap, Huge, "The component map count (2147483632) does not fit in the file.")]
        [InlineData(Field.FirstNetObjects, Huge, "The net object count (2147483632) does not fit in the file.")]
        [InlineData(Field.SecondSerialOffset, -1, "The data of export 2 lies outside the file.")]
        [InlineData(Field.FirstDependencies, Huge, "The dependency count (2147483632) does not fit in the file.")]
        public void RequireReadable_RejectsADamagedField_WithoutAllocatingFromIt(Field field, int value, string check)
        {
            byte[] package = BuildPackage();
            BitConverter.GetBytes(value).CopyTo(package, OffsetOf(field, package));
            string path = Write(package);

            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            var exception = Assert.Throws<UnreadablePackageException>(() => UePackageGuard.RequireReadable(path));
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

            Assert.StartsWith("TdGame.u is damaged", exception.Message);
            Assert.Equal(check, exception.InnerException?.Message);
            Assert.True(allocated < 1024 * 1024, $"The check allocated {allocated:N0} bytes.");
        }

        [Fact]
        public void RequireReadable_RejectsAPackageFromAnotherGame()
        {
            byte[] package = BuildPackage();
            BitConverter.GetBytes(584).CopyTo(package, 4);

            var exception = Assert.Throws<UnreadablePackageException>(() => UePackageGuard.RequireReadable(Write(package)));

            Assert.StartsWith("TdGame.u is not a Mirror's Edge package", exception.Message);
        }

        [Fact]
        public void RequireReadable_RejectsAPartiallyCompressedPackage()
        {
            byte[] package = BuildPackage();
            BitConverter.GetBytes(2).CopyTo(package, SyntheticTablesPackage.CompressionFlagsField);
            BitConverter.GetBytes(1).CopyTo(package, SyntheticTablesPackage.ChunkCountField);

            var exception = Assert.Throws<UnreadablePackageException>(() => UePackageGuard.RequireReadable(Write(package)));

            Assert.StartsWith("TdGame.u is still compressed", exception.Message);
        }

        // The chunk header of a fully compressed package puts its block size, 128 KB, right after the tag.
        [Fact]
        public void RequireReadable_RejectsAFullyCompressedPackage()
        {
            byte[] package = BuildPackage();
            BitConverter.GetBytes(128 * 1024).CopyTo(package, 4);

            var exception = Assert.Throws<UnreadablePackageException>(() => UePackageGuard.RequireReadable(Write(package)));

            Assert.StartsWith("TdGame.u is still compressed", exception.Message);
        }

        // UELib stops reading a depends map that ends early and loads the package anyway.
        [Fact]
        public void RequireReadable_AcceptsADependsMapThatEndsEarly()
        {
            byte[] package = BuildPackage();
            BitConverter.GetBytes(package.Length - 2).CopyTo(package, SyntheticTablesPackage.DependsOffsetField);

            UePackageGuard.RequireReadable(Write(package));
        }

        [Fact]
        public void LoadHeader_RejectsADamagedPackage_BeforeUELibReadsIt()
        {
            byte[] package = BuildPackage();
            BitConverter.GetBytes(Huge).CopyTo(package, SyntheticTablesPackage.ExportCountField);

            Assert.Throws<UnreadablePackageException>(() => UePackageLocator.LoadHeader(Write(package)));
        }

        [Fact]
        public void RequireReadable_LogsEachRejectionOnce()
        {
            byte[] package = BuildPackage();
            BitConverter.GetBytes(Huge).CopyTo(package, SyntheticTablesPackage.ExportCountField);
            string path = Write(package);
            string logDirectory = Path.Combine(_temp.Path, "logs");

            using (CrashLogRedirect.To(logDirectory))
            {
                Assert.Throws<UnreadablePackageException>(() => UePackageGuard.RequireReadable(path));
                Assert.Throws<UnreadablePackageException>(() => UePackageGuard.RequireReadable(path));
            }

            string log = File.ReadAllText(Path.Combine(logDirectory, "crash.log"));
            Assert.Single(Regex.Matches(log, Regex.Escape(path)));
            Assert.Contains($"{path} ({package.Length:N0} bytes) was not loaded. The export table runs past the end of the file.", log);
        }

        [Fact]
        public void ErrorDialogs_ShowTheMessage_AndTheFailedCheckAsDetails()
        {
            var exception = UnreadablePackageException.Damaged("TdGame.u", "The export table runs past the end of the file.");

            Assert.Equal(exception.Message, ErrorMessageHelper.Explain(exception));
            Assert.Equal("The export table runs past the end of the file.", ErrorMessageHelper.Details(exception));
        }

        // Holds a Core.Package import and three exports with 100, 200 and 50 bytes of data.
        private static byte[] BuildPackage()
        {
            var builder = new SyntheticTablesPackage();
            builder.Import("Core", "Package", 0, "Core");
            builder.Export(0, 0, "First", new byte[100]);
            builder.Export(0, 0, "Second", new byte[200]);
            builder.Export(0, 0, "Third", new byte[50]);
            return builder.Build();
        }

        // An export entry holds 32 bytes of indices, name and flags, then the serial size, serial offset,
        // component map count, export flags and net object count, and is 72 bytes long without maps or net objects.
        private static int OffsetOf(Field field, byte[] package)
        {
            int exportTable = BitConverter.ToInt32(package, SyntheticTablesPackage.ExportOffsetField);
            return field switch
            {
                Field.HeaderSize => SyntheticTablesPackage.HeaderSizeField,
                Field.FolderName => SyntheticTablesPackage.FolderNameField,
                Field.GenerationCount => SyntheticTablesPackage.GenerationCountField,
                Field.AdditionalPackages => SyntheticTablesPackage.AdditionalPackagesField,
                Field.NameCount => SyntheticTablesPackage.NameCountField,
                Field.NameOffset => SyntheticTablesPackage.NameOffsetField,
                Field.FirstName => BitConverter.ToInt32(package, SyntheticTablesPackage.NameOffsetField),
                Field.ImportCount => SyntheticTablesPackage.ImportCountField,
                Field.ExportCount => SyntheticTablesPackage.ExportCountField,
                Field.FirstComponentMap => exportTable + 40,
                Field.FirstNetObjects => exportTable + 48,
                Field.SecondSerialOffset => exportTable + 72 + 36,
                Field.FirstDependencies => BitConverter.ToInt32(package, SyntheticTablesPackage.DependsOffsetField),
                _ => throw new ArgumentOutOfRangeException(nameof(field)),
            };
        }

        private string Write(byte[] package)
        {
            string path = Path.Combine(_temp.Path, "TdGame.u");
            File.WriteAllBytes(path, package);
            return path;
        }
    }
}

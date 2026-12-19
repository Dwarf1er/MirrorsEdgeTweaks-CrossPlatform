using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.Services;
using MirrorsEdgeTweaks.Tests.TestSupport;

namespace MirrorsEdgeTweaks.Tests
{
    [Collection("BackupRoot")]
    public sealed class DecompressionServiceTests : IDisposable
    {
        // The decompressor would allocate a buffer of this many bytes from a damaged size, which is about 2 GB.
        private const int Huge = 0x7FFFFFF0;

        // SyntheticPackage writes the folder name length at 12, the chunk count at 97 and the chunk entry at 101,
        // and the chunk follows the summary at 125.
        private const int FolderNameField = 12;
        private const int ChunkCountField = 97;
        private const int ChunkEntry = 101;
        private const int ChunkEntrySize = 16;
        private const int ChunkCompressedOffsetField = ChunkEntry + 8;
        private const int ChunkHeader = 125;

        private readonly TempDirectory _temp = new();

        public DecompressionServiceTests() => PatchUtility.BackupRootOverrideForTests = Path.Combine(_temp.Path, "backups");

        public void Dispose()
        {
            PatchUtility.BackupRootOverrideForTests = null;
            _temp.Dispose();
        }

        [Fact]
        public void RunDecompressor_ReplacesACompressedPackage_WithItsDecompressedLayout()
        {
            var (compressed, decompressed) = SyntheticPackage.Build(Body());
            string path = WritePackage(compressed);
            Assert.True(DecompressionService.IsCompressed(path));

            new DecompressionService(new FileService()).RunDecompressor(path);

            Assert.Equal(decompressed, File.ReadAllBytes(path));
            Assert.False(DecompressionService.IsCompressed(path));
            Assert.Equal(path, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!)));
            Assert.False(Directory.Exists(PatchUtility.GetBackupDirectoryForPath(path)));
        }

        [Fact]
        public void RunDecompressor_KeepsTheReadOnlyAttribute()
        {
            var (compressed, decompressed) = SyntheticPackage.Build(Body());
            string path = WritePackage(compressed);
            File.SetAttributes(path, FileAttributes.ReadOnly);

            new DecompressionService(new FileService()).RunDecompressor(path);

            Assert.Equal(decompressed, File.ReadAllBytes(path));
            Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
            File.SetAttributes(path, FileAttributes.Normal);
        }

        [Fact]
        public void RunDecompressor_LeavesADecompressedPackageUntouched()
        {
            var (_, decompressed) = SyntheticPackage.Build(Body());
            string path = WritePackage(decompressed);
            var lastWrite = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, lastWrite);

            new DecompressionService(new FileService()).RunDecompressor(path);

            Assert.Equal(decompressed, File.ReadAllBytes(path));
            Assert.Equal(lastWrite, File.GetLastWriteTimeUtc(path));
        }

        [Fact]
        public void RunDecompressor_RejectsAChunkOutsideTheFile_WithoutAllocatingFromIt()
        {
            var (compressed, _) = SyntheticPackage.Build(Body());
            BitConverter.GetBytes(Huge).CopyTo(compressed, ChunkCompressedOffsetField);

            AssertRejected<InvalidDataException>(compressed);
        }

        // Both entries describe the one chunk, which the extra entry shifts later in the file by its own size,
        // so each entry is valid on its own and only their overlap is wrong.
        [Fact]
        public void RunDecompressor_RejectsChunksThatOverlap()
        {
            var (compressed, _) = SyntheticPackage.Build(Body());
            byte[] entry = compressed[ChunkEntry..(ChunkEntry + ChunkEntrySize)];
            byte[] twoChunks = [.. compressed[..(ChunkEntry + ChunkEntrySize)], .. entry, .. compressed[(ChunkEntry + ChunkEntrySize)..]];
            BitConverter.GetBytes(2).CopyTo(twoChunks, ChunkCountField);
            BitConverter.GetBytes(ChunkHeader + ChunkEntrySize).CopyTo(twoChunks, ChunkCompressedOffsetField);
            BitConverter.GetBytes(ChunkHeader + ChunkEntrySize).CopyTo(twoChunks, ChunkCompressedOffsetField + ChunkEntrySize);

            AssertRejected<InvalidDataException>(twoChunks);
        }

        [Fact]
        public void RunDecompressor_RejectsACompressedSizeLargerThanTheFile()
        {
            var (compressed, _) = SyntheticPackage.Build(Body());
            BitConverter.GetBytes(Huge).CopyTo(compressed, ChunkHeader + 8);

            AssertRejected<InvalidDataException>(compressed);
        }

        // The chunk's total and its one block both claim 768 MB, which is under the package limit but over the block limit.
        [Fact]
        public void RunDecompressor_RejectsABlockLargerThanTheLimit_WithoutAllocatingFromIt()
        {
            var (compressed, _) = SyntheticPackage.Build(Body());
            BitConverter.GetBytes(0x30000000).CopyTo(compressed, ChunkHeader + 12);
            BitConverter.GetBytes(0x30000000).CopyTo(compressed, ChunkHeader + 20);

            AssertRejected<InvalidDataException>(compressed);
        }

        [Fact]
        public void RunDecompressor_RejectsAFolderNameLongerThanTheFile_WithoutAllocatingFromIt()
        {
            var (compressed, _) = SyntheticPackage.Build(Body());
            BitConverter.GetBytes(Huge).CopyTo(compressed, FolderNameField);

            AssertRejected<EndOfStreamException>(compressed);
        }

        private void AssertRejected<TException>(byte[] compressed) where TException : Exception
        {
            string path = WritePackage(compressed);

            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            Assert.Throws<TException>(() => new DecompressionService(new FileService()).RunDecompressor(path));
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

            Assert.True(allocated < 4 * 1024 * 1024, $"The decompressor allocated {allocated:N0} bytes.");
            Assert.Equal(compressed, File.ReadAllBytes(path));
            Assert.False(File.Exists(path + ".metweaks.tmp"));
        }

        private static byte[] Body() => Enumerable.Range(0, 4096).Select(i => (byte)(i % 7)).ToArray();

        private string WritePackage(byte[] content)
        {
            string directory = Path.Combine(_temp.Path, "CookedPC");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "Engine.u");
            File.WriteAllBytes(path, content);
            return path;
        }
    }
}

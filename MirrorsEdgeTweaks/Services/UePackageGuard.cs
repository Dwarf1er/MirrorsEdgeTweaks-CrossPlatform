using MirrorsEdgeTweaks.Helpers;
using System.Collections.Concurrent;
using System.IO;

namespace MirrorsEdgeTweaks.Services
{
    // Checks a package's summary and tables before UELib reads them, by walking them the way UELib does for Mirror's Edge.
    // UELib sizes its lists, arrays and strings from the counts in the file without limits,
    // so a single damaged count could make it allocate many gigabytes.
    internal static class UePackageGuard
    {
        private const uint PackageTag = 0x9E2A83C1;
        private const uint MirrorsEdgeVersion = 536 | (43 << 16);

        // A name is a length, its characters and 8 bytes of flags.
        private const int NameFlagsSize = 8;
        private const int SmallestNameSize = sizeof(int) + NameFlagsSize;

        private const int ImportSize = 28;
        private const int ComponentMapEntrySize = 12;
        private const int GenerationSize = 12;
        private const int CompressedChunkSize = 16;

        // An export entry starts with its class, super, outer, name, archetype and object flags.
        // Its serial size and offset, component map, export flags and net objects follow,
        // and the package GUID and package flags end it.
        private const int ExportFieldsBeforeSerial = 32;
        private const int ExportTrailerSize = 20;
        private const int SmallestExportSize = ExportFieldsBeforeSerial + 5 * sizeof(int) + ExportTrailerSize;

        // A rejected package is checked again by every later load, so each rejection is logged once per run.
        private static readonly ConcurrentDictionary<string, bool> LoggedRejections = new(StringComparer.OrdinalIgnoreCase);

        // Throws an UnreadablePackageException that names the file when UELib could not read the package safely.
        public static void RequireReadable(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 64 * 1024);
            try
            {
                new Walker(stream, Path.GetFileName(path)).Walk();
            }
            catch (UnreadablePackageException ex)
            {
                string reason = ex.InnerException?.Message ?? ex.Message;
                if (LoggedRejections.TryAdd(path + "|" + reason, true))
                    CrashLog.Write("Package check", $"{path} ({stream.Length:N0} bytes) was not loaded. {reason}");
                throw;
            }
        }

        private sealed class Walker(FileStream stream, string fileName)
        {
            private readonly BinaryReader _reader = new(stream);
            private readonly long _length = stream.Length;

            private long Remaining => _length - stream.Position;

            public void Walk()
            {
                if (_length < 8 || _reader.ReadUInt32() != PackageTag)
                    throw UnreadablePackageException.NotMirrorsEdge(fileName);

                // A fully compressed package holds a chunk header where the version would be.
                uint version = _reader.ReadUInt32();
                if (DecompressionService.IsFullyCompressedPackage(version))
                    throw UnreadablePackageException.StillCompressed(fileName);
                if (version != MirrorsEdgeVersion)
                    throw UnreadablePackageException.NotMirrorsEdge(fileName);

                int headerSize = ReadInt32("header size");
                if (headerSize <= 0 || headerSize > _length)
                    throw Damaged($"The header size ({headerSize}) does not fit in the file.");

                SkipString("folder name");
                Skip(sizeof(uint), "package flags");
                int nameCount = ReadTableCount("name");
                int nameOffset = ReadInt32("name table offset");
                int exportCount = ReadTableCount("export");
                int exportOffset = ReadInt32("export table offset");
                int importCount = ReadTableCount("import");
                int importOffset = ReadInt32("import table offset");
                int dependsOffset = ReadInt32("depends map offset");
                Skip(16, "package GUID");
                SkipArray(GenerationSize, "generation");
                Skip(2 * sizeof(int), "engine and cooker versions");
                int compressionFlags = ReadInt32("compression flags");
                int chunkCount = SkipArray(CompressedChunkSize, "compressed chunk");

                // Tweaks decompresses packages before it loads them, so a compressed package here means the decompression failed.
                if (compressionFlags != 0 && chunkCount > 0)
                    throw UnreadablePackageException.StillCompressed(fileName);

                Skip(sizeof(uint), "package source");
                int additionalPackages = ReadCount(sizeof(int), "additional package");
                for (int i = 0; i < additionalPackages; i++)
                    SkipString("additional package name");

                if (nameCount > 0)
                {
                    Seek(nameOffset, "name table");
                    RequireRemaining((long)nameCount * SmallestNameSize, "name table");
                    for (int i = 0; i < nameCount; i++)
                    {
                        SkipString("name");
                        Skip(NameFlagsSize, "name flags");
                    }
                }

                if (importCount > 0)
                {
                    Seek(importOffset, "import table");
                    Skip((long)importCount * ImportSize, "import table");
                }

                if (exportCount > 0)
                {
                    Seek(exportOffset, "export table");
                    RequireRemaining((long)exportCount * SmallestExportSize, "export table");
                    for (int i = 1; i <= exportCount; i++)
                    {
                        Skip(ExportFieldsBeforeSerial, "export table");
                        int serialSize = ReadInt32("export table");
                        int serialOffset = ReadInt32("export table");
                        if (serialSize < 0 || (serialSize > 0 && (serialOffset < 0 || (long)serialOffset + serialSize > _length)))
                            throw Damaged($"The data of export {i} lies outside the file.");

                        SkipArray(ComponentMapEntrySize, "component map");
                        Skip(sizeof(uint), "export flags");
                        SkipArray(sizeof(int), "net object");
                        Skip(ExportTrailerSize, "export table");
                    }
                }

                // UELib gives up on a depends map that ends early, so only a count that would allocate past the end of the file is fatal.
                if (dependsOffset > 0 && dependsOffset < _length)
                {
                    stream.Position = dependsOffset;
                    for (int i = 0; i < exportCount && Remaining >= sizeof(int); i++)
                        SkipArray(sizeof(int), "dependency");
                }
            }

            // The field names only go into the message of a failed check, so the walk builds no strings for a sound package.
            private int ReadInt32(string field, string suffix = "")
            {
                if (Remaining < sizeof(int))
                    throw Damaged($"The {field}{suffix} runs past the end of the file.");
                return _reader.ReadInt32();
            }

            private int ReadTableCount(string table)
            {
                int count = ReadInt32(table, " count");
                if (count < 0)
                    throw Damaged($"The {table} count ({count}) is negative.");
                return count;
            }

            // Returns the count after checking that its elements fit in the rest of the file.
            private int ReadCount(int elementSize, string element)
            {
                int count = ReadInt32(element, " count");
                if (count < 0 || (long)count * elementSize > Remaining)
                    throw Damaged($"The {element} count ({count}) does not fit in the file.");
                return count;
            }

            private int SkipArray(int elementSize, string element)
            {
                int count = ReadCount(elementSize, element);
                stream.Seek((long)count * elementSize, SeekOrigin.Current);
                return count;
            }

            // A negative length counts UTF-16 characters.
            private void SkipString(string field)
            {
                int length = ReadInt32(field, " length");
                long bytes = length >= 0 ? length : -(long)length * 2;
                if (bytes > Remaining)
                    throw Damaged($"The {field} length ({length}) does not fit in the file.");
                stream.Seek(bytes, SeekOrigin.Current);
            }

            private void Skip(long count, string field)
            {
                RequireRemaining(count, field);
                stream.Seek(count, SeekOrigin.Current);
            }

            private void RequireRemaining(long count, string field)
            {
                if (count > Remaining)
                    throw Damaged($"The {field} runs past the end of the file.");
            }

            private void Seek(int offset, string table)
            {
                if (offset < 0 || offset > _length)
                    throw Damaged($"The {table} starts outside the file.");
                stream.Position = offset;
            }

            private UnreadablePackageException Damaged(string check) => UnreadablePackageException.Damaged(fileName, check);
        }
    }
}

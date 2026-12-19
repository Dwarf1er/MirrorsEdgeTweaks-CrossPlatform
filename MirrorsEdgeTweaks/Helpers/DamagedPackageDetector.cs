using MirrorsEdgeTweaks.Services;
using System.IO;

namespace MirrorsEdgeTweaks.Helpers
{
    // Finds an Engine.u or TdGame.u that Tweaks cannot read, so that the startup restore can replace it with a stock copy.
    internal static class DamagedPackageDetector
    {
        // A locked or inaccessible package is not reported, because a download could not replace it either.
        public static IReadOnlyList<LegacyFile> Detect(string cookedPcPath, IEnumerable<(string Package, Exception Error)> decompressionFailures)
        {
            var damaged = new List<LegacyFile>();
            foreach ((LegacyFile file, string name) in new[] { (LegacyFile.Engine, "Engine.u"), (LegacyFile.TdGame, "TdGame.u") })
            {
                string path = Path.Combine(cookedPcPath, name);
                Exception? corruption = decompressionFailures.FirstOrDefault(failure => failure.Package == name && IsCorruptData(failure.Error)).Error;

                // The startup flow shows no warning for corrupt compressed data, so the log keeps the decompressor's reason.
                if (corruption != null)
                    CrashLog.Write("Package decompression", $"{path} could not be decompressed. {corruption.Message}");

                if (corruption != null || IsUnreadable(path))
                    damaged.Add(file);
            }
            return damaged;
        }

        // The decompressor throws these for data it cannot decompress, and other IOExceptions for a locked or missing file.
        public static bool IsCorruptData(Exception error) =>
            error is InvalidDataException or EndOfStreamException or NotSupportedException;

        // The decompression failure decides whether a package that is still compressed is damaged.
        private static bool IsUnreadable(string path)
        {
            try
            {
                if (DecompressionService.IsCompressed(path))
                    return false;

                UePackageGuard.RequireReadable(path);
                return false;
            }
            catch (Exception ex) when (ex is UnreadablePackageException || IsCorruptData(ex))
            {
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}

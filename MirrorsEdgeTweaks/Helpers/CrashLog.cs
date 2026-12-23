using System.IO;

namespace MirrorsEdgeTweaks.Helpers
{
    // Appends entries to logs\crash.log in the app's local data folder, which bug reports can include.
    internal static class CrashLog
    {
        private static readonly object WriteLock = new();

        private static readonly string DefaultLogDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MirrorsEdgeTweaks", "logs");

        // The tests point this at a temporary folder, so they never write to the player's own log.
        internal static string? LogDirectoryOverrideForTests { get; set; }

        public static string LogDirectory => LogDirectoryOverrideForTests ?? DefaultLogDirectory;

        public static void Write(string source, Exception? exception) => Write(source, exception?.ToString() ?? "");

        public static void Write(string source, string details)
        {
            try
            {
                string entry =
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}{Environment.NewLine}" +
                    $"{details}{Environment.NewLine}{new string('-', 80)}{Environment.NewLine}";
                lock (WriteLock)
                {
                    Directory.CreateDirectory(LogDirectory);
                    File.AppendAllText(Path.Combine(LogDirectory, "crash.log"), entry);
                }
            }
            catch
            {
                // Logging must never introduce its own failure path.
            }
        }
    }
}

using MirrorsEdgeTweaks.Helpers;
using System.IO;

namespace MirrorsEdgeTweaks.Services
{
    // Fork: wraps upstream's SettingsStore with what the other platforms and the first launch need. App registers it.
    // - It picks where metweaksconfig.ini lives (see ResolvePath), and creates that folder when saving.
    // - Without a saved game folder, it offers the folder of a Steam copy, which MainViewModel then checks and saves like a selected folder.
    public sealed class PlatformSettingsStore : ISettingsStore
    {
        private const string IniFileName = "metweaksconfig.ini";

        private readonly ISettingsStore _store;
        private readonly IFileService _fileService;
        private readonly string _path;
        private readonly Func<string?> _findSteamGameDirectory;

        public PlatformSettingsStore(IFileService fileService, ISteamService steamService)
            : this(
                fileService,
                ResolvePath(
                    AppContext.BaseDirectory,
                    Environment.GetEnvironmentVariable("APPIMAGE"),
                    OperatingSystem.IsMacOS(),
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    OperatingSystem.IsLinux() && !IsWritable(AppContext.BaseDirectory)
                        ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
                        : null),
                () => SteamLibraryLocator.FindGameDirectory(SteamLibraryLocator.GetSteamRoots(
                    steamService.GetSteamInstallPath(),
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))))
        {
        }

        // Older versions save the file in the working directory, so upstream's store reads a copy there when the main path has none.
        internal PlatformSettingsStore(IFileService fileService, string path, Func<string?> findSteamGameDirectory)
        {
            _store = new SettingsStore(fileService, path, Path.GetFullPath(IniFileName));
            _fileService = fileService;
            _path = path;
            _findSteamGameDirectory = findSteamGameDirectory;
        }

        public AppSettings Load()
        {
            AppSettings settings = _store.Load();
            if (string.IsNullOrEmpty(settings.GameDirectoryPath) && _findSteamGameDirectory() is { } steamGameDirectory)
                return settings with { GameDirectoryPath = steamGameDirectory };
            return settings;
        }

        public void Save(AppSettings settings)
        {
            try
            {
                _store.Save(settings);
            }
            catch (DirectoryNotFoundException) when (Path.GetDirectoryName(_path) is { Length: > 0 } directory)
            {
                // Only a settings folder outside the executable's folder, such as Application Support on macOS, can be missing.
                _fileService.CreateDirectory(directory);
                _store.Save(settings);
            }
        }

        // The file sits next to the executable, as upstream keeps it, so Tweaks stays portable.
        // An AppImage runs from a read-only mount whose path changes on every launch, so its file sits next to the AppImage instead.
        // A macOS app bundle must not change after it is signed, so its file goes in the user's Application Support folder.
        // A Linux package installs into a read-only folder, so its file goes in ~/.config (readOnlyConfigHome is set only then).
        internal static string ResolvePath(string baseDirectory, string? appImagePath, bool isMacOs, string homeDirectory, string? readOnlyConfigHome = null)
        {
            if (!string.IsNullOrWhiteSpace(appImagePath) && Path.GetDirectoryName(appImagePath) is { Length: > 0 } appImageDirectory)
                return Path.Combine(appImageDirectory, IniFileName);

            string normalized = baseDirectory.Replace('\\', '/');
            if (isMacOs && normalized.Contains(".app/Contents/MacOS", StringComparison.Ordinal))
                return Path.Combine(homeDirectory, "Library", "Application Support", "MirrorsEdgeTweaks", IniFileName);

            if (!string.IsNullOrEmpty(readOnlyConfigHome))
                return Path.Combine(readOnlyConfigHome, "mirrors-edge-tweaks", IniFileName);

            return Path.Combine(baseDirectory, IniFileName);
        }

        internal static bool IsWritable(string directory)
        {
            try
            {
                using (File.Create(Path.Combine(directory, Path.GetRandomFileName()), 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}

using MirrorsEdgeTweaks.Services;
using MirrorsEdgeTweaks.Tests.TestSupport;

namespace MirrorsEdgeTweaks.Tests
{
    public sealed class PlatformSettingsStoreTests : IDisposable
    {
        private const string IniFileName = "metweaksconfig.ini";

        private readonly TempDirectory _temp = new();

        public void Dispose() => _temp.Dispose();

        [Fact]
        public void ResolvePath_KeepsTheFileNextToTheExecutable()
        {
            string baseDirectory = Path.Combine(Path.GetTempPath(), "Tweaks");

            Assert.Equal(Path.Combine(baseDirectory, IniFileName),
                PlatformSettingsStore.ResolvePath(baseDirectory, appImagePath: null, isMacOs: false, homeDirectory: "/home/player"));
        }

        [Fact]
        public void ResolvePath_KeepsAnAppImagesFileNextToTheAppImage_NotInItsReadOnlyMount()
        {
            string appImage = Path.Combine(Path.GetTempPath(), "Downloads", "MirrorsEdgeTweaks-x86_64.AppImage");

            Assert.Equal(Path.Combine(Path.GetTempPath(), "Downloads", IniFileName),
                PlatformSettingsStore.ResolvePath("/tmp/.mount_Mirror1a2b3c/usr/bin/", appImage, isMacOs: false, homeDirectory: "/home/player"));
        }

        [Fact]
        public void ResolvePath_KeepsAMacAppBundlesFileInApplicationSupport()
        {
            string home = Path.Combine(Path.GetTempPath(), "home");

            Assert.Equal(Path.Combine(home, "Library", "Application Support", "MirrorsEdgeTweaks", IniFileName),
                PlatformSettingsStore.ResolvePath("/Applications/Mirror's Edge Tweaks.app/Contents/MacOS/", null, isMacOs: true, home));
            Assert.Equal(Path.Combine("/Users/player/Tweaks/", IniFileName),
                PlatformSettingsStore.ResolvePath("/Users/player/Tweaks/", null, isMacOs: true, home));
        }

        [Fact]
        public void ResolvePath_KeepsAReadOnlyInstallsFileInTheConfigFolder()
        {
            string config = Path.Combine(Path.GetTempPath(), "home", ".config");

            Assert.Equal(Path.Combine(config, "mirrors-edge-tweaks", IniFileName),
                PlatformSettingsStore.ResolvePath("/opt/mirrors-edge-tweaks/", null, isMacOs: false, "/home/player", config));
        }

        [Fact]
        public void IsWritable_TellsAWritableFolderFromAMissingOne()
        {
            Assert.True(PlatformSettingsStore.IsWritable(_temp.Path));
            Assert.False(PlatformSettingsStore.IsWritable(Path.Combine(_temp.Path, "missing")));
            Assert.Empty(Directory.GetFiles(_temp.Path));
        }

        [Fact]
        public void Save_CreatesTheSettingsFolder()
        {
            string path = Path.Combine(_temp.Path, "Application Support", "MirrorsEdgeTweaks", IniFileName);
            var store = new PlatformSettingsStore(new FileService(), path, () => null);

            store.Save(new AppSettings { GameDirectoryPath = "/games/mirrors edge" });

            Assert.Equal("/games/mirrors edge", store.Load().GameDirectoryPath);
        }

        [Fact]
        public void Load_OffersTheSteamCopy_WhenNoGameFolderIsSaved()
        {
            string path = Path.Combine(_temp.Path, IniFileName);
            var store = new PlatformSettingsStore(new FileService(), path, () => "/steam/common/mirrors edge");

            Assert.Equal("/steam/common/mirrors edge", store.Load().GameDirectoryPath);

            store.Save(new AppSettings { Fov = "90" });
            AppSettings loaded = store.Load();
            Assert.Equal("/steam/common/mirrors edge", loaded.GameDirectoryPath);
            Assert.Equal("90", loaded.Fov);
        }

        [Fact]
        public void Load_KeepsTheSavedGameFolder_WithoutLookingForSteam()
        {
            string path = Path.Combine(_temp.Path, IniFileName);
            bool lookedForSteam = false;
            var store = new PlatformSettingsStore(new FileService(), path, () =>
            {
                lookedForSteam = true;
                return "/steam/common/mirrors edge";
            });
            store.Save(new AppSettings { GameDirectoryPath = "/games/mirrors edge" });

            Assert.Equal("/games/mirrors edge", store.Load().GameDirectoryPath);
            Assert.False(lookedForSteam);
        }
    }
}

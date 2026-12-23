using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.Services;
using System.IO;
using System.IO.Compression;

namespace MirrorsEdgeTweaks.ViewModels
{
    // Handles game files that older Tweaks releases changed in ways the current patchers cannot manage,
    // and packages that Tweaks cannot read.
    public class LegacyRestoreViewModel : BusyViewModel
    {
        private const string UnsupportedChangesIntro =
            "Mirror's Edge Tweaks detected outdated patches from an older version of Tweaks in your game files.";

        private const string DamagedTdGameNote =
            "Mirror's Edge Tweaks could not tell from the damaged TdGame.u which of these settings were on, so set them again if you used them: " +
            "FOV-agnostic sensitivity, Compensated near clipping plane, Skip Online Check, Uniform Sensitivity, Gamepad Buttons and Cinematic Faith Model.";

        private const string DamagedEngineNote =
            "Mirror's Edge Tweaks could not tell from the damaged Engine.u whether the FOV patch was on, so apply your FOV again if you used it.";

        private readonly IDialogService _dialogService;
        private readonly IDownloadService _download;
        private readonly IFileService _fileService;
        private readonly IAssetUrlProvider _assetUrls;
        private readonly IDecompressionService _decompressionService;
        private readonly ITweakSnapshotService _snapshots;
        private readonly PendingReapplyStore _pending;

        public LegacyRestoreViewModel(
            IDialogService dialogService,
            IDownloadService download,
            IFileService fileService,
            IAssetUrlProvider assetUrls,
            IDecompressionService decompressionService,
            ITweakSnapshotService snapshots,
            PendingReapplyStore pending,
            GameSession session,
            GameStatusViewModel gameStatus,
            DownloadProgressViewModel downloadProgress)
            : base(session, gameStatus, downloadProgress)
        {
            _dialogService = dialogService;
            _download = download;
            _fileService = fileService;
            _assetUrls = assetUrls;
            _decompressionService = decompressionService;
            _snapshots = snapshots;
            _pending = pending;
        }

        // Runs while the game directory is processed, before the packages are loaded.
        // The caller holds the apply gate, so the flows call the patchers directly.
        public async Task RunAsync(string gameDirectoryPath, IEnumerable<(string Package, Exception Error)> decompressionFailures)
        {
            _gameStatus.Status = "Checking the game files...";
            string? languageCode = LanguageSettingsViewModel.ReadInstalledLanguageCode(_session.Config);
            string cookedPc = Path.Combine(gameDirectoryPath, "TdGame", "CookedPC");
            LegacyChangeReport report = await Task.Run(() => LegacyChangeDetector.Detect(gameDirectoryPath, languageCode));
            IReadOnlyList<LegacyFile> damaged = await Task.Run(() => DamagedPackageDetector.Detect(cookedPc, decompressionFailures));
            TweakSnapshot? pending = _pending.Load(gameDirectoryPath);

            if (report.Affects(LegacyFile.Exe))
            {
                if (pending == null)
                    _pending.Save(gameDirectoryPath, await Task.Run(() => _snapshots.Capture(report)));
                await ShowVerifyDialogAsync(gameDirectoryPath);
            }
            else if (!report.IsEmpty || damaged.Count > 0)
            {
                await RestorePackagesAsync(gameDirectoryPath, languageCode, report, damaged, pending);
            }
            else if (pending != null)
            {
                _gameStatus.Status = "Re-applying your tweaks...";
                TweakReapplyResult result = await _snapshots.ReapplyAsync(pending, TweakScope.All);
                _pending.Clear(gameDirectoryPath);
                await ShowSummaryAsync(new List<string>(), new List<string>(), result);
            }
        }

        private async Task RestorePackagesAsync(string gameDir, string? languageCode, LegacyChangeReport report,
            IReadOnlyList<LegacyFile> damaged, TweakSnapshot? pending)
        {
            string cookedPc = Path.Combine(gameDir, "TdGame", "CookedPC");
            string enginePath = Path.Combine(cookedPc, "Engine.u");
            string tdGamePath = Path.Combine(cookedPc, "TdGame.u");
            string gameVersion = GameVersionHelper.GetGameVersion(gameDir).Version ?? string.Empty;
            await _assetUrls.EnsureLoadedAsync();

            bool engineDamaged = damaged.Contains(LegacyFile.Engine);
            bool tdGameDamaged = damaged.Contains(LegacyFile.TdGame);
            var assets = new List<RestoreAsset>();
            var notes = new List<string>();
            TweakScope unrestored = TweakScope.None;

            if (report.Affects(LegacyFile.Engine) || engineDamaged)
            {
                if (GameVersionHelper.GetEngineDownloadUrl(gameVersion, _assetUrls) is { } url)
                    assets.Add(new RestoreAsset(url, "Engine.u", TweakScope.Engine, new[] { enginePath }, Decompress: true));
                else
                {
                    notes.Add("Engine.u cannot be restored automatically, because the game version was not recognised.");
                    unrestored |= TweakScope.Engine;
                }
            }

            string? tdGameVersion = null;
            if (report.Affects(LegacyFile.TdGame) || tdGameDamaged)
            {
                // UELib cannot load a damaged TdGame.u, so its version comes from the GUID in its summary.
                tdGameVersion = await Task.Run(() => tdGameDamaged
                    ? TdGameVersionDetector.DetectFromSummary(tdGamePath) ?? TdGameVersionCatalog.Names[0]
                    : TdGameVersionDetector.DetectTdGameVersion(tdGamePath));
                if (GameVersionHelper.GetDownloadUrl(gameVersion, tdGameVersion, _assetUrls) is { } url)
                    assets.Add(new RestoreAsset(url, "TdGame.u", TweakScope.TdGame, new[] { tdGamePath }, Decompress: true));
                else
                {
                    // A damaged TdGame.u always has a version to download, so only the game version can be unknown.
                    notes.Add(tdGameDamaged
                        ? "TdGame.u cannot be restored automatically, because the game version was not recognised."
                        : "TdGame.u cannot be restored automatically, because its TdGame version was not recognised. " +
                            "Reinstall it from the TdGame version selector instead.");
                    unrestored |= TweakScope.TdGame;
                }
            }

            // The language pack replaces both of the language's packages.
            if (report.Affects(LegacyFile.Localisation))
            {
                if (languageCode != null && LanguageSettingsViewModel.LanguagePackFor(languageCode) is { } pack)
                {
                    assets.Add(new RestoreAsset(_assetUrls.For(pack), "language files", TweakScope.Localisation,
                        LegacyChangeDetector.LocalisationPackages(cookedPc, languageCode).ToArray(), Decompress: false));

                    // The overlay replaces packages that the language pack already lists.
                    if (GameVersionHelper.GetLanguageOverlayUrl(gameVersion, pack, _assetUrls) is { } overlayUrl)
                        assets.Add(new RestoreAsset(overlayUrl, "DLC language files", TweakScope.Localisation,
                            Array.Empty<string>(), Decompress: false));
                }
                else
                {
                    notes.Add("The language packages cannot be restored automatically, because the game language was not recognised.");
                    unrestored |= TweakScope.Localisation;
                }
            }

            if (report.Affects(LegacyFile.Characters))
            {
                assets.Add(new RestoreAsset(_assetUrls.For(CinematicFaithHelper.OriginalAssetFileName), "the original Faith model",
                    TweakScope.Characters, CinematicFaithHelper.PackagePaths(gameDir).ToArray(), Decompress: false));
            }

            string intro = Intro(report, damaged);
            string noteText = notes.Count > 0 ? "\n\n" + string.Join("\n\n", notes) : string.Empty;

            if (assets.Count == 0)
            {
                // LoadPackages reports a damaged package that cannot be restored, so only older changes need this message.
                if (!report.IsEmpty)
                    await _dialogService.ShowMessageAsync("Unsupported Game Files",
                        $"{intro}{noteText}\n\n" +
                        "Some tweaks cannot be applied to the affected files until they are restored.",
                        DialogMessageType.Warning);
                return;
            }

            string question = !report.IsEmpty
                ? "Download stock copies of the affected files and re-apply your tweaks? " +
                    "Until they are restored, some tweaks cannot be applied to them."
                : damaged.Count == 1 ? "Download a stock copy and re-apply your tweaks?" : "Download stock copies and re-apply your tweaks?";
            bool confirmed = await _dialogService.ShowConfirmationAsync("Restore Game Files", $"{intro}{noteText}\n\n{question}");
            if (!confirmed)
                return;

            TweakSnapshot snapshot = pending ?? await Task.Run(() => _snapshots.Capture(report));

            var restored = new List<string>();
            var failures = new List<string>();
            var failureDetails = new List<string>();
            TweakScope restoredScope = TweakScope.None;
            foreach (RestoreAsset asset in assets)
            {
                try
                {
                    await RunDownloadAndExtractAsync(_download, _fileService, asset.Url, gameDir, asset.Description,
                        customExtract: (zip, dest) => Task.Run(() => Extract(zip, dest, asset)));
                    foreach (string path in asset.Paths)
                        BackupRetentionService.PruneBackupForPath(path);

                    restored.AddRange(asset.Paths.Select(path => Path.GetFileName(path)));
                    restoredScope |= asset.Scope;
                }
                catch (Exception ex)
                {
                    failures.Add($"Could not restore {asset.Description}. {ErrorMessageHelper.Explain(ex)}");
                    if (ErrorMessageHelper.Details(ex) is { } details)
                        failureDetails.Add($"{asset.Description}: {details}");
                    unrestored |= asset.Scope;
                }
            }

            // A pending snapshot was taken before a file verification, which replaces every patched file.
            // Files that still hold older changes are left out, and the snapshot is kept until they are restored.
            TweakScope scope = pending != null ? TweakScope.All & ~unrestored : restoredScope;
            if (restoredScope == TweakScope.None)
            {
                await ShowSummaryAsync(restored, failures, new TweakReapplyResult(), failureDetails);
                return;
            }

            _gameStatus.Status = "Re-applying your tweaks...";
            TweakReapplyResult result = await _snapshots.ReapplyAsync(snapshot, scope);
            if (pending != null && unrestored == TweakScope.None)
                _pending.Clear(gameDir);
            await ShowSummaryAsync(restored, failures, result, failureDetails,
                RestoredNotes(restoredScope, tdGameVersion, engineDamaged, tdGameDamaged));
        }

        internal static string Intro(LegacyChangeReport report, IReadOnlyList<LegacyFile> damaged)
        {
            var parts = new List<string>();
            if (!report.IsEmpty)
                parts.Add(UnsupportedChangesIntro);
            if (damaged.Count > 0)
            {
                string files = string.Join(" and ", damaged.Select(file => file == LegacyFile.Engine ? "Engine.u" : "TdGame.u"));
                parts.Add(damaged.Count == 1
                    ? $"{files} is damaged, so Mirror's Edge Tweaks cannot read it."
                    : $"{files} are damaged, so Mirror's Edge Tweaks cannot read them.");
            }
            return string.Join("\n\n", parts);
        }

        // Names the restored TdGame version, and lists the settings that a damaged package could not reveal.
        internal static List<string> RestoredNotes(TweakScope restoredScope, string? tdGameVersion, bool engineDamaged, bool tdGameDamaged)
        {
            var notes = new List<string>();
            if (restoredScope.HasFlag(TweakScope.TdGame))
            {
                string version = $"The restored TdGame.u is the {tdGameVersion} version.";

                // The Original shares its GUID with the Time Trials Timer Fix, so a damaged copy cannot tell them apart.
                if (tdGameDamaged && tdGameVersion == TdGameVersionCatalog.Names[0])
                    version += " If you used the Time Trials Timer Fix or another TdGame version, install it again from the TdGame version selector.";

                notes.Add(version);
                if (tdGameDamaged)
                    notes.Add(DamagedTdGameNote);
            }
            if (engineDamaged && restoredScope.HasFlag(TweakScope.Engine))
                notes.Add(DamagedEngineNote);
            return notes;
        }

        // The runtime assets hold compressed packages, but the patchers need Engine.u and TdGame.u decompressed.
        private void Extract(string zipPath, string destination, RestoreAsset asset)
        {
            ZipFile.ExtractToDirectory(zipPath, destination, overwriteFiles: true);
            if (!asset.Decompress)
                return;

            Post(() => _gameStatus.Status = "Decompressing packages...");
            foreach (string package in asset.Paths)
                _decompressionService.RunDecompressor(package);
        }

        private async Task ShowVerifyDialogAsync(string gameDir)
        {
            string verify = await Task.Run(() => VerifyGameFilesHelper.GetInstructions(gameDir));

            await _dialogService.ShowMessageAsync("Verify Game Files",
                $"{UnsupportedChangesIntro}\n\n" +
                "Mirror's Edge Tweaks cannot download a stock MirrorsEdge.exe, so the game files need to be verified. " +
                $"{verify}\n\n" +
                "Your tweaks have been saved, and Mirror's Edge Tweaks will re-apply them the next time it starts. " +
                "If you use Unlocked Configs, Launch Arguments, Enable Logging, Multi-instance or Ambiguous Bypass, " +
                "enable them again afterwards.",
                DialogMessageType.Warning);
        }

        private async Task ShowSummaryAsync(List<string> restored, List<string> failures, TweakReapplyResult result,
            List<string>? restoreDetails = null, List<string>? notes = null)
        {
            var parts = new List<string>();
            if (restored.Count > 0)
                parts.Add($"Restored stock copies of {string.Join(", ", restored)}.");
            parts.AddRange(failures);
            if (result.ReappliedSettings.Count > 0)
                parts.Add($"Re-applied: {string.Join(", ", result.ReappliedSettings)}.");
            if (result.FailedSettings.Count > 0)
                parts.Add($"Could not re-apply: {string.Join(", ", result.FailedSettings)}. " +
                    "Please review these settings and apply them again.");
            if (notes != null)
                parts.AddRange(notes);

            if (parts.Count == 0)
                return;

            bool succeeded = failures.Count == 0 && result.FailedSettings.Count == 0;
            await _dialogService.ShowMessageAsync(
                succeeded ? "Tweaks Restored" : "Tweaks Partly Restored",
                string.Join("\n\n", parts),
                succeeded ? DialogMessageType.Success : DialogMessageType.Warning,
                string.Join("\n", (restoreDetails ?? Enumerable.Empty<string>()).Concat(result.FailureDetails)));
        }

        private sealed record RestoreAsset(string Url, string Description, TweakScope Scope, string[] Paths, bool Decompress);
    }
}

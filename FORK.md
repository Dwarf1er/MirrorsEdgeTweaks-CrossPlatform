# Maintaining the fork

This fork follows [softsoundd/MirrorsEdgeTweaks](https://github.com/softsoundd/MirrorsEdgeTweaks) and only replaces its WPF interface
with Avalonia, so it runs on Windows, Linux and macOS. Upstream does not plan to move away from WPF, so every upstream release
is merged here, and the fork is laid out so that those merges stay clean.

The rule behind the layout: **the fork adds files, and leaves upstream's files as upstream wrote them.**
A file that only upstream changes cannot conflict, so most upstream releases merge without any conflict.

## Following upstream

The [Upstream watch](.github/workflows/upstream-watch.yml) workflow checks upstream every Monday, and can be run by hand from the
Actions tab. While upstream has commits that `main` does not, it keeps one issue labelled `upstream-sync` open, saying whether they
merge cleanly and what to port by hand, and it closes the issue once `main` has caught up. `tools/upstream-sync.sh --check` prints
the same summary locally. It never merges: merging is this, run locally:

```sh
mise run upstream          # or: tools/upstream-sync.sh
```

The script:

1. sets up the git configuration that the merge relies on (an `upstream` remote, `rerere`, and the `ours` merge driver),
2. merges `upstream/main` into the current branch,
3. lists the upstream changes that need porting by hand, which the merge itself cannot surface (see below),
4. builds with warnings as errors and runs the tests.

If the merge stops on a conflict, resolve it, commit, and run `tools/upstream-sync.sh --report` for step 3.
`rerere` remembers each resolution, so a conflict that comes back is resolved the same way.

### What to port by hand

Upstream's WPF files stay in the tree, so its changes to them merge cleanly, but they are not compiled.
When the script lists one, read upstream's change (`git diff <base> <tip> -- <file>`, as the script prints) and make the same change
in the Avalonia counterpart:

| Upstream WPF file (not compiled) | Avalonia counterpart |
| --- | --- |
| `App.xaml`, `App.xaml.cs` | `App.axaml`, `App.axaml.cs`, `Program.cs` |
| `MainWindow.xaml`, `MainWindow.xaml.cs` | `MainWindow.axaml`, `MainWindow.axaml.cs` |
| `Themes/Generic.xaml`, `Themes/SectionExpander.xaml`, `Controls/ExpanderChevronToggle.cs`, `Controls/SectionExpanderProperties.cs` | The `SectionExpanderTheme` control themes and styles in `App.axaml` |
| `Behaviors/SmoothScrollBehavior.cs` | `Behaviors/SmoothScroll.cs` |
| `Controls/SettingRow.cs` | `Controls/SettingRow.Avalonia.cs` |
| `Helpers/BindingConverters.cs` | `Helpers/BindingConverters.Avalonia.cs` |
| `Helpers/ConfirmationDialog.cs` | `Helpers/ConfirmationDialog.Avalonia.cs` |
| `Helpers/KeybindCaptureDialog.cs` | `Helpers/KeybindCaptureDialog.Avalonia.cs` |
| `Helpers/MessageDialog.cs` | `Helpers/MessageDialog.Avalonia.cs` |
| `Helpers/TweaksScriptsUIVersionDialog.cs` | `Helpers/TweaksScriptsUIVersionDialog.Avalonia.cs` |
| `Services/FolderPickerService.cs` | `Services/FolderPickerService.Avalonia.cs` |
| `Services/TabLayoutPreWarmer.cs`, `AssemblyInfo.cs` | None: Avalonia needs neither |
| Tests: `SectionExpanderResourceTests.cs`, `TabLayoutPreWarmerTests.cs`, `TestSupport/StaWpfTestRunner.cs` | None |

The not-compiled list lives in `MirrorsEdgeTweaks/Directory.Build.targets` and `MirrorsEdgeTweaks.Tests/Directory.Build.targets`.
When upstream adds a WPF file, add it there and give it a counterpart.

The script also lists upstream changes to files that the fork owns outright, where the merge keeps the fork's version
(`merge=ours` in `.gitattributes`): `README.md`, `THIRD-PARTY-NOTICES.md`, the GitHub workflows, `.vscode/launch.json` and the publish profile.
Port whatever applies, such as a version badge or a new third-party notice.

### When the merged build fails

- **A missing `System.Windows` or `MaterialDesignThemes` member.** Upstream code calls a part of WPF that the compatibility layer
  does not cover yet. Add it to `MirrorsEdgeTweaks/Compat/` rather than editing the upstream file (see `Compat/README.md`).
- **CA1416, "only supported on: 'windows'".** Upstream added a Windows-only call, such as a registry read. Decide how it behaves
  outside Windows, then either list its file with the reason in `MirrorsEdgeTweaks/.editorconfig`, or register a fork service in its
  place in `App.axaml.cs` (see below).

## How the fork is laid out

| Part | Files |
| --- | --- |
| Builds the unchanged upstream projects with Avalonia | `build/Avalonia.BeforeSdk.targets`, and `Directory.Build.props` and `Directory.Build.targets` in each project folder |
| WPF compatibility layer, so upstream's view models and services compile unchanged | `MirrorsEdgeTweaks/Compat/` |
| Avalonia interface and startup | `*.axaml`, `*.axaml.cs`, `*.Avalonia.cs`, `Program.cs`, `Behaviors/SmoothScroll.cs`, `Helpers/DialogContent.cs`, `Helpers/UiThread.cs`, `Helpers/UserDataFolders.cs` (creates the user data folders that upstream's caches, backups and logs go in) |
| Services used in place of upstream's outside Windows, registered in `App.axaml.cs` | `Services/WineGameLauncher.cs`, `Services/WineLanguageRegistry.cs`, `Services/UnixSteamService.cs` |
| Services used on every platform, registered in `App.axaml.cs` | `Services/PlatformSettingsStore.cs` (settings location for AppImage, macOS and read-only Linux installs, and the Steam copy on first launch) |
| Wine, Steam and screen helpers | `Helpers/WinePrefix.cs`, `WineRegistryFile.cs`, `WineRunner.cs`, `SteamLibraryLocator.cs`, `ExecutableLocator.cs`, `PeVersionInfo.cs`, `ScreenSizes.cs`, `ScreenResolutions.cs` |
| Packaging and tooling | `packaging/`, `tools/`, `mise.toml`, `.github/workflows/build.yml` |
| Tests of the above | Every test file that upstream does not have |

## Edits to upstream files

A few upstream files still carry small fork edits, because the behaviour they change has no seam to hook into.
Each edit is a line or two, so a conflict there is rare and quick to resolve.

| File | Edit |
| --- | --- |
| `Helpers/UserTdGamePathHelper.cs` | The default user folder is inside the game's Wine prefix outside Windows. |
| `Helpers/CalculationHelper.cs` | Outside Windows, resolutions come from `ScreenResolutions`. The executable's version is read with `PeVersionInfo`. |
| `ViewModels/GraphicsTweaksViewModel.Resolution.cs` | Passes the configured resolution to the resolution list, so it is always offered. |
| `ViewModels/MainViewModel.cs` | Passes the game folder to `IsDefaultPath`, which needs it to find the Wine prefix. |
| `MirrorsEdgeTweaks.Tests/GameFileReadScopeTests.cs` | One test runs on Avalonia's headless dispatcher instead of WPF's. |
| `MirrorsEdgeTweaks.Tests/UserTdGamePathHelperTests.cs`, `PendingReapplyStoreTests.cs` | Rooted paths that work on every platform, instead of `C:\`. |
| `MirrorsEdgeTweaks.Tests/PhysXUpgradeHelperTests.cs` | Builds its test DLL instead of copying Windows' `version.dll`. |
| `.gitattributes`, `.gitignore` | Fork entries at the end. `.gitignore` merges with `merge=union`. |

The test portability fixes (`TestSupport/TestPaths.cs`, `TestSupport/SyntheticVersionedPe.cs`) would work upstream too.
Offering them upstream would remove those edits here.

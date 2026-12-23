using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using MirrorsEdgeTweaks.Helpers;
using MirrorsEdgeTweaks.Services;
using MirrorsEdgeTweaks.ViewModels;

namespace MirrorsEdgeTweaks
{
    public partial class App : Application
    {
        private const string SingleInstanceMutexName = "MirrorsEdgeTweaks_SingleInstance";

        private ServiceProvider? _services;
        private Mutex? _singleInstanceMutex;

        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            base.OnFrameworkInitializationCompleted();

            if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
                return;

            desktop.Exit += (_, _) => OnExit();

            // A second instance could corrupt the game files or metweaksconfig.ini by writing them alongside the first.
            _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool isFirstInstance);
            if (!isFirstInstance)
            {
                var notice = CreateNoticeWindow(
                    "Mirror's Edge Tweaks",
                    "Mirror's Edge Tweaks is already running.\n\nSwitch to the existing window to continue.");
                notice.Closed += (_, _) => desktop.Shutdown();
                desktop.MainWindow = notice;
                return;
            }

            RegisterGlobalExceptionHandlers();

            var services = new ServiceCollection();
            ConfigureServices(services);
            _services = services.BuildServiceProvider();

            desktop.MainWindow = _services.GetRequiredService<MainWindow>();
        }

        private void OnExit()
        {
            _services?.Dispose();
            _singleInstanceMutex?.Dispose();
        }

        // A plain window for messages shown before or outside the main window's DialogHost.
        private static Window CreateNoticeWindow(string title, string message)
        {
            var okButton = new Button
            {
                Content = "OK",
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0)
            };
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            panel.Children.Add(okButton);

            var window = new Window
            {
                Title = title,
                Content = panel,
                Width = 420,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };
            okButton.Click += (_, _) => window.Close();
            return window;
        }

        private void RegisterGlobalExceptionHandlers()
        {
            // UI thread exceptions are logged and shown, and the app keeps running,
            // so a failed binding or command does not end a patching session.
            Dispatcher.UIThread.UnhandledException += (_, args) =>
            {
                CrashLog.Write("DispatcherUnhandledException", args.Exception);
                var owner = (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
                var notice = CreateNoticeWindow(
                    "Mirror's Edge Tweaks - Error",
                    "Mirror's Edge Tweaks ran into an unexpected error. " +
                    $"A crash log with the details was written to:\n{CrashLog.LogDirectory}");
                if (owner is { IsVisible: true })
                    notice.ShowDialog(owner);
                else
                    notice.Show();
                args.Handled = true;
            };

            // The process ends after an exception on another thread, so this can only log it.
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
                CrashLog.Write("AppDomainUnhandledException", args.ExceptionObject as Exception);

            // Faulted tasks that nothing awaited are logged and marked as observed, so they cannot crash the process.
            TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                CrashLog.Write("UnobservedTaskException", args.Exception);
                args.SetObserved();
            };
        }

        // Upstream's services talk to Windows: its registry, Steam's registry keys and the shell.
        // Outside Windows the game runs through Wine, so the fork registers its own services there (see FORK.md).
        private static void AddPlatformServices(IServiceCollection services)
        {
            if (OperatingSystem.IsWindows())
            {
                services.AddSingleton<ISteamService, SteamService>();
                services.AddSingleton<IGameLanguageRegistry, GameLanguageRegistry>();
                services.AddSingleton<IGameLauncher, GameLauncherService>();
            }
            else
            {
                services.AddSingleton<ISteamService, UnixSteamService>();
                services.AddSingleton<IGameLanguageRegistry>(provider =>
                    new WineLanguageRegistry(() => provider.GetRequiredService<GameSession>().Config.GameDirectoryPath));
                services.AddSingleton<IGameLauncher>(provider =>
                    new WineGameLauncher(new GameLauncherService(provider.GetRequiredService<ISteamService>())));
            }

            services.AddSingleton<ISettingsStore, PlatformSettingsStore>();
        }

        private static void ConfigureServices(IServiceCollection services)
        {
            services.AddSingleton<IDialogService, DialogService>();
            services.AddSingleton<IFileService, FileService>();
            services.AddSingleton<IDownloadService, DownloadService>();
            services.AddSingleton<IAssetUrlProvider, AssetUrlProvider>();
            services.AddSingleton<IDecompressionService, DecompressionService>();
            services.AddSingleton<IOffsetFinderService, OffsetFinderService>();
            services.AddSingleton<IUIScalingService, UIScalingService>();
            services.AddSingleton<IGraphicsSettingsService, GraphicsSettingsService>();
            AddPlatformServices(services);
            services.AddSingleton<GameLanguageService>();
            services.AddSingleton<IAppSettingsService, AppSettingsService>();
            services.AddSingleton<IGameDataService, GameDataService>();
            services.AddSingleton<ITweakSnapshotService, TweakSnapshotService>();
            services.AddSingleton<PendingReapplyStore>();
            services.AddSingleton<IFolderPickerService, FolderPickerService>();
            services.AddSingleton<IGameProcessMonitor, GameProcessMonitor>();

            services.AddSingleton<GameSession>();

            services.AddSingleton<GameStatusViewModel>();
            services.AddSingleton<ConsoleViewModel>();
            services.AddSingleton<TweaksScriptsViewModel>();
            services.AddSingleton<UnlockedConfigsViewModel>();
            services.AddSingleton<DownloadProgressViewModel>();
            services.AddSingleton<TdGameVersionViewModel>();

            services.AddSingleton<ModsViewModel>();
            services.AddSingleton<PatchesViewModel>();
            services.AddSingleton<AudioSettingsViewModel>();
            services.AddSingleton<GraphicsTweaksViewModel>();
            services.AddSingleton<CinematicFaithViewModel>();
            services.AddSingleton<InputSettingsViewModel>();
            services.AddSingleton<KeybindsViewModel>();
            services.AddSingleton<InitialisationSettingsViewModel>();
            services.AddSingleton<LaunchArgumentsViewModel>();
            services.AddSingleton<LanguageSettingsViewModel>();
            services.AddSingleton<LegacyRestoreViewModel>();
            services.AddSingleton<RestoreSettingsViewModel>();
            services.AddSingleton<MainViewModel>();

            services.AddSingleton<MainWindow>();
        }
    }
}

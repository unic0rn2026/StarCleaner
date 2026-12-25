using System.IO;
using System.Windows;
using System.Windows.Threading;
using StarCleaner.App.ViewModels;
using StarCleaner.Core;
using Localization = StarCleaner.Core.Localization;

namespace StarCleaner.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        try
        {
            var options = StartupOptions.Parse(e.Args);

            Func<CleanCatalog> catalogFactory;
            IRecycleBinService recycleBin;
            AppCleanupContext appContext;
            string dataDirectory;
            var isSandbox = options.SandboxRoot is not null;

            if (options.SandboxRoot is not null)
            {
                // Validate before creating anything on disk. The factory is invoked
                // again after the saved interface language has been loaded.
                _ = CleanCatalog.CreateSandbox(options.SandboxRoot);
                Directory.CreateDirectory(options.SandboxRoot);
                var sandboxMarker = Path.Combine(options.SandboxRoot, CleanCatalog.SandboxMarkerFileName);
                if (!File.Exists(sandboxMarker))
                {
                    File.WriteAllText(sandboxMarker, "StarCleaner sandbox marker\n");
                }

                catalogFactory = () => CleanCatalog.CreateSandbox(options.SandboxRoot);
                recycleBin = new FolderRecycleBinService(Path.Combine(options.SandboxRoot, "recycle-bin"));
                dataDirectory = Path.Combine(options.SandboxRoot, ".data");

                // Sandbox mode never inspects or cleans real desktop app data. The
                // common-apps tab uses only fixture folders inside the sandbox.
                var sandboxApps = Path.Combine(options.SandboxRoot, "app-sandbox");
                appContext = new AppCleanupContext(
                    Path.Combine(sandboxApps, "user"),
                    Path.Combine(sandboxApps, "user", "Documents"),
                    Path.Combine(sandboxApps, "local"),
                    Path.Combine(sandboxApps, "roaming"),
                    Path.Combine(sandboxApps, "pf"),
                    Path.Combine(sandboxApps, "pf86"),
                    registryValue: _ => null);
            }
            else
            {
                var environment = CleanerEnvironment.FromMachine();
                catalogFactory = () => CleanCatalog.CreateDefault(environment);
                recycleBin = new ShellRecycleBinService();
                dataDirectory = Path.Combine(environment.LocalAppData, "StarCleaner");
                appContext = AppCleanupContext.FromMachine();
            }

            var settingsStore = new SettingsStore(Path.Combine(dataDirectory, "settings.json"));
            Localization.Current.SetLanguage(settingsStore.LoadLanguage());

            var historyStore = new HistoryStore(Path.Combine(dataDirectory, "history.json"));
            var viewModel = new MainViewModel(catalogFactory, recycleBin, historyStore, settingsStore, appContext, isSandbox);
            var window = new MainWindow(viewModel, options.OpenLeftovers, options.OpenApps, options.ElevatedRestart);
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            TryLogError("startup-error.log", ex);
            MessageBox.Show(
                Localization.Format("StartupFailed", ex.Message, StartupOptions.Usage),
                Localization.Get("AppName"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        TryLogError("ui-error.log", e.Exception);
        MessageBox.Show(
            Localization.Format("UiUnexpectedError", e.Exception.Message),
            Localization.Get("AppName"),
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }

    internal static void TryLogError(string fileName, Exception exception)
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "StarCleaner");
            Directory.CreateDirectory(directory);
            File.AppendAllText(
                Path.Combine(directory, fileName),
                DateTimeOffset.Now.ToString("O") + Environment.NewLine + exception + Environment.NewLine + Environment.NewLine);
        }
        catch
        {
            // Error logging is best effort only; never mask the original error dialog.
        }
    }
}

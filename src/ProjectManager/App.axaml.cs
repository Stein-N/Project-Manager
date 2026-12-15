// The application: main window, log window, tray icon, start in the background, auto-fetch and exit.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using ProjectManager.Core;
using ProjectManager.Services;
using ProjectManager.Ui;

namespace ProjectManager;

public partial class App : Application
{
    public static new App Current => (App)Application.Current!;

    /// <summary>Set by Program before the start.</summary>
    public static bool StartMinimized { get; set; }

    public static SingleInstance? Instance { get; set; }

    public Backend Api { get; private set; } = null!;
    public Store Store { get; private set; } = null!;
    public MainWindow? Main { get; private set; }
    public WindowIcon? WindowIcon { get; private set; }
    private LogWindow? _log;
    private IDisposable? _tray; // WindowsTray, elsewhere Avalonia's TrayIcon
    private bool _exiting;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // before the window opens, so the desktop gives it the right icon
            DesktopEntry.Install();
            WindowIcon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://project-manager/Assets/icon.png")));
            Api = new Backend(Config.Load());
            ActualThemeVariantChanged += (_, _) => ApplyNativeTheme();
            ApplyTheme();
            ApplyNativeTheme();
            Store = new Store(Api);
            Api.Scanned += scan => Dispatcher.UIThread.Post(() => UpdateTrayMenu(scan.Projects));
            Api.SettingsSaved += () => Dispatcher.UIThread.Post(() =>
            {
                ApplyTheme();
                ApplyTraySetting();
            });
            Main = new MainWindow(Store) { Icon = WindowIcon };
            Store.Dialogs.Owner = () => Main;
            // not desktop.MainWindow: Avalonia shows that one at the start, even if the app starts in the tray
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            // logout / shutdown of the system (session manager): end without asking, Avalonia then closes the windows
            desktop.ShutdownRequested += (_, _) => Release();
            Api.Rescan();
            ApplyTraySetting();
            if (!StartMinimized || _tray is null)
            {
                Main.Show();
                if (StartMinimized) Main.WindowState = WindowState.Minimized;
            }
            StartAutoFetch();
            if (Instance is { } instance)
            {
                // a second start shows the running window (a start with the system just ends)
                instance.Started += args => Dispatcher.UIThread.Post(() =>
                {
                    if (!args.Contains(AutostartFlag.Minimized)) ShowMain();
                });
            }
            React.Spawn(() => Actions.FirstStart(Store));
        }
        base.OnFrameworkInitializationCompleted();
    }

    public TopLevel? TopLevel() => Main;

    // ---------------------------------------------------------------- windows

    /// <summary>Brings the main window back (tray, second start).</summary>
    public void ShowMain()
    {
        if (Main is null) return;
        Main.Show();
        if (Main.WindowState == WindowState.Minimized) Main.WindowState = WindowState.Normal;
        Main.Activate();
    }

    /// <summary>
    /// Close button of the main window: into the tray while "minimize to tray" is on (the tray icon is there),
    /// otherwise exit.
    /// </summary>
    public void CloseRequested()
    {
        if (Main is null) return;
        if (_tray is not null)
        {
            Main.Hide();
            return;
        }
        Exit();
    }

    public bool Exiting => _exiting;

    /// <summary>Ends the app.</summary>
    public void Exit()
    {
        Release();
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }

    /// <summary>Gives up tray icon and single instance; the main window may close from then on.</summary>
    public void Release()
    {
        if (_exiting) return;
        _exiting = true;
        _tray?.Dispose();
        Instance?.Dispose();
    }

    /// <summary>Opens the log window (next to the main window the first time) or brings it to the front.</summary>
    public void OpenLog()
    {
        if (_log is { IsVisible: true })
        {
            if (_log.WindowState == WindowState.Minimized) _log.WindowState = WindowState.Normal;
            _log.Activate();
            return;
        }
        _log = new LogWindow(Api) { Icon = WindowIcon };
        if (Main is { } main && main.Screens.ScreenFromWindow(main) is { } screen)
        {
            // right of the main window if it fits on its screen
            var scale = main.RenderScaling;
            var right = main.Position.X + (int)(main.Bounds.Width * scale) + 8;
            if (right + 760 * scale <= screen.WorkingArea.Right)
            {
                _log.WindowStartupLocation = WindowStartupLocation.Manual;
                _log.Position = new PixelPoint(right, main.Position.Y);
            }
            else _log.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        _log.Show();
    }

    // ---------------------------------------------------------------- theme

    /// <summary>The theme of the settings; "system" follows the desktop, also while the app is running.</summary>
    private void ApplyTheme() => RequestedThemeVariant = Api.Config().Theme switch
    {
        ColorTheme.Light => ThemeVariant.Light,
        ColorTheme.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    /// <summary>The parts drawn by Windows follow the theme of the app.</summary>
    private void ApplyNativeTheme()
    {
        if (OperatingSystem.IsWindows()) WindowsTheme.Apply(ActualThemeVariant == ThemeVariant.Dark);
    }

    // ---------------------------------------------------------------- tray

    /// <summary>The tray icon is shown while "minimize to tray" is enabled.</summary>
    private void ApplyTraySetting()
    {
        var wanted = Api.Config().MinimizeToTray;
        if (wanted && _tray is null)
        {
            try
            {
                const string toolTip = "MC Mod Project Manager";
                // Windows: with the native menu of the system
                if (OperatingSystem.IsWindows()) _tray = new WindowsTray(toolTip, ShowMain);
                else
                {
                    var icon = new TrayIcon { Icon = WindowIcon, ToolTipText = toolTip, IsVisible = true };
                    icon.Clicked += (_, _) => ShowMain();
                    TrayIcon.SetIcons(this, [icon]);
                    _tray = icon;
                }
                UpdateTrayMenu(Api.Scan.Projects);
            }
            catch (Exception e)
            {
                Api.Log($"✖ Tray icon: {e.Message}");
                _tray = null;
            }
        }
        else if (!wanted && _tray is not null)
        {
            if (_tray is TrayIcon) TrayIcon.SetIcons(this, []);
            _tray.Dispose();
            _tray = null;
        }
    }

    /// <summary>New project list after a scan.</summary>
    private void UpdateTrayMenu(List<ModProject> projects)
    {
        if (_tray is null) return;
        List<TrayEntry> menu = [new("Open Project Manager", ShowMain), TrayEntry.Separator];
        if (projects.Count == 0) menu.Add(new TrayEntry("No projects"));
        else
        {
            menu.Add(new TrayEntry("Open in IntelliJ:"));
            foreach (var version in projects.GroupBy(p => p.McVersion))
            {
                var sub = version.Select(p => new TrayEntry(p.Branch is { } b ? $"{p.Name}  [{b}]" : p.Name,
                    () => React.Spawn(() => Api.OpenInIde(p.Path))));
                menu.Add(new TrayEntry($"Minecraft {version.Key}", Sub: sub.ToList()));
            }
        }
        menu.Add(TrayEntry.Separator);
        menu.Add(new TrayEntry("Exit", () =>
        {
            ShowMain();
            Exit();
        }));
        if (OperatingSystem.IsWindows() && _tray is WindowsTray windows) windows.Menu = menu;
        else if (_tray is TrayIcon icon) icon.Menu = ToNativeMenu(menu);
    }

    private static NativeMenu ToNativeMenu(List<TrayEntry> entries)
    {
        var menu = new NativeMenu();
        foreach (var entry in entries)
        {
            if (entry == TrayEntry.Separator)
            {
                menu.Add(new NativeMenuItemSeparator());
                continue;
            }
            var item = new NativeMenuItem(entry.Text) { IsEnabled = entry.Enabled };
            if (entry.Sub is { } sub) item.Menu = ToNativeMenu(sub);
            if (entry.Run is { } run) item.Click += (_, _) => run();
            menu.Add(item);
        }
        return menu;
    }

    // ---------------------------------------------------------------- auto-fetch

    /// <summary>Quiet background fetch every few minutes (settings); one summary line in the log, then the UI rescans.</summary>
    private void StartAutoFetch() => new Thread(() =>
    {
        var minutes = 0;
        while (true)
        {
            Thread.Sleep(TimeSpan.FromMinutes(1));
            minutes++;
            var every = Api.Config().AutoFetchMinutes;
            if (every == 0 || minutes < every || Interlocked.Exchange(ref Api.AutoFetchRunning, 1) == 1) continue;
            minutes = 0;
            var targets = Api.FetchTargets();
            var failed = targets.Count(t => !Api.Git.Run(t.Dir, "fetch", "--all", "--prune", "--quiet").Ok);
            Interlocked.Exchange(ref Api.AutoFetchRunning, 0);
            if (targets.Count == 0) continue;
            Api.Log($"Auto-fetch: {targets.Count} repositories{(failed > 0 ? $" ({failed} failed)" : "")}");
            Api.Rescan();
            Api.RequestRescan();
        }
    }) { IsBackground = true }.Start();
}

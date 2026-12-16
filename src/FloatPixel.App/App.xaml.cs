using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows;
using FloatPixel.Core.Settings;
using Forms = System.Windows.Forms;

namespace FloatPixel;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private Forms.NotifyIcon? _trayIcon;
    private MainWindow? _islandWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => LogCrash("AppDomain", ex.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, ex) => LogCrash("Dispatcher", ex.Exception);

        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "FloatPixel_SingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            Shutdown();
            return;
        }

        try
        {
            _islandWindow = new MainWindow();
            _islandWindow.Show();
            InitTrayIcon();
        }
        catch (Exception ex)
        {
            LogCrash("OnStartup", ex);
            Shutdown(1);
        }
    }

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.AppDataDirectory);
            File.AppendAllText(
                Path.Combine(SettingsStore.AppDataDirectory, "startup.log"),
                $"[{DateTime.Now:O}] {source}: {ex}\n");
        }
        catch { }
    }

    private void InitTrayIcon()
    {
        Icon? appIcon = null;
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "FloatPixel.exe");
            if (File.Exists(iconPath))
            {
                appIcon = Icon.ExtractAssociatedIcon(iconPath);
            }
        }
        catch { }

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = appIcon ?? SystemIcons.Application,
            Text = "Float Pixel — Permanently Free Edition",
            Visible = true
        };

        var menu = new Forms.ContextMenuStrip();

        var toggleIslandItem = new Forms.ToolStripMenuItem();
        toggleIslandItem.Click += (_, _) => Dispatcher.Invoke(() => _islandWindow?.ToggleIslandVisibility());

        var focusTimerItem = new Forms.ToolStripMenuItem();
        focusTimerItem.Click += (_, _) => Dispatcher.Invoke(() => _islandWindow?.ToggleFocusTimerFromTray());

        var obsRecordItem = new Forms.ToolStripMenuItem();
        obsRecordItem.Click += (_, _) => Dispatcher.Invoke(async () =>
        {
            if (_islandWindow is not null)
            {
                await _islandWindow.ToggleRecordActionAsync();
            }
        });

        var startupItem = new Forms.ToolStripMenuItem();
        startupItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            if (_islandWindow is null) return;
            _islandWindow.SetRunAtStartup(!_islandWindow.IsRunAtStartupEnabled());
        });

        var slimStripItem = new Forms.ToolStripMenuItem();
        slimStripItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            if (_islandWindow is null) return;
            _islandWindow.Settings.SlimWhenCovered = !_islandWindow.Settings.SlimWhenCovered;
            _islandWindow.ApplyExternalSettingsChange();
        });

        var hideFullscreenItem = new Forms.ToolStripMenuItem();
        hideFullscreenItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            if (_islandWindow is null) return;
            _islandWindow.Settings.HideInFullscreen = !_islandWindow.Settings.HideInFullscreen;
            _islandWindow.ApplyExternalSettingsChange();
        });

        var gamerOverlayItem = new Forms.ToolStripMenuItem();
        gamerOverlayItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            if (_islandWindow is null) return;
            _islandWindow.Settings.GamerOverlay = !_islandWindow.Settings.GamerOverlay;
            _islandWindow.ApplyExternalSettingsChange();
        });

        var settingsItem = new Forms.ToolStripMenuItem();
        settingsItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            if (_islandWindow is null) return;
            _islandWindow.Show();
            _islandWindow.OpenSettingsWindow();
        });

        var quitItem = new Forms.ToolStripMenuItem();
        quitItem.Click += (_, _) => Dispatcher.Invoke(Shutdown);

        menu.Items.AddRange(
        [
            toggleIslandItem,
            focusTimerItem,
            obsRecordItem,
            new Forms.ToolStripSeparator(),
            startupItem,
            slimStripItem,
            hideFullscreenItem,
            gamerOverlayItem,
            new Forms.ToolStripSeparator(),
            settingsItem,
            quitItem
        ]);

        menu.Opening += (_, _) =>
        {
            if (_islandWindow is null) return;
            var loc = _islandWindow.Localization;

            toggleIslandItem.Text = loc.T("Open or close the island");
            focusTimerItem.Text = _islandWindow.IsFocusRunning
                ? loc.T("Pause timer")
                : _islandWindow.IsFocusMidSession
                    ? loc.T("Resume timer")
                    : loc.T("Start focus timer");

            obsRecordItem.Text = _islandWindow.IsObsConnected
                ? loc.T(_islandWindow.IsObsRecording ? "OBS: stop recording" : "OBS: start recording")
                : _islandWindow.Settings.ObsEnabled
                    ? loc.T("OBS: waiting for OBS…")
                    : loc.T("Connect OBS…");

            startupItem.Text = loc.T("Run at startup");
            startupItem.Checked = _islandWindow.IsRunAtStartupEnabled();

            slimStripItem.Text = loc.T("Slim strip under maximized windows");
            slimStripItem.Checked = _islandWindow.Settings.SlimWhenCovered;

            hideFullscreenItem.Text = loc.T("Hide in fullscreen apps and games");
            hideFullscreenItem.Checked = _islandWindow.Settings.HideInFullscreen;

            gamerOverlayItem.Text = loc.T("Gamer overlay in fullscreen games");
            gamerOverlayItem.Checked = _islandWindow.Settings.GamerOverlay;

            settingsItem.Text = loc.T("Settings…");
            quitItem.Text = loc.T("Quit Float Pixel");
        };

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(() =>
        {
            if (_islandWindow is null) return;
            _islandWindow.Show();
            _islandWindow.ToggleExpanded();
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        if (_ownsMutex)
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}

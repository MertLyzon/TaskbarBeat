using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarBeat.Models;
using TaskbarBeat.Services;
using TaskbarBeat.Views;

namespace TaskbarBeat;

public partial class App : Application
{
    private const string MutexName = @"Global\TaskbarBeat_SingleInstance_Mutex";

    private Mutex? _singleInstanceMutex;
    private SettingsService? _settingsService;
    private ThemeService? _themeService;
    private MediaService? _mediaService;
    private TaskbarTracker? _taskbarTracker;
    private TrayIconService? _trayIconService;
    private WidgetWindow? _widgetWindow;
    private FlyoutWindow? _flyoutWindow;
    private SettingsWindow? _settingsWindow;
    private bool _isManuallyHidden;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnCurrentDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        LoggerService.Info("TaskbarBeat starting...");

        _singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            LoggerService.Info("Another instance is already running; exiting.");
            Shutdown();
            return;
        }

        try
        {
            _settingsService = new SettingsService();
            _themeService = new ThemeService();
            _mediaService = new MediaService();
            _taskbarTracker = new TaskbarTracker();
            _trayIconService = new TrayIconService();

            _flyoutWindow = new FlyoutWindow(
                _mediaService,
                _settingsService,
                OpenSettings,
                ToggleFloatingMode);

            _widgetWindow = new WidgetWindow(
                _mediaService,
                _settingsService,
                _themeService,
                _taskbarTracker,
                _flyoutWindow,
                OpenSettings,
                ToggleFloatingMode,
                ExitApplication);

            _trayIconService.PlayPauseRequested += async (_, _) => await _mediaService.TogglePlayPauseAsync();
            _trayIconService.PreviousRequested += async (_, _) => await _mediaService.PreviousAsync();
            _trayIconService.NextRequested += async (_, _) => await _mediaService.NextAsync();
            _trayIconService.ToggleVisibilityRequested += (_, _) => ToggleManualVisibility();
            _trayIconService.SettingsRequested += (_, _) => OpenSettings();
            _trayIconService.ToggleStartupRequested += (_, _) =>
            {
                _settingsService.Update(s => s.StartWithWindows = !s.StartWithWindows);
            };
            _trayIconService.ExitRequested += (_, _) => ExitApplication();

            _mediaService.MediaChanged += (_, media) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _trayIconService.UpdateState(media, _settingsService.Current, _isManuallyHidden);
                });
            };

            _settingsService.SettingsChanged += (_, settings) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    var palette = ResolvePalette(settings);
                    ApplyGlobalFluentResources(palette);
                    _trayIconService.UpdateState(_mediaService.CurrentMedia, settings, _isManuallyHidden);
                    _settingsWindow?.ApplyTheme(palette);
                    _flyoutWindow?.ApplyPalette(palette);
                    _flyoutWindow?.SyncFloatingState(settings, _taskbarTracker.GetFlyoutAnchorDipRect(), _taskbarTracker.GetMonitorWorkAreaDipRect(), palette);
                    _widgetWindow?.RefreshNow();
                });
            };

            _themeService.ThemeChanged += (_, _) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    var palette = ResolvePalette(_settingsService.Current);
                    ApplyGlobalFluentResources(palette);
                    _settingsWindow?.ApplyTheme(palette);
                    _flyoutWindow?.ApplyPalette(palette);
                });
            };

            var initialPalette = ResolvePalette(_settingsService.Current);
            ApplyGlobalFluentResources(initialPalette);
            _trayIconService.UpdateState(_mediaService.CurrentMedia, _settingsService.Current, _isManuallyHidden);

            _widgetWindow.Show();
            _taskbarTracker.Start();
            await _mediaService.InitializeAsync();

            if (_settingsService.Current.IsFloatingMode)
            {
                var p = _taskbarTracker.ComputePlacement(_settingsService.Current);
                _ = p;
                _flyoutWindow.SyncFloatingState(
                    _settingsService.Current,
                    _taskbarTracker.GetFlyoutAnchorDipRect(),
                    _taskbarTracker.GetMonitorWorkAreaDipRect(),
                    ResolvePalette(_settingsService.Current));
            }

            LoggerService.Info($"TaskbarBeat started successfully. Taskbars found: {TaskbarTracker.EnumerateTaskbars().Count}");
        }
        catch (Exception ex)
        {
            LoggerService.Error("Fatal error during startup.", ex);
            MessageBox.Show(
                $"TaskbarBeat başlatılırken hata oluştu:\n{ex.Message}\n\nLog: {LoggerService.GetLogsDirectory()}",
                "TaskbarBeat",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            ExitApplication();
        }
    }

    public static void ApplyGlobalFluentResources(WidgetPalette palette, ResourceDictionary? targetResources = null)
    {
        var resources = targetResources ?? Current?.Resources;
        if (resources is null) return;

        if (palette.IsDark)
        {
            resources["FluentBg"] = Frozen(Color.FromRgb(0x18, 0x18, 0x1B));
            resources["FluentCardBg"] = Frozen(Color.FromRgb(0x23, 0x23, 0x27));
            resources["FluentBorder"] = Frozen(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
            resources["FluentTextPrimary"] = Frozen(Color.FromRgb(0xF5, 0xF5, 0xF7));
            resources["FluentTextSecondary"] = Frozen(Color.FromRgb(0xB0, 0xB0, 0xBA));
            resources["FluentControlBg"] = Frozen(Color.FromRgb(0x2F, 0x2F, 0x35));
            resources["FluentControlHover"] = Frozen(Color.FromRgb(0x3D, 0x3D, 0x46));
            resources["FluentControlTrack"] = Frozen(Color.FromRgb(0x46, 0x46, 0x52));
            resources["FluentPopupBg"] = Frozen(Color.FromRgb(0x26, 0x26, 0x2C));
        }
        else
        {
            resources["FluentBg"] = Frozen(Color.FromRgb(0xF3, 0xF3, 0xF7));
            resources["FluentCardBg"] = Frozen(Color.FromRgb(0xFF, 0xFF, 0xFF));
            resources["FluentBorder"] = Frozen(Color.FromArgb(0x22, 0x00, 0x00, 0x00));
            resources["FluentTextPrimary"] = Frozen(Color.FromRgb(0x14, 0x14, 0x18));
            resources["FluentTextSecondary"] = Frozen(Color.FromRgb(0x5A, 0x5A, 0x66));
            resources["FluentControlBg"] = Frozen(Color.FromRgb(0xEB, 0xEB, 0xF0));
            resources["FluentControlHover"] = Frozen(Color.FromRgb(0xDF, 0xDF, 0xE6));
            resources["FluentControlTrack"] = Frozen(Color.FromRgb(0xD2, 0xD2, 0xDC));
            resources["FluentPopupBg"] = Frozen(Color.FromRgb(0xFA, 0xFA, 0xFC));
        }

        resources["FluentAccent"] = palette.AccentBrush;
        resources["FluentAccentHover"] = palette.AccentHoverBrush;
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private void ToggleFloatingMode()
    {
        if (_settingsService is null || _taskbarTracker is null || _flyoutWindow is null) return;

        bool enableFloating = !_settingsService.Current.IsFloatingMode;
        LoggerService.Info($"Switching floating mode: {enableFloating}");

        _settingsService.Update(s =>
        {
            s.IsFloatingMode = enableFloating;
            if (enableFloating && (!s.FloatingLeft.HasValue || !s.FloatingTop.HasValue))
            {
                var anchor = _taskbarTracker.GetFlyoutAnchorDipRect();
                var work = _taskbarTracker.GetMonitorWorkAreaDipRect();
                s.FloatingLeft = Math.Max(work.Left + 12, anchor.Left);
                s.FloatingTop = Math.Max(work.Top + 12, anchor.Top - 230);
            }
        });
    }

    private WidgetPalette ResolvePalette(AppSettings settings)
    {
        bool isDark = _themeService?.ResolveIsDark(settings.Theme) ?? true;
        var accent = isDark ? ColorExtractor.DefaultDarkAccent : ColorExtractor.DefaultLightAccent;
        if (settings.UseAlbumAccentColor && _mediaService?.CurrentMedia.Thumbnail is { } thumb)
        {
            accent = ColorExtractor.ExtractAccentColor(thumb, isDark);
        }

        return WidgetPalette.Create(isDark, accent);
    }

    private void ToggleManualVisibility()
    {
        _isManuallyHidden = !_isManuallyHidden;
        _widgetWindow?.SetManuallyHidden(_isManuallyHidden);
        if (_isManuallyHidden)
        {
            _flyoutWindow?.HideFlyout();
        }
        else if (_settingsService?.Current.IsFloatingMode == true && _taskbarTracker is not null)
        {
            _flyoutWindow?.SyncFloatingState(
                _settingsService.Current,
                _taskbarTracker.GetFlyoutAnchorDipRect(),
                _taskbarTracker.GetMonitorWorkAreaDipRect(),
                ResolvePalette(_settingsService.Current));
        }

        if (_mediaService is not null && _settingsService is not null)
        {
            _trayIconService?.UpdateState(_mediaService.CurrentMedia, _settingsService.Current, _isManuallyHidden);
        }
    }

    private void OpenSettings()
    {
        if (_settingsService is null || _themeService is null) return;

        try
        {
            if (_settingsWindow is { IsVisible: true })
            {
                _settingsWindow.Activate();
                return;
            }

            var monitors = TaskbarTracker.EnumerateTaskbars();
            var palette = ResolvePalette(_settingsService.Current);
            ApplyGlobalFluentResources(palette);

            _settingsWindow = new SettingsWindow(_settingsService, monitors);
            _settingsWindow.ApplyTheme(palette);
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                _widgetWindow?.SetSettingsPreviewActive(false);
            };

            _widgetWindow?.SetSettingsPreviewActive(true);
            _settingsWindow.Show();
            _settingsWindow.Activate();
        }
        catch (Exception ex)
        {
            _settingsWindow = null;
            _widgetWindow?.SetSettingsPreviewActive(false);
            LoggerService.Error("Failed to open Settings window.", ex);
            MessageBox.Show(
                $"Ayarlar penceresi açılamadı:\n{ex.Message}",
                "TaskbarBeat",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LoggerService.Error("Unhandled UI dispatcher exception.", e.Exception);
        e.Handled = true;
    }

    private void OnCurrentDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        LoggerService.Error("Unhandled AppDomain exception.", e.ExceptionObject as Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LoggerService.Error("Unobserved task exception.", e.Exception);
        e.SetObserved();
    }

    private void ExitApplication()
    {
        LoggerService.Info("TaskbarBeat exiting cleanly.");
        try { _flyoutWindow?.Close(); } catch { }
        try { _settingsWindow?.Close(); } catch { }
        try { _widgetWindow?.Close(); } catch { }
        _trayIconService?.Dispose();
        _taskbarTracker?.Dispose();
        _mediaService?.Dispose();
        _themeService?.Dispose();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayIconService?.Dispose();
        _taskbarTracker?.Dispose();
        _mediaService?.Dispose();
        _themeService?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}

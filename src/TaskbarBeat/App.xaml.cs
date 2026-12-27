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

    private readonly List<WidgetWindow> _widgetWindows = [];
    private Mutex? _singleInstanceMutex;
    private SettingsService? _settingsService;
    private ThemeService? _themeService;
    private MediaService? _mediaService;
    private TaskbarTracker? _taskbarTracker;
    private AudioVisualizerService? _visualizerService;
    private AudioVolumeService? _volumeService;
    private GlobalInputHookService? _inputHookService;
    private TrayIconService? _trayIconService;
    private FlyoutWindow? _flyoutWindow;
    private TrackToastWindow? _trackToastWindow;
    private LockKeysWindow? _lockKeysWindow;
    private SettingsWindow? _settingsWindow;

    private string _lastMonitorSetting = string.Empty;
    private string _lastToastedTrackKey = string.Empty;
    private string? _cachedMediaAccentKey;
    private Color? _cachedMediaAccentColor;
    private bool _isManuallyHidden;
    private bool _settingsPreviewActive;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnCurrentDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        LoggerService.Info("TaskbarBeat v2.1.0 starting...");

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
            _visualizerService = new AudioVisualizerService();
            _volumeService = new AudioVolumeService();
            _inputHookService = new GlobalInputHookService();
            _trayIconService = new TrayIconService();

            _mediaService.SetIgnoredApps(_settingsService.Current.IgnoredApps);

            _flyoutWindow = new FlyoutWindow(
                _mediaService,
                _settingsService,
                _visualizerService,
                _volumeService,
                OpenSettings,
                ToggleFloatingMode);

            _trackToastWindow = new TrackToastWindow(() =>
            {
                if (_mediaService.CurrentMedia.HasSession)
                {
                    _mediaService.FocusActiveApp();
                }
            });

            _lockKeysWindow = new LockKeysWindow();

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

            _inputHookService.LockKeyToggled += (_, args) =>
            {
                if (_settingsService is null || !_settingsService.Current.EnableLockKeysOsd) return;
                var work = GetPrimaryWorkAreaDip();
                _lockKeysWindow?.ShowLockState(args.Key, args.IsOn, _settingsService.Current, ResolvePalette(_settingsService.Current), work);
            };

            _inputHookService.MediaKeyPressed += (_, _) =>
            {
                if (_settingsService is null || !_settingsService.Current.ShowFlyoutOnMediaKeys) return;
                if (_isManuallyHidden) return;
                var anchor = GetPrimaryAnchorDip();
                var work = GetPrimaryWorkAreaDip();
                _flyoutWindow?.ShowTemporarilyForMediaKey(anchor, work, ResolvePalette(_settingsService.Current), _settingsService.Current.FlyoutAutoDismissSeconds);
            };

            _mediaService.MediaChanged += (_, media) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    var settings = _settingsService.Current;
                    _visualizerService.Configure(settings.EnableVisualizer, media.HasSession && media.IsPlaying, settings.VisualizerSensitivity);
                    _trayIconService.UpdateState(media, settings, _isManuallyHidden);
                    _flyoutWindow?.ApplyPalette(ResolveMediaPalette(settings));
                    MaybeShowTrackToast(media, settings);
                });
            };

            _settingsService.SettingsChanged += (_, settings) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _mediaService.SetIgnoredApps(settings.IgnoredApps);
                    _visualizerService.Configure(
                        settings.EnableVisualizer,
                        _mediaService.CurrentMedia.HasSession && _mediaService.CurrentMedia.IsPlaying,
                        settings.VisualizerSensitivity);

                    var stablePalette = ResolveStablePalette(settings);
                    var mediaPalette = ResolveMediaPalette(settings);
                    ApplyGlobalFluentResources(stablePalette);
                    _trayIconService.UpdateState(_mediaService.CurrentMedia, settings, _isManuallyHidden);
                    _settingsWindow?.ApplyTheme(stablePalette);
                    _flyoutWindow?.ApplyPalette(mediaPalette);

                    if (!string.Equals(_lastMonitorSetting, settings.TargetMonitorDevice, StringComparison.OrdinalIgnoreCase))
                    {
                        RebuildWidgetWindows();
                    }

                    _flyoutWindow?.SyncFloatingState(settings, GetPrimaryAnchorDip(), GetPrimaryWorkAreaDip(), mediaPalette);
                    foreach (var w in _widgetWindows) w.RefreshNow();
                });
            };

            _themeService.ThemeChanged += (_, _) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    var stablePalette = ResolveStablePalette(_settingsService.Current);
                    ApplyGlobalFluentResources(stablePalette);
                    _settingsWindow?.ApplyTheme(stablePalette);
                    _flyoutWindow?.ApplyPalette(ResolveMediaPalette(_settingsService.Current));
                });
            };

            var initialPalette = ResolveStablePalette(_settingsService.Current);
            ApplyGlobalFluentResources(initialPalette);
            _trayIconService.UpdateState(_mediaService.CurrentMedia, _settingsService.Current, _isManuallyHidden);

            RebuildWidgetWindows();
            _taskbarTracker.Start();
            _inputHookService.Start();
            await _mediaService.InitializeAsync();

            if (_settingsService.Current.IsFloatingMode)
            {
                _flyoutWindow.SyncFloatingState(
                    _settingsService.Current,
                    GetPrimaryAnchorDip(),
                    GetPrimaryWorkAreaDip(),
                    ResolveMediaPalette(_settingsService.Current));
            }

            LoggerService.Info($"TaskbarBeat v2.1.0 started successfully. Taskbars found: {TaskbarTracker.EnumerateTaskbars().Count}");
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

    private void RebuildWidgetWindows()
    {
        if (_mediaService is null || _settingsService is null || _themeService is null || _taskbarTracker is null || _visualizerService is null || _flyoutWindow is null)
        {
            return;
        }

        foreach (var existing in _widgetWindows)
        {
            try { existing.Close(); } catch { }
        }
        _widgetWindows.Clear();

        _lastMonitorSetting = _settingsService.Current.TargetMonitorDevice;

        if (_lastMonitorSetting == AppSettings.AllMonitorsToken)
        {
            var monitors = TaskbarTracker.EnumerateTaskbars();
            if (monitors.Count == 0)
            {
                CreateAndAddWidget(boundDevice: null);
            }
            else
            {
                foreach (var m in monitors)
                {
                    CreateAndAddWidget(boundDevice: m.DeviceName);
                }
            }
        }
        else
        {
            CreateAndAddWidget(boundDevice: null);
        }
    }

    private void CreateAndAddWidget(string? boundDevice)
    {
        var widget = new WidgetWindow(
            _mediaService!,
            _settingsService!,
            _themeService!,
            _taskbarTracker!,
            _visualizerService!,
            _flyoutWindow!,
            OpenSettings,
            ToggleFloatingMode,
            ExitApplication,
            boundMonitorDevice: boundDevice);

        widget.SetManuallyHidden(_isManuallyHidden);
        widget.SetSettingsPreviewActive(_settingsPreviewActive);
        widget.Show();
        _widgetWindows.Add(widget);
    }

    private void MaybeShowTrackToast(MediaSessionInfo media, AppSettings settings)
    {
        if (!settings.EnableTrackToast || !media.HasSession || !media.HasTitle || !media.IsPlaying)
        {
            return;
        }

        string trackKey = $"{media.SourceAppId}|{media.Title}|{media.Artist}";
        if (string.Equals(trackKey, _lastToastedTrackKey, StringComparison.Ordinal))
        {
            return;
        }

        _lastToastedTrackKey = trackKey;
        if (_flyoutWindow is { IsVisible: true }) return;

        _trackToastWindow?.ShowTrack(media, settings, ResolvePalette(settings), GetPrimaryWorkAreaDip());
    }

    private Rect GetPrimaryAnchorDip()
    {
        if (_widgetWindows.Count > 0 && _widgetWindows[0].LastOwnPlacement.WidthPx > 0)
        {
            return TaskbarTracker.ToAnchorDipRect(_widgetWindows[0].LastOwnPlacement);
        }

        var placement = _taskbarTracker!.ComputePlacement(_settingsService!.Current);
        return TaskbarTracker.ToAnchorDipRect(placement);
    }

    private Rect GetPrimaryWorkAreaDip()
    {
        if (_widgetWindows.Count > 0 && _widgetWindows[0].LastOwnPlacement.MonitorWorkRect.Width > 0)
        {
            return TaskbarTracker.ToWorkAreaDipRect(_widgetWindows[0].LastOwnPlacement);
        }

        var placement = _taskbarTracker!.ComputePlacement(_settingsService!.Current);
        return TaskbarTracker.ToWorkAreaDipRect(placement);
    }

    public static void ApplyGlobalFluentResources(WidgetPalette palette, ResourceDictionary? targetResources = null)
    {
        var resources = targetResources ?? Current?.Resources;
        if (resources is null) return;

        if (palette.IsDark)
        {
            resources["FluentBg"] = Frozen(Color.FromRgb(0x18, 0x18, 0x1B));
            resources["FluentCardBg"] = Frozen(Color.FromArgb(0xCC, 0x24, 0x24, 0x28));
            resources["FluentBorder"] = Frozen(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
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
            resources["FluentCardBg"] = Frozen(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF));
            resources["FluentBorder"] = Frozen(Color.FromArgb(0x20, 0x00, 0x00, 0x00));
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
                var anchor = GetPrimaryAnchorDip();
                var work = GetPrimaryWorkAreaDip();
                s.FloatingLeft = Math.Max(work.Left + 12, anchor.Left);
                s.FloatingTop = Math.Max(work.Top + 12, anchor.Top - 280);
            }
        });
    }

    private WidgetPalette ResolveStablePalette(AppSettings settings)
    {
        bool isDark = _themeService?.ResolveIsDark(settings.Theme) ?? true;
        var accent = ThemeService.ResolveStableAccentColor(settings, isDark);
        return WidgetPalette.Create(isDark, accent);
    }

    private WidgetPalette ResolveMediaPalette(AppSettings settings)
    {
        bool isDark = _themeService?.ResolveIsDark(settings.Theme) ?? true;
        var media = _mediaService?.CurrentMedia ?? MediaSessionInfo.Empty;
        var accent = ThemeService.ResolveMediaAccentColor(
            settings,
            media,
            isDark,
            ref _cachedMediaAccentKey,
            ref _cachedMediaAccentColor);
        return WidgetPalette.Create(isDark, accent);
    }

    private WidgetPalette ResolvePalette(AppSettings settings) => ResolveMediaPalette(settings);

    private void ToggleManualVisibility()
    {
        _isManuallyHidden = !_isManuallyHidden;
        foreach (var w in _widgetWindows) w.SetManuallyHidden(_isManuallyHidden);

        if (_isManuallyHidden)
        {
            _flyoutWindow?.HideFlyout();
        }
        else if (_settingsService?.Current.IsFloatingMode == true)
        {
            _flyoutWindow?.SyncFloatingState(
                _settingsService.Current,
                GetPrimaryAnchorDip(),
                GetPrimaryWorkAreaDip(),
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
            var seenApps = _mediaService?.GetSeenAppNames() ?? Array.Empty<string>();
            var palette = ResolveStablePalette(_settingsService.Current);
            ApplyGlobalFluentResources(palette);

            _settingsWindow = new SettingsWindow(
                _settingsService,
                monitors,
                seenApps,
                previewToast: () =>
                {
                    if (_settingsService is null) return;
                    _trackToastWindow?.ShowTrack(_mediaService!.CurrentMedia, _settingsService.Current, ResolvePalette(_settingsService.Current), GetPrimaryWorkAreaDip());
                },
                previewLockKeys: () =>
                {
                    if (_settingsService is null) return;
                    _lockKeysWindow?.ShowLockState(LockKeyKind.CapsLock, isOn: true, _settingsService.Current, ResolvePalette(_settingsService.Current), GetPrimaryWorkAreaDip());
                });

            _settingsWindow.ApplyTheme(palette);
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                _settingsPreviewActive = false;
                foreach (var w in _widgetWindows) w.SetSettingsPreviewActive(false);
            };

            _settingsPreviewActive = true;
            foreach (var w in _widgetWindows) w.SetSettingsPreviewActive(true);
            _settingsWindow.Show();
            _settingsWindow.Activate();
        }
        catch (Exception ex)
        {
            _settingsWindow = null;
            _settingsPreviewActive = false;
            foreach (var w in _widgetWindows) w.SetSettingsPreviewActive(false);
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
        try { _trackToastWindow?.Close(); } catch { }
        try { _lockKeysWindow?.Close(); } catch { }
        try { _flyoutWindow?.Close(); } catch { }
        try { _settingsWindow?.Close(); } catch { }
        foreach (var w in _widgetWindows) { try { w.Close(); } catch { } }
        _widgetWindows.Clear();

        _inputHookService?.Dispose();
        _visualizerService?.Dispose();
        _volumeService?.Dispose();
        _trayIconService?.Dispose();
        _taskbarTracker?.Dispose();
        _mediaService?.Dispose();
        _themeService?.Dispose();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _inputHookService?.Dispose();
        _visualizerService?.Dispose();
        _volumeService?.Dispose();
        _trayIconService?.Dispose();
        _taskbarTracker?.Dispose();
        _mediaService?.Dispose();
        _themeService?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}

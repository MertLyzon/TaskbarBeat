using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;
using TaskbarBeat.Services;
using TaskbarBeat.Views;

namespace TaskbarBeat;

public partial class App : Application
{
    private readonly List<WidgetWindow> _widgetWindows = [];
    private SingleInstanceService? _singleInstanceService;
    private SettingsService? _settingsService;
    private ThemeService? _themeService;
    private MediaService? _mediaService;
    private TaskbarTracker? _taskbarTracker;
    private AudioVisualizerService? _visualizerService;
    private AudioVolumeService? _volumeService;
    private LyricsService? _lyricsService;
    private SleepTimerService? _sleepTimerService;
    private PlaybackHistoryService? _historyService;
    private AutoUpdateService? _autoUpdateService;
    private GlobalInputHookService? _inputHookService;
    private TrayIconService? _trayIconService;
    private FlyoutWindow? _flyoutWindow;
    private LockKeysWindow? _lockKeysWindow;
    private VolumeOsdWindow? _volumeOsdWindow;
    private SettingsWindow? _settingsWindow;

    private string _lastMonitorSetting = string.Empty;
    private string _lastLyricsTrackKey = string.Empty;
    private IReadOnlyList<LyricLine> _currentLyrics = Array.Empty<LyricLine>();
    private CancellationTokenSource? _lyricsCts;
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
        SessionEnding += (_, _) => { try { _settingsService?.FlushPendingSave(); } catch { } };

        LoggerService.Info("TaskbarBeat v3.1.0 starting...");

        _singleInstanceService = new SingleInstanceService();
        if (!_singleInstanceService.IsPrimaryInstance)
        {
            bool signaled = _singleInstanceService.TrySignalRunningInstance();
            LoggerService.Info(signaled
                ? "Another instance is already running; signaled it to open Settings and exiting."
                : "Another instance is already running; exiting.");
            _singleInstanceService.Dispose();
            _singleInstanceService = null;
            Shutdown();
            return;
        }

        _singleInstanceService.ActivationRequested += (_, _) => Dispatcher.BeginInvoke(OpenSettings);

        try
        {
            _settingsService = new SettingsService();
            _themeService = new ThemeService();
            _singleInstanceService.StartListening();
            _mediaService = new MediaService();
            _taskbarTracker = new TaskbarTracker();
            _visualizerService = new AudioVisualizerService();
            _volumeService = new AudioVolumeService();
            _volumeService.SetVolumeNotificationsEnabled(_settingsService.Current.EnableVolumeOsd);
            _lyricsService = new LyricsService();
            _sleepTimerService = new SleepTimerService();
            _historyService = new PlaybackHistoryService();
            _autoUpdateService = new AutoUpdateService(_settingsService, () => Dispatcher.BeginInvoke(ExitApplication));
            _sleepTimerService.Expired += (_, _) =>
            {
                Dispatcher.BeginInvoke(async () =>
                {
                    if (_mediaService is not null)
                    {
                        LoggerService.Info("Sleep timer expired; pausing active media.");
                        await _mediaService.PauseAsync();
                    }
                });
            };
            _inputHookService = new GlobalInputHookService
            {
                EnableGlobalHotkeys = _settingsService.Current.EnableGlobalHotkeys
            };
            _trayIconService = new TrayIconService();

            _mediaService.SetIgnoredApps(_settingsService.Current.IgnoredApps);

            _flyoutWindow = new FlyoutWindow(
                _mediaService,
                _settingsService,
                _visualizerService,
                _volumeService,
                _sleepTimerService,
                OpenSettings,
                ToggleFloatingMode,
                _historyService,
                ExitApplication);

            _volumeService.MasterVolumeChanged += (_, args) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (_settingsService is null || !_settingsService.Current.EnableVolumeOsd) return;
                    if (_flyoutWindow is { IsVisible: true }) return;
                    GetOrCreateVolumeOsd().ShowVolume(args.VolumePercent, args.IsMuted, _settingsService.Current, ResolveStablePalette(_settingsService.Current), GetPrimaryWorkAreaDip());
                });
            };

            _trayIconService.PlayPauseRequested += async (_, _) => await _mediaService.TogglePlayPauseAsync();
            _trayIconService.PreviousRequested += async (_, _) => await _mediaService.PreviousAsync();
            _trayIconService.NextRequested += async (_, _) => await _mediaService.NextAsync();
            _trayIconService.ToggleVisibilityRequested += (_, _) => ToggleManualVisibility();
            _trayIconService.ToggleTaskbarLyricsRequested += (_, _) =>
            {
                _settingsService.Update(s =>
                {
                    bool enable = !(s.EnableSyncedLyrics && s.ShowLyricsOnTaskbar);
                    s.ShowLyricsOnTaskbar = enable;
                    if (enable) s.EnableSyncedLyrics = true;
                });
            };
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
                GetOrCreateLockKeys().ShowLockState(args.Key, args.IsOn, _settingsService.Current, ResolvePalette(_settingsService.Current), work);
            };

            _inputHookService.MediaKeyPressed += (_, _) =>
            {
                if (_settingsService is null || !_settingsService.Current.ShowFlyoutOnMediaKeys) return;
                if (_isManuallyHidden) return;
                var anchor = GetPrimaryAnchorDip();
                var work = GetPrimaryWorkAreaDip();
                _flyoutWindow?.ShowTemporarilyForMediaKey(anchor, work, ResolveMediaPalette(_settingsService.Current), _settingsService.Current.FlyoutAutoDismissSeconds);
            };

            _inputHookService.GlobalHotkeyTriggered += async (_, action) =>
            {
                if (_settingsService is null || _mediaService is null) return;
                switch (action)
                {
                    case GlobalHotkeyAction.PlayPause: await _mediaService.TogglePlayPauseAsync(); break;
                    case GlobalHotkeyAction.Previous: await _mediaService.PreviousAsync(); break;
                    case GlobalHotkeyAction.Next: await _mediaService.NextAsync(); break;
                    case GlobalHotkeyAction.ToggleFlyout:
                        _flyoutWindow?.ToggleAt(GetPrimaryAnchorDip(), GetPrimaryWorkAreaDip(), ResolveMediaPalette(_settingsService.Current));
                        break;
                    case GlobalHotkeyAction.ToggleFloating:
                        ToggleFloatingMode();
                        break;
                }
            };

            _mediaService.MediaChanged += (_, media) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    var settings = _settingsService.Current;
                    _visualizerService.Configure(settings.EnableVisualizer, media.HasSession && media.IsPlaying, settings.VisualizerSensitivity);
                    _trayIconService.UpdateState(media, settings, _isManuallyHidden);
                    if (settings.EnablePlaybackHistory && media.HasSession && media.HasTitle)
                    {
                        _historyService?.Record(media);
                    }
                    _flyoutWindow?.ApplyPalette(ResolveMediaPalette(settings));
                    MaybeFetchLyrics(media, settings);
                });
            };

            _settingsService.SettingsChanged += (_, settings) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _inputHookService.EnableGlobalHotkeys = settings.EnableGlobalHotkeys;
                    _inputHookService.SetHookActive(settings.EnableLockKeysOsd || settings.ShowFlyoutOnMediaKeys || settings.EnableGlobalHotkeys);
                    _volumeService.SetVolumeNotificationsEnabled(settings.EnableVolumeOsd);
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
                    MaybeFetchLyrics(_mediaService.CurrentMedia, settings);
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

            _taskbarTracker.MonitorsChanged += (_, _) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (_settingsService is null) return;
                    if (_settingsService.Current.TargetMonitorDevice == AppSettings.AllMonitorsToken || _widgetWindows.Count == 0)
                    {
                        if (_settingsService.Current.TargetMonitorDevice == AppSettings.AllMonitorsToken && _widgetWindows.Count > 0)
                        {
                            var liveDevices = TaskbarTracker.EnumerateTaskbars()
                                .Select(m => m.DeviceName)
                                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                                .ToArray();
                            var widgetDevices = _widgetWindows
                                .Select(w => w.BoundMonitorDevice ?? string.Empty)
                                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                                .ToArray();
                            if (liveDevices.Length > 0 && liveDevices.SequenceEqual(widgetDevices, StringComparer.OrdinalIgnoreCase))
                            {
                                foreach (var w in _widgetWindows) w.RefreshNow();
                                return;
                            }
                        }

                        LoggerService.Info("Monitor topology changed; rebuilding taskbar widget windows.");
                        RebuildWidgetWindows();
                    }
                });
            };

            RebuildWidgetWindows();
            _taskbarTracker.Start();
            _inputHookService.SetHookActive(
                _settingsService.Current.EnableLockKeysOsd
                || _settingsService.Current.ShowFlyoutOnMediaKeys
                || _settingsService.Current.EnableGlobalHotkeys);
            await _mediaService.InitializeAsync();
            _autoUpdateService.Start();

            if (_settingsService.Current.IsFloatingMode)
            {
                _flyoutWindow.SyncFloatingState(
                    _settingsService.Current,
                    GetPrimaryAnchorDip(),
                    GetPrimaryWorkAreaDip(),
                    ResolveMediaPalette(_settingsService.Current));
            }

            LoggerService.Info($"TaskbarBeat v3.1.0 started successfully. Taskbars found: {TaskbarTracker.EnumerateTaskbars().Count}");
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
            _sleepTimerService!,
            OpenSettings,
            ToggleFloatingMode,
            ExitApplication,
            boundMonitorDevice: boundDevice);

        widget.SetLyrics(_currentLyrics);
        widget.SetManuallyHidden(_isManuallyHidden);
        widget.SetSettingsPreviewActive(_settingsPreviewActive);
        widget.Show();
        _widgetWindows.Add(widget);
    }

    internal static void SafeCancelAndClear(ref CancellationTokenSource? field)
    {
        var previous = Interlocked.Exchange(ref field, null);
        if (previous is null) return;
        try
        {
            previous.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed after task completion.
        }
    }

    internal static void SafeReleaseAndDispose(ref CancellationTokenSource? field, CancellationTokenSource cts)
    {
        Interlocked.CompareExchange(ref field, null, cts);
        try
        {
            cts.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }
    }

    private void MaybeFetchLyrics(MediaSessionInfo media, AppSettings settings)
    {
        if (!settings.EnableSyncedLyrics || !media.HasSession || !media.HasTitle)
        {
            SafeCancelAndClear(ref _lyricsCts);
            _lastLyricsTrackKey = string.Empty;

            if (_currentLyrics.Count > 0)
            {
                _currentLyrics = Array.Empty<LyricLine>();
                _flyoutWindow?.SetLyrics(_currentLyrics);
                foreach (var w in _widgetWindows) w.SetLyrics(_currentLyrics);
            }
            return;
        }

        string trackKey = $"{media.SourceAppId}|{media.Title}|{media.Artist}";
        if (string.Equals(trackKey, _lastLyricsTrackKey, StringComparison.Ordinal))
        {
            return;
        }

        _lastLyricsTrackKey = trackKey;
        SafeCancelAndClear(ref _lyricsCts);
        var cts = new CancellationTokenSource();
        CancellationToken token = cts.Token;
        Volatile.Write(ref _lyricsCts, cts);

        if (_currentLyrics.Count > 0)
        {
            _currentLyrics = Array.Empty<LyricLine>();
            _flyoutWindow?.SetLyrics(_currentLyrics);
            foreach (var w in _widgetWindows) w.SetLyrics(_currentLyrics);
        }

        _ = Task.Run(async () =>
        {
            try
            {
                if (token.IsCancellationRequested) return;
                var lines = await _lyricsService!.GetLyricsAsync(media, token);
                if (token.IsCancellationRequested) return;
                await Dispatcher.BeginInvoke(() =>
                {
                    if (token.IsCancellationRequested || !string.Equals(trackKey, _lastLyricsTrackKey, StringComparison.Ordinal)) return;
                    _currentLyrics = lines;
                    _flyoutWindow?.SetLyrics(lines);
                    foreach (var w in _widgetWindows) w.SetLyrics(lines);
                });
            }
            catch (OperationCanceledException)
            {
                // Track changed or lyrics disabled mid-request.
            }
            catch (Exception ex)
            {
                LoggerService.Warn($"Lyrics fetch failed: {ex.Message}");
            }
            finally
            {
                SafeReleaseAndDispose(ref _lyricsCts, cts);
            }
        });
    }

    private LockKeysWindow GetOrCreateLockKeys()
    {
        return _lockKeysWindow ??= new LockKeysWindow();
    }

    private VolumeOsdWindow GetOrCreateVolumeOsd()
    {
        return _volumeOsdWindow ??= new VolumeOsdWindow();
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

        var elev = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        if (palette.IsDark)
        {
            elev.GradientStops.Add(new GradientStop(Color.FromArgb(0x36, 0xFF, 0xFF, 0xFF), 0.0));
            elev.GradientStops.Add(new GradientStop(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF), 1.0));
        }
        else
        {
            elev.GradientStops.Add(new GradientStop(Color.FromArgb(0x18, 0x00, 0x00, 0x00), 0.0));
            elev.GradientStops.Add(new GradientStop(Color.FromArgb(0x28, 0x00, 0x00, 0x00), 1.0));
        }
        elev.Freeze();
        resources["FluentElevationBorder"] = elev;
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

    private static void BringSettingsWindowToFront(SettingsWindow window)
    {
        window.ShowInTaskbar = true;
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }
        if (!window.IsVisible)
        {
            window.Show();
        }

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
            NativeMethods.SetForegroundWindow(hwnd);
        }

        bool prevTopmost = window.Topmost;
        window.Topmost = true;
        window.Activate();
        window.Topmost = prevTopmost;
        window.Focus();
    }

    private void OpenSettings()
    {
        if (_settingsService is null || _themeService is null) return;

        try
        {
            if (_settingsWindow is not null)
            {
                BringSettingsWindowToFront(_settingsWindow);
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
                previewLockKeys: () =>
                {
                    if (_settingsService is null) return;
                    GetOrCreateLockKeys().ShowLockState(LockKeyKind.CapsLock, isOn: true, _settingsService.Current, ResolveStablePalette(_settingsService.Current), GetPrimaryWorkAreaDip());
                },
                previewVolumeOsd: () =>
                {
                    if (_settingsService is null) return;
                    var (pct, muted, _) = _volumeService!.ReadVolume();
                    GetOrCreateVolumeOsd().ShowVolume(pct > 0 ? pct : 65, muted, _settingsService.Current, ResolveStablePalette(_settingsService.Current), GetPrimaryWorkAreaDip());
                },
                taskbarTracker: _taskbarTracker,
                historyService: _historyService,
                nowPlayingSummary: _mediaService?.CurrentMedia is { HasSession: true, HasTitle: true } m
                    ? (string.IsNullOrWhiteSpace(m.Artist) ? m.Title : $"{m.Title} — {m.Artist}")
                    : null,
                autoUpdateService: _autoUpdateService);

            _settingsWindow.ApplyTheme(palette);
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                _settingsPreviewActive = false;
                foreach (var w in _widgetWindows) w.SetSettingsPreviewActive(false);
                GC.Collect(1, GCCollectionMode.Optimized);
            };

            _settingsPreviewActive = true;
            foreach (var w in _widgetWindows) w.SetSettingsPreviewActive(true);
            BringSettingsWindowToFront(_settingsWindow);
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
        try { _settingsService?.FlushPendingSave(); } catch { }
        try { _lockKeysWindow?.Close(); } catch { }
        try { _volumeOsdWindow?.Close(); } catch { }
        try { _flyoutWindow?.Close(); } catch { }
        try { _settingsWindow?.Close(); } catch { }
        foreach (var w in _widgetWindows) { try { w.Close(); } catch { } }
        _widgetWindows.Clear();

        SafeCancelAndClear(ref _lyricsCts);
        _autoUpdateService?.Dispose();
        _autoUpdateService = null;
        _sleepTimerService?.Dispose();
        _inputHookService?.Dispose();
        _visualizerService?.Dispose();
        _volumeService?.Dispose();
        _trayIconService?.Dispose();
        _taskbarTracker?.Dispose();
        _mediaService?.Dispose();
        _themeService?.Dispose();
        _singleInstanceService?.Dispose();
        _singleInstanceService = null;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SafeCancelAndClear(ref _lyricsCts);
        _autoUpdateService?.Dispose();
        _autoUpdateService = null;
        _sleepTimerService?.Dispose();
        _inputHookService?.Dispose();
        _visualizerService?.Dispose();
        _volumeService?.Dispose();
        _trayIconService?.Dispose();
        _taskbarTracker?.Dispose();
        _mediaService?.Dispose();
        _themeService?.Dispose();
        _singleInstanceService?.Dispose();
        _singleInstanceService = null;
        base.OnExit(e);
    }
}

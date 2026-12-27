using System.Windows;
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

        _singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            Shutdown();
            return;
        }

        _settingsService = new SettingsService();
        _themeService = new ThemeService();
        _mediaService = new MediaService();
        _taskbarTracker = new TaskbarTracker();
        _trayIconService = new TrayIconService();

        _flyoutWindow = new FlyoutWindow(_mediaService, _settingsService, OpenSettings);
        _widgetWindow = new WidgetWindow(
            _mediaService,
            _settingsService,
            _themeService,
            _taskbarTracker,
            _flyoutWindow,
            OpenSettings,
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
                _trayIconService.UpdateState(_mediaService.CurrentMedia, settings, _isManuallyHidden);
                _settingsWindow?.ApplyTheme(ResolvePalette(settings));
            });
        };

        _themeService.ThemeChanged += (_, _) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _settingsWindow?.ApplyTheme(ResolvePalette(_settingsService.Current));
            });
        };

        _trayIconService.UpdateState(_mediaService.CurrentMedia, _settingsService.Current, _isManuallyHidden);

        _widgetWindow.Show();
        _taskbarTracker.Start();
        await _mediaService.InitializeAsync();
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

        if (_mediaService is not null && _settingsService is not null)
        {
            _trayIconService?.UpdateState(_mediaService.CurrentMedia, _settingsService.Current, _isManuallyHidden);
        }
    }

    private void OpenSettings()
    {
        if (_settingsService is null || _themeService is null) return;

        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settingsService);
        _settingsWindow.ApplyTheme(ResolvePalette(_settingsService.Current));
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ExitApplication()
    {
        _flyoutWindow?.Close();
        _settingsWindow?.Close();
        _widgetWindow?.Close();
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

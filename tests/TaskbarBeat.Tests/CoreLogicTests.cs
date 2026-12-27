using System.IO;
using System.Windows;
using System.Windows.Media;
using TaskbarBeat.Models;
using TaskbarBeat.Services;
using TaskbarBeat.Views;
using Xunit;

namespace TaskbarBeat.Tests;

public sealed class CoreLogicTests
{
    private static readonly object WpfInitLock = new();

    private static void RunOnSta(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                EnsureWpfResources();
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured is not null)
        {
            throw new Xunit.Sdk.XunitException($"STA UI test failed: {captured}");
        }
    }

    private static void EnsureWpfResources()
    {
        lock (WpfInitLock)
        {
            if (Application.Current is null)
            {
                _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            }

            var resources = Application.Current!.Resources;
            if (!resources.Contains("FluentBg"))
            {
                resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/TaskbarBeat;component/Themes/FluentControls.xaml", UriKind.Absolute)
                });
            }

            if (!resources.Contains("FlyoutIconButton"))
            {
                resources["FlyoutIconButton"] = new Style(typeof(System.Windows.Controls.Button));
            }
            if (!resources.Contains("WidgetIconButton"))
            {
                resources["WidgetIconButton"] = new Style(typeof(System.Windows.Controls.Button));
            }
        }
    }

    [Theory]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("Chrome", "Chrome")]
    [InlineData("MSEdge", "Microsoft Edge")]
    [InlineData("Mozilla.Firefox_308046B0AF4A39CB", "Firefox")]
    [InlineData("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App", "Apple Music")]
    [InlineData("VideoLAN.VLC", "VLC")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Media Player")]
    [InlineData("SomeVendor.MyCoolPlayer_12345!App", "MyCoolPlayer")]
    [InlineData("", "Media")]
    public void AppNameResolver_MapsKnownAndUnknownIds(string input, string expected)
    {
        Assert.Equal(expected, AppNameResolver.GetDisplayName(input));
    }

    [Fact]
    public void TimelineCalculator_InterpolatesWhenPlaying()
    {
        var updated = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        var now = updated.AddSeconds(15);

        var snapshot = TimelineCalculator.Compute(
            position: TimeSpan.FromSeconds(30),
            startTime: TimeSpan.Zero,
            endTime: TimeSpan.FromSeconds(180),
            lastUpdatedTime: updated,
            isPlaying: true,
            playbackRate: 1.0,
            now: now);

        Assert.True(snapshot.HasValidTimeline);
        Assert.Equal(TimeSpan.FromSeconds(45), snapshot.Elapsed);
        Assert.Equal(0.25, snapshot.Progress, precision: 4);
        Assert.Equal("0:45", snapshot.ElapsedText);
        Assert.Equal("3:00", snapshot.DurationText);
    }

    [Fact]
    public void TimelineCalculator_FreezesWhenPaused()
    {
        var updated = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        var now = updated.AddSeconds(60);

        var snapshot = TimelineCalculator.Compute(
            position: TimeSpan.FromSeconds(90),
            startTime: TimeSpan.Zero,
            endTime: TimeSpan.FromSeconds(180),
            lastUpdatedTime: updated,
            isPlaying: false,
            playbackRate: 1.0,
            now: now);

        Assert.Equal(TimeSpan.FromSeconds(90), snapshot.Elapsed);
        Assert.Equal(0.5, snapshot.Progress, precision: 4);
        Assert.Equal("1:30", snapshot.ElapsedText);
    }

    [Fact]
    public void TimelineCalculator_ClampsAtEndTime()
    {
        var updated = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        var now = updated.AddMinutes(10);

        var snapshot = TimelineCalculator.Compute(
            position: TimeSpan.FromSeconds(100),
            startTime: TimeSpan.Zero,
            endTime: TimeSpan.FromSeconds(120),
            lastUpdatedTime: updated,
            isPlaying: true,
            playbackRate: 1.0,
            now: now);

        Assert.Equal(TimeSpan.FromSeconds(120), snapshot.Elapsed);
        Assert.Equal(1.0, snapshot.Progress, precision: 4);
    }

    [Fact]
    public void TimelineCalculator_HandlesLivestreamOrMissingDuration()
    {
        var now = DateTimeOffset.UtcNow;
        var snapshot = TimelineCalculator.Compute(
            position: TimeSpan.FromSeconds(5),
            startTime: TimeSpan.Zero,
            endTime: TimeSpan.Zero,
            lastUpdatedTime: now,
            isPlaying: true,
            playbackRate: 1.0,
            now: now);

        Assert.False(snapshot.HasValidTimeline);
        Assert.Equal(0.0, snapshot.Progress);
    }

    [Fact]
    public void TimelineCalculator_FormatsHoursCorrectly()
    {
        Assert.Equal("1:05:09", TimelineCalculator.FormatDuration(new TimeSpan(1, 5, 9)));
        Assert.Equal("3:07", TimelineCalculator.FormatDuration(new TimeSpan(0, 3, 7)));
    }

    [Fact]
    public void ColorExtractor_FindsVibrantDominantColor()
    {
        const int w = 8;
        const int h = 8;
        byte[] bgra = new byte[w * h * 4];

        for (int i = 0; i < w * h; i++)
        {
            int idx = i * 4;
            if (i < 10)
            {
                bgra[idx] = 20;
                bgra[idx + 1] = 20;
                bgra[idx + 2] = 20;
                bgra[idx + 3] = 255;
            }
            else
            {
                bgra[idx] = 235;
                bgra[idx + 1] = 90;
                bgra[idx + 2] = 25;
                bgra[idx + 3] = 255;
            }
        }

        Color extractedDark = ColorExtractor.ExtractAccentFromBgra32(bgra, w, h, isDarkTheme: true);
        Color extractedLight = ColorExtractor.ExtractAccentFromBgra32(bgra, w, h, isDarkTheme: false);

        Assert.True(extractedDark.B > extractedDark.R);
        Assert.True(extractedLight.B > extractedLight.R);

        ColorExtractor.RgbToHsl(extractedDark.R, extractedDark.G, extractedDark.B, out _, out _, out double darkL);
        ColorExtractor.RgbToHsl(extractedLight.R, extractedLight.G, extractedLight.B, out _, out _, out double lightL);
        Assert.True(darkL > lightL);
    }

    [Fact]
    public void ColorExtractor_FallsBackOnMonochromeImage()
    {
        const int w = 4;
        const int h = 4;
        byte[] bgra = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            int idx = i * 4;
            bgra[idx] = 128;
            bgra[idx + 1] = 128;
            bgra[idx + 2] = 128;
            bgra[idx + 3] = 255;
        }

        Color extracted = ColorExtractor.ExtractAccentFromBgra32(bgra, w, h, isDarkTheme: true);
        Assert.Equal(ColorExtractor.DefaultDarkAccent, extracted);
    }

    [Fact]
    public void SettingsService_RoundTripsAndClampsAllV11Values()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_Tests_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            var service = new SettingsService(filePath);
            Assert.Equal(ControlDisplayMode.OnHover, service.Current.ControlMode);
            Assert.Equal(IdleBehavior.AutoHide, service.Current.IdleMode);
            Assert.Equal(5, service.Current.AutoHideDelaySeconds);
            Assert.False(service.Current.IsFloatingMode);
            Assert.True(File.Exists(filePath));

            var custom = new AppSettings
            {
                ControlMode = ControlDisplayMode.AlwaysVisible,
                IdleMode = IdleBehavior.ShowPaused,
                Theme = ThemePreference.Light,
                Language = AppLanguage.English,
                TargetMonitorDevice = @"\\.\DISPLAY2",
                AutoHideDelaySeconds = 120, // clamps to 60
                IsFloatingMode = true,
                FloatingLeft = 2620,
                FloatingTop = 320,
                FloatingOpacity = 0.2, // clamps to 0.60
                WidgetWidth = 999,     // clamps to 380
                LeftOffsetPx = -50,    // clamps to 0
                VerticalOffsetPx = 20, // clamps to 8
                UseAlbumAccentColor = false,
                ShowProgressBar = false,
                ScrollLongText = false,
                HideInFullscreen = false
            };

            service.Save(custom);

            var reloaded = new SettingsService(filePath);
            Assert.Equal(ControlDisplayMode.AlwaysVisible, reloaded.Current.ControlMode);
            Assert.Equal(IdleBehavior.ShowPaused, reloaded.Current.IdleMode);
            Assert.Equal(ThemePreference.Light, reloaded.Current.Theme);
            Assert.Equal(AppLanguage.English, reloaded.Current.Language);
            Assert.Equal(@"\\.\DISPLAY2", reloaded.Current.TargetMonitorDevice);
            Assert.Equal(60, reloaded.Current.AutoHideDelaySeconds);
            Assert.True(reloaded.Current.IsFloatingMode);
            Assert.Equal(2620, reloaded.Current.FloatingLeft);
            Assert.Equal(320, reloaded.Current.FloatingTop);
            Assert.Equal(0.60, reloaded.Current.FloatingOpacity, precision: 2);
            Assert.Equal(380, reloaded.Current.WidgetWidth);
            Assert.Equal(0, reloaded.Current.LeftOffsetPx);
            Assert.Equal(8, reloaded.Current.VerticalOffsetPx);
            Assert.False(reloaded.Current.UseAlbumAccentColor);
            Assert.False(reloaded.Current.ShowProgressBar);
            Assert.False(reloaded.Current.ScrollLongText);
            Assert.False(reloaded.Current.HideInFullscreen);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void SettingsService_LoadsLegacyV10JsonGracefully()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_Legacy_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(filePath, """
                {
                  "ControlMode": "OnHover",
                  "IdleMode": "AutoHide",
                  "Theme": "Auto",
                  "Language": "Turkish",
                  "WidgetWidth": 260,
                  "LeftOffsetPx": 16,
                  "VerticalOffsetPx": 0
                }
                """);

            var loaded = new SettingsService(filePath);
            Assert.Equal(260, loaded.Current.WidgetWidth);
            Assert.Equal(16, loaded.Current.LeftOffsetPx);
            Assert.Equal(string.Empty, loaded.Current.TargetMonitorDevice);
            Assert.Equal(5, loaded.Current.AutoHideDelaySeconds);
            Assert.False(loaded.Current.IsFloatingMode);
            Assert.Null(loaded.Current.FloatingLeft);
            Assert.Equal(0.96, loaded.Current.FloatingOpacity, precision: 2);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void TaskbarTracker_EnumeratesAtLeastOneTaskbar()
    {
        var taskbars = TaskbarTracker.EnumerateTaskbars();
        Assert.NotEmpty(taskbars);
        Assert.Contains(taskbars, t => t.IsPrimary);
        Assert.All(taskbars, t =>
        {
            Assert.True(t.DpiScale > 0);
            Assert.True(t.MonitorRect.Width > 0);
            Assert.True(t.MonitorRect.Height > 0);
        });
    }

    [Fact]
    public void SettingsWindow_ShowsAndLayoutsTemplatesWithoutCrashing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_UiTest_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                var settings = new SettingsService(filePath);
                var monitors = TaskbarTracker.EnumerateTaskbars();
                var window = new SettingsWindow(settings, monitors)
                {
                    ShowActivated = false,
                    Opacity = 0,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000
                };
                window.ApplyTheme(WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent));
                window.Show();
                window.UpdateLayout();
                window.ApplyTheme(WidgetPalette.Create(isDark: false, ColorExtractor.DefaultLightAccent));
                window.UpdateLayout();
                window.Close();
            });
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void FlyoutWindow_ShowsAndLayoutsTemplatesWithoutCrashing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_FlyoutTest_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, () => { }, () => { })
                {
                    ShowActivated = false,
                    Opacity = 0,
                    Left = -20000,
                    Top = -20000
                };
                var darkPalette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);
                flyout.ApplyPalette(darkPalette);
                flyout.Show();
                flyout.UpdateLayout();
                flyout.Close();
            });
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}

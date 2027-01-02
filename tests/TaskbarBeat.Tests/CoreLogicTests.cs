using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
    public void TimelineCalculator_RejectsWinRt1601EpochAndDoesNotJumpToEnd()
    {
        var winRtZero = new DateTimeOffset(1601, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 12, 27, 16, 0, 0, TimeSpan.Zero);

        Assert.False(TimelineCalculator.IsValidTimestamp(winRtZero, now));

        var snapshot = TimelineCalculator.Compute(
            position: TimeSpan.FromSeconds(42),
            startTime: TimeSpan.Zero,
            endTime: TimeSpan.FromSeconds(240),
            lastUpdatedTime: winRtZero,
            isPlaying: true,
            playbackRate: 1.0,
            now: now);

        Assert.True(snapshot.HasValidTimeline);
        Assert.Equal(TimeSpan.FromSeconds(42), snapshot.Elapsed);
        Assert.Equal("0:42", snapshot.ElapsedText);
    }

    [Fact]
    public void TimelineCalculator_RejectsFutureAndStaleTimestamps()
    {
        var now = new DateTimeOffset(2026, 12, 27, 16, 0, 0, TimeSpan.Zero);

        Assert.False(TimelineCalculator.IsValidTimestamp(now.AddSeconds(30), now));
        Assert.False(TimelineCalculator.IsValidTimestamp(now.AddHours(-24), now));
        Assert.True(TimelineCalculator.IsValidTimestamp(now.AddSeconds(-2), now));

        var futureSnap = TimelineCalculator.Compute(
            TimeSpan.FromSeconds(50), TimeSpan.Zero, TimeSpan.FromSeconds(200),
            now.AddSeconds(30), isPlaying: true, playbackRate: 1.0, now: now);
        Assert.Equal(TimeSpan.FromSeconds(50), futureSnap.Elapsed);

        var staleSnap = TimelineCalculator.Compute(
            TimeSpan.FromSeconds(50), TimeSpan.Zero, TimeSpan.FromSeconds(200),
            now.AddHours(-24), isPlaying: true, playbackRate: 1.0, now: now);
        Assert.Equal(TimeSpan.FromSeconds(50), staleSnap.Elapsed);
    }

    [Fact]
    public void TimelineCalculator_ComputeSeekTargetAndRelativeSkip_ClampsAccurately()
    {
        var start = TimeSpan.Zero;
        var end = TimeSpan.FromSeconds(200);

        Assert.Equal(TimeSpan.Zero, TimelineCalculator.ComputeSeekTarget(start, end, -0.5));
        Assert.Equal(TimeSpan.FromSeconds(100), TimelineCalculator.ComputeSeekTarget(start, end, 0.5));
        Assert.Equal(end, TimelineCalculator.ComputeSeekTarget(start, end, 1.5));

        Assert.Equal(TimeSpan.Zero, TimelineCalculator.ComputeRelativeSkip(TimeSpan.FromSeconds(4), start, end, TimeSpan.FromSeconds(-10)));
        Assert.Equal(TimeSpan.FromSeconds(110), TimelineCalculator.ComputeRelativeSkip(TimeSpan.FromSeconds(100), start, end, TimeSpan.FromSeconds(10)));
        Assert.Equal(end, TimelineCalculator.ComputeRelativeSkip(TimeSpan.FromSeconds(196), start, end, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void SeekReconciliationGuard_IgnoresStalePreSeekAndAcceptsSettledPosition()
    {
        var guard = new SeekReconciliationGuard(
            settleWindow: TimeSpan.FromMilliseconds(1000),
            matchTolerance: TimeSpan.FromSeconds(3));

        var t0 = new DateTimeOffset(2026, 12, 27, 16, 0, 0, TimeSpan.Zero);
        guard.BeginSeek(TimeSpan.FromSeconds(120), t0);

        // Stale SMTC tick 200ms later still reports old position 30s -> must return optimistic 120s
        var (pos1, _, usedOpt1) = guard.Reconcile(TimeSpan.FromSeconds(30), t0.AddMilliseconds(200), t0.AddMilliseconds(200));
        Assert.True(usedOpt1);
        Assert.Equal(TimeSpan.FromSeconds(120), pos1);

        // Player catches up to 121s -> lock clears and reports actual position
        var (pos2, _, usedOpt2) = guard.Reconcile(TimeSpan.FromSeconds(121), t0.AddMilliseconds(500), t0.AddMilliseconds(500));
        Assert.False(usedOpt2);
        Assert.Equal(TimeSpan.FromSeconds(121), pos2);

        // New seek that never catches up -> after settle window expires, accepts incoming reported position
        guard.BeginSeek(TimeSpan.FromSeconds(150), t0.AddSeconds(2));
        var (pos3, _, usedOpt3) = guard.Reconcile(TimeSpan.FromSeconds(60), t0.AddSeconds(4), t0.AddSeconds(4));
        Assert.False(usedOpt3);
        Assert.Equal(TimeSpan.FromSeconds(60), pos3);
    }

    [Fact]
    public void ThemeService_ColorStability_SystemAndFixedNeverDriftAcrossTracks()
    {
        var redThumb = CreateSolidBitmap(220, 40, 40);
        var blueThumb = CreateSolidBitmap(30, 80, 230);

        var trackA = MediaSessionInfo.Empty with { HasSession = true, SourceAppId = "Spotify", Title = "Song A", Thumbnail = redThumb };
        var trackB = MediaSessionInfo.Empty with { HasSession = true, SourceAppId = "Chrome", Title = "Video B", Thumbnail = blueThumb };
        var trackNull = MediaSessionInfo.Empty with { HasSession = true, SourceAppId = "Chrome", Title = "Video B", Thumbnail = null };

        foreach (var mode in new[] { AccentColorMode.System, AccentColorMode.Fixed })
        {
            var settings = new AppSettings { AccentMode = mode, CustomAccentHex = "#0078D4" };
            string? key = null;
            Color? cached = null;

            Color cA = ThemeService.ResolveMediaAccentColor(settings, trackA, isDark: true, ref key, ref cached);
            Color cB = ThemeService.ResolveMediaAccentColor(settings, trackB, isDark: true, ref key, ref cached);
            Color cNull = ThemeService.ResolveMediaAccentColor(settings, trackNull, isDark: true, ref key, ref cached);

            Assert.Equal(cA, cB);
            Assert.Equal(cA, cNull);
        }
    }

    [Fact]
    public void ThemeService_AlbumArtMode_CachesPerTrackAndRetainsColorOnTransientNullThumbnail()
    {
        var redThumb = CreateSolidBitmap(220, 40, 40);
        var settings = new AppSettings { AccentMode = AccentColorMode.AlbumArt };

        var trackWithArt = MediaSessionInfo.Empty with { HasSession = true, SourceAppId = "Spotify", Title = "Song A", Thumbnail = redThumb };
        var trackTransientNull = trackWithArt with { Thumbnail = null };

        string? key = null;
        Color? cached = null;

        Color first = ThemeService.ResolveMediaAccentColor(settings, trackWithArt, isDark: true, ref key, ref cached);
        Color second = ThemeService.ResolveMediaAccentColor(settings, trackTransientNull, isDark: true, ref key, ref cached);

        Assert.Equal(first, second);
        Assert.True(first.R > first.G && first.R > first.B);
    }

    private static BitmapSource CreateSolidBitmap(byte r, byte g, byte b)
    {
        const int size = 16;
        byte[] bgra = new byte[size * size * 4];
        for (int i = 0; i < size * size; i++)
        {
            int idx = i * 4;
            bgra[idx] = b;
            bgra[idx + 1] = g;
            bgra[idx + 2] = r;
            bgra[idx + 3] = 255;
        }

        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, bgra, size * 4);
        bmp.Freeze();
        return bmp;
    }

    [Fact]
    public void SpectrumAnalyzer_ProducesZeroForSilenceAndNonZeroForTone()
    {
        float[] silence = new float[SpectrumAnalyzer.FftSize];
        float[] bands = new float[SpectrumAnalyzer.DefaultBandCount];
        float[] prev = new float[SpectrumAnalyzer.DefaultBandCount];

        SpectrumAnalyzer.ComputeBands(silence, bands, prev, sensitivity: 1.25);
        Assert.All(bands, b => Assert.Equal(0f, b));

        // Generate 440Hz-like test sine wave across 256 samples
        float[] tone = new float[SpectrumAnalyzer.FftSize];
        for (int i = 0; i < tone.Length; i++)
        {
            tone[i] = (float)Math.Sin(2.0 * Math.PI * 12.0 * i / tone.Length);
        }

        SpectrumAnalyzer.ComputeBands(tone, bands, prev, sensitivity: 1.5);
        Assert.Contains(bands, b => b > 0.1f);
        Assert.All(bands, b => Assert.InRange(b, 0f, 1f));
    }

    [Theory]
    [InlineData(OsdPosition.TopLeft, 16, 16)]
    [InlineData(OsdPosition.TopCenter, 860, 16)]
    [InlineData(OsdPosition.TopRight, 1704, 16)]
    [InlineData(OsdPosition.BottomLeft, 16, 974)]
    [InlineData(OsdPosition.BottomCenter, 860, 974)]
    [InlineData(OsdPosition.BottomRight, 1704, 974)]
    public void TaskbarTracker_ComputesOsdPositionsAccurately(OsdPosition pos, double expectedX, double expectedY)
    {
        var work = new Rect(0, 0, 1920, 1040);
        var pt = TaskbarTracker.ComputeOsdPosition(pos, widthDip: 200, heightDip: 50, workAreaDip: work, margin: 16);
        Assert.Equal(expectedX, pt.X);
        Assert.Equal(expectedY, pt.Y);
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
    public void SettingsService_RoundTripsAndClampsAllV20Values()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_Tests_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            var service = new SettingsService(filePath);
            Assert.True(service.Current.EnableVisualizer);
            Assert.True(service.Current.EnableLockKeysOsd);
            Assert.True(service.Current.ShowFlyoutOnMediaKeys);

            var custom = new AppSettings
            {
                TargetMonitorDevice = AppSettings.AllMonitorsToken,
                Alignment = TaskbarAlignment.Right,
                AutoHideDelaySeconds = 120,
                IsFloatingMode = true,
                FloatingLeft = 2620,
                FloatingTop = 320,
                FloatingOpacity = 0.2,
                FlyoutAutoDismissSeconds = 99,
                ShowVolumeSlider = false,
                ShowShuffleRepeat = false,
                EnableVisualizer = true,
                VisualizerMode = VisualizerStyle.Mirror,
                VisualizerSensitivity = 9.0,
                EnableLockKeysOsd = false,
                LockKeysPosition = OsdPosition.TopCenter,
                IgnoredApps = ["Chrome", "Microsoft Edge"],
                WidgetWidth = 999,
                LeftOffsetPx = -50,
                VerticalOffsetPx = 20
            };

            service.Save(custom);

            var reloaded = new SettingsService(filePath);
            Assert.Equal(AppSettings.AllMonitorsToken, reloaded.Current.TargetMonitorDevice);
            Assert.Equal(TaskbarAlignment.Right, reloaded.Current.Alignment);
            Assert.Equal(60, reloaded.Current.AutoHideDelaySeconds);
            Assert.Equal(0.60, reloaded.Current.FloatingOpacity, precision: 2);
            Assert.Equal(15, reloaded.Current.FlyoutAutoDismissSeconds);
            Assert.Equal(VisualizerStyle.Mirror, reloaded.Current.VisualizerMode);
            Assert.Equal(3.0, reloaded.Current.VisualizerSensitivity, precision: 2);
            Assert.Equal(OsdPosition.TopCenter, reloaded.Current.LockKeysPosition);
            Assert.Equal(["Chrome", "Microsoft Edge"], reloaded.Current.IgnoredApps);
            Assert.Equal(380, reloaded.Current.WidgetWidth);
            Assert.Equal(0, reloaded.Current.LeftOffsetPx);
            Assert.Equal(8, reloaded.Current.VerticalOffsetPx);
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
            Assert.Equal(TaskbarAlignment.Left, loaded.Current.Alignment);
            Assert.True(loaded.Current.EnableVisualizer);
            Assert.True(loaded.Current.EnableLockKeysOsd);
            Assert.Empty(loaded.Current.IgnoredApps);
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
    public void LrcParser_ParsesSingleAndMultiTimestampLines()
    {
        const string lrc = """
            [ar:Test Artist]
            [ti:Test Track]
            [00:05.50]First line
            [00:12.00][01:02.250]Chorus line
            [00:18]Third line
            """;

        var lines = LrcParser.Parse(lrc);
        Assert.Equal(4, lines.Count);
        Assert.Equal("First line", lines[0].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(5500), lines[0].Timestamp);
        Assert.Equal("Chorus line", lines[1].Text);
        Assert.Equal(TimeSpan.FromSeconds(12), lines[1].Timestamp);
        Assert.Equal("Third line", lines[2].Text);
        Assert.Equal(TimeSpan.FromSeconds(18), lines[2].Timestamp);
        Assert.Equal("Chorus line", lines[3].Text);
        Assert.Equal(new TimeSpan(0, 0, 1, 2, 250), lines[3].Timestamp);
    }

    [Fact]
    public void LrcParser_GetWindowAt_TracksPreviousCurrentNextAccurately()
    {
        var lines = LrcParser.Parse("""
            [00:10.00]Line 1
            [00:20.00]Line 2
            [00:30.00]Line 3
            """);

        var before = LrcParser.GetWindowAt(lines, TimeSpan.FromSeconds(3));
        Assert.True(before.HasSyncedLyrics);
        Assert.Equal(string.Empty, before.CurrentLine);
        Assert.Equal("Line 1", before.NextLine);

        var mid = LrcParser.GetWindowAt(lines, TimeSpan.FromSeconds(22));
        Assert.Equal("Line 1", mid.PreviousLine);
        Assert.Equal("Line 2", mid.CurrentLine);
        Assert.Equal("Line 3", mid.NextLine);

        var end = LrcParser.GetWindowAt(lines, TimeSpan.FromSeconds(50));
        Assert.Equal("Line 2", end.PreviousLine);
        Assert.Equal("Line 3", end.CurrentLine);
        Assert.Equal(string.Empty, end.NextLine);
    }

    [Fact]
    public void LrcParser_HandlesEmptyAndPlainTextGracefully()
    {
        Assert.Empty(LrcParser.Parse(null));
        Assert.Empty(LrcParser.Parse("Plain text without timestamps"));
        var emptyWin = LrcParser.GetWindowAt(Array.Empty<LyricLine>(), TimeSpan.FromSeconds(10));
        Assert.False(emptyWin.HasSyncedLyrics);
    }

    [Fact]
    public void AppSettings_RoundTripsV22PropertiesAndDefaults()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_V22_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            var svc = new SettingsService(filePath);
            Assert.Equal(TaskbarWidgetStyle.Seamless, svc.Current.WidgetStyle);
            Assert.Equal(WidgetLayoutStyle.Standard, svc.Current.WidgetLayout);
            Assert.True(svc.Current.EnableSyncedLyrics);
            Assert.True(svc.Current.PreferAppVolume);
            Assert.False(svc.Current.EnableVolumeOsd);

            svc.Update(s =>
            {
                s.WidgetStyle = TaskbarWidgetStyle.GlassPill;
                s.WidgetLayout = WidgetLayoutStyle.ArtOnly;
                s.ShowLyricsOnTaskbar = true;
                s.EnableVolumeOsd = true;
                s.VolumeOsdPosition = OsdPosition.TopLeft;
                s.EnableGlobalHotkeys = true;
                s.AccentMode = AccentColorMode.Fixed;
                s.CustomAccentHex = "#0078D4";
            });

            var reloaded = new SettingsService(filePath);
            Assert.Equal(TaskbarWidgetStyle.GlassPill, reloaded.Current.WidgetStyle);
            Assert.Equal(WidgetLayoutStyle.ArtOnly, reloaded.Current.WidgetLayout);
            Assert.True(reloaded.Current.ShowLyricsOnTaskbar);
            Assert.True(reloaded.Current.EnableVolumeOsd);
            Assert.Equal(OsdPosition.TopLeft, reloaded.Current.VolumeOsdPosition);
            Assert.True(reloaded.Current.EnableGlobalHotkeys);
            Assert.Equal(AccentColorMode.Fixed, reloaded.Current.AccentMode);
            Assert.Equal("#0078D4", reloaded.Current.CustomAccentHex);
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
    public void VolumeOsdWindow_ShowsAndLayoutsWithoutCrashing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_VolTest_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                var settings = new SettingsService(filePath);
                var palette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);
                var offscreenWork = new Rect(-20000, -20000, 1920, 1040);

                var volOsd = new VolumeOsdWindow();
                volOsd.ShowVolume(68, isMuted: false, settings.Current, palette, offscreenWork);
                volOsd.UpdateLayout();
                volOsd.ShowVolume(0, isMuted: true, settings.Current, palette, offscreenWork);
                volOsd.UpdateLayout();
                volOsd.Close();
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
    public void WidgetWindow_SeamlessMode_HasFullClickableHitTestSurface()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_HitTest_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                settings.Update(s =>
                {
                    s.WidgetStyle = TaskbarWidgetStyle.Seamless;
                    s.WidgetLayout = WidgetLayoutStyle.Standard;
                    s.ControlMode = ControlDisplayMode.OnHover;
                });

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widget.Show();
                widget.UpdateLayout();

                // Background alpha must be >= 1 so WS_EX_LAYERED does not pass mouse events through to Shell_TrayWnd
                var bg = Assert.IsType<SolidColorBrush>(widget.RootBorderElement.Background);
                Assert.True(bg.Color.A >= 1, $"Expected non-zero alpha for Seamless hit-testing, got {bg.Color.A}");

                // Hit-test multiple coordinates across the widget (left edge, center, empty right area, bottom)
                double w = widget.ActualWidth > 0 ? widget.ActualWidth : 248;
                double h = widget.ActualHeight > 0 ? widget.ActualHeight : 38;
                var probes = new[]
                {
                    new Point(4, h / 2),
                    new Point(w * 0.25, h / 2),
                    new Point(w * 0.50, h / 2),
                    new Point(w * 0.75, h / 2),
                    new Point(w - 4, h / 2),
                    new Point(w / 2, 4),
                    new Point(w / 2, h - 4)
                };

                foreach (var pt in probes)
                {
                    var hit = VisualTreeHelper.HitTest(widget.RootBorderElement, pt);
                    Assert.NotNull(hit?.VisualHit);
                }

                widget.Close();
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

    [Fact]
    public void WidgetWindow_OnHoverMode_ShowsAndHidesControlsReliably()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_HoverTest_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                settings.Update(s =>
                {
                    s.WidgetStyle = TaskbarWidgetStyle.Seamless;
                    s.WidgetLayout = WidgetLayoutStyle.Standard;
                    s.ControlMode = ControlDisplayMode.OnHover;
                });

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widget.Show();
                widget.UpdateLayout();

                // Hover ON with active media -> controls must be visible and hit-testable
                widget.SetHoverStateForTest(hovered: true, hasActiveMedia: true);
                Assert.True(widget.HoverOverlayElement.IsHitTestVisible);
                Assert.Equal(1.0, widget.HoverOverlayElement.Opacity, precision: 2);

                // Even after RefreshNow(), hover controls must STAY visible while hovered (no clock lock!)
                widget.RefreshNow();
                Assert.True(widget.HoverOverlayElement.IsHitTestVisible);
                Assert.Equal(1.0, widget.HoverOverlayElement.Opacity, precision: 2);

                // Hover OFF -> controls must hide and stop intercepting clicks
                widget.SetHoverStateForTest(hovered: false, hasActiveMedia: true);
                Assert.False(widget.HoverOverlayElement.IsHitTestVisible);
                Assert.Equal(0.0, widget.HoverOverlayElement.Opacity, precision: 2);

                widget.Close();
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

    [Fact]
    public void WidgetWindow_AllStylesAndLayouts_RenderAndHitTestCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_StyleMatrix_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widget.Show();

                foreach (var style in Enum.GetValues<TaskbarWidgetStyle>())
                {
                    foreach (var layout in Enum.GetValues<WidgetLayoutStyle>())
                    {
                        settings.Update(s =>
                        {
                            s.WidgetStyle = style;
                            s.WidgetLayout = layout;
                        });
                        widget.SetHoverStateForTest(hovered: false, hasActiveMedia: true);
                        widget.UpdateLayout();

                        var bg = Assert.IsType<SolidColorBrush>(widget.RootBorderElement.Background);
                        Assert.True(bg.Color.A >= 1, $"Zero-alpha background found for {style}/{layout}");
                    }
                }

                widget.Close();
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

    [Fact]
    public void TaskbarLayoutSolver_RightAligned_NeverOverlapsWideSystemTray()
    {
        // Mirrors user's real primary monitor: 2560x48, Start=948..993, ReBar=993..1437, TrayNotifyWnd=2206..2560 (354px!)
        var zone = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1392, 2560, 1440),
            StartRect: new PixelRect(948, 1392, 993, 1440),
            TaskListRect: new PixelRect(993, 1392, 1437, 1440),
            TrayNotifyRect: new PixelRect(2206, 1392, 2560, 1440),
            DpiScale: 1.0,
            IsSecondary: false);

        var settings = new AppSettings
        {
            Alignment = TaskbarAlignment.Right,
            WidgetWidth = 248,
            LeftOffsetPx = 0
        };

        var solved = TaskbarLayoutSolver.Solve(zone, settings);
        Assert.True(solved.FitsCleanly);
        Assert.False(solved.UsedFallbackSide);
        Assert.Equal(354, solved.TrayReservedWidthPx);
        Assert.True(solved.LeftPx >= 1437 + 8, $"Overlapped app icons: LeftPx={solved.LeftPx}");
        Assert.True(solved.LeftPx + solved.WidthPx <= 2206 - 8, $"Overlapped TrayNotifyWnd: Right={solved.LeftPx + solved.WidthPx}");
    }

    [Fact]
    public void TaskbarLayoutSolver_LeftAligned_NeverOverlapsCenteredStartButton()
    {
        var zone = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1392, 2560, 1440),
            StartRect: new PixelRect(948, 1392, 993, 1440),
            TaskListRect: new PixelRect(993, 1392, 1437, 1440),
            TrayNotifyRect: new PixelRect(2206, 1392, 2560, 1440),
            DpiScale: 1.0,
            IsSecondary: false);

        var settings = new AppSettings
        {
            Alignment = TaskbarAlignment.Left,
            WidgetWidth = 248,
            LeftOffsetPx = 12
        };

        var solved = TaskbarLayoutSolver.Solve(zone, settings);
        Assert.True(solved.FitsCleanly);
        Assert.False(solved.UsedFallbackSide);
        Assert.True(solved.LeftPx >= 4);
        Assert.True(solved.LeftPx + solved.WidthPx <= 948 - 8);
    }

    [Fact]
    public void TaskbarLayoutSolver_LeftAlignedTaskbarIcons_AutoFlipsToRightSafeZone()
    {
        var zone = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1032, 1920, 1080),
            StartRect: new PixelRect(0, 1032, 48, 1080),
            TaskListRect: new PixelRect(48, 1032, 620, 1080),
            TrayNotifyRect: new PixelRect(1600, 1032, 1920, 1080),
            DpiScale: 1.0,
            IsSecondary: false);

        var settings = new AppSettings
        {
            Alignment = TaskbarAlignment.Left,
            WidgetWidth = 248,
            LeftOffsetPx = 12
        };

        var solved = TaskbarLayoutSolver.Solve(zone, settings);
        Assert.True(solved.FitsCleanly);
        Assert.True(solved.UsedFallbackSide);
        Assert.True(solved.LeftPx >= 620 + 8);
        Assert.True(solved.LeftPx + solved.WidthPx <= 1600 - 8);
    }

    [Fact]
    public void TaskbarLayoutSolver_CrowdedTaskbar_ShrinksThenFallsBackToArtOnly()
    {
        var tightZone = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1032, 1920, 1080),
            StartRect: new PixelRect(0, 1032, 48, 1080),
            TaskListRect: new PixelRect(48, 1032, 1400, 1080),
            TrayNotifyRect: new PixelRect(1600, 1032, 1920, 1080),
            DpiScale: 1.0,
            IsSecondary: false);

        var settings = new AppSettings { Alignment = TaskbarAlignment.Right, WidgetWidth = 280 };
        var shrunk = TaskbarLayoutSolver.Solve(tightZone, settings);
        Assert.True(shrunk.FitsCleanly);
        Assert.True(shrunk.WidthPx <= shrunk.AvailableZoneWidthPx);
        Assert.Equal(WidgetLayoutStyle.Standard, shrunk.EffectiveLayout);

        var ultraTightZone = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1032, 1920, 1080),
            StartRect: new PixelRect(0, 1032, 48, 1080),
            TaskListRect: new PixelRect(48, 1032, 1520, 1080),
            TrayNotifyRect: new PixelRect(1600, 1032, 1920, 1080),
            DpiScale: 1.0,
            IsSecondary: false);

        var artOnly = TaskbarLayoutSolver.Solve(ultraTightZone, settings);
        Assert.True(artOnly.FitsCleanly);
        Assert.Equal(WidgetLayoutStyle.ArtOnly, artOnly.EffectiveLayout);
        Assert.Equal(42, artOnly.WidthPx);
    }

    [Fact]
    public void TaskbarLayoutSolver_SecondaryMonitor_ReservesClockSpace()
    {
        // Mirrors user's real secondary monitor: 2560..4480 (1920px wide), no TrayNotifyWnd child
        var zone = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(2560, 1284, 4480, 1332),
            StartRect: new PixelRect(3188, 1284, 3233, 1332),
            TaskListRect: new PixelRect(3233, 1284, 3677, 1332),
            TrayNotifyRect: null,
            DpiScale: 1.0,
            IsSecondary: true);

        var settings = new AppSettings { Alignment = TaskbarAlignment.Right, WidgetWidth = 248, LeftOffsetPx = 0 };
        var solved = TaskbarLayoutSolver.Solve(zone, settings);
        Assert.True(solved.FitsCleanly);
        Assert.Equal(116, solved.TrayReservedWidthPx);
        Assert.True(solved.LeftPx + solved.WidthPx <= 4480 - 116 - 8);
    }

    [Fact]
    public void TaskbarTracker_EnumeratesAtLeastOneTaskbar()
    {
        var taskbars = TaskbarTracker.EnumerateTaskbars();
        Assert.NotEmpty(taskbars);
        Assert.Contains(taskbars, t => t.IsPrimary);
    }

    [Fact]
    public void SettingsWindow_ShowsAndNavigatesAllSixPagesWithoutCrashing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_UiTest_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                var settings = new SettingsService(filePath);
                var monitors = TaskbarTracker.EnumerateTaskbars();
                var window = new SettingsWindow(settings, monitors, ["Spotify", "Chrome"])
                {
                    ShowActivated = false,
                    Opacity = 0,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000
                };
                window.ApplyTheme(WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent));
                window.Show();
                for (int page = 0; page < 6; page++)
                {
                    window.SelectPage(page);
                    window.UpdateLayout();
                }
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
    public void FlyoutToastAndLockWindows_ShowAndLayoutWithoutCrashing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_WindowsTest_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var palette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);
                var offscreenWork = new Rect(-20000, -20000, 1920, 1040);

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { })
                {
                    ShowActivated = false,
                    Opacity = 0,
                    Left = -20000,
                    Top = -20000
                };
                flyout.ApplyPalette(palette);
                flyout.Show();
                flyout.UpdateLayout();
                flyout.Close();

                var lockKeys = new LockKeysWindow();
                lockKeys.ShowLockState(LockKeyKind.CapsLock, isOn: true, settings.Current, palette, offscreenWork);
                lockKeys.UpdateLayout();
                lockKeys.ShowLockState(LockKeyKind.NumLock, isOn: false, settings.Current, palette, offscreenWork);
                lockKeys.UpdateLayout();
                lockKeys.Close();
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
    public void SleepTimerService_CountsDownFormatsAndExpiresOnce()
    {
        using var timer = new SleepTimerService(enableDispatcherTimer: false);
        int expiredCount = 0;
        timer.Expired += (_, _) => expiredCount++;

        var t0 = new DateTimeOffset(2026, 12, 27, 17, 0, 0, TimeSpan.Zero);
        timer.Start(TimeSpan.FromMinutes(15), t0);

        Assert.True(timer.IsActive);
        Assert.Equal("15:00", timer.FormattedRemaining);

        bool expiredMid = timer.Tick(t0 + TimeSpan.FromSeconds(8));
        Assert.False(expiredMid);
        Assert.True(timer.IsActive);
        Assert.Equal("14:52", timer.FormattedRemaining);
        Assert.Equal(0, expiredCount);

        bool expiredNow = timer.Tick(t0 + TimeSpan.FromMinutes(15));
        Assert.True(expiredNow);
        Assert.False(timer.IsActive);
        Assert.Equal("00:00", timer.FormattedRemaining);
        Assert.Equal(1, expiredCount);

        // Subsequent ticks must not expire a second time
        bool expiredAgain = timer.Tick(t0 + TimeSpan.FromMinutes(16));
        Assert.False(expiredAgain);
        Assert.Equal(1, expiredCount);
    }

    [Fact]
    public void SleepTimerService_CancelPreventsExpiration()
    {
        using var timer = new SleepTimerService(enableDispatcherTimer: false);
        int expiredCount = 0;
        timer.Expired += (_, _) => expiredCount++;

        var t0 = new DateTimeOffset(2026, 12, 27, 17, 0, 0, TimeSpan.Zero);
        timer.Start(TimeSpan.FromMinutes(30), t0);
        Assert.True(timer.IsActive);

        timer.Cancel();
        Assert.False(timer.IsActive);
        Assert.Equal("00:00", timer.FormattedRemaining);

        bool expired = timer.Tick(t0 + TimeSpan.FromMinutes(45));
        Assert.False(expired);
        Assert.Equal(0, expiredCount);
    }

    [Fact]
    public void SettingsService_ExportAndImport_RestoresAllSettings()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_Backup_{Guid.NewGuid():N}");
        string sourcePath = Path.Combine(tempDir, "source.json");
        string exportPath = Path.Combine(tempDir, "backup", "exported.json");
        string targetPath = Path.Combine(tempDir, "target.json");

        try
        {
            var source = new SettingsService(sourcePath);
            source.Update(s =>
            {
                s.Alignment = TaskbarAlignment.Right;
                s.WidgetWidth = 312;
                s.WidgetStyle = TaskbarWidgetStyle.GlassPill;
                s.WidgetLayout = WidgetLayoutStyle.CompactSingleLine;
                s.EnableVolumeOsd = true;
                s.EnableGlobalHotkeys = true;
                s.AccentMode = AccentColorMode.Fixed;
                s.CustomAccentHex = "#E74856";
                s.IgnoredApps = ["Chrome", "Edge"];
            });
            source.ExportToFile(exportPath);
            Assert.True(File.Exists(exportPath));

            var target = new SettingsService(targetPath);
            int changedEvents = 0;
            target.SettingsChanged += (_, _) => changedEvents++;

            var imported = target.ImportFromFile(exportPath);
            Assert.Equal(1, changedEvents);
            Assert.Equal(TaskbarAlignment.Right, imported.Alignment);
            Assert.Equal(312, imported.WidgetWidth);
            Assert.Equal(TaskbarWidgetStyle.GlassPill, imported.WidgetStyle);
            Assert.Equal(WidgetLayoutStyle.CompactSingleLine, imported.WidgetLayout);
            Assert.True(imported.EnableVolumeOsd);
            Assert.True(imported.EnableGlobalHotkeys);
            Assert.Equal(AccentColorMode.Fixed, imported.AccentMode);
            Assert.Equal("#E74856", imported.CustomAccentHex);
            Assert.Equal(["Chrome", "Edge"], imported.IgnoredApps);

            // Re-loading from disk confirms persistence
            var persisted = new SettingsService(targetPath);
            Assert.Equal(312, persisted.Current.WidgetWidth);
            Assert.Equal("#E74856", persisted.Current.CustomAccentHex);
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
    public void FlyoutWindow_ShortenSourceLabel_AbbreviatesCleanly()
    {
        Assert.Equal("Edge", FlyoutWindow.ShortenSourceLabel("Microsoft Edge", 2));
        Assert.Equal("Apple", FlyoutWindow.ShortenSourceLabel("Apple Music", 2));
        Assert.Equal("Media", FlyoutWindow.ShortenSourceLabel("Windows Media Player", 3));
        Assert.Equal("Spotify", FlyoutWindow.ShortenSourceLabel("Spotify", 2));
        Assert.Equal("Spotify", FlyoutWindow.ShortenSourceLabel("Spotify", 3));

        string trunc2 = FlyoutWindow.ShortenSourceLabel("SuperLongPlayerName", 2);
        Assert.True(trunc2.Length <= 11 && trunc2.EndsWith('…'));

        string trunc3 = FlyoutWindow.ShortenSourceLabel("SuperLongPlayerName", 3);
        Assert.True(trunc3.Length <= 8 && trunc3.EndsWith('…'));
    }

    [Fact]
    public void TaskbarTracker_MultiMonitorPollingState_StaysFastWhileAnyWindowActive()
    {
        using var tracker = new TaskbarTracker();
        var hwnd1 = new IntPtr(0x1001);
        var hwnd2 = new IntPtr(0x1002);

        tracker.UpdateWindowPollingState(hwnd1, needsFastPoll: true);
        tracker.UpdateWindowPollingState(hwnd2, needsFastPoll: true);
        Assert.Equal(TimeSpan.FromMilliseconds(400), tracker.CurrentWatchdogIntervalForTest);

        // One monitor hides -> still fast while the other monitor is active
        tracker.UpdateWindowPollingState(hwnd1, needsFastPoll: false);
        Assert.Equal(TimeSpan.FromMilliseconds(400), tracker.CurrentWatchdogIntervalForTest);

        // Both monitors idle -> drops to 2000ms
        tracker.UpdateWindowPollingState(hwnd2, needsFastPoll: false);
        Assert.Equal(TimeSpan.FromMilliseconds(2000), tracker.CurrentWatchdogIntervalForTest);
    }

    [Fact]
    public void FlyoutWindow_UnifiedSourceHeader_HidesBadgeWhenSegmentedPillsActive()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_UnifiedHeader_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var palette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { })
                {
                    ShowActivated = false,
                    Opacity = 0,
                    Left = -20000,
                    Top = -20000
                };
                flyout.ApplyPalette(palette);

                // 1 source -> SourceBadge visible, segmented control hidden
                flyout.ApplyMediaForTest(MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceDisplayName = "Spotify",
                    Title = "Track 1",
                    AvailableSources = ["Spotify"],
                    ActiveSessionIndex = 0
                });
                Assert.Equal(Visibility.Visible, flyout.SourceBadgeElement.Visibility);
                Assert.Equal(Visibility.Collapsed, flyout.SourceSegmentElement.Visibility);

                // 2 sources -> SourceBadge hidden, inline segmented control visible
                flyout.ApplyMediaForTest(MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceDisplayName = "Spotify",
                    Title = "Track 1",
                    AvailableSources = ["Spotify", "Chrome"],
                    ActiveSessionIndex = 0
                });
                Assert.Equal(Visibility.Collapsed, flyout.SourceBadgeElement.Visibility);
                Assert.Equal(Visibility.Visible, flyout.SourceSegmentElement.Visibility);

                // 3 sources -> SourceBadge hidden, inline segmented control visible
                flyout.ApplyMediaForTest(MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceDisplayName = "Chrome",
                    Title = "Video",
                    AvailableSources = ["Spotify", "Chrome", "Microsoft Edge"],
                    ActiveSessionIndex = 1
                });
                Assert.Equal(Visibility.Collapsed, flyout.SourceBadgeElement.Visibility);
                Assert.Equal(Visibility.Visible, flyout.SourceSegmentElement.Visibility);

                // 4 sources -> falls back to SourceBadge + < 1/4 > switcher
                flyout.ApplyMediaForTest(MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceDisplayName = "VLC",
                    Title = "Movie",
                    AvailableSources = ["Spotify", "Chrome", "Microsoft Edge", "VLC"],
                    ActiveSessionIndex = 3
                });
                Assert.Equal(Visibility.Visible, flyout.SourceBadgeElement.Visibility);
                Assert.Equal(Visibility.Collapsed, flyout.SourceSegmentElement.Visibility);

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

    [Fact]
    public void FlyoutWindow_ToggleAt_OpensCleanlyWithFullWindowOpacityAndDockedAboveTaskbar()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_FlyoutOpen_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var palette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);

                var workArea = new Rect(-20000, -21000, 1920, 1040);
                var anchor = new Rect(-19984, -19956, 248, 40);

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { })
                {
                    ShowActivated = false
                };
                flyout.ToggleAt(anchor, workArea, palette);
                flyout.UpdateLayout();

                Assert.True(flyout.IsVisible);
                Assert.Equal(1.0, flyout.Opacity, precision: 2);
                Assert.True(flyout.Top + flyout.ActualHeight <= workArea.Bottom + 0.5,
                    $"Flyout extended below workArea: Top={flyout.Top}, ActualHeight={flyout.ActualHeight}, Bottom={workArea.Bottom}");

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

    [Fact]
    public void FlyoutWindow_DynamicHeightChange_ReAnchorsAboveTaskbar()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_FlyoutReanchor_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var palette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);

                var workArea = new Rect(-20000, -21000, 1920, 1040);
                var anchor = new Rect(-19984, -19956, 248, 40);

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { })
                {
                    ShowActivated = false
                };
                flyout.ToggleAt(anchor, workArea, palette);
                flyout.UpdateLayout();

                // Populate media with valid timeline + album title to expand flyout height
                flyout.ApplyMediaForTest(MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceDisplayName = "Spotify",
                    Title = "Long Test Track",
                    Artist = "Test Artist",
                    AlbumTitle = "Test Album",
                    StartTime = TimeSpan.Zero,
                    EndTime = TimeSpan.FromMinutes(3),
                    Position = TimeSpan.FromSeconds(45),
                    LastUpdatedTime = DateTimeOffset.UtcNow,
                    CanSeek = true,
                    AvailableSources = ["Spotify", "Chrome"],
                    ActiveSessionIndex = 0
                });
                flyout.UpdateLayout();

                Assert.True(flyout.IsVisible);
                Assert.True(flyout.Top + flyout.ActualHeight <= anchor.Top + 0.5,
                    $"Flyout overlapped anchor after height change: Top={flyout.Top}, ActualHeight={flyout.ActualHeight}, AnchorTop={anchor.Top}");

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

    [Fact]
    public void WidgetWindow_HideOnSecondaryMonitor_DoesNotCloseOpenFlyout()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_MultiMonFlyout_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var palette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { })
                {
                    ShowActivated = false
                };

                var widget1 = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };
                var widget2 = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -18000,
                    Top = -20000
                };

                widget1.Show();
                widget2.Show();

                var workArea = new Rect(-20000, -21000, 1920, 1040);
                var anchor = new Rect(-19984, -19956, 248, 40);
                flyout.ToggleAt(anchor, workArea, palette);
                Assert.True(flyout.IsVisible);

                // Hiding secondary widget must NOT close the flyout open on primary monitor
                widget2.HideWidgetForTest();
                Assert.True(flyout.IsVisible);

                widget1.Close();
                widget2.Close();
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

    [Fact]
    public void SessionSelectionEngine_PinnedPlayingSessionPauses_ImmediatelySwitchesToOtherPlayingSession()
    {
        var t0 = new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
        var candidates = new[]
        {
            new SessionCandidate("chrome", IsPlaying: false, HasTitle: true, IsSystemCurrent: true),
            new SessionCandidate("spotify", IsPlaying: true, HasTitle: true, IsSystemCurrent: false)
        };
        var pin = new SessionPinState("chrome", PinnedWasPlaying: true, PinnedAtUtc: t0 - TimeSpan.FromMinutes(2));

        var result = SessionSelectionEngine.Select(candidates, pin, t0);
        Assert.Equal(1, result.SelectedIndex);
        Assert.Null(result.NextPinState.PinnedSourceId);
    }

    [Fact]
    public void SessionSelectionEngine_ManualPinOfPausedSession_HoldsBrieflyThenYieldsToPlayingSession()
    {
        var t0 = new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
        var candidates = new[]
        {
            new SessionCandidate("chrome", IsPlaying: false, HasTitle: true, IsSystemCurrent: false),
            new SessionCandidate("spotify", IsPlaying: true, HasTitle: true, IsSystemCurrent: true)
        };
        var pin = new SessionPinState("chrome", PinnedWasPlaying: false, PinnedAtUtc: t0);

        // Within 6s grace hold -> stay on manually selected paused session
        var held = SessionSelectionEngine.Select(candidates, pin, t0 + TimeSpan.FromSeconds(3));
        Assert.Equal(0, held.SelectedIndex);
        Assert.Equal("chrome", held.NextPinState.PinnedSourceId);

        // After 6s hold expires -> yield back to actively playing Spotify
        var yielded = SessionSelectionEngine.Select(candidates, pin, t0 + TimeSpan.FromSeconds(7));
        Assert.Equal(1, yielded.SelectedIndex);
        Assert.Null(yielded.NextPinState.PinnedSourceId);
    }

    [Fact]
    public void SessionSelectionEngine_ManualPinOfPausedSession_StaysPinnedWhenNoOtherPlays()
    {
        var t0 = new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
        var candidates = new[]
        {
            new SessionCandidate("chrome", IsPlaying: false, HasTitle: true, IsSystemCurrent: true),
            new SessionCandidate("spotify", IsPlaying: false, HasTitle: true, IsSystemCurrent: false)
        };
        var pin = new SessionPinState("spotify", PinnedWasPlaying: false, PinnedAtUtc: t0 - TimeSpan.FromMinutes(1));

        var result = SessionSelectionEngine.Select(candidates, pin, t0);
        Assert.Equal(1, result.SelectedIndex);
        Assert.Equal("spotify", result.NextPinState.PinnedSourceId);
    }

    [Fact]
    public void SessionSelectionEngine_BothPlaying_PrefersPinnedOrSystemCurrent()
    {
        var t0 = new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
        var candidates = new[]
        {
            new SessionCandidate("chrome", IsPlaying: true, HasTitle: true, IsSystemCurrent: false),
            new SessionCandidate("spotify", IsPlaying: true, HasTitle: true, IsSystemCurrent: true)
        };

        // Unpinned -> picks system current playing session
        var unpinned = SessionSelectionEngine.Select(candidates, SessionPinState.None, t0);
        Assert.Equal(1, unpinned.SelectedIndex);

        // Pinned to playing Chrome -> respects user's pin
        var pinned = SessionSelectionEngine.Select(candidates, new SessionPinState("chrome", PinnedWasPlaying: true, PinnedAtUtc: t0), t0);
        Assert.Equal(0, pinned.SelectedIndex);
        Assert.Equal("chrome", pinned.NextPinState.PinnedSourceId);
    }

    [Fact]
    public void SessionSelectionEngine_NonePlaying_PrefersSessionWithTitleOverGhostSession()
    {
        var t0 = new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
        var candidates = new[]
        {
            new SessionCandidate("ghost", IsPlaying: false, HasTitle: false, IsSystemCurrent: true),
            new SessionCandidate("spotify", IsPlaying: false, HasTitle: true, IsSystemCurrent: false)
        };

        var result = SessionSelectionEngine.Select(candidates, SessionPinState.None, t0);
        Assert.Equal(1, result.SelectedIndex);
        Assert.Null(result.NextPinState.PinnedSourceId);
    }

    [Fact]
    public void SessionSelectionEngine_PinnedSessionStartsPlayingThenPauses_UpdatesWasPlayingAndYields()
    {
        var t0 = new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
        var initialPin = new SessionPinState("chrome", PinnedWasPlaying: false, PinnedAtUtc: t0);

        // Step 1: User hits Play on Chrome while Spotify is playing -> PinnedWasPlaying flips to true
        var bothPlaying = new[]
        {
            new SessionCandidate("chrome", IsPlaying: true, HasTitle: true, IsSystemCurrent: true),
            new SessionCandidate("spotify", IsPlaying: true, HasTitle: true, IsSystemCurrent: false)
        };
        var step1 = SessionSelectionEngine.Select(bothPlaying, initialPin, t0 + TimeSpan.FromSeconds(1));
        Assert.Equal(0, step1.SelectedIndex);
        Assert.True(step1.NextPinState.PinnedWasPlaying);

        // Step 2: 1 second later user pauses Chrome -> immediately yields back to Spotify (no 6s wait!)
        var chromePaused = new[]
        {
            new SessionCandidate("chrome", IsPlaying: false, HasTitle: true, IsSystemCurrent: true),
            new SessionCandidate("spotify", IsPlaying: true, HasTitle: true, IsSystemCurrent: false)
        };
        var step2 = SessionSelectionEngine.Select(chromePaused, step1.NextPinState, t0 + TimeSpan.FromSeconds(2));
        Assert.Equal(1, step2.SelectedIndex);
        Assert.Null(step2.NextPinState.PinnedSourceId);
    }

    [Fact]
    public void FlyoutWindow_ApplyPalette_SkipsRedundantRebuildsWhenUnchanged()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_PalCache_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var palette1 = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);
                var palette2 = WidgetPalette.Create(isDark: true, System.Windows.Media.Color.FromRgb(0x00, 0x78, 0xD4));

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                flyout.ApplyPalette(palette1);
                Assert.Equal(1, flyout.PaletteApplyCountForTest);

                // Calling again with identical theme + accent must skip full rebuild
                flyout.ApplyPalette(palette1);
                Assert.Equal(1, flyout.PaletteApplyCountForTest);

                // Different accent must apply cleanly
                flyout.ApplyPalette(palette2);
                Assert.Equal(2, flyout.PaletteApplyCountForTest);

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

    [Fact]
    public void FlyoutWindow_ToggleAt_RepositionsWhenClickedOnDifferentMonitor()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_FlyoutMove_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var palette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { })
                {
                    ShowActivated = false
                };

                var work1 = new Rect(-20000, -21000, 1920, 1040);
                var anchor1 = new Rect(-19984, -19956, 248, 40);
                flyout.ToggleAt(anchor1, work1, palette);
                Assert.True(flyout.IsVisible);
                double firstLeft = flyout.Left;

                // Clicking Monitor 2's widget while Flyout is open must move it there instead of closing it
                var work2 = new Rect(-18000, -21000, 1920, 1040);
                var anchor2 = new Rect(-17984, -19956, 248, 40);
                flyout.ToggleAt(anchor2, work2, palette);
                Assert.True(flyout.IsVisible);
                Assert.True(Math.Abs(flyout.Left - firstLeft) > 500, $"Flyout did not move to second monitor: first={firstLeft}, second={flyout.Left}");

                // Clicking Monitor 2's widget a second time toggles closed
                flyout.ToggleAt(anchor2, work2, palette);
                Assert.False(flyout.IsVisible);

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

    [Fact]
    public void LockKeysAndVolumeOsd_ShowWithFullWindowOpacityAndNoAcrylicGlitch()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_OsdOpacity_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                var settings = new SettingsService(filePath);
                var palette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);
                var offscreenWork = new Rect(-20000, -20000, 1920, 1040);

                var lockOsd = new LockKeysWindow();
                lockOsd.ShowLockState(LockKeyKind.CapsLock, isOn: true, settings.Current, palette, offscreenWork);
                lockOsd.UpdateLayout();
                Assert.True(lockOsd.IsVisible);
                Assert.Equal(1.0, lockOsd.Opacity, precision: 2);
                lockOsd.Close();

                var volOsd = new VolumeOsdWindow();
                volOsd.ShowVolume(55, isMuted: false, settings.Current, palette, offscreenWork);
                volOsd.UpdateLayout();
                Assert.True(volOsd.IsVisible);
                Assert.Equal(1.0, volOsd.Opacity, precision: 2);
                volOsd.Close();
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
    public void AudioVisualizerService_RapidConfigureAndStop_DoesNotThrowOrLeak()
    {
        using var viz = new AudioVisualizerService();
        var buffer = new float[SpectrumAnalyzer.DefaultBandCount];

        for (int i = 0; i < 6; i++)
        {
            viz.Configure(enabled: true, isPlaying: false, sensitivity: 1.0 + i * 0.2);
            viz.CopyLevels(buffer);
            viz.Configure(enabled: false, isPlaying: false, sensitivity: 1.25);
        }

        Assert.All(buffer, level => Assert.True(level >= 0f && level <= 1f));
    }

    [Fact]
    public void SettingsWindow_SliderUpdates_DoNotLeakTaskbarTracker()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_SettingsPerf_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var sharedTracker = new TaskbarTracker();
                var settings = new SettingsService(filePath);
                var monitors = TaskbarTracker.EnumerateTaskbars();
                var window = new SettingsWindow(settings, monitors, ["Spotify"], taskbarTracker: sharedTracker)
                {
                    ShowActivated = false,
                    Opacity = 0,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000
                };
                window.Show();
                for (int w = 200; w <= 300; w += 20)
                {
                    settings.Update(s => s.WidgetWidth = w);
                }
                window.Close();

                // Shared tracker must remain usable after SettingsWindow closes
                var p = sharedTracker.ComputePlacement(settings.Current);
                Assert.True(p.HeightPx > 0);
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
    public void UpdateCheckService_UserAgentVersion_MatchesAssemblyVersion()
    {
        var v = UpdateCheckService.GetCurrentVersion();
        string ua = UpdateCheckService.GetUserAgent();
        Assert.Equal($"TaskbarBeat/{v.Major}.{v.Minor}.{v.Build}", ua);
    }

    [Fact]
    public void WidgetWindow_HoverOverlay_AdaptsPerStyleWithoutBlackBlotch()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_HoverStyles_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widget.Show();
                widget.UpdateLayout();

                foreach (var themePref in new[] { ThemePreference.Dark, ThemePreference.Light })
                {
                    bool isDark = themePref == ThemePreference.Dark;
                    var expectedPalette = WidgetPalette.Create(isDark, ColorExtractor.DefaultDarkAccent);

                    foreach (var style in new[] { TaskbarWidgetStyle.Seamless, TaskbarWidgetStyle.GlassPill, TaskbarWidgetStyle.SolidCard })
                    {
                        settings.Update(s =>
                        {
                            s.Theme = themePref;
                            s.WidgetStyle = style;
                            s.WidgetLayout = WidgetLayoutStyle.Standard;
                            s.ControlMode = ControlDisplayMode.OnHover;
                        });

                        widget.SetHoverStateForTest(hovered: true, hasActiveMedia: true);
                        widget.UpdateLayout();

                        Assert.IsType<LinearGradientBrush>(widget.TextColumnElement.OpacityMask);
                        Assert.IsType<LinearGradientBrush>(widget.VisualizerCanvasElement.OpacityMask);

                        switch (style)
                        {
                            case TaskbarWidgetStyle.Seamless:
                                Assert.Equal(Brushes.Transparent, widget.HoverOverlayElement.Background);
                                Assert.Equal(new Thickness(0), widget.HoverOverlayElement.BorderThickness);
                                break;

                            case TaskbarWidgetStyle.GlassPill:
                                var glassBg = Assert.IsType<SolidColorBrush>(widget.HoverOverlayElement.Background);
                                Assert.Equal(0xFF, glassBg.Color.R);
                                Assert.True(glassBg.Color.A < 0x90, $"Expected translucent glass hover capsule, got alpha={glassBg.Color.A}");
                                Assert.True(widget.HoverOverlayElement.BorderThickness.Left > 0);
                                Assert.True(widget.HoverOverlayElement.CornerRadius.TopLeft > 0);
                                break;

                            case TaskbarWidgetStyle.SolidCard:
                                var cardGrad = Assert.IsType<LinearGradientBrush>(widget.HoverOverlayElement.Background);
                                Assert.True(cardGrad.GradientStops.Count >= 3);
                                Assert.Equal(expectedPalette.HoverSurfaceBrush.Color, cardGrad.GradientStops[^1].Color);
                                break;
                        }

                        widget.SetHoverStateForTest(hovered: false, hasActiveMedia: true);
                        widget.UpdateLayout();

                        Assert.Null(widget.TextColumnElement.OpacityMask);
                        Assert.Null(widget.VisualizerCanvasElement.OpacityMask);
                    }
                }

                widget.Close();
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

    [Fact]
    public void WidgetWindow_HoverOverlay_DoesNotShowOnEffectiveArtOnly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_HoverArtOnly_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                settings.Update(s =>
                {
                    s.WidgetLayout = WidgetLayoutStyle.ArtOnly;
                    s.ControlMode = ControlDisplayMode.OnHover;
                });

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widget.Show();
                widget.SetHoverStateForTest(hovered: true, hasActiveMedia: true);
                widget.UpdateLayout();

                Assert.Equal(0.0, widget.HoverOverlayElement.Opacity, precision: 2);
                Assert.False(widget.HoverOverlayElement.IsHitTestVisible);
                Assert.Null(widget.TextColumnElement.OpacityMask);

                widget.Close();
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

    [Theory]
    [InlineData(true, true, 5, false)]
    [InlineData(false, true, 1, true)]
    [InlineData(false, false, 1, false)]
    [InlineData(false, false, 2, true)]
    public void TaskbarTracker_ShouldSuppressBehindTaskbar_CoversShellOverlayAndTransientTicks(
        bool isAboveTaskbar,
        bool isShellOverlayForeground,
        int consecutiveBelowCount,
        bool expected)
    {
        Assert.Equal(
            expected,
            TaskbarTracker.ShouldSuppressBehindTaskbar(isAboveTaskbar, isShellOverlayForeground, consecutiveBelowCount));
    }

    [Fact]
    public void FluentMenuItem_SubmenuHeader_HasPopupPartForSubmenus()
    {
        RunOnSta(() =>
        {
            var style = Assert.IsType<Style>(Application.Current!.TryFindResource("FluentMenuItem"));
            var parent = new System.Windows.Controls.MenuItem { Header = "Sleep Timer", Style = style };
            parent.Items.Add(new System.Windows.Controls.MenuItem { Header = "15 min", Style = style });
            var menu = new System.Windows.Controls.ContextMenu();
            menu.Items.Add(parent);
            parent.ApplyTemplate();

            var popup = parent.Template.FindName("PART_Popup", parent) as System.Windows.Controls.Primitives.Popup;
            Assert.NotNull(popup);
        });
    }

    [Fact]
    public void FlyoutWindow_LyricsToggle_PreservesAccentColorAcrossPaletteReapply()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_LyricsAccent_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { })
                {
                    ShowActivated = false
                };

                var p1 = WidgetPalette.Create(isDark: true, Color.FromRgb(0x1D, 0xB9, 0x54));
                var p2 = WidgetPalette.Create(isDark: true, Color.FromRgb(0x00, 0x78, 0xD4));
                flyout.ApplyPalette(p1);
                flyout.ToggleLyricsForTest();
                Assert.Equal(p1.AccentBrush, flyout.LyricsToggleButtonElement.Foreground);

                // Reapplying a new accent palette must keep the active lyrics button highlighted
                flyout.ApplyPalette(p2);
                Assert.Equal(p2.AccentBrush, flyout.LyricsToggleButtonElement.Foreground);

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

    [Fact]
    public void SettingsService_SaveLiveAndFlush_UpdatesImmediatelyAndPersistsOnFlush()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_SaveLive_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            var svc = new SettingsService(filePath);
            int changedCount = 0;
            svc.SettingsChanged += (_, _) => changedCount++;

            for (int w = 200; w <= 300; w += 25)
            {
                var copy = svc.Current.Clone();
                copy.WidgetWidth = w;
                svc.SaveLive(copy);
            }

            Assert.Equal(5, changedCount);
            Assert.Equal(300, svc.Current.WidgetWidth);

            svc.FlushPendingSave();

            var reloaded = new SettingsService(filePath);
            Assert.Equal(300, reloaded.Current.WidgetWidth);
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
    public void WidgetWindow_RepeatedHoverToggles_ReuseFrozenHoverMask()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_MaskCache_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widget.Show();
                widget.SetHoverStateForTest(hovered: true, hasActiveMedia: true);
                var firstMask = widget.TextColumnElement.OpacityMask;
                Assert.NotNull(firstMask);
                Assert.True(firstMask!.IsFrozen);

                widget.SetHoverStateForTest(hovered: false, hasActiveMedia: true);
                Assert.Null(widget.TextColumnElement.OpacityMask);

                widget.SetHoverStateForTest(hovered: true, hasActiveMedia: true);
                Assert.Same(firstMask, widget.TextColumnElement.OpacityMask);

                widget.Close();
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

    [Fact]
    public void AppSettings_PerMonitorProfiles_ResolveIndependentlyAndPersistAcrossRestart()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_Profiles_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");
        string exportPath = Path.Combine(tempDir, "export.json");

        try
        {
            var svc = new SettingsService(filePath);
            svc.Update(s =>
            {
                s.TargetMonitorDevice = AppSettings.AllMonitorsToken;
                s.ShowLyricsPanel = true;
                s.SetMonitorProfile(@"\\.\DISPLAY1", new MonitorWidgetProfile
                {
                    Enabled = true,
                    Alignment = TaskbarAlignment.Left,
                    WidgetStyle = TaskbarWidgetStyle.SolidCard,
                    WidgetLayout = WidgetLayoutStyle.Standard,
                    WidgetWidth = 260,
                    LeftOffsetPx = 12
                });
                s.SetMonitorProfile(@"\\.\DISPLAY2", new MonitorWidgetProfile
                {
                    Enabled = true,
                    Alignment = TaskbarAlignment.Right,
                    WidgetStyle = TaskbarWidgetStyle.Seamless,
                    WidgetLayout = WidgetLayoutStyle.ArtOnly,
                    LeftOffsetPx = 8
                });
            });

            // Simulate full app restart
            var reloaded = new SettingsService(filePath);
            Assert.True(reloaded.Current.ShowLyricsPanel);
            Assert.Equal(AppSettings.AllMonitorsToken, reloaded.Current.TargetMonitorDevice);

            var d1 = reloaded.Current.ResolveForMonitor(@"\\.\DISPLAY1");
            Assert.Equal(TaskbarWidgetStyle.SolidCard, d1.WidgetStyle);
            Assert.Equal(WidgetLayoutStyle.Standard, d1.WidgetLayout);
            Assert.Equal(TaskbarAlignment.Left, d1.Alignment);
            Assert.Equal(260, d1.WidgetWidth);

            var d2 = reloaded.Current.ResolveForMonitor(@"\\.\display2"); // case-insensitive
            Assert.Equal(TaskbarWidgetStyle.Seamless, d2.WidgetStyle);
            Assert.Equal(WidgetLayoutStyle.ArtOnly, d2.WidgetLayout);
            Assert.Equal(TaskbarAlignment.Right, d2.Alignment);
            Assert.Equal(8, d2.LeftOffsetPx);

            // Export + import round-trip
            reloaded.ExportToFile(exportPath);
            var importedSvc = new SettingsService(Path.Combine(tempDir, "imported.json"));
            var imported = importedSvc.ImportFromFile(exportPath);
            Assert.True(imported.ShowLyricsPanel);
            Assert.Equal(TaskbarWidgetStyle.SolidCard, imported.ResolveForMonitor(@"\\.\DISPLAY1").WidgetStyle);
            Assert.Equal(WidgetLayoutStyle.ArtOnly, imported.ResolveForMonitor(@"\\.\DISPLAY2").WidgetLayout);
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
    public void TaskbarLayoutSolver_MultiMonitorMixedProfiles_ComputesCardAndArtOnlyIndependently()
    {
        var baseSettings = new AppSettings { TargetMonitorDevice = AppSettings.AllMonitorsToken };
        baseSettings.SetMonitorProfile(@"\\.\DISPLAY1", new MonitorWidgetProfile
        {
            WidgetStyle = TaskbarWidgetStyle.SolidCard,
            WidgetLayout = WidgetLayoutStyle.Standard,
            WidgetWidth = 260,
            Alignment = TaskbarAlignment.Left
        });
        baseSettings.SetMonitorProfile(@"\\.\DISPLAY2", new MonitorWidgetProfile
        {
            WidgetStyle = TaskbarWidgetStyle.Seamless,
            WidgetLayout = WidgetLayoutStyle.ArtOnly,
            Alignment = TaskbarAlignment.Left
        });

        var zone1 = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1392, 2560, 1440),
            StartRect: new PixelRect(948, 1392, 993, 1440),
            TaskListRect: new PixelRect(993, 1392, 1437, 1440),
            TrayNotifyRect: new PixelRect(2238, 1392, 2560, 1440),
            DpiScale: 1.0,
            IsSecondary: false);

        var zone2 = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(2560, 1284, 4480, 1332),
            StartRect: new PixelRect(3188, 1284, 3233, 1332),
            TaskListRect: new PixelRect(3233, 1284, 3677, 1332),
            TrayNotifyRect: null,
            DpiScale: 1.0,
            IsSecondary: true);

        var solved1 = TaskbarLayoutSolver.Solve(zone1, baseSettings.ResolveForMonitor(@"\\.\DISPLAY1"));
        var solved2 = TaskbarLayoutSolver.Solve(zone2, baseSettings.ResolveForMonitor(@"\\.\DISPLAY2"));

        Assert.True(solved1.FitsCleanly);
        Assert.Equal(WidgetLayoutStyle.Standard, solved1.EffectiveLayout);
        Assert.Equal(260, solved1.WidthPx);

        Assert.True(solved2.FitsCleanly);
        Assert.Equal(WidgetLayoutStyle.ArtOnly, solved2.EffectiveLayout);
        Assert.Equal(42, solved2.WidthPx);
    }

    [Fact]
    public void WidgetWindow_PreShowCalls_DoNotPrematurelyLockVisibilityOrHideSecondMonitor()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_PreShow_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                settings.Update(s =>
                {
                    s.TargetMonitorDevice = AppSettings.AllMonitorsToken;
                    s.IdleMode = IdleBehavior.ShowPlaceholder;
                    s.SetMonitorProfile(@"\\.\DISPLAY1", new MonitorWidgetProfile
                    {
                        WidgetStyle = TaskbarWidgetStyle.SolidCard,
                        WidgetLayout = WidgetLayoutStyle.Standard
                    });
                    s.SetMonitorProfile(@"\\.\DISPLAY2", new MonitorWidgetProfile
                    {
                        WidgetStyle = TaskbarWidgetStyle.Seamless,
                        WidgetLayout = WidgetLayoutStyle.ArtOnly
                    });
                });

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var w1 = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { }, @"\\.\DISPLAY1")
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };
                var w2 = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { }, @"\\.\DISPLAY2")
                {
                    ShowActivated = false,
                    Left = -18000,
                    Top = -20000
                };

                // Exact pre-Show sequence from App.CreateAndAddWidget
                w1.SetLyrics(Array.Empty<LyricLine>());
                w1.SetManuallyHidden(false);
                w1.SetSettingsPreviewActive(false);

                w2.SetLyrics(Array.Empty<LyricLine>());
                w2.SetManuallyHidden(false);
                w2.SetSettingsPreviewActive(false);

                w1.Show();
                w2.Show();
                w1.UpdateLayout();
                w2.UpdateLayout();

                Assert.Equal(Visibility.Visible, w1.Visibility);
                Assert.Equal(Visibility.Visible, w2.Visibility);

                // Display 1 uses Standard card layout; Display 2 uses centered ArtOnly icon layout
                Assert.Equal(Visibility.Visible, w1.TextColumnElement.Visibility);
                Assert.Equal(Visibility.Collapsed, w2.TextColumnElement.Visibility);
                Assert.Equal(new Thickness(0), w2.MainContentElement.Margin);
                Assert.Equal(HorizontalAlignment.Center, w2.ArtContainerElement.HorizontalAlignment);

                w1.Close();
                w2.Close();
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

    [Fact]
    public void WidgetWindow_PerMonitorDisabledProfile_HidesOnlyThatMonitor()
    {
        var settings = new AppSettings { TargetMonitorDevice = AppSettings.AllMonitorsToken };
        settings.SetMonitorProfile(@"\\.\DISPLAY2", new MonitorWidgetProfile { Enabled = false });

        Assert.True(settings.IsMonitorEnabled(@"\\.\DISPLAY1"));
        Assert.False(settings.IsMonitorEnabled(@"\\.\DISPLAY2"));
    }

    [Fact]
    public void SettingsWindow_PerMonitorProfileEditor_LoadsAndSavesIndependentDisplayProfile()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_ProfileUi_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var sharedTracker = new TaskbarTracker();
                var settings = new SettingsService(filePath);
                settings.Update(s =>
                {
                    s.TargetMonitorDevice = AppSettings.AllMonitorsToken;
                    s.WidgetStyle = TaskbarWidgetStyle.Seamless;
                    s.WidgetLayout = WidgetLayoutStyle.Standard;
                });

                var monitors = new List<MonitorTaskbarInfo>
                {
                    new(IntPtr.Zero, IntPtr.Zero, @"\\.\DISPLAY1", true, new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1392), new PixelRect(0, 1392, 2560, 1440), 1.0, false),
                    new(IntPtr.Zero, IntPtr.Zero, @"\\.\DISPLAY2", false, new PixelRect(2560, 0, 4480, 1080), new PixelRect(2560, 0, 4480, 1032), new PixelRect(2560, 1032, 4480, 1080), 1.0, false)
                };

                var window = new SettingsWindow(settings, monitors, ["Spotify"], taskbarTracker: sharedTracker)
                {
                    ShowActivated = false,
                    Opacity = 0,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000
                };
                window.Show();

                // Select Display 2 directly with 1 click (no gatekeeper checkbox required)
                Assert.Equal(2, window.DisplayCardCountForTest);
                window.SelectMonitorCardForTest(@"\\.\DISPLAY2");
                window.SelectWidgetStyleForTest(TaskbarWidgetStyle.SolidCard);
                window.SelectWidgetLayoutForTest(WidgetLayoutStyle.ArtOnly);

                var d1Live = settings.Current.ResolveForMonitor(@"\\.\DISPLAY1");
                var d2Live = settings.Current.ResolveForMonitor(@"\\.\DISPLAY2");
                Assert.Equal(TaskbarWidgetStyle.Seamless, d1Live.WidgetStyle);
                Assert.Equal(WidgetLayoutStyle.Standard, d1Live.WidgetLayout);
                Assert.Equal(TaskbarWidgetStyle.SolidCard, d2Live.WidgetStyle);
                Assert.Equal(WidgetLayoutStyle.ArtOnly, d2Live.WidgetLayout);

                // Reset Display 2 back to shared default
                window.ClickResetDisplayProfileForTest();
                Assert.Equal(WidgetLayoutStyle.Standard, settings.Current.ResolveForMonitor(@"\\.\DISPLAY2").WidgetLayout);

                // Apply Display 2 custom settings to all displays
                window.SelectWidgetStyleForTest(TaskbarWidgetStyle.GlassPill);
                window.SelectWidgetLayoutForTest(WidgetLayoutStyle.CompactSingleLine);
                window.ClickApplyToAllDisplaysForTest();
                window.Close();

                var reloaded = new SettingsService(filePath);
                var d1 = reloaded.Current.ResolveForMonitor(@"\\.\DISPLAY1");
                var d2 = reloaded.Current.ResolveForMonitor(@"\\.\DISPLAY2");

                Assert.Equal(TaskbarWidgetStyle.GlassPill, d1.WidgetStyle);
                Assert.Equal(WidgetLayoutStyle.CompactSingleLine, d1.WidgetLayout);
                Assert.Equal(TaskbarWidgetStyle.GlassPill, d2.WidgetStyle);
                Assert.Equal(WidgetLayoutStyle.CompactSingleLine, d2.WidgetLayout);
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
    public void TaskbarLayoutSolver_SecondaryMonitor_IgnoresBogusFullSpanTaskListAndPlacesCleanly()
    {
        var settings = new AppSettings
        {
            Alignment = TaskbarAlignment.Left,
            WidgetWidth = 248,
            LeftOffsetPx = 12,
            WidgetLayout = WidgetLayoutStyle.Standard
        };

        // Exact live Shell_SecondaryTrayWnd uninitialized full-span bounds
        var centeredZone = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(2560, 1284, 4480, 1332),
            StartRect: new PixelRect(2560, 1284, 2608, 1332),
            TaskListRect: new PixelRect(2608, 1284, 4480, 1332),
            TrayNotifyRect: null,
            DpiScale: 1.0,
            IsSecondary: true,
            IsTaskbarCentered: true);

        var centeredSolved = TaskbarLayoutSolver.Solve(centeredZone, settings);
        Assert.True(centeredSolved.FitsCleanly);
        Assert.False(centeredSolved.UsedFallbackSide);
        Assert.Equal(248, centeredSolved.WidthPx);
        Assert.Equal(2576, centeredSolved.LeftPx);
        Assert.Equal(WidgetLayoutStyle.Standard, centeredSolved.EffectiveLayout);

        var leftAlignedZone = centeredZone with { IsTaskbarCentered = false };
        var leftSolved = TaskbarLayoutSolver.Solve(leftAlignedZone, settings);
        Assert.True(leftSolved.FitsCleanly);
        Assert.True(leftSolved.UsedFallbackSide);
        Assert.True(leftSolved.LeftPx + leftSolved.WidthPx <= 4480 - 116);
    }

    private static Rect GetElementBoundsInRoot(FrameworkElement element, FrameworkElement root)
        => element.TransformToAncestor(root).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    [Fact]
    public void WidgetWindow_ArtOnly_IsPixelCenteredAcrossAllStylesThemesProgressAndControls()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_ArtCenter_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widget.Show();
                var activeTrack = MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    Title = "Centered Cover Test",
                    Artist = "TaskbarBeat",
                    IsPlaying = true,
                    StartTime = TimeSpan.Zero,
                    EndTime = TimeSpan.FromMinutes(3),
                    Position = TimeSpan.FromSeconds(45),
                    LastUpdatedTime = DateTimeOffset.UtcNow
                };

                var zone = new TaskbarZoneSnapshot(
                    TaskbarRect: new PixelRect(0, 1392, 2560, 1440),
                    StartRect: new PixelRect(948, 1392, 993, 1440),
                    TaskListRect: new PixelRect(993, 1392, 1437, 1440),
                    TrayNotifyRect: new PixelRect(2238, 1392, 2560, 1440),
                    DpiScale: 1.0,
                    IsSecondary: false);

                foreach (var style in Enum.GetValues<TaskbarWidgetStyle>())
                {
                    foreach (var themePref in new[] { ThemePreference.Dark, ThemePreference.Light })
                    {
                        foreach (bool showProgress in new[] { false, true })
                        {
                            foreach (var ctrlMode in Enum.GetValues<ControlDisplayMode>())
                            {
                                settings.Update(s =>
                                {
                                    s.WidgetStyle = style;
                                    s.Theme = themePref;
                                    s.WidgetLayout = WidgetLayoutStyle.ArtOnly;
                                    s.ShowProgressBar = showProgress;
                                    s.ControlMode = ctrlMode;
                                    s.EnableVisualizer = true;
                                });

                                var solved = TaskbarLayoutSolver.Solve(zone, settings.Current);
                                widget.Width = solved.WidthPx;
                                widget.Height = solved.HeightPx;
                                widget.ApplyMediaForTest(activeTrack);
                                widget.SetHoverStateForTest(hovered: true, hasActiveMedia: true);
                                widget.UpdateLayout();

                                double rootW = widget.RootBorderElement.ActualWidth;
                                double rootH = widget.RootBorderElement.ActualHeight;
                                var artBounds = GetElementBoundsInRoot(widget.ArtContainerElement, widget.RootBorderElement);

                                double artCenterX = artBounds.Left + (artBounds.Width / 2.0);
                                double artCenterY = artBounds.Top + (artBounds.Height / 2.0);
                                double expectedCenterX = rootW / 2.0;
                                double expectedCenterY = rootH / 2.0;

                                Assert.True(
                                    Math.Abs(artCenterX - expectedCenterX) <= 1.0,
                                    $"ArtOnly X center off for {style}/{themePref}/prog={showProgress}/{ctrlMode}: artCenterX={artCenterX:F2}, rootCenterX={expectedCenterX:F2}, bounds={artBounds}");
                                Assert.True(
                                    Math.Abs(artCenterY - expectedCenterY) <= 1.0,
                                    $"ArtOnly Y center off for {style}/{themePref}/prog={showProgress}/{ctrlMode}: artCenterY={artCenterY:F2}, rootCenterY={expectedCenterY:F2}, bounds={artBounds}");

                                Assert.True(artBounds.Left >= 1.0 && artBounds.Top >= 1.0, $"ArtOnly clipped top-left: {artBounds}");
                                Assert.True(artBounds.Right <= rootW - 1.0 && artBounds.Bottom <= rootH - 1.0, $"ArtOnly clipped bottom-right: {artBounds} vs {rootW}x{rootH}");

                                Assert.Equal(0.0, widget.HoverOverlayElement.Opacity, precision: 2);
                                Assert.False(widget.HoverOverlayElement.IsHitTestVisible);
                                Assert.Equal(Visibility.Collapsed, widget.VisualizerCanvasElement.Visibility);
                                Assert.Equal(Visibility.Collapsed, widget.AlwaysControlsElement.Visibility);
                            }
                        }
                    }
                }

                widget.Close();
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

    [Fact]
    public void WidgetWindow_StandardAndCompact_NoOverlapAndStableVerticalCenterWithProgressBar()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_LayoutBounds_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widget.Show();
                var activeTrack = MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    Title = "Very Long Track Title For Layout Overflow Verification",
                    Artist = "Artist Name",
                    IsPlaying = true,
                    StartTime = TimeSpan.Zero,
                    EndTime = TimeSpan.FromMinutes(4),
                    Position = TimeSpan.FromMinutes(1),
                    LastUpdatedTime = DateTimeOffset.UtcNow
                };

                foreach (var layout in new[] { WidgetLayoutStyle.Standard, WidgetLayoutStyle.CompactSingleLine })
                {
                    foreach (double width in new[] { 180.0, 248.0, 340.0 })
                    {
                        foreach (var ctrlMode in Enum.GetValues<ControlDisplayMode>())
                        {
                            settings.Update(s =>
                            {
                                s.WidgetLayout = layout;
                                s.WidgetWidth = width;
                                s.ControlMode = ctrlMode;
                                s.ShowProgressBar = false;
                            });
                            widget.Width = width;
                            widget.Height = 40;
                            widget.ApplyMediaForTest(activeTrack);
                            widget.UpdateLayout();

                            var artNoProg = GetElementBoundsInRoot(widget.ArtContainerElement, widget.RootBorderElement);
                            var textBounds = GetElementBoundsInRoot(widget.TextColumnElement, widget.RootBorderElement);
                            Assert.True(
                                artNoProg.Right <= textBounds.Left + 0.5,
                                $"Art overlaps text for {layout}/{width}/{ctrlMode}: art={artNoProg}, text={textBounds}");

                            if (ctrlMode == ControlDisplayMode.AlwaysVisible)
                            {
                                var ctrlBounds = GetElementBoundsInRoot(widget.AlwaysControlsElement, widget.RootBorderElement);
                                Assert.True(
                                    textBounds.Right <= ctrlBounds.Left + 0.5,
                                    $"Text overlaps AlwaysVisible controls for {layout}/{width}: text={textBounds}, ctrl={ctrlBounds}");
                                Assert.True(
                                    ctrlBounds.Right <= widget.RootBorderElement.ActualWidth + 0.5,
                                    $"Controls clipped for {layout}/{width}: ctrl={ctrlBounds}, rootW={widget.RootBorderElement.ActualWidth}");
                            }

                            settings.Update(s => s.ShowProgressBar = true);
                            widget.ApplyMediaForTest(activeTrack);
                            widget.UpdateLayout();

                            var artWithProg = GetElementBoundsInRoot(widget.ArtContainerElement, widget.RootBorderElement);
                            Assert.True(
                                Math.Abs(artWithProg.Top - artNoProg.Top) <= 0.5,
                                $"ProgressBar shifted ArtContainer vertically for {layout}/{width}/{ctrlMode}: before={artNoProg.Top:F2}, after={artWithProg.Top:F2}");
                        }
                    }
                }

                widget.Close();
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

    [Fact]
    public void WidgetWindow_LiveLayoutTransitions_StandardToArtOnlyAndBack_CleanlyResetsGeometry()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_LayoutSwitch_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widget.Show();
                var track = MediaSessionInfo.Empty with { HasSession = true, Title = "Switch Track", Artist = "Artist", IsPlaying = true };

                // 1. Standard 248px
                settings.Update(s => { s.WidgetLayout = WidgetLayoutStyle.Standard; s.WidgetWidth = 248; });
                widget.Width = 248; widget.Height = 40;
                widget.ApplyMediaForTest(track);
                widget.UpdateLayout();
                Assert.Equal(Visibility.Visible, widget.TextColumnElement.Visibility);
                Assert.Equal(HorizontalAlignment.Left, widget.ArtContainerElement.HorizontalAlignment);

                // 2. ArtOnly 42px
                settings.Update(s => s.WidgetLayout = WidgetLayoutStyle.ArtOnly);
                widget.Width = 42; widget.Height = 40;
                widget.ApplyMediaForTest(track);
                widget.UpdateLayout();
                Assert.Equal(Visibility.Collapsed, widget.TextColumnElement.Visibility);
                var artBounds = GetElementBoundsInRoot(widget.ArtContainerElement, widget.RootBorderElement);
                Assert.True(Math.Abs((artBounds.Left + artBounds.Width / 2.0) - (widget.RootBorderElement.ActualWidth / 2.0)) <= 1.0);

                // 3. CompactSingleLine 220px
                settings.Update(s => { s.WidgetLayout = WidgetLayoutStyle.CompactSingleLine; s.WidgetWidth = 220; });
                widget.Width = 220; widget.Height = 40;
                widget.ApplyMediaForTest(track);
                widget.UpdateLayout();
                Assert.Equal(Visibility.Visible, widget.TextColumnElement.Visibility);
                Assert.Equal(HorizontalAlignment.Left, widget.ArtContainerElement.HorizontalAlignment);
                Assert.Equal(1, System.Windows.Controls.Grid.GetColumnSpan(widget.ArtContainerElement));

                // 4. Back to Standard 248px
                settings.Update(s => { s.WidgetLayout = WidgetLayoutStyle.Standard; s.WidgetWidth = 248; });
                widget.Width = 248; widget.Height = 40;
                widget.ApplyMediaForTest(track);
                widget.UpdateLayout();
                Assert.Equal(Visibility.Visible, widget.TextColumnElement.Visibility);
                Assert.Equal(HorizontalAlignment.Left, widget.ArtContainerElement.HorizontalAlignment);

                widget.Close();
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

    [Fact]
    public void PlaybackHistoryService_RecordsDeduplicatesCapsAndPersistsAtomically()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_History_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "history.json");

        try
        {
            var svc = new PlaybackHistoryService(filePath);
            Assert.False(svc.Record(MediaSessionInfo.Empty));

            for (int i = 1; i <= 55; i++)
            {
                Assert.True(svc.Record(MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    Title = $"Track {i}",
                    Artist = $"Artist {i}",
                    SourceAppId = "Spotify"
                }));
            }

            // Duplicate top entry must be ignored
            Assert.False(svc.Record(MediaSessionInfo.Empty with
            {
                HasSession = true,
                Title = "Track 55",
                Artist = "Artist 55",
                SourceAppId = "Spotify"
            }));

            Assert.Equal(PlaybackHistoryService.MaxEntries, svc.Entries.Count);
            Assert.Equal("Track 55", svc.Entries[0].Title);
            Assert.Equal("Track 55 - Artist 55", PlaybackHistoryService.FormatTrackCopyText(svc.Entries[0]));

            // Reload from disk verifies atomic persistence
            var reloaded = new PlaybackHistoryService(filePath);
            Assert.Equal(PlaybackHistoryService.MaxEntries, reloaded.Entries.Count);
            Assert.Equal("Track 55", reloaded.Entries[0].Title);

            reloaded.Clear();
            Assert.Empty(new PlaybackHistoryService(filePath).Entries);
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
    public void PlaybackHistoryService_CorruptJson_RecoversGracefully()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_HistCorrupt_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "history.json");

        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(filePath, "{ not valid json !!!");
            var svc = new PlaybackHistoryService(filePath);
            Assert.Empty(svc.Entries);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("Speakers (Realtek High Definition Audio)", "Speakers (Realtek HD Audio)")]
    [InlineData("Headphones (Sony WH-1000XM5 Stereo)", "Headphones (Sony WH-1000XM5 Stereo)")]
    [InlineData("ROG PG27AQDM (NVIDIA High Definition Audio)", "ROG PG27AQDM")]
    [InlineData("", "Audio Output")]
    public void AudioVolumeService_ShortenDeviceName_FormatsCleanly(string input, string expectedStart)
    {
        string result = AudioVolumeService.ShortenDeviceName(input);
        if (input == "Headphones (Sony WH-1000XM5 Stereo)")
        {
            Assert.StartsWith("Headphones (", result);
            Assert.True(result.Length <= 38);
        }
        else
        {
            Assert.Equal(expectedStart, result);
        }
    }

    [Fact]
    public void AudioVolumeService_GetActiveOutputDevices_DisposesSafelyAndHandlesInvalidSwitch()
    {
        using var vol = new AudioVolumeService();
        var devices = vol.GetActiveOutputDevices();
        Assert.NotNull(devices);
        Assert.False(vol.SetDefaultOutputDevice(""));
        Assert.False(vol.SetDefaultOutputDevice(null));
    }

    [Fact]
    public void FluentMenuItem_IsChecked_ShowsCheckMarkElement()
    {
        RunOnSta(() =>
        {
            var style = Assert.IsType<Style>(Application.Current!.TryFindResource("FluentMenuItem"));
            var item = new System.Windows.Controls.MenuItem { Header = "Seamless", IsCheckable = true, IsChecked = true, Style = style };
            item.ApplyTemplate();

            var checkMark = item.Template.FindName("CheckMark", item) as System.Windows.Controls.TextBlock;
            Assert.NotNull(checkMark);
        });
    }

    [Fact]
    public void FlyoutWindow_SeekHoverPreview_ComputesAccurateTimestamp()
    {
        var track = MediaSessionInfo.Empty with
        {
            HasSession = true,
            StartTime = TimeSpan.Zero,
            EndTime = TimeSpan.FromMinutes(4),
            Position = TimeSpan.FromSeconds(10)
        };

        Assert.Equal("0:00", FlyoutWindow.ComputeSeekPreviewText(track, 0.0));
        Assert.Equal("2:00", FlyoutWindow.ComputeSeekPreviewText(track, 0.5));
        Assert.Equal("4:00", FlyoutWindow.ComputeSeekPreviewText(track, 1.0));
        Assert.Equal(string.Empty, FlyoutWindow.ComputeSeekPreviewText(MediaSessionInfo.Empty, 0.5));
    }

    [Fact]
    public void FlyoutWindow_CompactFloatingMode_TogglesAndPersistsCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_CompactFloat_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });

                Assert.False(flyout.IsCompactFloatingForTest);
                flyout.ToggleCompactFloatingForTest();
                Assert.True(flyout.IsCompactFloatingForTest);
                Assert.True(new SettingsService(filePath).Current.IsCompactFloating);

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

    [Fact]
    public void FlyoutWindow_HistoryDrawer_RendersRecordedTracksAndClears()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_FlyoutHist_{Guid.NewGuid():N}");
        string settingsPath = Path.Combine(tempDir, "settings.json");
        string historyPath = Path.Combine(tempDir, "history.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(settingsPath);
                var history = new PlaybackHistoryService(historyPath);
                history.Record(MediaSessionInfo.Empty with { HasSession = true, Title = "Midnight City", Artist = "M83", SourceAppId = "Spotify" });

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { }, history);
                Assert.Equal(Visibility.Collapsed, flyout.HistoryPanelElement.Visibility);
                flyout.ToggleHistoryForTest();
                Assert.Equal(Visibility.Visible, flyout.HistoryPanelElement.Visibility);

                history.Clear();
                Assert.Empty(history.Entries);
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

    [Fact]
    public void SettingsWindow_SearchIndex_FindsTurkishAndEnglishSettingsAndNavigates()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_Search_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var sharedTracker = new TaskbarTracker();
                var settings = new SettingsService(filePath);
                var window = new SettingsWindow(settings, [], ["Spotify"], taskbarTracker: sharedTracker)
                {
                    ShowActivated = false,
                    Opacity = 0,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000
                };
                window.Show();

                Assert.Contains(window.SearchSettingsForTest("görselleştirici"), r => r.PageIndex == 3);
                Assert.Contains(window.SearchSettingsForTest("history"), r => r.PageIndex == 2);
                Assert.Contains(window.SearchSettingsForTest("accent"), r => r.PageIndex == 0);
                Assert.Empty(window.SearchSettingsForTest("zzznonexistentzzz"));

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

    private static int CountLogicalComboBoxes(DependencyObject root)
    {
        int count = root is System.Windows.Controls.ComboBox ? 1 : 0;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject dep)
            {
                count += CountLogicalComboBoxes(dep);
            }
        }
        return count;
    }

    [Fact]
    public void SettingsWindow_VisualStyleCardsAndAccentSwatches_SyncWithSettings()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_VisualCards_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var sharedTracker = new TaskbarTracker();
                var settings = new SettingsService(filePath);
                var window = new SettingsWindow(settings, [], ["Spotify"], taskbarTracker: sharedTracker)
                {
                    ShowActivated = false,
                    Opacity = 0,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000
                };
                window.Show();

                // Verify zero duplicate dropdowns remain alongside visual cards / accent swatches
                Assert.Equal(3, CountLogicalComboBoxes(window.PageGeneralElement)); // Language, Theme, AccentMode
                Assert.Equal(4, CountLogicalComboBoxes(window.PageTaskbarElement)); // Alignment, ControlMode, IdleMode, HideDelay

                Assert.Equal(ThemeService.AccentPresets.Length, window.AccentSwatchButtonsForTest.Count);
                window.SelectWidgetStyleForTest(TaskbarWidgetStyle.SolidCard);
                window.SelectWidgetLayoutForTest(WidgetLayoutStyle.ArtOnly);
                window.SelectAccentPresetForTest(1); // Windows Blue (#0078D4)

                Assert.True(window.CardStyleSolidForTest.IsChecked);
                Assert.True(window.CardLayoutArtOnlyForTest.IsChecked);
                Assert.True(window.AccentSwatchButtonsForTest[1].IsChecked);
                window.Close();

                var reloaded = new SettingsService(filePath);
                Assert.Equal(TaskbarWidgetStyle.SolidCard, reloaded.Current.WidgetStyle);
                Assert.Equal(WidgetLayoutStyle.ArtOnly, reloaded.Current.WidgetLayout);
                Assert.Equal(AccentColorMode.Fixed, reloaded.Current.AccentMode);
                Assert.Equal(ThemeService.AccentPresets[1].Hex, reloaded.Current.CustomAccentHex);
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

    private static void FlushDispatcher()
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    }

    [Fact]
    public void WidgetWindow_TaskbarLyrics_RespectsToggleMasterSwitchProgressBarOffAndSeekBack()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_LyricsWidget_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widget.Show();

                IReadOnlyList<LyricLine> lyrics =
                [
                    new LyricLine(TimeSpan.FromSeconds(10), "Line 1"),
                    new LyricLine(TimeSpan.FromSeconds(20), "Line 2")
                ];

                MediaSessionInfo MakeMedia(TimeSpan pos, bool playing = true) => MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceAppId = "Spotify",
                    SourceDisplayName = "Spotify",
                    Title = "Midnight City",
                    Artist = "M83",
                    IsPlaying = playing,
                    Position = pos,
                    StartTime = TimeSpan.Zero,
                    EndTime = TimeSpan.FromMinutes(3),
                    LastUpdatedTime = DateTimeOffset.UtcNow,
                    PlaybackRate = 1.0
                };

                // 1. ShowLyricsOnTaskbar = false -> Artist shown even when lyrics loaded
                settings.Update(s =>
                {
                    s.EnableSyncedLyrics = true;
                    s.ShowLyricsOnTaskbar = false;
                    s.WidgetLayout = WidgetLayoutStyle.Standard;
                });
                widget.SetLyrics(lyrics);
                widget.ApplyMediaForTest(MakeMedia(TimeSpan.FromSeconds(12)));
                FlushDispatcher();
                Assert.Equal("M83", widget.ArtistTextElement.Text);

                // 2. ShowLyricsOnTaskbar = true + EnableSyncedLyrics = false -> Master switch enforced
                settings.Update(s =>
                {
                    s.EnableSyncedLyrics = false;
                    s.ShowLyricsOnTaskbar = true;
                });
                FlushDispatcher();
                Assert.Equal("M83", widget.ArtistTextElement.Text);

                // 3. Both enabled + ShowProgressBar = false -> still updates lyrics on tick & seek-back reverts
                settings.Update(s =>
                {
                    s.EnableSyncedLyrics = true;
                    s.ShowLyricsOnTaskbar = true;
                    s.ShowProgressBar = false;
                });
                FlushDispatcher();
                Assert.Equal("♪ Line 1", widget.ArtistTextElement.Text);
                Assert.Equal(Visibility.Collapsed, widget.ProgressHostElement.Visibility);

                widget.ApplyMediaForTest(MakeMedia(TimeSpan.FromSeconds(22)));
                widget.UpdateProgressBarForTest();
                Assert.Equal("♪ Line 2", widget.ArtistTextElement.Text);

                widget.ApplyMediaForTest(MakeMedia(TimeSpan.FromSeconds(3)));
                widget.UpdateProgressBarForTest();
                Assert.Equal("M83", widget.ArtistTextElement.Text);

                // 4. Advance back into lyric line, then toggle ShowLyricsOnTaskbar OFF live -> restores Artist
                widget.ApplyMediaForTest(MakeMedia(TimeSpan.FromSeconds(12)));
                widget.UpdateProgressBarForTest();
                Assert.Equal("♪ Line 1", widget.ArtistTextElement.Text);

                settings.Update(s => s.ShowLyricsOnTaskbar = false);
                FlushDispatcher();
                Assert.Equal("M83", widget.ArtistTextElement.Text);

                // 5. Re-enable, then pause -> restores Artist immediately
                settings.Update(s => s.ShowLyricsOnTaskbar = true);
                FlushDispatcher();
                Assert.Equal("♪ Line 1", widget.ArtistTextElement.Text);

                widget.ApplyMediaForTest(MakeMedia(TimeSpan.FromSeconds(12), playing: false));
                Assert.Equal("M83", widget.ArtistTextElement.Text);

                // 6. Resume, then clear lyrics (track change) -> restores Artist immediately
                widget.ApplyMediaForTest(MakeMedia(TimeSpan.FromSeconds(12), playing: true));
                Assert.Equal("♪ Line 1", widget.ArtistTextElement.Text);

                widget.SetLyrics(Array.Empty<LyricLine>());
                Assert.Equal("M83", widget.ArtistTextElement.Text);

                widget.Close();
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

    [Fact]
    public void WidgetWindow_TaskbarLyrics_ContextMenuToggleAndPerMonitorIsolation()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_LyricsCtx_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                settings.Update(s =>
                {
                    s.EnableSyncedLyrics = false;
                    s.ShowLyricsOnTaskbar = false;
                    s.TargetMonitorDevice = AppSettings.AllMonitorsToken;
                    s.SetMonitorProfile(@"\\.\DISPLAY2", new MonitorWidgetProfile
                    {
                        Enabled = true,
                        WidgetLayout = WidgetLayoutStyle.ArtOnly
                    });
                    s.SetMonitorProfile(@"\\.\DISPLAY1", new MonitorWidgetProfile
                    {
                        Enabled = true,
                        WidgetLayout = WidgetLayoutStyle.CompactSingleLine
                    });
                });

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widgetArtOnly = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { }, boundMonitorDevice: @"\\.\DISPLAY2")
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };
                var widgetCompact = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { }, boundMonitorDevice: @"\\.\DISPLAY1")
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widgetArtOnly.Show();
                widgetCompact.Show();

                IReadOnlyList<LyricLine> lyrics = [new LyricLine(TimeSpan.FromSeconds(5), "Synced Line")];
                var playing = MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceAppId = "Spotify",
                    SourceDisplayName = "Spotify",
                    Title = "Song",
                    Artist = "Artist",
                    IsPlaying = true,
                    Position = TimeSpan.FromSeconds(8),
                    StartTime = TimeSpan.Zero,
                    EndTime = TimeSpan.FromMinutes(3),
                    LastUpdatedTime = DateTimeOffset.UtcNow,
                    PlaybackRate = 1.0
                };

                // Turning ON from OFF/OFF enables both ShowLyricsOnTaskbar and EnableSyncedLyrics
                widgetArtOnly.ToggleTaskbarLyricsFromContextMenuForTest();
                Assert.True(settings.Current.EnableSyncedLyrics);
                Assert.True(settings.Current.ShowLyricsOnTaskbar);

                // Turning OFF disables only ShowLyricsOnTaskbar while preserving EnableSyncedLyrics = true
                widgetArtOnly.ToggleTaskbarLyricsFromContextMenuForTest();
                Assert.True(settings.Current.EnableSyncedLyrics);
                Assert.False(settings.Current.ShowLyricsOnTaskbar);

                // Re-enable and verify persistence + per-monitor ArtOnly & CompactSingleLine isolation
                widgetArtOnly.ToggleTaskbarLyricsFromContextMenuForTest();
                widgetArtOnly.SetLyrics(lyrics);
                widgetCompact.SetLyrics(lyrics);
                widgetArtOnly.ApplyMediaForTest(playing);
                widgetCompact.ApplyMediaForTest(playing);
                FlushDispatcher();

                widgetArtOnly.UpdateProgressBarForTest();
                widgetCompact.UpdateProgressBarForTest();

                Assert.Equal(Visibility.Collapsed, widgetArtOnly.TextColumnElement.Visibility);
                var artistClip = Assert.IsAssignableFrom<FrameworkElement>(widgetCompact.ArtistTextElement.Parent);
                Assert.Equal(Visibility.Collapsed, artistClip.Visibility);

                settings.FlushPendingSave();
                var reloaded = new SettingsService(filePath);
                Assert.True(reloaded.Current.EnableSyncedLyrics);
                Assert.True(reloaded.Current.ShowLyricsOnTaskbar);

                widgetArtOnly.Close();
                widgetCompact.Close();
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

    [Fact]
    public void FlyoutWindow_LyricsPanel_CollapsesWhenDisabledOrSessionEnds()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_LyricsFlyout_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                settings.Update(s => s.EnableSyncedLyrics = true);

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var playingNoTimeline = MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceAppId = "Spotify",
                    SourceDisplayName = "Spotify",
                    Title = "Track",
                    Artist = "Artist",
                    IsPlaying = true,
                    Position = TimeSpan.FromSeconds(5),
                    StartTime = TimeSpan.Zero,
                    EndTime = TimeSpan.Zero,
                    LastUpdatedTime = DateTimeOffset.UtcNow,
                    PlaybackRate = 1.0
                };

                flyout.ApplyMediaForTest(playingNoTimeline);
                flyout.SetLyrics([new LyricLine(TimeSpan.FromSeconds(1), "Hello world")]);
                flyout.ToggleLyricsForTest();
                Assert.Equal(Visibility.Visible, flyout.LyricsPanelElement.Visibility);
                Assert.Equal(Visibility.Visible, flyout.LyricsToggleButtonElement.Visibility);

                // Disabling EnableSyncedLyrics collapses both panel and toggle button immediately (even with invalid timeline)
                settings.Update(s => s.EnableSyncedLyrics = false);
                FlushDispatcher();
                Assert.Equal(Visibility.Collapsed, flyout.LyricsPanelElement.Visibility);
                Assert.Equal(Visibility.Collapsed, flyout.LyricsToggleButtonElement.Visibility);

                // Re-enabling shows panel again; ending media session collapses panel immediately
                settings.Update(s => s.EnableSyncedLyrics = true);
                FlushDispatcher();
                Assert.Equal(Visibility.Visible, flyout.LyricsPanelElement.Visibility);

                flyout.ApplyMediaForTest(MediaSessionInfo.Empty);
                Assert.Equal(Visibility.Collapsed, flyout.LyricsPanelElement.Visibility);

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

    [Fact]
    public void SettingsWindow_TaskbarLyrics_AvailabilityExternalSyncAndSearch()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_LyricsSettings_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var sharedTracker = new TaskbarTracker();
                var settings = new SettingsService(filePath);
                settings.Update(s =>
                {
                    s.EnableSyncedLyrics = false;
                    s.ShowLyricsOnTaskbar = true;
                });

                var window = new SettingsWindow(settings, [], ["Spotify"], taskbarTracker: sharedTracker)
                {
                    ShowActivated = false,
                    Opacity = 0,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000
                };
                window.Show();

                Assert.False(window.ChkTaskbarLyricsForTest.IsEnabled);

                // Enable synced lyrics externally -> taskbar lyrics toggle becomes enabled
                settings.Update(s => s.EnableSyncedLyrics = true);
                FlushDispatcher();
                Assert.True(window.ChkTaskbarLyricsForTest.IsEnabled);
                Assert.True(window.ChkTaskbarLyricsForTest.IsChecked);

                // External toggle OFF (e.g. from tray or context menu) syncs checkbox live
                settings.Update(s => s.ShowLyricsOnTaskbar = false);
                FlushDispatcher();
                Assert.False(window.ChkTaskbarLyricsForTest.IsChecked);

                // Modifying another setting in SettingsWindow must NOT revert ShowLyricsOnTaskbar back to true
                window.SelectWidgetStyleForTest(TaskbarWidgetStyle.GlassPill);
                Assert.False(settings.Current.ShowLyricsOnTaskbar);

                // Bilingual search finds Taskbar Lyrics on Page 1
                Assert.Contains(window.SearchSettingsForTest("sistem tepsisi"), r => r.PageIndex == 1);
                Assert.Contains(window.SearchSettingsForTest("lyrics"), r => r.PageIndex == 1);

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
    public void WidgetWindow_ContextMenu_PointHitTestAndForegroundDismissLogic()
    {
        var rects = new[]
        {
            new PixelRect(10, 1000, 220, 1380),   // Main menu
            new PixelRect(218, 1180, 410, 1360)   // Open submenu
        };

        // Inside main menu and submenu
        Assert.True(WidgetWindow.IsPointInsideAnyRect(50, 1100, rects));
        Assert.True(WidgetWindow.IsPointInsideAnyRect(300, 1250, rects));
        // Outside both (desktop, taskbar, secondary monitor)
        Assert.False(WidgetWindow.IsPointInsideAnyRect(500, 500, rects));
        Assert.False(WidgetWindow.IsPointInsideAnyRect(100, 1410, rects));
        Assert.False(WidgetWindow.IsPointInsideAnyRect(2700, 800, rects));

        var ownPid = 1000u;
        var otherPid = 2000u;
        var fgOpen = new IntPtr(0x1234);
        var fgOther = new IntPtr(0x5678);

        // Same external window that was already foreground at open must KEEP menu open (instant-close regression test)
        Assert.False(WidgetWindow.ShouldDismissContextMenuOnForegroundChange(fgOpen, fgOpen, otherPid, ownPid, 5000.0, isShellOverlayForeground: false));
        // Different external window within 250ms settle window (e.g. HideFlyout restoring fg) -> keep open
        Assert.False(WidgetWindow.ShouldDismissContextMenuOnForegroundChange(fgOther, fgOpen, otherPid, ownPid, 80.0, isShellOverlayForeground: false));
        // Own process holds foreground -> keep open
        Assert.False(WidgetWindow.ShouldDismissContextMenuOnForegroundChange(fgOther, fgOpen, ownPid, ownPid, 500.0, isShellOverlayForeground: false));
        // Different external process takes foreground after 250ms (Alt+Tab / app switch) -> dismiss
        Assert.True(WidgetWindow.ShouldDismissContextMenuOnForegroundChange(fgOther, fgOpen, otherPid, ownPid, 300.0, isShellOverlayForeground: false));
        // Shell overlay (Start Menu / Action Center) -> dismiss immediately even during settle window
        Assert.True(WidgetWindow.ShouldDismissContextMenuOnForegroundChange(fgOpen, fgOpen, otherPid, ownPid, 10.0, isShellOverlayForeground: true));
    }

    [Fact]
    public void WidgetWindow_ContextMenu_VisualStyleAndPlacementAvoidShadowClippingAndDoubleShadow()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_CtxVisual_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widget.Show();
                var menu = widget.WidgetContextMenuElement;

                Assert.False(menu.HasDropShadow);
                Assert.Equal(PlacementMode.MousePoint, menu.Placement);
                Assert.Equal(0.0, menu.HorizontalOffset);
                Assert.Equal(0.0, menu.VerticalOffset);
                Assert.Equal(PlacementMode.MousePoint, System.Windows.Controls.ContextMenuService.GetPlacement(widget));
                Assert.Equal(0.0, System.Windows.Controls.ContextMenuService.GetHorizontalOffset(widget));
                Assert.Equal(0.0, System.Windows.Controls.ContextMenuService.GetVerticalOffset(widget));

                widget.Close();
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

    [Fact]
    public void WidgetWindow_ContextMenu_OpenAndDismissLifecycle_CleansHoverAndUnhooksMouseWatcher()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_CtxLifecycle_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                settings.Update(s => s.ControlMode = ControlDisplayMode.OnHover);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                widget.Show();
                widget.SetHoverStateForTest(hovered: true, hasActiveMedia: true);
                Assert.True(widget.HoverOverlayElement.IsHitTestVisible);

                widget.WidgetContextMenuElement.IsOpen = true;
                FlushDispatcher();
                Assert.True(widget.WidgetContextMenuElement.IsOpen);
                Assert.False(widget.HoverOverlayElement.IsHitTestVisible);
                Assert.True(widget.IsMenuWatchersActiveForTest);

                // Inside click keeps menu open; outside click closes menu and unhooks BOTH watchers
                var rects = widget.GetOpenContextMenuRectsForTest();
                Assert.NotEmpty(rects);
                var r = rects[0];
                widget.SimulateGlobalMouseDownForTest((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
                FlushDispatcher();
                Assert.True(widget.WidgetContextMenuElement.IsOpen);

                widget.SimulateGlobalMouseDownForTest(r.Right + 100, r.Bottom + 100);
                FlushDispatcher();
                Assert.False(widget.WidgetContextMenuElement.IsOpen);
                Assert.False(widget.IsMenuWatchersActiveForTest);

                // Escape key dismisses menu and unhooks both watchers
                widget.WidgetContextMenuElement.IsOpen = true;
                FlushDispatcher();
                Assert.True(widget.IsMenuWatchersActiveForTest);
                widget.SimulateEscapeKeyForTest();
                FlushDispatcher();
                Assert.False(widget.WidgetContextMenuElement.IsOpen);
                Assert.False(widget.IsMenuWatchersActiveForTest);

                // Opening again and closing the widget directly must also leave no active hook
                widget.WidgetContextMenuElement.IsOpen = true;
                FlushDispatcher();
                widget.Close();
                Assert.False(widget.IsMenuWatchersActiveForTest);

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

    [Fact]
    public void FlyoutWindow_HideFlyout_ClosesOpenChildContextMenus()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_FlyoutCtx_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });

                Assert.NotNull(flyout.SleepTimerMenuElement);
                flyout.SleepTimerMenuElement!.IsOpen = true;
                FlushDispatcher();
                Assert.True(flyout.SleepTimerMenuElement.IsOpen);

                flyout.HideFlyout();
                FlushDispatcher();
                Assert.False(flyout.SleepTimerMenuElement.IsOpen);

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

    [Fact]
    public void FlyoutWindow_ContextMenu_WorksInFloatingAndCompactModesAndClosesOnDeactivate()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_FlyoutFloatCtx_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                settings.Update(s =>
                {
                    s.IsFloatingMode = true;
                    s.Language = AppLanguage.Turkish;
                });

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { }, exitApp: () => { });
                var palette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);
                flyout.SyncFloatingState(settings.Current, new Rect(-20000, -20000, 248, 40), new Rect(-20000, -20000, 1920, 1040), palette);

                var menu = flyout.FlyoutContextMenuElement;
                Assert.NotNull(menu);
                Assert.False(menu.HasDropShadow);
                Assert.Equal(PlacementMode.MousePoint, menu.Placement);

                menu.IsOpen = true;
                FlushDispatcher();
                Assert.True(menu.IsOpen);

                var dockItem = menu.Items.OfType<System.Windows.Controls.MenuItem>().First(m => m.Name == "FlyCtxDockToggle");
                var compactItem = menu.Items.OfType<System.Windows.Controls.MenuItem>().First(m => m.Name == "FlyCtxCompactFloat");
                Assert.Equal("Görev Çubuğuna Geri Sabitle", dockItem.Header);
                Assert.Equal(Visibility.Visible, compactItem.Visibility);

                // Even in floating mode, HideFlyout/closing clears open child menus cleanly
                flyout.HideFlyout();
                FlushDispatcher();
                Assert.False(menu.IsOpen);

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

    [Fact]
    public void WidgetWindow_EqBadge_OnlyVisibleInArtOnlyModeWhilePlaying()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_EqBadge_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };
                widget.Show();

                MediaSessionInfo MakeMedia(bool playing) => MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceAppId = "Spotify",
                    SourceDisplayName = "Spotify",
                    Title = "Song",
                    Artist = "Artist",
                    IsPlaying = playing,
                    LastUpdatedTime = DateTimeOffset.UtcNow
                };

                // Standard playing -> EqBadge hidden
                settings.Update(s => s.WidgetLayout = WidgetLayoutStyle.Standard);
                widget.ApplyMediaForTest(MakeMedia(playing: true));
                FlushDispatcher();
                Assert.Equal(Visibility.Collapsed, widget.EqBadgeElement.Visibility);

                // CompactSingleLine playing -> EqBadge hidden
                settings.Update(s => s.WidgetLayout = WidgetLayoutStyle.CompactSingleLine);
                widget.ApplyMediaForTest(MakeMedia(playing: true));
                FlushDispatcher();
                Assert.Equal(Visibility.Collapsed, widget.EqBadgeElement.Visibility);

                // ArtOnly playing -> EqBadge visible at bottom-right of album cover
                settings.Update(s => s.WidgetLayout = WidgetLayoutStyle.ArtOnly);
                widget.ApplyMediaForTest(MakeMedia(playing: true));
                FlushDispatcher();
                Assert.Equal(Visibility.Visible, widget.EqBadgeElement.Visibility);
                Assert.Equal(HorizontalAlignment.Right, widget.EqBadgeElement.HorizontalAlignment);
                Assert.Equal(VerticalAlignment.Bottom, widget.EqBadgeElement.VerticalAlignment);

                // ArtOnly paused -> EqBadge hidden
                widget.ApplyMediaForTest(MakeMedia(playing: false));
                Assert.Equal(Visibility.Collapsed, widget.EqBadgeElement.Visibility);

                // Flyout: EqBadge hidden when live visualizer is enabled, visible when disabled
                settings.Update(s => s.EnableVisualizer = true);
                flyout.ApplyMediaForTest(MakeMedia(playing: true));
                FlushDispatcher();
                Assert.Equal(Visibility.Collapsed, flyout.FlyoutEqBadgeElement.Visibility);

                settings.Update(s => s.EnableVisualizer = false);
                FlushDispatcher();
                Assert.Equal(Visibility.Visible, flyout.FlyoutEqBadgeElement.Visibility);

                widget.Close();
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

    [Fact]
    public void AudioVisualizer_WidgetAndFlyout_ReceiveIdenticalSynchronizedNormalizedFrames()
    {
        // 1. Pure linear scaling parity check across low/mid/peak levels
        foreach (float level in new[] { 0.05f, 0.42f, 1.0f })
        {
            double widgetH = SpectrumAnalyzer.ComputeBarHeight(level, canvasHeight: 20.0, minBarHeight: 2.0, verticalPadding: 2.0);
            double flyoutH = SpectrumAnalyzer.ComputeBarHeight(level, canvasHeight: 20.0, minBarHeight: 2.0, verticalPadding: 2.0);
            double widgetNorm = (widgetH - 2.0) / (20.0 - 2.0 - 2.0);
            double flyoutNorm = (flyoutH - 2.0) / (20.0 - 2.0 - 2.0);
            Assert.Equal(level, widgetNorm, precision: 3);
            Assert.Equal(widgetNorm, flyoutNorm, precision: 3);
        }

        // 2. Shared-clock broadcast parity across real STA WidgetWindow + FlyoutWindow
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_VisSync_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                settings.Update(s =>
                {
                    s.EnableVisualizer = true;
                    s.WidgetLayout = WidgetLayoutStyle.Standard;
                    s.VisualizerMode = VisualizerStyle.Bars;
                });

                var palette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                var playing = MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceAppId = "Spotify",
                    SourceDisplayName = "Spotify",
                    Title = "Sync Track",
                    Artist = "Tester",
                    IsPlaying = true,
                    LastUpdatedTime = DateTimeOffset.UtcNow
                };

                widget.Show();
                widget.SetSettingsPreviewActive(true);
                widget.ApplyMediaForTest(playing);
                widget.ApplyPlacementMetricsForTest(widthDip: 248, heightDip: 38, effectiveScale: 1.0);

                flyout.ApplyPalette(palette);
                flyout.Show();
                flyout.ApplyMediaForTest(playing);
                flyout.UpdateLayout();

                Assert.Equal(2, viz.ActiveConsumerCount);

                float[] testFrame = [0.05f, 0.15f, 0.30f, 0.50f, 0.72f, 0.90f, 1.00f, 0.80f, 0.60f, 0.40f, 0.22f, 0.08f];
                viz.DispatchTestFrame(testFrame);

                double wUsable = widget.VisualizerCanvasElement.ActualHeight - 2.0 - 2.0;
                double fUsable = flyout.FlyoutVisualizerCanvasElement.ActualHeight - 2.0 - 2.0;
                Assert.True(wUsable > 5 && fUsable > 5);

                for (int i = 0; i < testFrame.Length; i++)
                {
                    double wNorm = (widget.VisualizerBarsForTest[i].Height - 2.0) / wUsable;
                    double fNorm = (flyout.FlyoutVisualizerBarsForTest[i].Height - 2.0) / fUsable;
                    Assert.True(Math.Abs(wNorm - fNorm) <= 0.02, $"Band {i} diverged: widget={wNorm:F3}, flyout={fNorm:F3}");
                }

                widget.Close();
                flyout.Close();
                Assert.Equal(0, viz.ActiveConsumerCount);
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
    public void DisplayProfileResolver_RecommendsOptimalScaleAndWidthAcrossLaptopAndDesktopScreens()
    {
        // 1366x768 @ 100% compact laptop
        var compact1366 = DisplayProfileResolver.Recommend(1366, 768, taskbarHeightPx: 40, dpiScale: 1.0, isLaptop: true);
        Assert.Equal(DisplayClass.CompactLaptop, compact1366.DisplayClass);
        Assert.Equal(0.88, compact1366.WidgetScale, precision: 2);
        Assert.Equal(224, compact1366.RecommendedWidthDip);

        // 1920x1080 @ 150% laptop (1280x720 logical)
        var fhd150 = DisplayProfileResolver.Recommend(1920, 1080, taskbarHeightPx: 72, dpiScale: 1.5, isLaptop: true);
        Assert.Equal(DisplayClass.CompactLaptop, fhd150.DisplayClass);
        Assert.Equal(0.88, fhd150.WidgetScale, precision: 2);
        Assert.Equal(224, fhd150.RecommendedWidthDip);
        Assert.Equal(1280, fhd150.LogicalWidthDip);
        Assert.Equal(720, fhd150.LogicalHeightDip);

        // 1920x1080 @ 125% laptop (Windows default baseline: 1536x864 logical) & 2880x1800 @ 200% OLED laptop (1440x900 logical)
        var fhd125 = DisplayProfileResolver.Recommend(1920, 1080, taskbarHeightPx: 60, dpiScale: 1.25, isLaptop: true);
        Assert.Equal(DisplayClass.StandardLaptop, fhd125.DisplayClass);
        Assert.Equal(0.92, fhd125.WidgetScale, precision: 2);
        Assert.Equal(244, fhd125.RecommendedWidthDip);

        var oled200 = DisplayProfileResolver.Recommend(2880, 1800, taskbarHeightPx: 96, dpiScale: 2.0, isLaptop: true);
        Assert.Equal(DisplayClass.StandardLaptop, oled200.DisplayClass);
        Assert.Equal(0.92, oled200.WidgetScale, precision: 2);
        Assert.Equal(244, oled200.RecommendedWidthDip);

        // Desktop FHD @ 100% vs QHD @ 125% (Windows hi-DPI desktop)
        var fhdDesktop100 = DisplayProfileResolver.Recommend(1920, 1080, taskbarHeightPx: 48, dpiScale: 1.0, isLaptop: false);
        Assert.Equal(DisplayClass.FullHdDesktop, fhdDesktop100.DisplayClass);
        Assert.Equal(1.00, fhdDesktop100.WidgetScale, precision: 2);
        Assert.Equal(248, fhdDesktop100.RecommendedWidthDip);

        var qhdDesktop125 = DisplayProfileResolver.Recommend(2560, 1440, taskbarHeightPx: 60, dpiScale: 1.25, isLaptop: false);
        Assert.Equal(DisplayClass.FullHdDesktop, qhdDesktop125.DisplayClass);
        Assert.Equal(0.96, qhdDesktop125.WidgetScale, precision: 2);
        Assert.Equal(244, qhdDesktop125.RecommendedWidthDip);

        // 2560x1440 @ 100% desktop
        var qhd = DisplayProfileResolver.Recommend(2560, 1440, taskbarHeightPx: 48, dpiScale: 1.0, isLaptop: false);
        Assert.Equal(DisplayClass.QhdHiDpiDesktop, qhd.DisplayClass);
        Assert.Equal(1.00, qhd.WidgetScale, precision: 2);
        Assert.Equal(248, qhd.RecommendedWidthDip);

        // 3440x1440 @ 100% ultrawide
        var uw = DisplayProfileResolver.Recommend(3440, 1440, taskbarHeightPx: 48, dpiScale: 1.0, isLaptop: false);
        Assert.Equal(DisplayClass.UltrawideOr4K, uw.DisplayClass);
        Assert.Equal(1.06, uw.WidgetScale, precision: 2);
        Assert.Equal(284, uw.RecommendedWidthDip);

        // Compact 40px taskbar caps MaxSafeScaleForTaskbar at 1.00x
        var tightBar = DisplayProfileResolver.Recommend(1920, 1080, taskbarHeightPx: 40, dpiScale: 1.0, isLaptop: true);
        Assert.Equal(1.00, tightBar.MaxSafeScaleForTaskbar, precision: 2);

        // OEM manufacturer normalization
        Assert.Equal("ASUS", DisplayProfileResolver.NormalizeManufacturer("ASUSTeK COMPUTER INC."));
        Assert.Equal("Lenovo", DisplayProfileResolver.NormalizeManufacturer("LENOVO"));
        Assert.Equal("HP", DisplayProfileResolver.NormalizeManufacturer("Hewlett-Packard"));
        Assert.Equal("Dell", DisplayProfileResolver.NormalizeManufacturer("Dell Inc."));
        Assert.Equal("MSI", DisplayProfileResolver.NormalizeManufacturer("Micro-Star International Co., Ltd."));
        Assert.Equal("Laptop", new HardwareDeviceInfo("To be filled by O.E.M.", "System Product Name", IsLaptop: true).FormatShortName(AppLanguage.English));
        Assert.Equal("Masaüstü", new HardwareDeviceInfo("Default string", "Default string", IsLaptop: false).FormatShortName(AppLanguage.Turkish));
    }

    [Fact]
    public void TaskbarLayoutSolver_AutoAdaptsWidthAndScaleOnHighDpiLaptopVsUltrawide()
    {
        var autoSettings = new AppSettings
        {
            Alignment = TaskbarAlignment.Left,
            WidgetLayout = WidgetLayoutStyle.Standard,
            WidgetWidth = 248,
            AutoAdaptDisplayScale = true
        };

        // 1920x1080 @ 150% laptop (centered Win11 taskbar)
        var laptopZone = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1008, 1920, 1080),
            StartRect: new PixelRect(720, 1008, 792, 1080),
            TaskListRect: new PixelRect(792, 1008, 1200, 1080),
            TrayNotifyRect: new PixelRect(1600, 1008, 1920, 1080),
            DpiScale: 1.5,
            IsSecondary: false,
            IsTaskbarCentered: true,
            MonitorWidthPx: 1920,
            MonitorHeightPx: 1080,
            IsLaptop: true);

        var laptopSolved = TaskbarLayoutSolver.Solve(laptopZone, autoSettings);
        Assert.True(laptopSolved.FitsCleanly);
        Assert.Equal(0.88, laptopSolved.EffectiveScale, precision: 2);
        Assert.Equal(336, laptopSolved.WidthPx); // 224 DIP * 1.5 = 336 px

        // 1920x1080 @ 125% Windows default laptop baseline
        var laptop125Zone = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1020, 1920, 1080),
            StartRect: new PixelRect(720, 1020, 780, 1080),
            TaskListRect: new PixelRect(780, 1020, 1200, 1080),
            TrayNotifyRect: new PixelRect(1600, 1020, 1920, 1080),
            DpiScale: 1.25,
            IsSecondary: false,
            IsTaskbarCentered: true,
            MonitorWidthPx: 1920,
            MonitorHeightPx: 1080,
            IsLaptop: true);

        var laptop125Solved = TaskbarLayoutSolver.Solve(laptop125Zone, autoSettings);
        Assert.True(laptop125Solved.FitsCleanly);
        Assert.Equal(0.92, laptop125Solved.EffectiveScale, precision: 2);
        Assert.Equal(305, laptop125Solved.WidthPx); // 244 DIP * 1.25 = 305 px

        // 3440x1440 @ 100% ultrawide desktop
        var uwZone = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1392, 3440, 1440),
            StartRect: new PixelRect(1400, 1392, 1448, 1440),
            TaskListRect: new PixelRect(1448, 1392, 2040, 1440),
            TrayNotifyRect: new PixelRect(3180, 1392, 3440, 1440),
            DpiScale: 1.0,
            IsSecondary: false,
            IsTaskbarCentered: true,
            MonitorWidthPx: 3440,
            MonitorHeightPx: 1440,
            IsLaptop: false);

        var uwSolved = TaskbarLayoutSolver.Solve(uwZone, autoSettings);
        Assert.True(uwSolved.FitsCleanly);
        Assert.Equal(1.06, uwSolved.EffectiveScale, precision: 2);
        Assert.Equal(284, uwSolved.WidthPx);

        // Manual override respects user's scale & width
        var manualSettings = autoSettings.Clone();
        manualSettings.AutoAdaptDisplayScale = false;
        manualSettings.WidgetScale = 1.15;
        manualSettings.WidgetWidth = 260;

        var manualSolved = TaskbarLayoutSolver.Solve(uwZone, manualSettings);
        Assert.Equal(1.15, manualSolved.EffectiveScale, precision: 2);
        Assert.Equal(260, manualSolved.WidthPx);
    }

    [Fact]
    public void AppSettings_AutoDisplayScaleAndWidgetScale_RoundTripAndPerMonitorOverride()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_DisplayScale_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            var settings = new SettingsService(filePath);
            settings.Update(s =>
            {
                s.AutoAdaptDisplayScale = false;
                s.WidgetScale = 2.5; // Clamped to 1.30
                s.SetMonitorProfile(@"\\.\DISPLAY2", new MonitorWidgetProfile
                {
                    Enabled = true,
                    AutoAdaptDisplayScale = true,
                    WidgetScale = 0.4 // Clamped to 0.80
                });
            });
            settings.FlushPendingSave();

            var reloaded = new SettingsService(filePath);
            Assert.False(reloaded.Current.AutoAdaptDisplayScale);
            Assert.Equal(1.30, reloaded.Current.WidgetScale, precision: 2);

            var mon2 = reloaded.Current.ResolveForMonitor(@"\\.\DISPLAY2");
            Assert.True(mon2.AutoAdaptDisplayScale);
            Assert.Equal(0.80, mon2.WidgetScale, precision: 2);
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
    public void SettingsWindow_DisplayScaleControls_WorkWithoutDuplicateComboBoxes()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_ScaleUi_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var sharedTracker = new TaskbarTracker();
                var settings = new SettingsService(filePath);
                var window = new SettingsWindow(settings, [], ["Spotify"], taskbarTracker: sharedTracker)
                {
                    ShowActivated = false,
                    Opacity = 0,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000
                };
                window.Show();

                // Verify zero duplicate ComboBoxes were introduced
                Assert.Equal(3, CountLogicalComboBoxes(window.PageGeneralElement));
                Assert.Equal(4, CountLogicalComboBoxes(window.PageTaskbarElement));

                Assert.False(string.IsNullOrWhiteSpace(window.DisplayProfileBannerTextForTest.Text));
                Assert.True(window.ChkAutoDisplayScaleForTest.IsChecked);
                Assert.False(window.WidgetScaleSliderForTest.IsEnabled);

                // Disabling auto scale enables manual scale slider
                window.ChkAutoDisplayScaleForTest.IsChecked = false;
                FlushDispatcher();
                Assert.True(window.WidgetScaleSliderForTest.IsEnabled);
                Assert.False(settings.Current.AutoAdaptDisplayScale);

                // One-click optimizer re-enables auto scale and applies recommended width/scale
                window.ClickOptimizeDisplayForTest();
                FlushDispatcher();
                Assert.True(window.ChkAutoDisplayScaleForTest.IsChecked);
                Assert.True(settings.Current.AutoAdaptDisplayScale);

                // Bilingual search finds Display Scaling on Page 1
                Assert.Contains(window.SearchSettingsForTest("çözünürlük"), r => r.PageIndex == 1);
                Assert.Contains(window.SearchSettingsForTest("dpi"), r => r.PageIndex == 1);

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
    public void WidgetWindow_VisualGeometryAudit_ZeroOverlapAcrossLaptopDesktopAndDpiScenarios()
    {
        var scenarios = new (string Name, int MonW, int MonH, int TaskbarPx, double Dpi, bool IsLaptop, double? ManualScale)[]
        {
            ("CompactLaptop_1366_100", 1366, 768, 40, 1.00, true, null),
            ("StandardLaptop_1080p_125", 1920, 1080, 60, 1.25, true, null),
            ("Laptop_1080p_150", 1920, 1080, 72, 1.50, true, null),
            ("Laptop_1600p_150", 2560, 1600, 72, 1.50, true, null),
            ("OledLaptop_2880_200", 2880, 1800, 96, 2.00, true, null),
            ("Desktop_1080p_100", 1920, 1080, 48, 1.00, false, null),
            ("Desktop_1440p_125", 2560, 1440, 60, 1.25, false, null),
            ("Ultrawide_3440_100", 3440, 1440, 48, 1.00, false, null),
            ("ManualMax_TightBar_40_100", 1920, 1080, 40, 1.00, true, 1.30)
        };

        var layouts = new[] { WidgetLayoutStyle.Standard, WidgetLayoutStyle.CompactSingleLine, WidgetLayoutStyle.ArtOnly };
        var controlModes = new[] { ControlDisplayMode.OnHover, ControlDisplayMode.AlwaysVisible };

        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_GeomAudit_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                var playing = MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceAppId = "Spotify",
                    SourceDisplayName = "Spotify",
                    Title = "Very Long Track Title For Overflow Geometry Verification",
                    Artist = "Artist Name",
                    IsPlaying = true,
                    StartTime = TimeSpan.Zero,
                    Position = TimeSpan.FromSeconds(45),
                    EndTime = TimeSpan.FromMinutes(3),
                    LastUpdatedTime = DateTimeOffset.UtcNow,
                    PlaybackRate = 1.0
                };

                widget.Show();
                widget.SetSettingsPreviewActive(true);
                widget.ApplyMediaForTest(playing);

                float[] peakFrame = [0.20f, 0.45f, 0.70f, 0.92f, 1.00f, 0.85f, 0.65f, 0.50f, 0.78f, 0.95f, 0.40f, 0.15f];

                foreach (var sc in scenarios)
                {
                    var rec = DisplayProfileResolver.Recommend(sc.MonW, sc.MonH, sc.TaskbarPx, sc.Dpi, sc.IsLaptop);
                    double taskbarDip = sc.TaskbarPx / sc.Dpi;
                    double widgetHeightDip = Math.Max(30.0, taskbarDip - 8.0);
                    double scale = sc.ManualScale.HasValue
                        ? Math.Round(Math.Clamp(sc.ManualScale.Value, 0.80, Math.Max(0.85, rec.MaxSafeScaleForTaskbar)), 2)
                        : rec.WidgetScale;

                    foreach (var layout in layouts)
                    {
                        foreach (var ctrlMode in controlModes)
                        {
                            double widthDip = layout == WidgetLayoutStyle.ArtOnly
                                ? widgetHeightDip
                                : rec.RecommendedWidthDip;

                            settings.Update(s =>
                            {
                                s.WidgetLayout = layout;
                                s.ControlMode = ctrlMode;
                                s.EnableVisualizer = true;
                                s.ShowProgressBar = true;
                                s.VisualizerMode = VisualizerStyle.Bars;
                            });
                            FlushDispatcher();

                            widget.ApplyMediaForTest(playing);
                            widget.ApplyPlacementMetricsForTest(widthDip, widgetHeightDip, scale);

                            Rect rootBounds = new Rect(0, 0, widget.RootBorderElement.ActualWidth, widget.RootBorderElement.ActualHeight);
                            Rect artRect = widget.ArtContainerElement.TransformToAncestor(widget.RootBorderElement)
                                .TransformBounds(new Rect(0, 0, widget.ArtContainerElement.ActualWidth, widget.ArtContainerElement.ActualHeight));
                            Rect progressRect = widget.ProgressHostElement.TransformToAncestor(widget.RootBorderElement)
                                .TransformBounds(new Rect(0, 0, widget.ProgressHostElement.ActualWidth, widget.ProgressHostElement.ActualHeight));

                            string ctx = $"{sc.Name}|{layout}|{ctrlMode} (w={widthDip:F1},h={widgetHeightDip:F1},s={scale:F2})";

                            // No vertical clipping of album art or progress bar inside RootBorder
                            Assert.True(artRect.Top >= -0.5 && artRect.Bottom <= rootBounds.Bottom + 0.5, $"Art clipped vertically in {ctx}: art={artRect}, root={rootBounds}");
                            Assert.True(progressRect.Bottom <= rootBounds.Bottom + 0.5, $"Progress clipped vertically in {ctx}: prog={progressRect}, root={rootBounds}");

                            if (layout == WidgetLayoutStyle.ArtOnly)
                            {
                                // Album art must sit cleanly above the slim bottom progress bar (>= 1.5 DIP clearance)
                                Assert.True(artRect.Bottom <= progressRect.Top - 1.5, $"Art overlaps/crowds progress in {ctx}: artBottom={artRect.Bottom:F2}, progTop={progressRect.Top:F2}");
                            }
                            else
                            {
                                // Progress bar starts strictly to the right of album art (zero horizontal overlap)
                                Assert.True(progressRect.Left >= artRect.Right - 0.5, $"Progress overlaps art horizontally in {ctx}: artRight={artRect.Right:F2}, progLeft={progressRect.Left:F2}");

                                if (widget.VisualizerCanvasElement.Visibility == Visibility.Visible)
                                {
                                    Rect visRect = widget.VisualizerCanvasElement.TransformToAncestor(widget.RootBorderElement)
                                        .TransformBounds(new Rect(0, 0, widget.VisualizerCanvasElement.ActualWidth, widget.VisualizerCanvasElement.ActualHeight));
                                    Rect textRect = widget.TextColumnElement.TransformToAncestor(widget.RootBorderElement)
                                        .TransformBounds(new Rect(0, 0, widget.TextColumnElement.ActualWidth, widget.TextColumnElement.ActualHeight));

                                    Assert.True(visRect.Left >= artRect.Right - 0.5, $"Visualizer overlaps art in {ctx}");
                                    Assert.True(visRect.Left >= textRect.Right - 0.5, $"Visualizer overlaps text in {ctx}: textRight={textRect.Right:F2}, visLeft={visRect.Left:F2}");
                                    Assert.True(visRect.Bottom <= rootBounds.Bottom + 0.5, $"Visualizer clipped vertically in {ctx}");

                                    viz.DispatchTestFrame(peakFrame);
                                    double visW = widget.VisualizerCanvasElement.ActualWidth;
                                    double visH = widget.VisualizerCanvasElement.ActualHeight;
                                    for (int i = 0; i < widget.VisualizerBarsForTest.Length; i++)
                                    {
                                        var bar = widget.VisualizerBarsForTest[i];
                                        double bx = System.Windows.Controls.Canvas.GetLeft(bar);
                                        double by = System.Windows.Controls.Canvas.GetTop(bar);
                                        Assert.True(bx >= -0.2 && bx + bar.Width <= visW + 0.5, $"Bar {i} escapes X bounds in {ctx}: x={bx:F2}, bw={bar.Width:F2}, visW={visW:F2}");
                                        Assert.True(by >= -0.2 && by + bar.Height <= visH + 0.5, $"Bar {i} escapes Y bounds in {ctx}: y={by:F2}, bh={bar.Height:F2}, visH={visH:F2}");
                                    }
                                }
                            }
                        }
                    }
                }

                widget.Close();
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

    [Fact]
    public void AppManifest_DeclaresPerMonitorV2DpiAwareness()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TaskbarBeat.sln")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);

        string manifestPath = Path.Combine(dir!.FullName, "src", "TaskbarBeat", "app.manifest");
        string csprojPath = Path.Combine(dir.FullName, "src", "TaskbarBeat", "TaskbarBeat.csproj");
        Assert.True(File.Exists(manifestPath), $"Missing {manifestPath}");
        Assert.True(File.Exists(csprojPath), $"Missing {csprojPath}");

        var manifestDoc = System.Xml.Linq.XDocument.Load(manifestPath);
        string? dpiAware = manifestDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "dpiAware")?.Value.Trim();
        string? dpiAwareness = manifestDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "dpiAwareness")?.Value.Trim();

        Assert.Equal("true/pm", dpiAware);
        Assert.Equal("PerMonitorV2", dpiAwareness);

        var csprojDoc = System.Xml.Linq.XDocument.Load(csprojPath);
        Assert.Null(csprojDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "ApplicationHighDpiMode"));
    }

    private sealed class FakeClipboardBackend : IClipboardBackend, IDisposable
    {
        private readonly List<IntPtr> _allocated = [];
        public int OpenCalls;
        public int CloseCalls;
        public int EmptyCalls;
        public int SetDataCalls;
        public int GlobalFreeCalls;
        public int GlobalUnlockCalls;
        public int OpenFailuresBeforeSuccess;
        public bool ReturnZeroAlloc;
        public bool ReturnZeroLock;
        public bool ReturnZeroSetData;
        public bool ThrowOnEmpty;
        public string? CapturedText;

        public bool OpenClipboard(IntPtr hWndNewOwner)
        {
            OpenCalls++;
            return OpenCalls > OpenFailuresBeforeSuccess;
        }

        public bool CloseClipboard()
        {
            CloseCalls++;
            return true;
        }

        public bool EmptyClipboard()
        {
            EmptyCalls++;
            if (ThrowOnEmpty) throw new InvalidOperationException("Simulated clipboard fault");
            return true;
        }

        public IntPtr SetClipboardData(uint uFormat, IntPtr hMem)
        {
            SetDataCalls++;
            if (ReturnZeroSetData) return IntPtr.Zero;
            CapturedText = System.Runtime.InteropServices.Marshal.PtrToStringUni(hMem);
            return hMem;
        }

        public IntPtr GetClipboardData(uint uFormat) => IntPtr.Zero;

        public IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes)
        {
            if (ReturnZeroAlloc) return IntPtr.Zero;
            IntPtr ptr = System.Runtime.InteropServices.Marshal.AllocHGlobal((int)dwBytes.ToUInt32());
            _allocated.Add(ptr);
            return ptr;
        }

        public IntPtr GlobalLock(IntPtr hMem) => ReturnZeroLock ? IntPtr.Zero : hMem;

        public bool GlobalUnlock(IntPtr hMem)
        {
            GlobalUnlockCalls++;
            return true;
        }

        public IntPtr GlobalFree(IntPtr hMem)
        {
            GlobalFreeCalls++;
            return IntPtr.Zero;
        }

        public bool IsWindow(IntPtr hWnd) => hWnd != IntPtr.Zero;
        public void Sleep(int milliseconds) { }

        public void Dispose()
        {
            foreach (var ptr in _allocated)
            {
                System.Runtime.InteropServices.Marshal.FreeHGlobal(ptr);
            }
            _allocated.Clear();
        }
    }

    [Fact]
    public void ClipboardService_FormatTrackText_HandlesNormalTurkishEmojiNullsAndEmpty()
    {
        Assert.Equal("Midnight City - M83", ClipboardService.FormatTrackText("Midnight City", "M83"));
        Assert.Equal("Solo Title", ClipboardService.FormatTrackText("  Solo Title  ", "   "));
        Assert.Equal("Şarkı ğüşiöçİĞÜŞÖÇ - Sanatçı 🎵", ClipboardService.FormatTrackText("Şarkı ğüşiöçİĞÜŞÖÇ", "Sanatçı 🎵"));
        Assert.Equal("Clean - Artist", ClipboardService.FormatTrackText("Cle\0an", "Art\0ist"));
        Assert.Equal(string.Empty, ClipboardService.FormatTrackText("", "Artist"));
        Assert.Equal(string.Empty, ClipboardService.FormatTrackText(null, "Artist"));
        Assert.Equal(string.Empty, ClipboardService.FormatTrackText("\0\0", "Artist"));
        Assert.Equal(string.Empty, ClipboardService.FormatTrackText(MediaSessionInfo.Empty));
    }

    [Fact]
    public void ClipboardService_SimulatedWin32Failures_RetriesCleanlyAndNeverLeaksOrCrashes()
    {
        // 1. Transient clipboard lock: fails 3x, succeeds on 4th attempt with zero leaks
        using (var transient = new FakeClipboardBackend { OpenFailuresBeforeSuccess = 3 })
        {
            Assert.True(ClipboardService.TrySetText("Track - Artist", transient, maxAttempts: 6, retryDelayMs: 0));
            Assert.Equal(4, transient.OpenCalls);
            Assert.Equal(1, transient.CloseCalls);
            Assert.Equal(0, transient.GlobalFreeCalls);
            Assert.Equal(1, transient.GlobalUnlockCalls);
            Assert.Equal("Track - Artist", transient.CapturedText);
        }

        // 2. Permanent clipboard lock: exhausts retries safely
        using (var locked = new FakeClipboardBackend { OpenFailuresBeforeSuccess = 100 })
        {
            Assert.False(ClipboardService.TrySetText("Track", locked, maxAttempts: 5, retryDelayMs: 0));
            Assert.Equal(5, locked.OpenCalls);
            Assert.Equal(0, locked.CloseCalls);
            Assert.Equal(0, locked.GlobalFreeCalls);
        }

        // 3. GlobalAlloc failure: closes clipboard cleanly
        using (var allocFail = new FakeClipboardBackend { ReturnZeroAlloc = true })
        {
            Assert.False(ClipboardService.TrySetText("Track", allocFail, maxAttempts: 2, retryDelayMs: 0));
            Assert.Equal(1, allocFail.CloseCalls);
            Assert.Equal(0, allocFail.GlobalFreeCalls);
        }

        // 4. GlobalLock failure: frees native handle AND closes clipboard
        using (var lockFail = new FakeClipboardBackend { ReturnZeroLock = true })
        {
            Assert.False(ClipboardService.TrySetText("Track", lockFail, maxAttempts: 2, retryDelayMs: 0));
            Assert.Equal(1, lockFail.GlobalFreeCalls);
            Assert.Equal(1, lockFail.CloseCalls);
        }

        // 5. SetClipboardData failure: unlocks, frees native handle AND closes clipboard
        using (var setFail = new FakeClipboardBackend { ReturnZeroSetData = true })
        {
            Assert.False(ClipboardService.TrySetText("Track", setFail, maxAttempts: 2, retryDelayMs: 0));
            Assert.Equal(1, setFail.GlobalUnlockCalls);
            Assert.Equal(1, setFail.GlobalFreeCalls);
            Assert.Equal(1, setFail.CloseCalls);
        }

        // 6. Unexpected exception inside backend: caught cleanly and clipboard closed
        using (var boom = new FakeClipboardBackend { ThrowOnEmpty = true })
        {
            Assert.False(ClipboardService.TrySetText("Track", boom, maxAttempts: 2, retryDelayMs: 0));
            Assert.Equal(1, boom.CloseCalls);
        }
    }

    [Fact]
    public async Task ClipboardService_LiveWin32RoundTrip_AndConcurrentStress_SucceedsWithoutCrash()
    {
        string? backup = ClipboardService.TryGetText();
        try
        {
            const string sample = "Şarkı Adı - Sanatçı 🎵";
            bool setOk = await Task.Run(() => ClipboardService.TrySetText(sample));
            Assert.True(setOk);
            Assert.Equal(sample, ClipboardService.TryGetText());

            var payloads = Enumerable.Range(0, 10).Select(i => $"Concurrent Track #{i} - Artist").ToArray();
            var tasks = payloads.Select(p => Task.Run(() => ClipboardService.TrySetText(p))).ToArray();
            await Task.WhenAll(tasks);

            string? finalVal = ClipboardService.TryGetText();
            Assert.NotNull(finalVal);
            Assert.Contains(finalVal!, payloads);
        }
        finally
        {
            if (backup is not null)
            {
                ClipboardService.TrySetText(backup);
            }
        }
    }

    [Fact]
    public void WidgetAndFlyout_CopyTrackInfo_NeverThrowsOnLockedClipboardAndShowsFeedbackOnlyOnSuccess()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_CopyUi_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };
                widget.Show();

                // Empty media safely no-ops
                Assert.False(flyout.CopyCurrentTrackForTestAsync(_ => true).GetAwaiter().GetResult());
                Assert.False(widget.CopyCurrentTrackForTestAsync(_ => true).GetAwaiter().GetResult());

                var track = MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceAppId = "Spotify",
                    SourceDisplayName = "Spotify",
                    Title = "Şarkı Test",
                    Artist = "Sanatçı",
                    LastUpdatedTime = DateTimeOffset.UtcNow
                };
                widget.ApplyMediaForTest(track);
                flyout.ApplyMediaForTest(track);

                // Locked clipboard returning false must not throw and must not show checkmark
                string? seenWidgetText = null;
                Assert.False(widget.CopyCurrentTrackForTestAsync(t => { seenWidgetText = t; return false; }).GetAwaiter().GetResult());
                Assert.Equal("Şarkı Test - Sanatçı", seenWidgetText);
                Assert.False(widget.IsMenuWatchersActiveForTest);

                Assert.False(flyout.CopyCurrentTrackForTestAsync(_ => false).GetAwaiter().GetResult());
                FlushDispatcher();
                Assert.Equal("\uE8C8", flyout.CopyTrackGlyphTextForTest);

                // Successful write switches Flyout copy glyph to checkmark
                var okTask = flyout.CopyCurrentTrackForTestAsync(_ => true);
                while (!okTask.IsCompleted)
                {
                    FlushDispatcher();
                    Thread.Sleep(5);
                }
                Assert.True(okTask.GetAwaiter().GetResult());
                FlushDispatcher();
                Assert.Equal("\uE73E", flyout.CopyTrackGlyphTextForTest);

                widget.Close();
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

    [Fact]
    public async Task SingleInstanceService_SecondInstanceSignalsPrimaryRepeatedlyAndReleasesOnDispose()
    {
        string id = Guid.NewGuid().ToString("N");
        string mutexName = $@"Local\TaskbarBeat_TestMutex_{id}";
        string eventName = $@"Local\TaskbarBeat_TestEvent_{id}";

        using var primary = new SingleInstanceService(mutexName, eventName);
        Assert.True(primary.IsPrimaryInstance);

        using var activations = new CountdownEvent(2);
        primary.ActivationRequested += (_, _) =>
        {
            if (activations.CurrentCount > 0) activations.Signal();
        };
        primary.StartListening();

        // Run the second instance on a separate thread because Windows mutexes are re-entrant on the owning thread.
        await Task.Run(() =>
        {
            using var secondary = new SingleInstanceService(mutexName, eventName);
            Assert.False(secondary.IsPrimaryInstance);
            Assert.True(secondary.TrySignalRunningInstance());
            Thread.Sleep(60);
            Assert.True(secondary.TrySignalRunningInstance());
        });

        Assert.True(activations.Wait(TimeSpan.FromSeconds(2)), "Primary instance did not receive both relaunch signals.");

        primary.Dispose();

        await Task.Run(() =>
        {
            using var third = new SingleInstanceService(mutexName, eventName);
            Assert.True(third.IsPrimaryInstance);
        });
    }

    [Fact]
    public async Task App_LyricsCancellation_RapidSwitchesAndCompletions_NeverThrowsObjectDisposedException()
    {
        CancellationTokenSource? shared = null;
        var tasks = new List<Task>(100);

        for (int i = 0; i < 100; i++)
        {
            // Simulate cancelling after a prior fetch completed and disposed its CTS.
            App.SafeCancelAndClear(ref shared);

            var cts = new CancellationTokenSource();
            Volatile.Write(ref shared, cts);
            bool completeFast = i % 2 == 0;

            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    if (!completeFast)
                    {
                        await Task.Delay(1, cts.Token);
                    }
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    App.SafeReleaseAndDispose(ref shared, cts);
                }
            }));

            if (completeFast)
            {
                await tasks[^1];
                // Explicitly cancel after task already released & disposed cts (exact app.log bug scenario).
                App.SafeCancelAndClear(ref shared);
            }
        }

        await Task.WhenAll(tasks);
        App.SafeCancelAndClear(ref shared);
        Assert.Null(Volatile.Read(ref shared));
    }

    [Fact]
    public void WidgetAndFlyout_StartWithWindows_ContextMenuToggleSyncsSettingsAndLabels()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_StartCtx_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };
                widget.Show();

                // Turkish initial state
                settings.Update(s =>
                {
                    s.Language = AppLanguage.Turkish;
                    s.StartWithWindows = false;
                });
                widget.WidgetContextMenuElement.IsOpen = true;
                FlushDispatcher();
                Assert.Equal("Windows ile başlat", widget.CtxStartWithWindowsElement.Header);
                Assert.False(widget.CtxStartWithWindowsElement.IsChecked);

                widget.ToggleStartWithWindowsFromContextMenuForTest();
                Assert.True(settings.Current.StartWithWindows);
                widget.DismissContextMenu();

                flyout.OpenFlyoutContextMenuForTest();
                Assert.Equal("Windows ile başlat", flyout.FlyCtxStartWithWindowsElement.Header);
                Assert.True(flyout.FlyCtxStartWithWindowsElement.IsChecked);

                // Switch to English and toggle off via Flyout context menu
                settings.Update(s => s.Language = AppLanguage.English);
                flyout.ToggleStartWithWindowsFromContextMenuForTest();
                Assert.False(settings.Current.StartWithWindows);
                flyout.OpenFlyoutContextMenuForTest();
                Assert.Equal("Start with Windows", flyout.FlyCtxStartWithWindowsElement.Header);
                Assert.False(flyout.FlyCtxStartWithWindowsElement.IsChecked);

                widget.WidgetContextMenuElement.IsOpen = true;
                FlushDispatcher();
                Assert.Equal("Start with Windows", widget.CtxStartWithWindowsElement.Header);
                Assert.False(widget.CtxStartWithWindowsElement.IsChecked);
                widget.DismissContextMenu();

                widget.Close();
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

    [Fact]
    public void UpdateCheckService_ParseReleaseJson_Sha256AndTrustedUrlValidation()
    {
        const string sampleHashExe = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        const string sampleHashZip = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
        const string releaseJson = """
            {
              "tag_name": "v3.2.0",
              "html_url": "https://github.com/MertLyzon/TaskbarBeat/releases/tag/v3.2.0",
              "assets": [
                {
                  "name": "TaskbarBeat-Setup-3.2.0.exe",
                  "size": 78000000,
                  "browser_download_url": "https://github.com/MertLyzon/TaskbarBeat/releases/download/v3.2.0/TaskbarBeat-Setup-3.2.0.exe"
                },
                {
                  "name": "TaskbarBeat-3.2.0-win-x64-portable.zip",
                  "size": 74000000,
                  "browser_download_url": "https://objects.githubusercontent.com/github-production-release-asset/123/TaskbarBeat-3.2.0-win-x64-portable.zip"
                },
                {
                  "name": "SHA256SUMS.txt",
                  "size": 210,
                  "browser_download_url": "https://github.com/MertLyzon/TaskbarBeat/releases/download/v3.2.0/SHA256SUMS.txt"
                },
                {
                  "name": "TaskbarBeat-Setup-9.9.9.exe",
                  "size": 1024,
                  "browser_download_url": "https://evil.example.com/TaskbarBeat-Setup-9.9.9.exe"
                }
              ]
            }
            """;

        var newer = UpdateCheckService.ParseReleaseJson(releaseJson, new Version(3, 1, 0));
        Assert.True(newer.UpdateAvailable);
        Assert.Equal("3.1.0", newer.CurrentVersion);
        Assert.Equal("3.2.0", newer.LatestVersion);
        Assert.Equal("https://github.com/MertLyzon/TaskbarBeat/releases/download/v3.2.0/TaskbarBeat-Setup-3.2.0.exe", newer.InstallerDownloadUrl);
        Assert.Equal(78000000, newer.InstallerSizeBytes);
        Assert.Equal("https://objects.githubusercontent.com/github-production-release-asset/123/TaskbarBeat-3.2.0-win-x64-portable.zip", newer.PortableZipDownloadUrl);
        Assert.Equal("https://github.com/MertLyzon/TaskbarBeat/releases/download/v3.2.0/SHA256SUMS.txt", newer.ChecksumsDownloadUrl);

        var same = UpdateCheckService.ParseReleaseJson(releaseJson, new Version(3, 2, 0));
        Assert.False(same.UpdateAvailable);

        var older = UpdateCheckService.ParseReleaseJson(releaseJson, new Version(3, 5, 0));
        Assert.False(older.UpdateAvailable);

        // SHA256SUMS parsing (handles both space and binary '*' markers, case-insensitive)
        string sums = $"{sampleHashExe.ToUpperInvariant()}  TaskbarBeat-Setup-3.2.0.exe\n{sampleHashZip} *TaskbarBeat-3.2.0-win-x64-portable.zip\n";
        Assert.Equal(sampleHashExe, UpdateCheckService.ParseSha256Sums(sums, "TaskbarBeat-Setup-3.2.0.exe"));
        Assert.Equal(sampleHashZip, UpdateCheckService.ParseSha256Sums(sums, "taskbarbeat-3.2.0-win-x64-portable.zip"));
        Assert.Null(UpdateCheckService.ParseSha256Sums(sums, "missing.exe"));

        // Trusted URL validation
        Assert.True(UpdateCheckService.IsTrustedDownloadUrl("https://github.com/MertLyzon/TaskbarBeat/releases/download/v3.2.0/TaskbarBeat-Setup-3.2.0.exe"));
        Assert.True(UpdateCheckService.IsTrustedDownloadUrl("https://release-assets.githubusercontent.com/asset/123"));
        Assert.False(UpdateCheckService.IsTrustedDownloadUrl("http://github.com/MertLyzon/TaskbarBeat/releases/download/v3.2.0/a.exe"));
        Assert.False(UpdateCheckService.IsTrustedDownloadUrl("https://github.com/otheruser/otherrepo/releases/download/v1/a.exe"));
        Assert.False(UpdateCheckService.IsTrustedDownloadUrl("https://evil.example.com/TaskbarBeat-Setup-3.2.0.exe"));
    }

    [Fact]
    public void AutoUpdateService_ScheduleGuard_InstallMode_AndArtifactValidation()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_AutoUpd_{Guid.NewGuid():N}");
        string installDir = Path.Combine(tempDir, "installed");
        string portableDir = Path.Combine(tempDir, "portable");
        string updatesDir = Path.Combine(tempDir, "updates");
        string settingsPath = Path.Combine(tempDir, "settings.json");
        Directory.CreateDirectory(installDir);
        Directory.CreateDirectory(portableDir);
        Directory.CreateDirectory(updatesDir);

        try
        {
            // 1. Schedule checks
            var now = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
            var s = new AppSettings { AutoUpdateEnabled = true, AutoUpdateIntervalHours = 6, LastUpdateCheckUtc = string.Empty };
            Assert.True(AutoUpdateService.ShouldCheckNow(s, now));

            s.LastUpdateCheckUtc = now.AddHours(-2).ToString("O");
            Assert.False(AutoUpdateService.ShouldCheckNow(s, now));

            s.LastUpdateCheckUtc = now.AddHours(-6.5).ToString("O");
            Assert.True(AutoUpdateService.ShouldCheckNow(s, now));

            s.AutoUpdateEnabled = false;
            Assert.False(AutoUpdateService.ShouldCheckNow(s, now));

            // 2. Settings round-trip & clamping
            var svc = new SettingsService(settingsPath);
            svc.Update(cfg =>
            {
                cfg.AutoUpdateEnabled = false;
                cfg.AutoUpdateIntervalHours = 999; // clamped to 168
            });
            svc.FlushPendingSave();
            var reloaded = new SettingsService(settingsPath);
            Assert.False(reloaded.Current.AutoUpdateEnabled);
            Assert.Equal(168, reloaded.Current.AutoUpdateIntervalHours);

            // 3. Install mode detection
            File.WriteAllText(Path.Combine(installDir, "unins000.exe"), "stub");
            Assert.Equal(UpdateInstallMode.Installer, AutoUpdateService.DetectInstallMode(Path.Combine(installDir, "TaskbarBeat.exe")));
            Assert.Equal(UpdateInstallMode.Portable, AutoUpdateService.DetectInstallMode(Path.Combine(portableDir, "TaskbarBeat.exe")));

            // 4. Artifact validation (PE exe + SHA-256, fake HTML, portable ZIP)
            string validExe = Path.Combine(tempDir, "setup.exe");
            File.WriteAllBytes(validExe, [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00]);
            string exeHash = AutoUpdateService.ComputeFileSha256(validExe);
            Assert.True(AutoUpdateService.ValidateDownloadedArtifact(validExe, UpdateInstallMode.Installer, exeHash, out _));
            Assert.False(AutoUpdateService.ValidateDownloadedArtifact(validExe, UpdateInstallMode.Installer, "0000000000000000000000000000000000000000000000000000000000000000", out _));

            string fakeExe = Path.Combine(tempDir, "notfound.exe");
            File.WriteAllText(fakeExe, "<html>404 Not Found</html>");
            Assert.False(AutoUpdateService.ValidateDownloadedArtifact(fakeExe, UpdateInstallMode.Installer, null, out _));

            string validZip = Path.Combine(tempDir, "valid.zip");
            using (var zip = System.IO.Compression.ZipFile.Open(validZip, System.IO.Compression.ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("TaskbarBeat.exe");
                using var w = entry.Open();
                w.Write([0x4D, 0x5A]);
            }
            string zipHash = AutoUpdateService.ComputeFileSha256(validZip);
            Assert.True(AutoUpdateService.ValidateDownloadedArtifact(validZip, UpdateInstallMode.Portable, zipHash, out _));

            string badZip = Path.Combine(tempDir, "bad.zip");
            using (var zip = System.IO.Compression.ZipFile.Open(badZip, System.IO.Compression.ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("readme.txt");
                using var w = new StreamWriter(entry.Open());
                w.Write("wrong archive");
            }
            Assert.False(AutoUpdateService.ValidateDownloadedArtifact(badZip, UpdateInstallMode.Portable, null, out _));

            // 5. Crash-loop guard & cleanup after version bump
            using var updater = new AutoUpdateService(svc, () => { }, updatesDir);
            Assert.True(updater.CanAttemptAutoInstall("3.2.0"));
            updater.RecordInstallAttempt("3.2.0");
            Assert.True(updater.CanAttemptAutoInstall("3.2.0"));
            updater.RecordInstallAttempt("3.2.0");
            Assert.False(updater.CanAttemptAutoInstall("3.2.0"));

            File.WriteAllText(Path.Combine(updatesDir, "TaskbarBeat-Setup-3.2.0.exe"), "old");
            updater.CleanupStaleUpdates("3.2.0");
            Assert.True(updater.CanAttemptAutoInstall("3.2.0"));
            Assert.False(File.Exists(Path.Combine(updatesDir, "TaskbarBeat-Setup-3.2.0.exe")));

            // 6. Silent installer arguments & portable swap script
            Assert.Contains("/VERYSILENT", AutoUpdateService.BuildInstallerArguments());
            Assert.Contains("/AUTORESTART", AutoUpdateService.BuildInstallerArguments());
            string script = AutoUpdateService.BuildPortableSwapScript(1234, @"C:\stage\TaskbarBeat.exe", @"C:\app\TaskbarBeat.exe", @"C:\stage");
            Assert.Contains("1234", script);
            Assert.Contains(@"C:\app\TaskbarBeat.exe", script);
            Assert.Contains("Start-Process", script);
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
    public void WidgetWindow_DualMonitor_ArtOnlyDisplay2_CentersArtStrictlyInside42PxAndHydratesMediaOnLoad()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_DualMonArt_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);

                settings.Update(s =>
                {
                    s.TargetMonitorDevice = AppSettings.AllMonitorsToken;
                    s.WidgetStyle = TaskbarWidgetStyle.SolidCard;
                    s.WidgetLayout = WidgetLayoutStyle.Standard;
                    s.ShowProgressBar = true;
                    s.EnableVisualizer = true;
                    s.SetMonitorProfile(@"\\.\DISPLAY2", new MonitorWidgetProfile
                    {
                        Enabled = true,
                        WidgetStyle = TaskbarWidgetStyle.Seamless,
                        WidgetLayout = WidgetLayoutStyle.ArtOnly,
                        WidgetWidth = 248,
                        AutoAdaptDisplayScale = false,
                        WidgetScale = 1.0
                    });
                });

                var playing = MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceAppId = "Spotify",
                    SourceDisplayName = "Spotify",
                    Title = "Dual Monitor Song",
                    Artist = "Tester",
                    IsPlaying = true,
                    StartTime = TimeSpan.Zero,
                    Position = TimeSpan.FromSeconds(30),
                    EndTime = TimeSpan.FromMinutes(3),
                    LastUpdatedTime = DateTimeOffset.UtcNow,
                    PlaybackRate = 1.0
                };

                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var d1 = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { }, boundMonitorDevice: @"\\.\DISPLAY1")
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };
                var d2 = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { }, boundMonitorDevice: @"\\.\DISPLAY2")
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };

                d1.Show();
                d2.Show();

                // Verify media state is synchronized without dropping album art across rebuilds
                d2.ApplyMediaForTest(playing);
                d2.ApplyPlacementMetricsForTest(widthDip: 42, heightDip: 40, effectiveScale: 1.0);
                d2.UpdateLayout();

                Assert.Equal(42, d2.Width, precision: 1);
                Assert.Equal(Visibility.Collapsed, d2.TextColumnElement.Visibility);
                Assert.Equal(Visibility.Collapsed, d2.VisualizerCanvasElement.Visibility);

                Rect artRect = d2.ArtContainerElement.TransformToAncestor(d2.RootBorderElement)
                    .TransformBounds(new Rect(0, 0, d2.ArtContainerElement.ActualWidth, d2.ArtContainerElement.ActualHeight));
                Assert.True(artRect.Left >= 2.0 && artRect.Right <= 40.0, $"ArtOnly clipped horizontally on DISPLAY2: {artRect}");
                Assert.True(artRect.Top >= 2.0 && artRect.Bottom <= 38.0, $"ArtOnly clipped vertically on DISPLAY2: {artRect}");

                // Toggle DISPLAY2 Standard -> ArtOnly -> Hide -> Restore and verify bounds never drift off-screen
                settings.Update(s => s.SetMonitorProfile(@"\\.\DISPLAY2", new MonitorWidgetProfile
                {
                    Enabled = true,
                    WidgetStyle = TaskbarWidgetStyle.Seamless,
                    WidgetLayout = WidgetLayoutStyle.Standard,
                    WidgetWidth = 248,
                    AutoAdaptDisplayScale = false,
                    WidgetScale = 1.0
                }));
                FlushDispatcher();
                d2.ApplyPlacementMetricsForTest(widthDip: 248, heightDip: 40, effectiveScale: 1.0);
                Assert.Equal(Visibility.Visible, d2.TextColumnElement.Visibility);

                settings.Update(s => s.SetMonitorProfile(@"\\.\DISPLAY2", new MonitorWidgetProfile
                {
                    Enabled = true,
                    WidgetStyle = TaskbarWidgetStyle.Seamless,
                    WidgetLayout = WidgetLayoutStyle.ArtOnly,
                    WidgetWidth = 248,
                    AutoAdaptDisplayScale = false,
                    WidgetScale = 1.0
                }));
                FlushDispatcher();
                d2.HideWidgetForTest();
                d2.ApplyPlacementMetricsForTest(widthDip: 42, heightDip: 40, effectiveScale: 1.0);
                Assert.Equal(Visibility.Collapsed, d2.VisualizerCanvasElement.Visibility);

                artRect = d2.ArtContainerElement.TransformToAncestor(d2.RootBorderElement)
                    .TransformBounds(new Rect(0, 0, d2.ArtContainerElement.ActualWidth, d2.ArtContainerElement.ActualHeight));
                Assert.True(artRect.Left >= 2.0 && artRect.Right <= 40.0, $"ArtOnly drifted after toggle on DISPLAY2: {artRect}");
                Assert.Equal("Dual Monitor Song", d2.CurrentMediaForTest.Title);

                // DISPLAY1 remains completely unaffected (Standard)
                Assert.Equal(Visibility.Visible, d1.TextColumnElement.Visibility);

                d1.Close();
                d2.Close();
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

    [Fact]
    public void WidgetWindow_OpacityRecovery_NeverSticksInvisibleAfterHideOrAnimation()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_OpacityRec_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                using var media = new MediaService();
                using var theme = new ThemeService();
                using var tracker = new TaskbarTracker();
                using var viz = new AudioVisualizerService();
                using var vol = new AudioVolumeService();
                using var sleep = new SleepTimerService(enableDispatcherTimer: false);
                var settings = new SettingsService(filePath);
                var flyout = new FlyoutWindow(media, settings, viz, vol, sleep, () => { }, () => { });
                var widget = new WidgetWindow(media, settings, theme, tracker, viz, flyout, sleep, () => { }, () => { }, () => { })
                {
                    ShowActivated = false,
                    Left = -20000,
                    Top = -20000
                };
                widget.Show();

                widget.HideWidgetForTest();
                Assert.Equal(0.0, widget.TargetRootOpacityForTest, precision: 2);

                widget.SimulateOpacityShowRecoveryForTest();
                Assert.Equal(1.0, widget.TargetRootOpacityForTest, precision: 2);
                Assert.Equal(Visibility.Visible, widget.Visibility);

                // Pump dispatcher past the 20ms animation so Completed clears HoldEnd clock
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 120)
                {
                    FlushDispatcher();
                    Thread.Sleep(5);
                }
                Assert.False(widget.RootBorderElement.HasAnimatedProperties);
                Assert.Equal(1.0, widget.RootBorderElement.Opacity, precision: 2);

                widget.Close();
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

    [Fact]
    public void TaskbarTracker_BoundMonitorMissing_DoesNotHijackPrimaryDisplay()
    {
        var onlyDisplay1 = new List<MonitorTaskbarInfo>
        {
            new(
                TaskbarHwnd: new IntPtr(0x10144),
                MonitorHandle: new IntPtr(1),
                DeviceName: @"\\.\DISPLAY1",
                IsPrimary: true,
                MonitorRect: new PixelRect(0, 0, 2560, 1440),
                WorkRect: new PixelRect(0, 0, 2560, 1392),
                TaskbarRect: new PixelRect(0, 1392, 2560, 1440),
                DpiScale: 1.0,
                IsTaskbarHidden: false)
        };

        var settings = new AppSettings
        {
            TargetMonitorDevice = AppSettings.AllMonitorsToken,
            WidgetLayout = WidgetLayoutStyle.Standard
        };
        settings.SetMonitorProfile(@"\\.\DISPLAY2", new MonitorWidgetProfile
        {
            Enabled = true,
            WidgetLayout = WidgetLayoutStyle.ArtOnly
        });

        // Bound DISPLAY2 widget must NOT fall back to DISPLAY1 when DISPLAY2 disconnects
        var boundMissing = TaskbarTracker.ComputePlacementFromSnapshotList(
            onlyDisplay1,
            settings,
            @"\\.\DISPLAY2",
            allowPrimaryFallback: false);
        Assert.True(boundMissing.IsTaskbarHidden);
        Assert.False(boundMissing.FitsCleanly);
        Assert.Equal(@"\\.\DISPLAY2", boundMissing.DeviceName);
        Assert.Equal(WidgetLayoutStyle.ArtOnly, boundMissing.EffectiveLayout);

        // Unbound single-monitor mode still falls back cleanly to DISPLAY1
        var unboundFallback = TaskbarTracker.ComputePlacementFromSnapshotList(
            onlyDisplay1,
            settings,
            @"\\.\DISPLAY2",
            allowPrimaryFallback: true);
        Assert.False(unboundFallback.IsTaskbarHidden);
        Assert.Equal(@"\\.\DISPLAY1", unboundFallback.DeviceName);
    }

    [Fact]
    public void SettingsWindow_ExternalMonitorProfileChange_SyncsOpenWindowWithoutClobberingDisplay2()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_ExtProf_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                var monitors = new List<MonitorTaskbarInfo>
                {
                    new(new IntPtr(1), new IntPtr(1), @"\\.\DISPLAY1", true, new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1392), new PixelRect(0, 1392, 2560, 1440), 1.0, false),
                    new(new IntPtr(2), new IntPtr(2), @"\\.\DISPLAY2", false, new PixelRect(2560, 0, 4480, 1080), new PixelRect(2560, 0, 4480, 1032), new PixelRect(2560, 1032, 4480, 1080), 1.0, false)
                };

                using var tracker = new TaskbarTracker();
                var settings = new SettingsService(filePath);
                settings.Update(s =>
                {
                    s.TargetMonitorDevice = AppSettings.AllMonitorsToken;
                    s.WidgetStyle = TaskbarWidgetStyle.SolidCard;
                    s.WidgetLayout = WidgetLayoutStyle.Standard;
                });

                var window = new SettingsWindow(settings, monitors, ["Spotify"], taskbarTracker: tracker)
                {
                    ShowActivated = false,
                    Opacity = 0,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000
                };
                window.Show();

                // Select Display 2 visual card in Settings UI
                window.SelectMonitorCardForTest(@"\\.\DISPLAY2");
                FlushDispatcher();

                // Simulate external right-click menu change on Display 2 while Settings is open
                settings.Update(s => s.SetMonitorProfile(@"\\.\DISPLAY2", new MonitorWidgetProfile
                {
                    Enabled = true,
                    WidgetStyle = TaskbarWidgetStyle.GlassPill,
                    WidgetLayout = WidgetLayoutStyle.ArtOnly
                }));
                FlushDispatcher();

                Assert.Contains("Özel", window.ActiveDisplayScopeTextForTest);
                Assert.True(window.CardLayoutArtOnlyForTest.IsChecked);

                // Toggling an unrelated setting must NOT overwrite Display 2 with Display 1's defaults
                window.ChkAutoUpdateForTest.IsChecked = false;
                FlushDispatcher();

                var mon2 = settings.Current.ResolveForMonitor(@"\\.\DISPLAY2");
                Assert.Equal(TaskbarWidgetStyle.GlassPill, mon2.WidgetStyle);
                Assert.Equal(WidgetLayoutStyle.ArtOnly, mon2.WidgetLayout);
                Assert.False(settings.Current.AutoUpdateEnabled);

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
    public void SettingsWindow_DisplayCards_ToggleIsolationAndConflictPrevention()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_CardToggle_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                var monitors = new List<MonitorTaskbarInfo>
                {
                    new(new IntPtr(1), new IntPtr(1), @"\\.\DISPLAY1", true, new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1392), new PixelRect(0, 1392, 2560, 1440), 1.0, false),
                    new(new IntPtr(2), new IntPtr(2), @"\\.\DISPLAY2", false, new PixelRect(2560, 0, 4480, 1080), new PixelRect(2560, 0, 4480, 1032), new PixelRect(2560, 1032, 4480, 1080), 1.0, false)
                };

                using var tracker = new TaskbarTracker();
                var settings = new SettingsService(filePath);
                settings.Update(s =>
                {
                    s.TargetMonitorDevice = AppSettings.AllMonitorsToken;
                    s.WidgetStyle = TaskbarWidgetStyle.Seamless;
                    s.WidgetLayout = WidgetLayoutStyle.Standard;
                    s.ShowVolumeSlider = true;
                    s.SetMonitorProfile(@"\\.\DISPLAY2", new MonitorWidgetProfile
                    {
                        Enabled = true,
                        WidgetStyle = TaskbarWidgetStyle.SolidCard,
                        WidgetLayout = WidgetLayoutStyle.ArtOnly
                    });
                });

                var window = new SettingsWindow(settings, monitors, ["Spotify"], taskbarTracker: tracker)
                {
                    ShowActivated = false,
                    Opacity = 0,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000
                };
                window.Show();

                // 1. Disabling Display 2 moves TargetMonitorDevice to Display 1 while preserving Display 2's saved ArtOnly profile
                window.SetMonitorCardEnabledForTest(@"\\.\DISPLAY2", false);
                FlushDispatcher();
                Assert.Equal(@"\\.\DISPLAY1", settings.Current.TargetMonitorDevice);
                Assert.Equal(WidgetLayoutStyle.ArtOnly, settings.Current.ResolveForMonitor(@"\\.\DISPLAY2").WidgetLayout);

                // 2. Trying to disable the sole remaining active monitor (Display 1) is blocked
                window.SetMonitorCardEnabledForTest(@"\\.\DISPLAY1", false);
                FlushDispatcher();
                Assert.Equal(@"\\.\DISPLAY1", settings.Current.TargetMonitorDevice);

                // 3. Re-enabling Display 2 restores __ALL__ and keeps Display 2's ArtOnly profile
                window.SetMonitorCardEnabledForTest(@"\\.\DISPLAY2", true);
                FlushDispatcher();
                Assert.Equal(AppSettings.AllMonitorsToken, settings.Current.TargetMonitorDevice);
                Assert.Equal(WidgetLayoutStyle.ArtOnly, settings.Current.ResolveForMonitor(@"\\.\DISPLAY2").WidgetLayout);

                // 4. Selecting ArtOnly disables non-applicable WidthSlider and ControlModeCombo
                window.SelectMonitorCardForTest(@"\\.\DISPLAY2");
                FlushDispatcher();
                Assert.False(window.IsWidthSliderEnabledForTest);
                Assert.False(window.IsControlModeEnabledForTest);

                window.SelectWidgetLayoutForTest(WidgetLayoutStyle.Standard);
                FlushDispatcher();
                Assert.True(window.IsWidthSliderEnabledForTest);
                Assert.True(window.IsControlModeEnabledForTest);

                // 5. Turning off ShowVolumeSlider disables PreferAppVolume conflict
                Assert.True(window.IsPreferAppVolumeEnabledForTest);
                settings.Update(s => s.ShowVolumeSlider = false);
                FlushDispatcher();
                Assert.False(window.IsPreferAppVolumeEnabledForTest);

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
}

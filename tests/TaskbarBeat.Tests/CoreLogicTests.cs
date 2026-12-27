using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
            Assert.True(service.Current.EnableTrackToast);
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
                EnableTrackToast = false,
                TrackToastPosition = OsdPosition.BottomLeft,
                TrackToastDurationSeconds = 50,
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
            Assert.Equal(OsdPosition.BottomLeft, reloaded.Current.TrackToastPosition);
            Assert.Equal(10, reloaded.Current.TrackToastDurationSeconds);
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
        Assert.Equal(44, artOnly.WidthPx);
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

                var toast = new TrackToastWindow(() => { });
                toast.ShowTrack(MediaSessionInfo.Empty, settings.Current, palette, offscreenWork);
                toast.UpdateLayout();
                toast.Close();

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
    public void TaskbarTracker_ComputeTrackToastPosition_AboveWidgetAlignsLeftAndRightCleanly()
    {
        var workArea = new Rect(0, 0, 2560, 1392);

        // Bottom-left widget anchor -> toast aligns flush on left edge, 10px above widget
        var leftAnchor = new Rect(16, 1396, 248, 40);
        var leftPos = TaskbarTracker.ComputeTrackToastPosition(
            OsdPosition.AboveWidget, TaskbarAlignment.Left, 312, 74, workArea, leftAnchor);
        Assert.Equal(16, leftPos.X);
        Assert.Equal(1312, leftPos.Y);

        // Bottom-right widget anchor -> toast aligns flush on right edge, clamped inside workArea
        var rightAnchor = new Rect(1980, 1396, 248, 40);
        var rightPos = TaskbarTracker.ComputeTrackToastPosition(
            OsdPosition.AboveWidget, TaskbarAlignment.Right, 312, 74, workArea, rightAnchor);
        Assert.Equal(1916, rightPos.X);
        Assert.Equal(1312, rightPos.Y);
    }

    [Fact]
    public void TaskbarTracker_ComputeTrackToastPosition_AboveWidgetFallsBackWhenNoAnchor()
    {
        var workArea = new Rect(0, 0, 1920, 1032);

        var leftFallback = TaskbarTracker.ComputeTrackToastPosition(
            OsdPosition.AboveWidget, TaskbarAlignment.Left, 312, 74, workArea, widgetAnchorDip: null);
        Assert.Equal(12, leftFallback.X);
        Assert.Equal(1032 - 74 - 12, leftFallback.Y);

        var rightFallback = TaskbarTracker.ComputeTrackToastPosition(
            OsdPosition.AboveWidget, TaskbarAlignment.Right, 312, 74, workArea, widgetAnchorDip: null);
        Assert.Equal(1920 - 312 - 12, rightFallback.X);
        Assert.Equal(1032 - 74 - 12, rightFallback.Y);
    }

    [Fact]
    public void TrackToastWindow_AboveWidgetPosition_ShowsWithFullWindowOpacity()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_ToastAnchor_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                var settings = new SettingsService(filePath);
                Assert.Equal(OsdPosition.TaskbarInline, settings.Current.TrackToastPosition);
                settings.Update(s => s.TrackToastPosition = OsdPosition.AboveWidget);

                var palette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);
                var workArea = new Rect(-20000, -21000, 1920, 1040);
                var anchor = new Rect(-19984, -19956, 248, 40);

                var toast = new TrackToastWindow(() => { });
                toast.ShowTrack(MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceDisplayName = "Spotify",
                    Title = "Test Song",
                    Artist = "Test Artist"
                }, settings.Current, palette, workArea, anchor);
                toast.UpdateLayout();

                Assert.True(toast.IsVisible);
                Assert.Equal(1.0, toast.Opacity, precision: 2);
                Assert.Equal(-19984, toast.Left);
                Assert.True(toast.Top + toast.Height <= anchor.Top);

                toast.Close();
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
    public void TaskbarLayoutSolver_SolveInlineToast_LeftWidgetExpandsRightBeforeStartButton()
    {
        var zone = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1392, 2560, 1440),
            StartRect: new PixelRect(970, 1392, 1015, 1440),
            TaskListRect: new PixelRect(1015, 1392, 1459, 1440),
            TrayNotifyRect: new PixelRect(2238, 1392, 2560, 1440),
            DpiScale: 1.0,
            IsSecondary: false);

        var settings = new AppSettings { Alignment = TaskbarAlignment.Left, WidgetWidth = 248, LeftOffsetPx = 12 };
        var widget = TaskbarLayoutSolver.Solve(zone, settings);
        var solved = TaskbarLayoutSolver.SolveInlineToast(zone, settings);

        Assert.True(solved.FitsInline);
        Assert.True(solved.ExpandsRight);
        Assert.Equal(widget.LeftPx + widget.WidthPx + 8, solved.LeftPx);
        Assert.True(solved.LeftPx + solved.WidthPx <= 970 - 12, $"Overlapped Start button: Right={solved.LeftPx + solved.WidthPx}");
        Assert.InRange(solved.TopPx, 1392, 1440 - solved.HeightPx);
    }

    [Fact]
    public void TaskbarLayoutSolver_SolveInlineToast_RightWidgetExpandsLeftAfterAppIcons()
    {
        var zone = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1392, 2560, 1440),
            StartRect: new PixelRect(970, 1392, 1015, 1440),
            TaskListRect: new PixelRect(1015, 1392, 1459, 1440),
            TrayNotifyRect: new PixelRect(2238, 1392, 2560, 1440),
            DpiScale: 1.0,
            IsSecondary: false);

        var settings = new AppSettings { Alignment = TaskbarAlignment.Right, WidgetWidth = 248, LeftOffsetPx = 12 };
        var widget = TaskbarLayoutSolver.Solve(zone, settings);
        var solved = TaskbarLayoutSolver.SolveInlineToast(zone, settings);

        Assert.True(solved.FitsInline);
        Assert.False(solved.ExpandsRight);
        Assert.Equal(widget.LeftPx - 8, solved.LeftPx + solved.WidthPx);
        Assert.True(solved.LeftPx >= 1459 + 12, $"Overlapped app icons: Left={solved.LeftPx}");
        Assert.InRange(solved.TopPx, 1392, 1440 - solved.HeightPx);
    }

    [Fact]
    public void TaskbarLayoutSolver_SolveInlineToast_FallsBackToOppositeSideOrFloatingWhenCrowded()
    {
        // Left side only has ~320px total, widget takes 248px -> inline falls back to empty right side
        var narrowLeft = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1032, 1920, 1080),
            StartRect: new PixelRect(340, 1032, 385, 1080),
            TaskListRect: new PixelRect(385, 1032, 780, 1080),
            TrayNotifyRect: new PixelRect(1600, 1032, 1920, 1080),
            DpiScale: 1.0,
            IsSecondary: false);

        var leftSettings = new AppSettings { Alignment = TaskbarAlignment.Left, WidgetWidth = 248, LeftOffsetPx = 12 };
        var opposite = TaskbarLayoutSolver.SolveInlineToast(narrowLeft, leftSettings);
        Assert.True(opposite.FitsInline);
        Assert.False(opposite.ExpandsRight);
        Assert.True(opposite.LeftPx >= 780 + 12);
        Assert.True(opposite.LeftPx + opposite.WidthPx <= 1600 - 12);

        // Both sides crowded -> Falls back to AboveWidget (FitsInline = false)
        var crowded = new TaskbarZoneSnapshot(
            TaskbarRect: new PixelRect(0, 1032, 1920, 1080),
            StartRect: new PixelRect(100, 1032, 148, 1080),
            TaskListRect: new PixelRect(148, 1032, 1520, 1080),
            TrayNotifyRect: new PixelRect(1600, 1032, 1920, 1080),
            DpiScale: 1.0,
            IsSecondary: false);

        var solved = TaskbarLayoutSolver.SolveInlineToast(crowded, leftSettings);
        Assert.False(solved.FitsInline);
    }

    [Fact]
    public void TrackToastWindow_TaskbarInlineMode_ShowsCompactCapsuleWithoutCrashing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_InlineToast_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            RunOnSta(() =>
            {
                var settings = new SettingsService(filePath);
                var palette = WidgetPalette.Create(isDark: true, ColorExtractor.DefaultDarkAccent);
                var workArea = new Rect(-20000, -21000, 2560, 1392);
                var inlineLayout = new SolvedInlineToastLayout(
                    LeftPx: -19728,
                    TopPx: -19604,
                    WidthPx: 308,
                    HeightPx: 40,
                    FitsInline: true,
                    ExpandsRight: true,
                    DpiScale: 1.0);

                var toast = new TrackToastWindow(() => { });
                toast.ShowTrack(MediaSessionInfo.Empty with
                {
                    HasSession = true,
                    SourceDisplayName = "Spotify",
                    Title = "Inline Test Song",
                    Artist = "Inline Test Artist"
                }, settings.Current, palette, workArea, null, inlineLayout);
                toast.UpdateLayout();

                Assert.True(toast.IsVisible);
                Assert.Equal(Visibility.Visible, toast.InlineContentElement.Visibility);
                Assert.Equal(Visibility.Collapsed, toast.StandardContentElement.Visibility);
                Assert.Equal(308, toast.Width);
                Assert.Equal(40, toast.Height);

                toast.Close();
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

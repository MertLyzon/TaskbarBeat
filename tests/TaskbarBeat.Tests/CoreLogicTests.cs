using System.IO;
using System.Windows.Media;
using TaskbarBeat.Models;
using TaskbarBeat.Services;
using Xunit;

namespace TaskbarBeat.Tests;

public sealed class CoreLogicTests
{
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

        // Fill mostly with vibrant blue (B=235, G=90, R=25, A=255) and a few dark gray pixels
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

        // Dominant channel should stay blue
        Assert.True(extractedDark.B > extractedDark.R);
        Assert.True(extractedLight.B > extractedLight.R);

        // Dark theme accent should be brighter than light theme accent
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
    public void SettingsService_RoundTripsAndClampsValues()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"TaskbarBeat_Tests_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "settings.json");

        try
        {
            var service = new SettingsService(filePath);
            Assert.Equal(ControlDisplayMode.OnHover, service.Current.ControlMode);
            Assert.Equal(IdleBehavior.AutoHide, service.Current.IdleMode);
            Assert.True(File.Exists(filePath));

            var custom = new AppSettings
            {
                ControlMode = ControlDisplayMode.AlwaysVisible,
                IdleMode = IdleBehavior.ShowPaused,
                Theme = ThemePreference.Light,
                Language = AppLanguage.English,
                WidgetWidth = 999,   // should clamp to 380
                LeftOffsetPx = -50,  // should clamp to 0
                VerticalOffsetPx = 20, // should clamp to 8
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
}

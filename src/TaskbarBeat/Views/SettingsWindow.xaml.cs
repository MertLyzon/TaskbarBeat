using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;
using TaskbarBeat.Services;

namespace TaskbarBeat.Views;

public partial class SettingsWindow : Window
{
    private static readonly int[] HideDelayValues = [0, 3, 5, 15, 30];

    private readonly SettingsService _settingsService;
    private readonly IReadOnlyList<MonitorTaskbarInfo> _monitors;
    private WidgetPalette? _pendingPalette;

    // Must start true so Slider/ComboBox property coercion during InitializeComponent() cannot fire handlers
    private bool _loading = true;

    public SettingsWindow(SettingsService settingsService, IReadOnlyList<MonitorTaskbarInfo>? monitors = null)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _monitors = monitors ?? TaskbarTracker.EnumerateTaskbars();

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyRoundedCorners(hwnd);
            if (_pendingPalette is not null)
            {
                NativeMethods.ApplyDarkTitleBar(hwnd, _pendingPalette.IsDark);
            }
        };

        LoadValues(_settingsService.Current);
    }

    public void ApplyTheme(WidgetPalette palette)
    {
        _pendingPalette = palette;

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.ApplyDarkTitleBar(hwnd, palette.IsDark);
        }

        TipCard.Background = new SolidColorBrush(Color.FromArgb(
            palette.IsDark ? (byte)0x26 : (byte)0x18,
            palette.AccentColor.R,
            palette.AccentColor.G,
            palette.AccentColor.B));
    }

    private void LoadValues(AppSettings s)
    {
        _loading = true;

        PopulateLocalizedCombos(s.Language, s.TargetMonitorDevice);
        ApplyLocalization(s.Language);

        WindowModeCombo.SelectedIndex = s.IsFloatingMode ? 1 : 0;

        ControlModeCombo.SelectedIndex = s.ControlMode switch
        {
            ControlDisplayMode.AlwaysVisible => 1,
            ControlDisplayMode.Minimal => 2,
            _ => 0
        };

        IdleModeCombo.SelectedIndex = s.IdleMode switch
        {
            IdleBehavior.ShowPaused => 1,
            IdleBehavior.ShowPlaceholder => 2,
            _ => 0
        };

        HideDelayCombo.SelectedIndex = FindNearestDelayIndex(s.AutoHideDelaySeconds);
        HideDelayCombo.IsEnabled = s.IdleMode == IdleBehavior.AutoHide;

        ThemeCombo.SelectedIndex = s.Theme switch
        {
            ThemePreference.Dark => 1,
            ThemePreference.Light => 2,
            _ => 0
        };

        LanguageCombo.SelectedIndex = s.Language == AppLanguage.English ? 1 : 0;

        WidthSlider.Value = s.WidgetWidth;
        LeftOffsetSlider.Value = s.LeftOffsetPx;
        VertOffsetSlider.Value = s.VerticalOffsetPx;
        FloatOpacitySlider.Value = Math.Round(s.FloatingOpacity * 100);
        UpdateSliderReadouts();
        UpdateControlAvailability(s.IsFloatingMode, s.IdleMode);

        ChkAlbumAccent.IsChecked = s.UseAlbumAccentColor;
        ChkProgressBar.IsChecked = s.ShowProgressBar;
        ChkScrollText.IsChecked = s.ScrollLongText;
        ChkHideFullscreen.IsChecked = s.HideInFullscreen;
        ChkAutoStart.IsChecked = s.StartWithWindows;

        _loading = false;
    }

    private void PopulateLocalizedCombos(AppLanguage lang, string selectedMonitorDevice)
    {
        bool tr = lang == AppLanguage.Turkish;

        // Monitors
        int prevMonitorIdx = MonitorCombo.SelectedIndex;
        MonitorCombo.Items.Clear();
        int targetMonitorIdx = 0;
        for (int i = 0; i < _monitors.Count; i++)
        {
            MonitorCombo.Items.Add(_monitors[i].FormatLabel(i + 1, lang));
            if (!string.IsNullOrWhiteSpace(selectedMonitorDevice)
                && string.Equals(_monitors[i].DeviceName, selectedMonitorDevice, StringComparison.OrdinalIgnoreCase))
            {
                targetMonitorIdx = i;
            }
        }
        if (MonitorCombo.Items.Count == 0)
        {
            MonitorCombo.Items.Add(tr ? "Ekran 1 (Ana)" : "Display 1 (Primary)");
        }
        MonitorCombo.SelectedIndex = !string.IsNullOrWhiteSpace(selectedMonitorDevice)
            ? targetMonitorIdx
            : (prevMonitorIdx >= 0 && prevMonitorIdx < MonitorCombo.Items.Count ? prevMonitorIdx : 0);

        // Window mode
        int winModeIdx = WindowModeCombo.SelectedIndex;
        WindowModeCombo.Items.Clear();
        WindowModeCombo.Items.Add(tr ? "Görev çubuğuna sabit" : "Docked to taskbar");
        WindowModeCombo.Items.Add(tr ? "Yüzer pencere (sürüklenebilir)" : "Floating window (draggable)");
        WindowModeCombo.SelectedIndex = winModeIdx >= 0 ? winModeIdx : 0;

        // Control mode
        int controlIdx = ControlModeCombo.SelectedIndex;
        ControlModeCombo.Items.Clear();
        ControlModeCombo.Items.Add(tr ? "Üzerine gelince göster" : "Show on hover");
        ControlModeCombo.Items.Add(tr ? "Her zaman görünür" : "Always visible");
        ControlModeCombo.Items.Add(tr ? "Minimal (gizli)" : "Minimal (hidden)");
        ControlModeCombo.SelectedIndex = controlIdx >= 0 ? controlIdx : 0;

        // Idle mode
        int idleIdx = IdleModeCombo.SelectedIndex;
        IdleModeCombo.Items.Clear();
        IdleModeCombo.Items.Add(tr ? "Otomatik gizle" : "Auto-hide");
        IdleModeCombo.Items.Add(tr ? "Duraklatılmış göster" : "Keep paused track");
        IdleModeCombo.Items.Add(tr ? "Yer tutucu göster" : "Show placeholder");
        IdleModeCombo.SelectedIndex = idleIdx >= 0 ? idleIdx : 0;

        // Hide delay
        int delayIdx = HideDelayCombo.SelectedIndex;
        HideDelayCombo.Items.Clear();
        HideDelayCombo.Items.Add(tr ? "Anında (0 sn)" : "Instant (0 s)");
        HideDelayCombo.Items.Add(tr ? "3 saniye" : "3 seconds");
        HideDelayCombo.Items.Add(tr ? "5 saniye" : "5 seconds");
        HideDelayCombo.Items.Add(tr ? "15 saniye" : "15 seconds");
        HideDelayCombo.Items.Add(tr ? "30 saniye" : "30 seconds");
        HideDelayCombo.SelectedIndex = delayIdx >= 0 ? delayIdx : 2;

        // Theme
        int themeIdx = ThemeCombo.SelectedIndex;
        ThemeCombo.Items.Clear();
        ThemeCombo.Items.Add(tr ? "Otomatik (Windows)" : "Auto (Windows)");
        ThemeCombo.Items.Add(tr ? "Koyu" : "Dark");
        ThemeCombo.Items.Add(tr ? "Açık" : "Light");
        ThemeCombo.SelectedIndex = themeIdx >= 0 ? themeIdx : 0;

        if (LanguageCombo.Items.Count == 0)
        {
            LanguageCombo.Items.Add("Türkçe");
            LanguageCombo.Items.Add("English");
        }
    }

    private void ApplyLocalization(AppLanguage lang)
    {
        bool tr = lang == AppLanguage.Turkish;
        Title = tr ? "TaskbarBeat Ayarları" : "TaskbarBeat Settings";
        HeaderTitle.Text = Title;
        HeaderSubtitle.Text = tr
            ? "Değişiklikler anında uygulanır — canlı önizleme aktif."
            : "Changes apply immediately — live preview active.";

        SecPosition.Text = tr ? "Ekran, Mod ve Konum" : "Display, Mode & Position";
        LblMonitor.Text = tr ? "Hedef ekran" : "Target display";
        LblWindowMode.Text = tr ? "Pencere modu" : "Window mode";
        LblWidth.Text = tr ? "Widget genişliği" : "Widget width";
        LblLeftOffset.Text = tr ? "Sol kenar boşluğu" : "Left offset";
        LblVertOffset.Text = tr ? "Dikey ince ayar" : "Vertical offset";
        LblFloatOpacity.Text = tr ? "Yüzer pencere opaklığı" : "Floating opacity";

        SecBehavior.Text = tr ? "Davranış ve Görünüm" : "Behavior & Appearance";
        LblControlMode.Text = tr ? "Oynatma tuşları" : "Playback controls";
        LblIdleMode.Text = tr ? "Medya yokken" : "When idle";
        LblHideDelay.Text = tr ? "Gizleme gecikmesi" : "Auto-hide delay";
        LblTheme.Text = tr ? "Tema" : "Theme";
        LblLanguage.Text = "Dil / Language";

        SecOptions.Text = tr ? "Seçenekler" : "Options";
        ChkAlbumAccent.Content = tr ? "Albüm kapağından vurgu rengi al" : "Adaptive accent color from album art";
        ChkProgressBar.Content = tr ? "Alt ilerleme çubuğunu göster" : "Show slim progress bar";
        ChkScrollText.Content = tr ? "Uzun şarkı başlıklarını kaydır" : "Scroll long track titles";
        ChkHideFullscreen.Content = tr ? "Aynı ekrandaki tam ekran uygulama/oyunlarda gizle" : "Hide on fullscreen apps/games (same display)";
        ChkAutoStart.Content = tr ? "Windows ile otomatik başlat" : "Start with Windows";

        TipText.Text = tr
            ? "İpucu: Mini kartın sağ üstündeki ayır (↗) simgesine tıklayarak oynatıcıyı görev çubuğundan ayırıp istediğiniz ekrana sürükleyebilirsiniz."
            : "Tip: Click the detach button in the mini player's top-right corner to pop it out as a draggable floating window on any display.";

        LogsBtn.Content = tr ? "Log Klasörü" : "Open Logs";
        ResetBtn.Content = tr ? "Varsayılana Sıfırla" : "Reset Defaults";
        CloseBtn.Content = tr ? "Kapat" : "Close";
    }

    private void UpdateSliderReadouts()
    {
        if (ValWidth is null || WidthSlider is null) return;
        ValWidth.Text = $"{(int)Math.Round(WidthSlider.Value)} px";
        if (ValLeftOffset is not null && LeftOffsetSlider is not null)
        {
            ValLeftOffset.Text = $"{(int)Math.Round(LeftOffsetSlider.Value)} px";
        }
        if (ValVertOffset is not null && VertOffsetSlider is not null)
        {
            ValVertOffset.Text = $"{(int)Math.Round(VertOffsetSlider.Value)} px";
        }
        if (ValFloatOpacity is not null && FloatOpacitySlider is not null)
        {
            ValFloatOpacity.Text = $"{(int)Math.Round(FloatOpacitySlider.Value)}%";
        }
    }

    private void UpdateControlAvailability(bool isFloating, IdleBehavior idleMode)
    {
        WidthSlider.IsEnabled = !isFloating;
        LeftOffsetSlider.IsEnabled = !isFloating;
        VertOffsetSlider.IsEnabled = !isFloating;
        MonitorCombo.IsEnabled = !isFloating;
        FloatOpacitySlider.IsEnabled = isFloating;
        HideDelayCombo.IsEnabled = idleMode == IdleBehavior.AutoHide && !isFloating;
    }

    private static int FindNearestDelayIndex(int seconds)
    {
        int bestIdx = 0;
        int bestDiff = int.MaxValue;
        for (int i = 0; i < HideDelayValues.Length; i++)
        {
            int diff = Math.Abs(HideDelayValues[i] - seconds);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    private void AnySlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        UpdateSliderReadouts();
        SaveCurrentFromUi();
    }

    private void AnySetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var selectedLang = LanguageCombo.SelectedIndex == 1 ? AppLanguage.English : AppLanguage.Turkish;
        if (ReferenceEquals(sender, LanguageCombo) && selectedLang != _settingsService.Current.Language)
        {
            _loading = true;
            string currentMon = GetSelectedMonitorDevice();
            PopulateLocalizedCombos(selectedLang, currentMon);
            ApplyLocalization(selectedLang);
            _loading = false;
        }

        SaveCurrentFromUi();
    }

    private string GetSelectedMonitorDevice()
    {
        int idx = MonitorCombo.SelectedIndex;
        if (idx >= 0 && idx < _monitors.Count)
        {
            return _monitors[idx].DeviceName;
        }
        return string.Empty;
    }

    private void SaveCurrentFromUi()
    {
        bool isFloating = WindowModeCombo.SelectedIndex == 1;
        var idleMode = IdleModeCombo.SelectedIndex switch
        {
            1 => IdleBehavior.ShowPaused,
            2 => IdleBehavior.ShowPlaceholder,
            _ => IdleBehavior.AutoHide
        };

        UpdateControlAvailability(isFloating, idleMode);

        int delayIdx = Math.Clamp(HideDelayCombo.SelectedIndex, 0, HideDelayValues.Length - 1);
        var updated = _settingsService.Current.Clone();
        updated.TargetMonitorDevice = GetSelectedMonitorDevice();
        updated.IsFloatingMode = isFloating;
        updated.ControlMode = ControlModeCombo.SelectedIndex switch
        {
            1 => ControlDisplayMode.AlwaysVisible,
            2 => ControlDisplayMode.Minimal,
            _ => ControlDisplayMode.OnHover
        };
        updated.IdleMode = idleMode;
        updated.AutoHideDelaySeconds = HideDelayValues[delayIdx];
        updated.Theme = ThemeCombo.SelectedIndex switch
        {
            1 => ThemePreference.Dark,
            2 => ThemePreference.Light,
            _ => ThemePreference.Auto
        };
        updated.Language = LanguageCombo.SelectedIndex == 1 ? AppLanguage.English : AppLanguage.Turkish;
        updated.WidgetWidth = Math.Round(WidthSlider.Value);
        updated.LeftOffsetPx = (int)Math.Round(LeftOffsetSlider.Value);
        updated.VerticalOffsetPx = (int)Math.Round(VertOffsetSlider.Value);
        updated.FloatingOpacity = Math.Round(FloatOpacitySlider.Value) / 100.0;
        updated.UseAlbumAccentColor = ChkAlbumAccent.IsChecked == true;
        updated.ShowProgressBar = ChkProgressBar.IsChecked == true;
        updated.ScrollLongText = ChkScrollText.IsChecked == true;
        updated.HideInFullscreen = ChkHideFullscreen.IsChecked == true;
        updated.StartWithWindows = ChkAutoStart.IsChecked == true;

        _settingsService.Save(updated);
    }

    private void LogsBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = LoggerService.GetLogsDirectory(),
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            LoggerService.Error("Failed to open logs directory.", ex);
        }
    }

    private void ResetBtn_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.ResetDefaults();
        LoadValues(_settingsService.Current);
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
}

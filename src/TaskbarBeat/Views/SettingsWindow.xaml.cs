using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;
using TaskbarBeat.Services;

namespace TaskbarBeat.Views;

public partial class SettingsWindow : Window
{
    private static readonly int[] HideDelayValues = [0, 3, 5, 15, 30];
    private static readonly OsdPosition[] ToastPositionOrder =
    [
        OsdPosition.TaskbarInline,
        OsdPosition.AboveWidget,
        OsdPosition.BottomLeft,
        OsdPosition.BottomCenter,
        OsdPosition.BottomRight,
        OsdPosition.TopLeft,
        OsdPosition.TopCenter,
        OsdPosition.TopRight
    ];
    private static readonly string[] DefaultFilterApps = ["Chrome", "Microsoft Edge", "Firefox", "Brave", "Opera", "Spotify", "Apple Music", "VLC", "Media Player"];

    private readonly SettingsService _settingsService;
    private readonly IReadOnlyList<MonitorTaskbarInfo> _monitors;
    private readonly IReadOnlyList<string> _seenApps;
    private readonly Action? _previewToast;
    private readonly Action? _previewLockKeys;
    private readonly Action? _previewVolumeOsd;
    private WidgetPalette? _pendingPalette;

    // Must start true so XAML Slider/ComboBox/RadioButton init cannot invoke handlers prematurely
    private bool _loading = true;

    public SettingsWindow(
        SettingsService settingsService,
        IReadOnlyList<MonitorTaskbarInfo>? monitors = null,
        IReadOnlyList<string>? seenApps = null,
        Action? previewToast = null,
        Action? previewLockKeys = null,
        Action? previewVolumeOsd = null)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _monitors = monitors ?? TaskbarTracker.EnumerateTaskbars();
        _seenApps = seenApps ?? Array.Empty<string>();
        _previewToast = previewToast;
        _previewLockKeys = previewLockKeys;
        _previewVolumeOsd = previewVolumeOsd;

        SourceInitialized += (_, _) =>
        {
            if (_pendingPalette is not null)
            {
                ApplyBackdrop(_pendingPalette);
            }
        };

        LoadValues(_settingsService.Current);
    }

    public void ApplyTheme(WidgetPalette palette)
    {
        _pendingPalette = palette;
        ApplyBackdrop(palette);

        TipCard.Background = new SolidColorBrush(Color.FromArgb(
            palette.IsDark ? (byte)0x26 : (byte)0x18,
            palette.AccentColor.R,
            palette.AccentColor.G,
            palette.AccentColor.B));
    }

    public void SelectPage(int pageIndex)
    {
        switch (pageIndex)
        {
            case 0: NavGeneral.IsChecked = true; break;
            case 1: NavTaskbar.IsChecked = true; break;
            case 2: NavFlyout.IsChecked = true; break;
            case 3: NavVisualizer.IsChecked = true; break;
            case 4: NavNotifications.IsChecked = true; break;
            case 5: NavApps.IsChecked = true; break;
        }
        UpdateVisiblePage();
    }

    private void ApplyBackdrop(WidgetPalette palette)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        bool hasMica = WindowBackdropHelper.ApplyBackdrop(this, BackdropKind.Mica, palette.IsDark);
        RootGrid.Background = hasMica
            ? Brushes.Transparent
            : (palette.IsDark
                ? new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x1B))
                : new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF7)));
    }

    private void LoadValues(AppSettings s)
    {
        _loading = true;

        PopulateLocalizedCombos(s.Language, s.TargetMonitorDevice);
        ApplyLocalization(s.Language);

        AlignmentCombo.SelectedIndex = s.Alignment == TaskbarAlignment.Right ? 1 : 0;
        WidgetStyleCombo.SelectedIndex = s.WidgetStyle switch
        {
            TaskbarWidgetStyle.GlassPill => 1,
            TaskbarWidgetStyle.SolidCard => 2,
            _ => 0
        };
        WidgetLayoutCombo.SelectedIndex = s.WidgetLayout switch
        {
            WidgetLayoutStyle.CompactSingleLine => 1,
            WidgetLayoutStyle.ArtOnly => 2,
            _ => 0
        };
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

        ThemeCombo.SelectedIndex = s.Theme switch
        {
            ThemePreference.Dark => 1,
            ThemePreference.Light => 2,
            _ => 0
        };

        AccentModeCombo.SelectedIndex = s.AccentMode switch
        {
            AccentColorMode.Fixed => 1,
            AccentColorMode.AlbumArt => 2,
            _ => 0
        };

        AccentPresetCombo.SelectedIndex = FindPresetIndex(s.CustomAccentHex);

        LanguageCombo.SelectedIndex = s.Language == AppLanguage.English ? 1 : 0;

        VisualizerStyleCombo.SelectedIndex = s.VisualizerMode switch
        {
            VisualizerStyle.Mirror => 1,
            VisualizerStyle.SubtleGlow => 2,
            _ => 0
        };

        int toastPosIdx = Array.IndexOf(ToastPositionOrder, s.TrackToastPosition);
        ToastPosCombo.SelectedIndex = toastPosIdx >= 0 ? toastPosIdx : 0;
        LockPosCombo.SelectedIndex = Math.Clamp((int)s.LockKeysPosition, 0, 5);
        VolumeOsdPosCombo.SelectedIndex = Math.Clamp((int)s.VolumeOsdPosition, 0, 5);

        WidthSlider.Value = s.WidgetWidth;
        LeftOffsetSlider.Value = s.LeftOffsetPx;
        VertOffsetSlider.Value = s.VerticalOffsetPx;
        FloatOpacitySlider.Value = Math.Round(s.FloatingOpacity * 100);
        FlyoutDismissSlider.Value = s.FlyoutAutoDismissSeconds;
        VisualizerSensSlider.Value = s.VisualizerSensitivity;
        ToastDurationSlider.Value = s.TrackToastDurationSeconds;
        UpdateSliderReadouts();

        ChkProgressBar.IsChecked = s.ShowProgressBar;
        ChkScrollText.IsChecked = s.ScrollLongText;
        ChkTaskbarLyrics.IsChecked = s.ShowLyricsOnTaskbar;
        ChkHideFullscreen.IsChecked = s.HideInFullscreen;
        ChkAutoStart.IsChecked = s.StartWithWindows;
        ChkMediaKeyFlyout.IsChecked = s.ShowFlyoutOnMediaKeys;
        ChkShuffleRepeat.IsChecked = s.ShowShuffleRepeat;
        ChkVolumeSlider.IsChecked = s.ShowVolumeSlider;
        ChkPreferAppVolume.IsChecked = s.PreferAppVolume;
        ChkSyncedLyrics.IsChecked = s.EnableSyncedLyrics;
        ChkGlobalHotkeys.IsChecked = s.EnableGlobalHotkeys;
        ChkEnableVisualizer.IsChecked = s.EnableVisualizer;
        ChkEnableTrackToast.IsChecked = s.EnableTrackToast;
        ChkEnableLockKeys.IsChecked = s.EnableLockKeysOsd;
        ChkEnableVolumeOsd.IsChecked = s.EnableVolumeOsd;

        RebuildAppFilterList(s.IgnoredApps);
        UpdateControlAvailability(s);

        _loading = false;
    }

    private void RebuildAppFilterList(IReadOnlyCollection<string> ignoredApps)
    {
        AppFilterListPanel.Children.Clear();

        var ignoredSet = new HashSet<string>(ignoredApps, StringComparer.OrdinalIgnoreCase);
        var allApps = new SortedSet<string>(DefaultFilterApps, StringComparer.OrdinalIgnoreCase);
        foreach (string app in _seenApps) allApps.Add(app);
        foreach (string app in ignoredApps) allApps.Add(app);

        var toggleStyle = TryFindResource("FluentToggleSwitch") as Style;
        foreach (string appName in allApps)
        {
            var chk = new CheckBox
            {
                Content = appName,
                Tag = appName,
                IsChecked = ignoredSet.Contains(appName),
                Margin = new Thickness(0, 0, 0, 6),
                Style = toggleStyle
            };
            chk.Checked += AnySetting_Changed;
            chk.Unchecked += AnySetting_Changed;
            AppFilterListPanel.Children.Add(chk);
        }
    }

    private void PopulateLocalizedCombos(AppLanguage lang, string selectedMonitorDevice)
    {
        bool tr = lang == AppLanguage.Turkish;

        // Monitors: index 0..N-1 = individual displays, last item = All Displays (when 2+ monitors exist)
        MonitorCombo.Items.Clear();
        int targetIdx = 0;
        for (int i = 0; i < _monitors.Count; i++)
        {
            MonitorCombo.Items.Add(_monitors[i].FormatLabel(i + 1, lang));
            if (string.Equals(_monitors[i].DeviceName, selectedMonitorDevice, StringComparison.OrdinalIgnoreCase))
            {
                targetIdx = i;
            }
        }
        if (MonitorCombo.Items.Count == 0)
        {
            MonitorCombo.Items.Add(tr ? "Ekran 1 (Ana)" : "Display 1 (Primary)");
        }
        if (_monitors.Count > 1)
        {
            MonitorCombo.Items.Add(tr ? $"Tüm Ekranlar ({_monitors.Count})" : $"All Displays ({_monitors.Count})");
            if (selectedMonitorDevice == AppSettings.AllMonitorsToken)
            {
                targetIdx = MonitorCombo.Items.Count - 1;
            }
        }
        MonitorCombo.SelectedIndex = targetIdx;

        RefillCombo(AlignmentCombo,
            tr ? "Sol alt (Widgets alanı)" : "Bottom-left (Widgets area)",
            tr ? "Sağ alt (Sistem tepsisi yanı)" : "Bottom-right (Next to tray)");

        RefillCombo(WidgetStyleCombo,
            tr ? "Windows 11 Yerel (Şeffaf)" : "Native Seamless (Transparent)",
            tr ? "Cam Kapsül (Glass Pill)" : "Glass Pill",
            tr ? "Belirgin Kart (Solid)" : "Solid Card");

        RefillCombo(WidgetLayoutCombo,
            tr ? "Standart (2 satır)" : "Standard (2 lines)",
            tr ? "Tek Satır Kompakt" : "Compact Single-Line",
            tr ? "Sadece Albüm Kapağı" : "Album Art Only");

        RefillCombo(WindowModeCombo,
            tr ? "Görev çubuğuna sabit" : "Docked to taskbar",
            tr ? "Yüzer pencere (sürüklenebilir)" : "Floating window (draggable)");

        RefillCombo(ControlModeCombo,
            tr ? "Üzerine gelince göster" : "Show on hover",
            tr ? "Her zaman görünür" : "Always visible",
            tr ? "Minimal (gizli)" : "Minimal (hidden)");

        RefillCombo(IdleModeCombo,
            tr ? "Otomatik gizle" : "Auto-hide",
            tr ? "Duraklatılmış göster" : "Keep paused track",
            tr ? "Yer tutucu göster" : "Show placeholder");

        RefillCombo(HideDelayCombo,
            tr ? "Anında (0 sn)" : "Instant (0 s)",
            tr ? "3 saniye" : "3 seconds",
            tr ? "5 saniye" : "5 seconds",
            tr ? "15 saniye" : "15 seconds",
            tr ? "30 saniye" : "30 seconds");

        RefillCombo(ThemeCombo,
            tr ? "Otomatik (Windows)" : "Auto (Windows)",
            tr ? "Koyu" : "Dark",
            tr ? "Açık" : "Light");

        RefillCombo(AccentModeCombo,
            tr ? "Windows Sistem Rengi (Kararlı)" : "Windows System Accent (Stable)",
            tr ? "Sabit Özel Renk" : "Fixed Custom Color",
            tr ? "Albüm Kapağına Uyarlı" : "Adaptive Album Art");

        string[] presetLabels = ThemeService.AccentPresets
            .Select(p => tr ? p.NameTr : p.NameEn)
            .ToArray();
        RefillCombo(AccentPresetCombo, presetLabels);

        RefillCombo(VisualizerStyleCombo,
            tr ? "Klasik Çubuklar" : "Classic Bars",
            tr ? "Ayna (Ortalı)" : "Mirrored (Center)",
            tr ? "Hafif Parlama" : "Subtle Glow");

        string[] toastPositions = tr
            ? ["Görev Çubuğu İçi (Sağ Boş Alan)", "Widget Üstü (Akıllı)", "Sol Alt", "Alt Orta", "Sağ Alt", "Sol Üst", "Üst Orta", "Sağ Üst"]
            : ["Taskbar Inline (Right Safe Zone)", "Above Widget (Smart)", "Bottom Left", "Bottom Center", "Bottom Right", "Top Left", "Top Center", "Top Right"];

        string[] osdPositions = tr
            ? ["Sol Üst", "Üst Orta", "Sağ Üst", "Sol Alt", "Alt Orta", "Sağ Alt"]
            : ["Top Left", "Top Center", "Top Right", "Bottom Left", "Bottom Center", "Bottom Right"];

        RefillCombo(ToastPosCombo, toastPositions);
        RefillCombo(LockPosCombo, osdPositions);
        RefillCombo(VolumeOsdPosCombo, osdPositions);

        if (LanguageCombo.Items.Count == 0)
        {
            LanguageCombo.Items.Add("Türkçe");
            LanguageCombo.Items.Add("English");
        }
    }

    private static void RefillCombo(ComboBox combo, params string[] items)
    {
        int prev = combo.SelectedIndex;
        combo.Items.Clear();
        foreach (string item in items) combo.Items.Add(item);
        combo.SelectedIndex = prev >= 0 && prev < items.Length ? prev : 0;
    }

    private void ApplyLocalization(AppLanguage lang)
    {
        bool tr = lang == AppLanguage.Turkish;
        Title = tr ? "TaskbarBeat Ayarları" : "TaskbarBeat Settings";

        NavGeneralText.Text = tr ? "Genel" : "General";
        NavTaskbarText.Text = tr ? "Görev Çubuğu" : "Taskbar Widget";
        NavFlyoutText.Text = tr ? "Medya Kartı" : "Media Flyout";
        NavVisualizerText.Text = tr ? "Görselleştirici" : "Visualizer";
        NavNotificationsText.Text = tr ? "Bildirimler & OSD" : "Toasts & OSD";
        NavAppsText.Text = tr ? "Uygulama Filtresi" : "App Filter";

        TitleGeneral.Text = tr ? "Genel Ayarlar" : "General Settings";
        SubGeneral.Text = tr ? "Tema, dil ve sistem başlangıç tercihleri." : "Theme, language, and startup preferences.";
        LblTheme.Text = tr ? "Tema" : "Theme";
        LblAccentMode.Text = tr ? "Vurgu rengi modu" : "Accent color mode";
        LblAccentPreset.Text = tr ? "Özel vurgu rengi" : "Custom accent color";
        ChkAutoStart.Content = tr ? "Windows açıldığında otomatik başlat" : "Start automatically with Windows";
        TipText.Text = tr
            ? "TaskbarBeat v2.4 tamamen ücretsiz ve açık kaynaklıdır (MIT). Windows 11 Yerel görev çubuğu uyumu, uyku zamanlayıcısı, tek tıkla kaynak geçişi, canlı senkronize şarkı sözleri (LRCLIB), uygulama bazlı ses kontrolü ve genel kısayollar dahildir."
            : "TaskbarBeat v2.4 is 100% free and open-source (MIT). Includes native seamless taskbar blending, sleep timer, 1-click source switcher, live synced lyrics (LRCLIB), per-app volume control, Volume OSD, and global hotkeys.";
        LblUpdateTitle.Text = tr ? "Sürüm Kontrolü" : "Updates";
        UpdateStatusText.Text = tr ? "Mevcut sürüm: v2.5.1" : "Current version: v2.5.1";
        CheckUpdateBtn.Content = tr ? "Güncellemeleri Denetle" : "Check for Updates";
        LblBackupTitle.Text = tr ? "Ayar Yedekleme" : "Settings Backup";
        ImportExportStatusText.Text = tr
            ? "Ayarlarınızı JSON dosyası olarak dışa veya içe aktarın."
            : "Export or import your settings as a JSON file.";
        ExportSettingsBtn.Content = tr ? "Dışa Aktar" : "Export";
        ImportSettingsBtn.Content = tr ? "İçe Aktar" : "Import";

        TitleTaskbar.Text = tr ? "Görev Çubuğu Widget'ı" : "Taskbar Widget";
        SubTaskbar.Text = tr ? "Değişiklikler görev çubuğunda canlı önizleme ile anında görünür." : "Changes appear immediately on your taskbar with live preview.";
        LblMonitor.Text = tr ? "Hedef ekran" : "Target display";
        LblAlignment.Text = tr ? "Hizalama" : "Alignment";
        LblWidgetStyle.Text = tr ? "Widget stili" : "Widget style";
        LblWidgetLayout.Text = tr ? "Yerleşim" : "Layout";
        LblControlMode.Text = tr ? "Oynatma tuşları" : "Playback controls";
        LblIdleMode.Text = tr ? "Medya yokken" : "When idle";
        LblHideDelay.Text = tr ? "Gizleme gecikmesi" : "Auto-hide delay";
        LblWidth.Text = tr ? "Widget genişliği" : "Widget width";
        LblLeftOffset.Text = tr ? "Kenar boşluğu" : "Edge offset";
        LblVertOffset.Text = tr ? "Dikey ince ayar" : "Vertical offset";
        ChkProgressBar.Content = tr ? "Alt ilerleme çubuğunu göster" : "Show slim progress bar";
        ChkScrollText.Content = tr ? "Uzun şarkı başlıklarını kaydır" : "Scroll long track titles";
        ChkTaskbarLyrics.Content = tr ? "Görev çubuğunda canlı şarkı sözü göster" : "Show live synced lyric line on taskbar";
        ChkHideFullscreen.Content = tr ? "Aynı ekrandaki tam ekran oyun/videolarda gizle" : "Hide on fullscreen games/videos (same display)";

        TitleFlyout.Text = tr ? "Medya Kartı ve Yüzer Mod" : "Media Flyout & Floating Mode";
        SubFlyout.Text = tr ? "Windows 11 Acrylic medya kartı, medya tuşları ve sürüklenebilir yüzer pencere." : "Windows 11 Acrylic media flyout, media-key popup, and draggable floating window.";
        LblWindowMode.Text = tr ? "Pencere modu" : "Window mode";
        LblFloatOpacity.Text = tr ? "Yüzer pencere opaklığı" : "Floating opacity";
        ChkMediaKeyFlyout.Content = tr ? "Klavye medya tuşlarına basıldığında kartı otomatik aç" : "Auto-show media flyout on hardware media keys";
        LblFlyoutDismiss.Text = tr ? "Otomatik kapanma süresi" : "Auto-dismiss timeout";
        ChkShuffleRepeat.Content = tr ? "Karıştır (Shuffle) ve Tekrar (Repeat) tuşlarını göster" : "Show Shuffle & Repeat buttons";
        ChkVolumeSlider.Content = tr ? "Ses düzeyi kaydırıcısı ve sessize alma tuşunu göster" : "Show volume slider & mute button";
        ChkPreferAppVolume.Content = tr ? "Öncelikle oynatıcı uygulamasının sesini kontrol et" : "Prefer active app volume over system master";
        ChkSyncedLyrics.Content = tr ? "Canlı senkronize şarkı sözlerini (LRCLIB) etkinleştir" : "Enable live synced lyrics (LRCLIB)";
        ChkGlobalHotkeys.Content = tr ? "Genel klavye kısayolları (Ctrl+Alt+Space / Oklar / M / F)" : "Global hotkeys (Ctrl+Alt+Space / Arrows / M / F)";

        TitleVisualizer.Text = tr ? "Canlı Ses Görselleştirici" : "Live Audio Visualizer";
        SubVisualizer.Text = tr ? "Sistem sesine gerçek zamanlı tepki veren WASAPI spektrum çubukları (tamamen ücretsiz)." : "Real-time WASAPI audio spectrum bars reacting to system audio (100% free).";
        ChkEnableVisualizer.Content = tr ? "Canlı ses görselleştiriciyi etkinleştir" : "Enable real-time audio visualizer";
        LblVisualizerStyle.Text = tr ? "Görselleştirici stili" : "Visualizer style";
        LblVisualizerSens.Text = tr ? "Hassasiyet" : "Sensitivity";

        TitleNotifications.Text = tr ? "Bildirimler ve Kilit Tuşları" : "Track Toast & Lock Keys OSD";
        SubNotifications.Text = tr ? "Şarkı değişim bildirimi ve Caps/Num/Scroll Lock için Windows 11 Acrylic OSD." : "Windows 11 Acrylic notifications for track changes and Caps/Num/Scroll Lock.";
        ChkEnableTrackToast.Content = tr ? "Şarkı değiştiğinde 'Şimdi Çalıyor' bildirimi göster" : "Show 'Now Playing' toast on track change";
        LblToastPos.Text = tr ? "Bildirim konumu" : "Toast position";
        LblToastDuration.Text = tr ? "Gösterim süresi" : "Display duration";
        PreviewToastBtn.Content = tr ? "Şarkı Bildirimini Önizle" : "Preview Track Toast";
        ChkEnableLockKeys.Content = tr ? "Caps Lock, Num Lock ve Scroll Lock OSD göster" : "Show Caps Lock, Num Lock & Scroll Lock OSD";
        LblLockPos.Text = tr ? "Kilit tuşları konumu" : "Lock keys position";
        PreviewLockBtn.Content = tr ? "Kilit Tuşları OSD'sini Önizle" : "Preview Lock Keys OSD";
        ChkEnableVolumeOsd.Content = tr ? "Ses düzeyi değişiminde Fluent Acrylic OSD göster" : "Show Fluent Acrylic Volume OSD on change";
        LblVolumeOsdPos.Text = tr ? "Ses OSD konumu" : "Volume OSD position";
        PreviewVolumeBtn.Content = tr ? "Ses OSD'sini Önizle" : "Preview Volume OSD";

        TitleApps.Text = tr ? "Uygulama Filtresi" : "App Filter";
        SubApps.Text = tr
            ? "Görev çubuğunda görünmesini İSTEMEDİĞİNİZ uygulamaları işaretleyin (ör. tarayıcı sekmeleri)."
            : "Toggle ON any apps you want TaskbarBeat to IGNORE (e.g. browser tabs).";

        LogsBtn.Content = tr ? "Log Klasörü" : "Open Logs";
        ResetBtn.Content = tr ? "Varsayılana Sıfırla" : "Reset Defaults";
        CloseBtn.Content = tr ? "Kapat" : "Close";
        UpdateSliderReadouts();
    }

    private void UpdateSliderReadouts()
    {
        bool tr = LanguageCombo?.SelectedIndex != 1;
        string sec = tr ? "sn" : "s";

        if (ValWidth is not null && WidthSlider is not null)
            ValWidth.Text = $"{(int)Math.Round(WidthSlider.Value)} px";
        if (ValLeftOffset is not null && LeftOffsetSlider is not null)
            ValLeftOffset.Text = $"{(int)Math.Round(LeftOffsetSlider.Value)} px";
        if (ValVertOffset is not null && VertOffsetSlider is not null)
            ValVertOffset.Text = $"{(int)Math.Round(VertOffsetSlider.Value)} px";
        if (ValFloatOpacity is not null && FloatOpacitySlider is not null)
            ValFloatOpacity.Text = $"{(int)Math.Round(FloatOpacitySlider.Value)}%";
        if (ValFlyoutDismiss is not null && FlyoutDismissSlider is not null)
            ValFlyoutDismiss.Text = $"{(int)Math.Round(FlyoutDismissSlider.Value)} {sec}";
        if (ValVisualizerSens is not null && VisualizerSensSlider is not null)
            ValVisualizerSens.Text = $"{VisualizerSensSlider.Value:0.00}x";
        if (ValToastDuration is not null && ToastDurationSlider is not null)
            ValToastDuration.Text = $"{(int)Math.Round(ToastDurationSlider.Value)} {sec}";
    }

    private void UpdateControlAvailability(AppSettings s)
    {
        bool floating = s.IsFloatingMode;
        WidthSlider.IsEnabled = !floating;
        LeftOffsetSlider.IsEnabled = !floating;
        VertOffsetSlider.IsEnabled = !floating;
        MonitorCombo.IsEnabled = !floating;
        AlignmentCombo.IsEnabled = !floating;
        FloatOpacitySlider.IsEnabled = floating;
        HideDelayCombo.IsEnabled = s.IdleMode == IdleBehavior.AutoHide && !floating;
        FlyoutDismissSlider.IsEnabled = s.ShowFlyoutOnMediaKeys;
        VisualizerStyleCombo.IsEnabled = s.EnableVisualizer;
        VisualizerSensSlider.IsEnabled = s.EnableVisualizer;
        ToastPosCombo.IsEnabled = s.EnableTrackToast;
        ToastDurationSlider.IsEnabled = s.EnableTrackToast;
        LockPosCombo.IsEnabled = s.EnableLockKeysOsd;
        VolumeOsdPosCombo.IsEnabled = s.EnableVolumeOsd;
        WidgetStyleCombo.IsEnabled = !floating;
        WidgetLayoutCombo.IsEnabled = !floating;
        AccentPresetCombo.IsEnabled = s.AccentMode == AccentColorMode.Fixed;
        UpdateSafeZoneStatus(s);
    }

    private void UpdateSafeZoneStatus(AppSettings s)
    {
        if (SafeZoneStatusText is null) return;
        bool tr = s.Language == AppLanguage.Turkish;
        if (s.IsFloatingMode)
        {
            SafeZoneStatusText.Text = tr
                ? "Yüzer pencere modu aktif — ekranlar arasında serbestçe sürükleyebilirsiniz."
                : "Floating window mode active — drag freely across displays.";
            return;
        }

        try
        {
            using var tracker = new TaskbarTracker();
            var p = tracker.ComputePlacementForMonitor(s, s.TargetMonitorDevice);
            int availDip = (int)Math.Round(p.AvailableZoneWidthPx / Math.Max(0.5, p.DpiScale));
            int trayDip = (int)Math.Round(p.TrayReservedWidthPx / Math.Max(0.5, p.DpiScale));
            string status = p.FitsCleanly
                ? (tr ? "Çakışma yok ✓" : "Zero overlap ✓")
                : (tr ? "Alan dar — otomatik gizlenebilir" : "Tight space — auto-hide active");
            string fallback = p.UsedFallbackSide
                ? (tr ? " • Sağ alana alındı" : " • Auto-flipped right")
                : string.Empty;
            SafeZoneStatusText.Text = tr
                ? $"Güvenli alan: {availDip} px • Tepsi: {trayDip} px • {status}{fallback}"
                : $"Safe zone: {availDip} px • Tray: {trayDip} px • {status}{fallback}";
        }
        catch
        {
            SafeZoneStatusText.Text = tr ? "Güvenli alan hazır" : "Safe zone ready";
        }
    }

    private static int FindPresetIndex(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            for (int i = 0; i < ThemeService.AccentPresets.Length; i++)
            {
                if (string.Equals(ThemeService.AccentPresets[i].Hex, hex.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }
        return 0;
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

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageGeneral is null) return;
        UpdateVisiblePage();
    }

    private void UpdateVisiblePage()
    {
        PageGeneral.Visibility = NavGeneral.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageTaskbar.Visibility = NavTaskbar.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageFlyout.Visibility = NavFlyout.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageVisualizer.Visibility = NavVisualizer.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageNotifications.Visibility = NavNotifications.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageApps.Visibility = NavApps.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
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
        if (_monitors.Count > 1 && idx == MonitorCombo.Items.Count - 1)
        {
            return AppSettings.AllMonitorsToken;
        }
        if (idx >= 0 && idx < _monitors.Count)
        {
            return _monitors[idx].DeviceName;
        }
        return string.Empty;
    }

    private void SaveCurrentFromUi()
    {
        int delayIdx = Math.Clamp(HideDelayCombo.SelectedIndex, 0, HideDelayValues.Length - 1);

        var ignored = new List<string>();
        foreach (var child in AppFilterListPanel.Children)
        {
            if (child is CheckBox { IsChecked: true, Tag: string appName })
            {
                ignored.Add(appName);
            }
        }

        var updated = _settingsService.Current.Clone();
        updated.TargetMonitorDevice = GetSelectedMonitorDevice();
        updated.Alignment = AlignmentCombo.SelectedIndex == 1 ? TaskbarAlignment.Right : TaskbarAlignment.Left;
        updated.WidgetStyle = WidgetStyleCombo.SelectedIndex switch
        {
            1 => TaskbarWidgetStyle.GlassPill,
            2 => TaskbarWidgetStyle.SolidCard,
            _ => TaskbarWidgetStyle.Seamless
        };
        updated.WidgetLayout = WidgetLayoutCombo.SelectedIndex switch
        {
            1 => WidgetLayoutStyle.CompactSingleLine,
            2 => WidgetLayoutStyle.ArtOnly,
            _ => WidgetLayoutStyle.Standard
        };
        updated.IsFloatingMode = WindowModeCombo.SelectedIndex == 1;
        updated.ControlMode = ControlModeCombo.SelectedIndex switch
        {
            1 => ControlDisplayMode.AlwaysVisible,
            2 => ControlDisplayMode.Minimal,
            _ => ControlDisplayMode.OnHover
        };
        updated.IdleMode = IdleModeCombo.SelectedIndex switch
        {
            1 => IdleBehavior.ShowPaused,
            2 => IdleBehavior.ShowPlaceholder,
            _ => IdleBehavior.AutoHide
        };
        updated.AutoHideDelaySeconds = HideDelayValues[delayIdx];
        updated.Theme = ThemeCombo.SelectedIndex switch
        {
            1 => ThemePreference.Dark,
            2 => ThemePreference.Light,
            _ => ThemePreference.Auto
        };
        updated.AccentMode = AccentModeCombo.SelectedIndex switch
        {
            1 => AccentColorMode.Fixed,
            2 => AccentColorMode.AlbumArt,
            _ => AccentColorMode.System
        };
        int presetIdx = Math.Clamp(AccentPresetCombo.SelectedIndex, 0, ThemeService.AccentPresets.Length - 1);
        updated.CustomAccentHex = ThemeService.AccentPresets[presetIdx].Hex;
        updated.Language = LanguageCombo.SelectedIndex == 1 ? AppLanguage.English : AppLanguage.Turkish;
        updated.WidgetWidth = Math.Round(WidthSlider.Value);
        updated.LeftOffsetPx = (int)Math.Round(LeftOffsetSlider.Value);
        updated.VerticalOffsetPx = (int)Math.Round(VertOffsetSlider.Value);
        updated.FloatingOpacity = Math.Round(FloatOpacitySlider.Value) / 100.0;
        updated.ShowFlyoutOnMediaKeys = ChkMediaKeyFlyout.IsChecked == true;
        updated.FlyoutAutoDismissSeconds = (int)Math.Round(FlyoutDismissSlider.Value);
        updated.ShowShuffleRepeat = ChkShuffleRepeat.IsChecked == true;
        updated.ShowVolumeSlider = ChkVolumeSlider.IsChecked == true;
        updated.PreferAppVolume = ChkPreferAppVolume.IsChecked == true;
        updated.EnableSyncedLyrics = ChkSyncedLyrics.IsChecked == true;
        updated.EnableGlobalHotkeys = ChkGlobalHotkeys.IsChecked == true;
        updated.EnableVisualizer = ChkEnableVisualizer.IsChecked == true;
        updated.VisualizerMode = VisualizerStyleCombo.SelectedIndex switch
        {
            1 => VisualizerStyle.Mirror,
            2 => VisualizerStyle.SubtleGlow,
            _ => VisualizerStyle.Bars
        };
        updated.VisualizerSensitivity = Math.Round(VisualizerSensSlider.Value, 2);
        updated.EnableTrackToast = ChkEnableTrackToast.IsChecked == true;
        int toastIdx = Math.Clamp(ToastPosCombo.SelectedIndex, 0, ToastPositionOrder.Length - 1);
        updated.TrackToastPosition = ToastPositionOrder[toastIdx];
        updated.TrackToastDurationSeconds = (int)Math.Round(ToastDurationSlider.Value);
        updated.EnableLockKeysOsd = ChkEnableLockKeys.IsChecked == true;
        updated.LockKeysPosition = (OsdPosition)Math.Clamp(LockPosCombo.SelectedIndex, 0, 5);
        updated.EnableVolumeOsd = ChkEnableVolumeOsd.IsChecked == true;
        updated.VolumeOsdPosition = (OsdPosition)Math.Clamp(VolumeOsdPosCombo.SelectedIndex, 0, 5);
        updated.IgnoredApps = ignored;
        updated.ShowProgressBar = ChkProgressBar.IsChecked == true;
        updated.ScrollLongText = ChkScrollText.IsChecked == true;
        updated.ShowLyricsOnTaskbar = ChkTaskbarLyrics.IsChecked == true;
        updated.HideInFullscreen = ChkHideFullscreen.IsChecked == true;
        updated.StartWithWindows = ChkAutoStart.IsChecked == true;

        UpdateControlAvailability(updated);
        _settingsService.Save(updated);
    }

    private void PreviewToastBtn_Click(object sender, RoutedEventArgs e) => _previewToast?.Invoke();
    private void PreviewLockBtn_Click(object sender, RoutedEventArgs e) => _previewLockKeys?.Invoke();
    private void PreviewVolumeBtn_Click(object sender, RoutedEventArgs e) => _previewVolumeOsd?.Invoke();

    private async void CheckUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        CheckUpdateBtn.IsEnabled = false;
        UpdateStatusText.Text = tr ? "Kontrol ediliyor..." : "Checking for updates...";

        var result = await UpdateCheckService.CheckForUpdatesAsync();
        CheckUpdateBtn.IsEnabled = true;

        if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
        {
            UpdateStatusText.Text = tr
                ? $"Kontrol edilemedi ({result.ErrorMessage})"
                : $"Check failed ({result.ErrorMessage})";
            return;
        }

        if (result.UpdateAvailable)
        {
            UpdateStatusText.Text = tr
                ? $"Yeni sürüm mevcut: v{result.LatestVersion} (açılıyor...)"
                : $"Update available: v{result.LatestVersion} (opening...)";
            try
            {
                Process.Start(new ProcessStartInfo { FileName = result.ReleaseUrl, UseShellExecute = true });
            }
            catch { }
        }
        else
        {
            UpdateStatusText.Text = tr
                ? $"Güncelsiniz! (v{result.CurrentVersion})"
                : $"You're up to date! (v{result.CurrentVersion})";
        }
    }

    private void ExportSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        var dlg = new SaveFileDialog
        {
            Title = tr ? "Ayarları Dışa Aktar" : "Export Settings",
            Filter = "JSON (*.json)|*.json",
            DefaultExt = ".json",
            FileName = "taskbarbeat-settings.json"
        };

        if (dlg.ShowDialog(this) != true) return;

        try
        {
            _settingsService.ExportToFile(dlg.FileName);
            ImportExportStatusText.Text = tr ? "Ayarlar dışa aktarıldı ✓" : "Settings exported ✓";
        }
        catch (Exception ex)
        {
            LoggerService.Error("Failed to export settings.", ex);
            ImportExportStatusText.Text = tr ? $"Hata: {ex.Message}" : $"Error: {ex.Message}";
        }
    }

    private void ImportSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        var dlg = new OpenFileDialog
        {
            Title = tr ? "Ayarları İçe Aktar" : "Import Settings",
            Filter = "JSON (*.json)|*.json",
            DefaultExt = ".json"
        };

        if (dlg.ShowDialog(this) != true) return;

        try
        {
            var imported = _settingsService.ImportFromFile(dlg.FileName);
            LoadValues(imported);
            ImportExportStatusText.Text = tr ? "Ayarlar içe aktarıldı ✓" : "Settings imported ✓";
        }
        catch (Exception ex)
        {
            LoggerService.Error("Failed to import settings.", ex);
            ImportExportStatusText.Text = tr ? $"Geçersiz dosya: {ex.Message}" : $"Invalid file: {ex.Message}";
        }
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

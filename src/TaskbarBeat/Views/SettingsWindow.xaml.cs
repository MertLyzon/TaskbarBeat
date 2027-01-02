using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;
using TaskbarBeat.Services;

namespace TaskbarBeat.Views;

public sealed record SettingsSearchItem(int PageIndex, string TitleTr, string TitleEn, string Keywords);

public partial class SettingsWindow : Window
{
    private static readonly SettingsSearchItem[] SearchIndex =
    [
        new(0, "Dil / Tema / Başlangıç", "Language / Theme / Startup", "dil language tema theme dark light auto başlangıç startup autostart"),
        new(0, "Vurgu Rengi / Özel Renk", "Accent Color / Swatches", "vurgu renk accent color swatch hex preset albüm album"),
        new(0, "Güncellemeler ve Yedekleme", "Updates & JSON Backup", "update güncelleme otomatik auto backup yedek export import json dışa içe"),
        new(1, "Ekran Çözünürlüğü ve DPI Ölçeklendirme", "Display Resolution & DPI Scaling", "çözünürlük resolution dpi ölçek scale laptop dizüstü ekran optimize boyut size"),
        new(1, "Çoklu Ekran ve Görsel Ekran Kartları", "Multi-Monitor & Visual Display Cards", "ekran monitor display kart card profil profile tümüne uygula apply ortak shared hizalama alignment left right"),
        new(1, "Widget Stili ve Yerleşim", "Widget Style & Layout Cards", "stil style seamless şeffaf glass cam solid kart card layout standard compact tek satır artonly simge icon"),
        new(1, "Oynatma Tuşları / Genişlik / Boşluk", "Controls / Width / Offsets", "tuş control hover genişlik width offset dikey vertical progress ilerleme marquee kaydır animasyon animation"),
        new(1, "Tam Ekran Gizleme ve Görev Çubuğu Sözleri", "Fullscreen Hide & Taskbar Lyrics", "tam ekran fullscreen gizle hide söz lyrics lyric şarkı sözü sistem tepsisi taskbar"),
        new(2, "Yüzer Pencere ve Mini Mod", "Floating Window & Compact Mini-Float", "yüzer floating mini compact opaklık opacity medya tuşu media key"),
        new(2, "Karıştır / Tekrar / Ses / Kısayol", "Shuffle / Repeat / Volume / Hotkeys", "shuffle karıştır repeat tekrar volume ses app uygulama hotkey kısayol"),
        new(2, "Canlı Şarkı Sözleri ve Çalma Geçmişi", "Synced Lyrics & Playback History", "lyrics lyric söz şarkı sözü sistem tepsisi lrclib geçmiş history son çalınan clear temizle"),
        new(3, "Canlı Ses Görselleştirici", "Live Audio Visualizer", "visualizer görselleştirici spektrum spectrum wasapi bars mirror glow hassasiyet sensitivity"),
        new(4, "Kilit Tuşları ve Ses OSD", "Lock Keys & Volume OSD", "osd caps num scroll lock ses volume konum position"),
        new(5, "Uygulama Filtresi (Yok Sayma Listesi)", "App Filter (Ignore List)", "filtre filter ignore yok say chrome edge spotify vlc firefox brave")
    ];

    private static readonly SolidColorBrush FallbackDarkBgBrush = CreateFrozenBrush(Color.FromRgb(0x18, 0x18, 0x1B));
    private static readonly SolidColorBrush FallbackLightBgBrush = CreateFrozenBrush(Color.FromRgb(0xF3, 0xF3, 0xF7));
    private static readonly int[] HideDelayValues = [0, 3, 5, 15, 30];
    private static readonly string[] DefaultFilterApps = ["Chrome", "Microsoft Edge", "Firefox", "Brave", "Opera", "Spotify", "Apple Music", "VLC", "Media Player"];

    private readonly SettingsService _settingsService;
    private readonly IReadOnlyList<MonitorTaskbarInfo> _monitors;
    private readonly IReadOnlyList<string> _seenApps;
    private readonly TaskbarTracker _taskbarTracker;
    private readonly bool _ownsTracker;
    private readonly Action? _previewLockKeys;
    private readonly Action? _previewVolumeOsd;
    private readonly PlaybackHistoryService? _historyService;
    private readonly string? _nowPlayingSummary;
    private readonly AutoUpdateService? _autoUpdateService;
    private readonly List<RadioButton> _accentSwatchButtons = [];
    private readonly List<Border> _displayCardElements = [];
    private WidgetPalette? _pendingPalette;

    // Must start true so XAML Slider/ComboBox/RadioButton init cannot invoke handlers prematurely
    private bool _loading = true;
    private bool _savingFromSelf;
    private string? _selectedDisplayDevice;
    private TaskbarWidgetStyle _selectedWidgetStyle = TaskbarWidgetStyle.Seamless;
    private WidgetLayoutStyle _selectedWidgetLayout = WidgetLayoutStyle.Standard;
    private int _selectedAccentPresetIndex;

    internal int DisplayCardCountForTest => _displayCardElements.Count;
    internal string? SelectedDisplayDeviceForTest => _selectedDisplayDevice;
    internal string ActiveDisplayScopeTextForTest => ActiveDisplayScopeText.Text;
    internal bool IsWidthSliderEnabledForTest => WidthSlider.IsEnabled;
    internal bool IsControlModeEnabledForTest => ControlModeCombo.IsEnabled;
    internal bool IsPreferAppVolumeEnabledForTest => ChkPreferAppVolume.IsEnabled;
    internal System.Windows.Controls.CheckBox ChkTaskbarLyricsForTest => ChkTaskbarLyrics;
    internal System.Windows.Controls.CheckBox ChkSyncedLyricsForTest => ChkSyncedLyrics;
    internal System.Windows.Controls.CheckBox ChkAutoDisplayScaleForTest => ChkAutoDisplayScale;
    internal System.Windows.Controls.CheckBox ChkAutoUpdateForTest => ChkAutoUpdate;
    internal Slider WidgetScaleSliderForTest => WidgetScaleSlider;
    internal TextBlock DisplayProfileBannerTextForTest => DisplayProfileBannerText;
    internal void ClickOptimizeDisplayForTest() => OptimizeDisplayBtn_Click(OptimizeDisplayBtn, new RoutedEventArgs());
    internal void ClickApplyToAllDisplaysForTest() => ApplyToAllDisplaysBtn_Click(ApplyToAllDisplaysBtn, new RoutedEventArgs());
    internal void ClickResetDisplayProfileForTest() => ResetDisplayProfileBtn_Click(ResetDisplayProfileBtn, new RoutedEventArgs());
    internal void SelectMonitorCardForTest(string deviceName) => SelectDisplayCard(deviceName);
    internal void SetMonitorCardEnabledForTest(string deviceName, bool enabled) => ToggleDisplayEnabled(deviceName, enabled);
    internal TextBox SearchBoxForTest => SettingsSearchBox;
    internal RadioButton CardStyleSolidForTest => CardStyleSolid;
    internal RadioButton CardLayoutArtOnlyForTest => CardLayoutArtOnly;
    internal StackPanel PageGeneralElement => PageGeneral;
    internal StackPanel PageTaskbarElement => PageTaskbar;
    internal IReadOnlyList<RadioButton> AccentSwatchButtonsForTest => _accentSwatchButtons;

    internal void SelectWidgetStyleForTest(TaskbarWidgetStyle style)
    {
        _selectedWidgetStyle = style;
        SyncVisualOptionCards(_selectedWidgetStyle, _selectedWidgetLayout);
        SaveCurrentFromUi();
    }

    internal void SelectWidgetLayoutForTest(WidgetLayoutStyle layout)
    {
        _selectedWidgetLayout = layout;
        SyncVisualOptionCards(_selectedWidgetStyle, _selectedWidgetLayout);
        SaveCurrentFromUi();
    }

    internal void SelectAccentPresetForTest(int index)
    {
        _loading = true;
        AccentModeCombo.SelectedIndex = 1;
        _selectedAccentPresetIndex = Math.Clamp(index, 0, ThemeService.AccentPresets.Length - 1);
        _loading = false;
        SaveCurrentFromUi();
    }

    internal IReadOnlyList<SettingsSearchItem> SearchSettingsForTest(string query)
        => QuerySearchIndex(query);

    public SettingsWindow(
        SettingsService settingsService,
        IReadOnlyList<MonitorTaskbarInfo>? monitors = null,
        IReadOnlyList<string>? seenApps = null,
        Action? previewLockKeys = null,
        Action? previewVolumeOsd = null,
        TaskbarTracker? taskbarTracker = null,
        PlaybackHistoryService? historyService = null,
        string? nowPlayingSummary = null,
        AutoUpdateService? autoUpdateService = null)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _monitors = monitors ?? TaskbarTracker.EnumerateTaskbars();
        _seenApps = seenApps ?? Array.Empty<string>();
        _previewLockKeys = previewLockKeys;
        _previewVolumeOsd = previewVolumeOsd;
        _historyService = historyService;
        _nowPlayingSummary = nowPlayingSummary;
        _autoUpdateService = autoUpdateService;
        _ownsTracker = taskbarTracker is null;
        _taskbarTracker = taskbarTracker ?? new TaskbarTracker();
        BuildAccentSwatchRow();

        _settingsService.SettingsChanged += OnExternalSettingsChanged;

        Closed += (_, _) =>
        {
            _settingsService.SettingsChanged -= OnExternalSettingsChanged;
            _settingsService.FlushPendingSave();
            if (_ownsTracker)
            {
                _taskbarTracker.Dispose();
            }
        };

        SourceInitialized += (_, _) =>
        {
            if (_pendingPalette is not null)
            {
                ApplyBackdrop(_pendingPalette);
            }
        };

        LoadValues(_settingsService.Current);
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public void ApplyTheme(WidgetPalette palette)
    {
        _pendingPalette = palette;
        ApplyBackdrop(palette);

        TipCard.Background = CreateFrozenBrush(Color.FromArgb(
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
            : (palette.IsDark ? FallbackDarkBgBrush : FallbackLightBgBrush);
    }

    private void LoadValues(AppSettings s)
    {
        _loading = true;

        PopulateLocalizedCombos();
        EnsureSelectedDisplayDevice(s);
        RebuildDisplayCards(s);
        ApplyLocalization(s.Language);
        LoadDisplayControlsFromSettings(s);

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

        _selectedAccentPresetIndex = FindPresetIndex(s.CustomAccentHex);

        LanguageCombo.SelectedIndex = s.Language == AppLanguage.English ? 1 : 0;

        VisualizerStyleCombo.SelectedIndex = s.VisualizerMode switch
        {
            VisualizerStyle.Mirror => 1,
            VisualizerStyle.SubtleGlow => 2,
            _ => 0
        };

        LockPosCombo.SelectedIndex = Math.Clamp((int)s.LockKeysPosition, 0, 5);
        VolumeOsdPosCombo.SelectedIndex = Math.Clamp((int)s.VolumeOsdPosition, 0, 5);

        WindowModeCombo.SelectedIndex = s.IsFloatingMode ? 1 : 0;
        FloatOpacitySlider.Value = Math.Round(s.FloatingOpacity * 100);
        FlyoutDismissSlider.Value = s.FlyoutAutoDismissSeconds;
        VisualizerSensSlider.Value = s.VisualizerSensitivity;
        UpdateSliderReadouts();

        ChkProgressBar.IsChecked = s.ShowProgressBar;
        ChkScrollText.IsChecked = s.ScrollLongText;
        ChkTrackChangeAnim.IsChecked = s.EnableTrackChangeAnimation;
        ChkTaskbarLyrics.IsChecked = s.ShowLyricsOnTaskbar;
        ChkHideFullscreen.IsChecked = s.HideInFullscreen;
        ChkAutoStart.IsChecked = s.StartWithWindows;
        ChkAutoUpdate.IsChecked = s.AutoUpdateEnabled;
        ChkMediaKeyFlyout.IsChecked = s.ShowFlyoutOnMediaKeys;
        ChkShuffleRepeat.IsChecked = s.ShowShuffleRepeat;
        ChkVolumeSlider.IsChecked = s.ShowVolumeSlider;
        ChkPreferAppVolume.IsChecked = s.PreferAppVolume;
        ChkSyncedLyrics.IsChecked = s.EnableSyncedLyrics;
        ChkPlaybackHistory.IsChecked = s.EnablePlaybackHistory;
        ChkGlobalHotkeys.IsChecked = s.EnableGlobalHotkeys;
        ChkEnableVisualizer.IsChecked = s.EnableVisualizer;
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

    private void PopulateLocalizedCombos()
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        if (LanguageCombo.SelectedIndex == 1) tr = false;
        else if (LanguageCombo.SelectedIndex == 0) tr = true;

        RefillCombo(AlignmentCombo,
            tr ? "Sol alt (Widgets alanı)" : "Bottom-left (Widgets area)",
            tr ? "Sağ alt (Sistem tepsisi yanı)" : "Bottom-right (Next to tray)");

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

        RefillCombo(VisualizerStyleCombo,
            tr ? "Klasik Çubuklar" : "Classic Bars",
            tr ? "Ayna (Ortalı)" : "Mirrored (Center)",
            tr ? "Hafif Parlama" : "Subtle Glow");

        string[] osdPositions = tr
            ? ["Sol Üst", "Üst Orta", "Sağ Üst", "Sol Alt", "Alt Orta", "Sağ Alt"]
            : ["Top Left", "Top Center", "Top Right", "Bottom Left", "Bottom Center", "Bottom Right"];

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
        NavNotificationsText.Text = "OSD";
        NavAppsText.Text = tr ? "Uygulama Filtresi" : "App Filter";

        TitleGeneral.Text = tr ? "Genel Ayarlar" : "General Settings";
        SubGeneral.Text = tr ? "Tema, dil ve sistem başlangıç tercihleri." : "Theme, language, and startup preferences.";
        SettingsSearchBox.Tag = tr ? "Ayar ara..." : "Search settings...";
        TitleSearchResults.Text = tr ? "Arama Sonuçları" : "Search Results";
        NoSearchResultsText.Text = tr ? "Eşleşen ayar bulunamadı." : "No matching settings found.";
        HeroTitleText.Text = tr ? "TaskbarBeat Aktif" : "TaskbarBeat Active";
        int monCount = Math.Max(1, _monitors.Count);
        string monText = tr ? $"{monCount} ekran" : $"{monCount} display{(monCount > 1 ? "s" : "")}";
        string nowText = string.IsNullOrWhiteSpace(_nowPlayingSummary)
            ? (tr ? "Medya bekleniyor" : "Waiting for player")
            : _nowPlayingSummary!;
        HeroSubtitleText.Text = $"{monText} • {nowText}";
        LblTheme.Text = tr ? "Tema" : "Theme";
        LblAccentMode.Text = tr ? "Vurgu rengi modu" : "Accent color mode";
        LblAccentPreset.Text = tr ? "Özel vurgu rengi" : "Custom accent color";
        ChkAutoStart.Content = tr ? "Windows açıldığında otomatik başlat" : "Start automatically with Windows";
        ChkAutoUpdate.Content = tr ? "Güncellemeleri otomatik indir ve kur" : "Download and install updates automatically";
        TipText.Text = tr
            ? "TaskbarBeat v3.1 tamamen ücretsiz ve açık kaynaklıdır (MIT). Ekran ve DPI uyumlu ölçeklendirme, ekran bazlı profiller, ses çıkış değiştirici, çalma geçmişi, mini yüzer mod, canlı şarkı sözleri (LRCLIB), uygulama bazlı ses ve genel kısayollar dahildir."
            : "TaskbarBeat v3.1 is 100% free and open-source (MIT). Includes adaptive display & DPI scaling, per-display profiles, audio output device switcher, playback history, seek preview, compact mini-float mode, synced lyrics (LRCLIB), per-app volume, and global hotkeys.";
        LblUpdateTitle.Text = tr ? "Sürüm Kontrolü" : "Updates";
        UpdateStatusText.Text = tr ? "Mevcut sürüm: v3.1.0" : "Current version: v3.1.0";
        CardStyleSeamlessText.Text = tr ? "Şeffaf" : "Seamless";
        CardStyleGlassText.Text = tr ? "Cam Kapsül" : "Glass Pill";
        CardStyleSolidText.Text = tr ? "Belirgin Kart" : "Solid Card";
        CardLayoutStandardText.Text = tr ? "2 Satır" : "2 Lines";
        CardLayoutCompactText.Text = tr ? "Tek Satır" : "Single-Line";
        CardLayoutArtOnlyText.Text = tr ? "Sadece Simge" : "Icon Only";
        CheckUpdateBtn.Content = tr ? "Güncellemeleri Denetle" : "Check for Updates";
        LblBackupTitle.Text = tr ? "Ayar Yedekleme" : "Settings Backup";
        ImportExportStatusText.Text = tr
            ? "Ayarlarınızı JSON dosyası olarak dışa veya içe aktarın."
            : "Export or import your settings as a JSON file.";
        ExportSettingsBtn.Content = tr ? "Dışa Aktar" : "Export";
        ImportSettingsBtn.Content = tr ? "İçe Aktar" : "Import";

        TitleTaskbar.Text = tr ? "Görev Çubuğu Widget'ı" : "Taskbar Widget";
        SubTaskbar.Text = tr ? "Değişiklikler görev çubuğunda canlı önizleme ile anında görünür." : "Changes appear immediately on your taskbar with live preview.";
        LblDisplaySectionTitle.Text = tr ? "Ekran Seçimi ve Özelleştirme" : "Display Selection & Customization";
        LblDisplaySectionSub.Text = tr
            ? "Widget'ın hangi ekranlarda görüneceğini aç/kapat; görünümü düzenlemek için ekrana tıkla."
            : "Toggle which displays show the widget; click a display to customize it.";
        ResetDisplayProfileBtn.Content = tr ? "Ortak Ayara Döndür" : "Use Shared";
        ApplyToAllDisplaysBtn.Content = tr ? "Tümüne Uygula" : "Apply to All";
        LblAlignment.Text = tr ? "Hizalama" : "Alignment";
        LblWidgetStyle.Text = tr ? "Widget stili" : "Widget style";
        LblWidgetLayout.Text = tr ? "Yerleşim" : "Layout";
        LblControlMode.Text = tr ? "Oynatma tuşları" : "Playback controls";
        LblIdleMode.Text = tr ? "Medya yokken" : "When idle";
        LblHideDelay.Text = tr ? "Gizleme gecikmesi" : "Auto-hide delay";
        OptimizeDisplayBtn.Content = tr ? "Bu Ekran İçin Optimize Et" : "Optimize for This Display";
        ChkAutoDisplayScale.Content = tr ? "Ekran çözünürlüğüne ve DPI'a göre otomatik ölçeklendir" : "Auto-scale to display resolution and DPI";
        LblWidgetScale.Text = tr ? "Widget ölçeği" : "Widget scale";
        LblWidth.Text = tr ? "Widget genişliği" : "Widget width";
        LblLeftOffset.Text = tr ? "Kenar boşluğu" : "Edge offset";
        LblVertOffset.Text = tr ? "Dikey ince ayar" : "Vertical offset";
        ChkProgressBar.Content = tr ? "Alt ilerleme çubuğunu göster" : "Show slim progress bar";
        ChkScrollText.Content = tr ? "Uzun şarkı başlıklarını kaydır" : "Scroll long track titles";
        ChkTrackChangeAnim.Content = tr ? "Parça değişiminde yumuşak geçiş animasyonu" : "Smooth track-change transition animation";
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
        ChkPlaybackHistory.Content = tr ? "Son çalınan parça geçmişini kaydet" : "Keep recent playback history";
        ClearHistoryBtn.Content = tr ? "Çalma Geçmişini Temizle" : "Clear Playback History";
        ChkGlobalHotkeys.Content = tr ? "Genel klavye kısayolları (Ctrl+Alt+Space / Oklar / M / F)" : "Global hotkeys (Ctrl+Alt+Space / Arrows / M / F)";

        TitleVisualizer.Text = tr ? "Canlı Ses Görselleştirici" : "Live Audio Visualizer";
        SubVisualizer.Text = tr ? "Sistem sesine gerçek zamanlı tepki veren WASAPI spektrum çubukları (tamamen ücretsiz)." : "Real-time WASAPI audio spectrum bars reacting to system audio (100% free).";
        ChkEnableVisualizer.Content = tr ? "Canlı ses görselleştiriciyi etkinleştir" : "Enable real-time audio visualizer";
        LblVisualizerStyle.Text = tr ? "Görselleştirici stili" : "Visualizer style";
        LblVisualizerSens.Text = tr ? "Hassasiyet" : "Sensitivity";

        TitleNotifications.Text = tr ? "Kilit Tuşları ve Ses OSD" : "Lock Keys & Volume OSD";
        SubNotifications.Text = tr ? "Caps/Num/Scroll Lock ve ses düzeyi için Windows 11 Acrylic OSD." : "Windows 11 Acrylic OSD for Caps/Num/Scroll Lock and volume changes.";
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
        if (ValWidgetScale is not null && WidgetScaleSlider is not null)
        {
            int pct = (int)Math.Round(WidgetScaleSlider.Value);
            ValWidgetScale.Text = ChkAutoDisplayScale?.IsChecked == true
                ? (tr ? $"Otomatik ({pct}%)" : $"Auto ({pct}%)")
                : $"{pct}%";
        }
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
    }

    internal static bool IsDisplayActive(AppSettings s, MonitorTaskbarInfo monitor, IReadOnlyList<MonitorTaskbarInfo> allMonitors)
    {
        if (allMonitors.Count <= 1) return true;
        if (s.TargetMonitorDevice == AppSettings.AllMonitorsToken)
        {
            return s.IsMonitorEnabled(monitor.DeviceName);
        }
        if (string.IsNullOrWhiteSpace(s.TargetMonitorDevice))
        {
            return monitor.IsPrimary;
        }
        return string.Equals(s.TargetMonitorDevice, monitor.DeviceName, StringComparison.OrdinalIgnoreCase);
    }

    internal static void ApplyDisplayEnabledToggle(
        AppSettings s,
        string deviceName,
        bool enabled,
        IReadOnlyList<MonitorTaskbarInfo> allMonitors)
    {
        if (allMonitors.Count <= 1) return;

        var activeDevices = allMonitors
            .Where(m => IsDisplayActive(s, m, allMonitors))
            .Select(m => m.DeviceName)
            .ToList();

        string? existing = activeDevices.FirstOrDefault(d => string.Equals(d, deviceName, StringComparison.OrdinalIgnoreCase));
        if (enabled && existing is null)
        {
            activeDevices.Add(deviceName);
        }
        else if (!enabled && existing is not null)
        {
            // Keep at least one display active so users cannot accidentally hide the widget everywhere.
            if (activeDevices.Count <= 1) return;
            activeDevices.Remove(existing);
        }

        if (activeDevices.Count == 1)
        {
            s.TargetMonitorDevice = activeDevices[0];
            if (s.TryGetMonitorProfile(activeDevices[0], out var soleProfile) && soleProfile is not null)
            {
                var copy = soleProfile.Clone();
                copy.Enabled = true;
                s.SetMonitorProfile(activeDevices[0], copy);
            }
            return;
        }

        s.TargetMonitorDevice = AppSettings.AllMonitorsToken;
        foreach (var mon in allMonitors)
        {
            bool isOn = activeDevices.Any(d => string.Equals(d, mon.DeviceName, StringComparison.OrdinalIgnoreCase));
            if (s.TryGetMonitorProfile(mon.DeviceName, out var prof) && prof is not null)
            {
                var copy = prof.Clone();
                copy.Enabled = isOn;
                s.SetMonitorProfile(mon.DeviceName, copy);
            }
            else if (!isOn)
            {
                var disabled = MonitorWidgetProfile.FromGlobal(s);
                disabled.Enabled = false;
                s.SetMonitorProfile(mon.DeviceName, disabled);
            }
        }
    }

    private void EnsureSelectedDisplayDevice(AppSettings s)
    {
        if (_monitors.Count == 0)
        {
            _selectedDisplayDevice = null;
            return;
        }

        if (!string.IsNullOrWhiteSpace(_selectedDisplayDevice)
            && _monitors.Any(m => string.Equals(m.DeviceName, _selectedDisplayDevice, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var firstActive = _monitors.FirstOrDefault(m => IsDisplayActive(s, m, _monitors));
        _selectedDisplayDevice = (firstActive ?? _monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitors[0]).DeviceName;
    }

    private void RebuildDisplayCards(AppSettings s)
    {
        if (DisplayCardsGrid is null) return;
        DisplayCardsGrid.Children.Clear();
        _displayCardElements.Clear();

        bool tr = s.Language == AppLanguage.Turkish;
        var accentBrush = TryFindResource("FluentAccent") as Brush ?? Brushes.MediumSeaGreen;
        var cardBg = TryFindResource("FluentControlBg") as Brush ?? Brushes.DimGray;
        var borderBrush = TryFindResource("FluentBorder") as Brush ?? Brushes.Gray;
        var primaryText = TryFindResource("FluentTextPrimary") as Brush ?? Brushes.White;
        var secondaryText = TryFindResource("FluentTextSecondary") as Brush ?? Brushes.LightGray;
        var toggleStyle = TryFindResource("FluentToggleSwitch") as Style;

        if (_monitors.Count == 0)
        {
            DisplayCardsGrid.Columns = 1;
            DisplayCardsGrid.Children.Add(CreateSingleFallbackCard(tr, accentBrush, cardBg, primaryText, secondaryText));
            UpdateActiveDisplayScopeBar(s);
            return;
        }

        DisplayCardsGrid.Columns = Math.Min(_monitors.Count, 3);
        int activeCount = _monitors.Count(m => IsDisplayActive(s, m, _monitors));

        for (int i = 0; i < _monitors.Count; i++)
        {
            var mon = _monitors[i];
            int displayNumber = i + 1;
            bool isActive = IsDisplayActive(s, mon, _monitors);
            bool isSelected = string.Equals(mon.DeviceName, _selectedDisplayDevice, StringComparison.OrdinalIgnoreCase);
            bool hasCustom = s.TryGetMonitorProfile(mon.DeviceName, out var prof) && prof is not null;
            AppSettings effective = s.ResolveForMonitor(mon.DeviceName);

            var card = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(11, 9, 11, 9),
                Margin = i < _monitors.Count - 1 ? new Thickness(0, 0, 8, 0) : new Thickness(0),
                Background = cardBg,
                BorderBrush = isSelected ? accentBrush : borderBrush,
                BorderThickness = new Thickness(isSelected ? 2 : 1),
                Opacity = isActive ? 1.0 : 0.62,
                Cursor = Cursors.Hand,
                Tag = mon.DeviceName
            };

            var stack = new StackPanel();
            var topRow = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var badge = new Border
            {
                Width = 24,
                Height = 18,
                CornerRadius = new CornerRadius(4),
                Background = isSelected ? accentBrush : borderBrush,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            badge.Child = new TextBlock
            {
                Text = displayNumber.ToString(),
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(badge, 0);
            topRow.Children.Add(badge);

            string label = tr
                ? $"Ekran {displayNumber}{(mon.IsPrimary ? " (Ana)" : string.Empty)}"
                : $"Display {displayNumber}{(mon.IsPrimary ? " (Primary)" : string.Empty)}";
            var title = new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = primaryText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(title, 1);
            topRow.Children.Add(title);

            if (_monitors.Count > 1)
            {
                var sw = new CheckBox
                {
                    Style = toggleStyle,
                    IsChecked = isActive,
                    IsEnabled = !(isActive && activeCount <= 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = tr ? "Bu ekranda widget'ı aç/kapat" : "Show/hide widget on this display"
                };
                string dev = mon.DeviceName;
                sw.Click += (_, e) =>
                {
                    e.Handled = true;
                    ToggleDisplayEnabled(dev, sw.IsChecked == true);
                };
                Grid.SetColumn(sw, 2);
                topRow.Children.Add(sw);
            }

            stack.Children.Add(topRow);

            int dpiPct = (int)Math.Round(Math.Max(0.5, mon.DpiScale) * 100.0);
            stack.Children.Add(new TextBlock
            {
                Text = $"{mon.MonitorRect.Width}×{mon.MonitorRect.Height} • {(tr ? $"%{dpiPct}" : $"{dpiPct}%")} DPI",
                FontSize = 10.5,
                Foreground = secondaryText,
                Margin = new Thickness(0, 0, 0, 3)
            });

            string layoutName = effective.WidgetLayout switch
            {
                WidgetLayoutStyle.CompactSingleLine => tr ? "Tek Satır" : "Single-Line",
                WidgetLayoutStyle.ArtOnly => tr ? "Simge" : "Icon Only",
                _ => tr ? "2 Satır" : "2 Lines"
            };
            string chipText = !isActive
                ? (tr ? "Kapalı" : "Off")
                : hasCustom
                    ? (tr ? $"Özel • {layoutName}" : $"Custom • {layoutName}")
                    : (tr ? $"Ortak • {layoutName}" : $"Shared • {layoutName}");

            var chip = new TextBlock
            {
                Text = chipText,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = !isActive ? secondaryText : (hasCustom ? accentBrush : secondaryText)
            };
            stack.Children.Add(chip);

            card.Child = stack;
            string cardDev = mon.DeviceName;
            card.MouseLeftButtonUp += (_, e) =>
            {
                if (IsInsideCheckBox(e.OriginalSource as DependencyObject)) return;
                SelectDisplayCard(cardDev);
            };

            _displayCardElements.Add(card);
            DisplayCardsGrid.Children.Add(card);
        }

        UpdateActiveDisplayScopeBar(s);
    }

    private Border CreateSingleFallbackCard(bool tr, Brush accentBrush, Brush cardBg, Brush primaryText, Brush secondaryText)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 9, 12, 9),
            Background = cardBg,
            BorderBrush = accentBrush,
            BorderThickness = new Thickness(2)
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = tr ? "Ekran 1 (Ana)" : "Display 1 (Primary)",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = primaryText
        });
        stack.Children.Add(new TextBlock
        {
            Text = tr ? "Varsayılan ekran" : "Default display",
            FontSize = 10.5,
            Foreground = secondaryText
        });
        card.Child = stack;
        _displayCardElements.Add(card);
        return card;
    }

    private static bool IsInsideCheckBox(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is CheckBox) return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private void SelectDisplayCard(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) return;
        _selectedDisplayDevice = deviceName;
        _loading = true;
        RebuildDisplayCards(_settingsService.Current);
        LoadDisplayControlsFromSettings(_settingsService.Current);
        UpdateControlAvailability(_settingsService.Current);
        _loading = false;
    }

    private void ToggleDisplayEnabled(string deviceName, bool enabled)
    {
        if (_monitors.Count <= 1) return;
        var updated = _settingsService.Current.Clone();
        ApplyDisplayEnabledToggle(updated, deviceName, enabled, _monitors);
        _settingsService.Save(updated);

        _loading = true;
        EnsureSelectedDisplayDevice(_settingsService.Current);
        RebuildDisplayCards(_settingsService.Current);
        LoadDisplayControlsFromSettings(_settingsService.Current);
        UpdateControlAvailability(_settingsService.Current);
        _loading = false;
    }

    private void UpdateActiveDisplayScopeBar(AppSettings s)
    {
        if (ActiveDisplayScopeText is null) return;
        bool tr = s.Language == AppLanguage.Turkish;
        var mon = ResolveActiveMonitorForSettings(s);
        int idx = mon is not null ? _monitors.ToList().FindIndex(m => string.Equals(m.DeviceName, mon.DeviceName, StringComparison.OrdinalIgnoreCase)) : 0;
        int num = idx >= 0 ? idx + 1 : 1;
        string name = tr
            ? $"Ekran {num}{(mon?.IsPrimary == true ? " (Ana)" : string.Empty)}"
            : $"Display {num}{(mon?.IsPrimary == true ? " (Primary)" : string.Empty)}";

        bool isActive = mon is null || IsDisplayActive(s, mon, _monitors);
        bool hasCustom = mon is not null && s.TryGetMonitorProfile(mon.DeviceName, out _);

        if (!isActive)
        {
            ActiveDisplayScopeText.Text = tr
                ? $"{name} kapalı — düzenlemek için karttan açın"
                : $"{name} is off — toggle it on to edit";
            ResetDisplayProfileBtn.Visibility = Visibility.Collapsed;
            ApplyToAllDisplaysBtn.Visibility = Visibility.Collapsed;
            return;
        }

        string modeTag = hasCustom
            ? (tr ? "Özel Profil" : "Custom Profile")
            : (tr ? "Ortak" : "Shared");
        ActiveDisplayScopeText.Text = tr
            ? $"Düzenlenen: {name} • {modeTag}"
            : $"Editing: {name} • {modeTag}";

        ResetDisplayProfileBtn.Visibility = (_monitors.Count > 1 && hasCustom) ? Visibility.Visible : Visibility.Collapsed;
        ApplyToAllDisplaysBtn.Visibility = _monitors.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ResetDisplayProfileBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_selectedDisplayDevice)) return;
        var updated = _settingsService.Current.Clone();
        if (updated.TryGetMonitorProfile(_selectedDisplayDevice, out var existing) && existing is not null)
        {
            if (existing.Enabled)
            {
                updated.RemoveMonitorProfile(_selectedDisplayDevice);
            }
            else
            {
                var reset = MonitorWidgetProfile.FromGlobal(updated);
                reset.Enabled = false;
                updated.SetMonitorProfile(_selectedDisplayDevice, reset);
            }
        }
        _settingsService.Save(updated);

        _loading = true;
        RebuildDisplayCards(_settingsService.Current);
        LoadDisplayControlsFromSettings(_settingsService.Current);
        UpdateControlAvailability(_settingsService.Current);
        _loading = false;
    }

    private void ApplyToAllDisplaysBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_monitors.Count <= 1) return;
        var updated = _settingsService.Current.Clone();
        var src = !string.IsNullOrWhiteSpace(_selectedDisplayDevice)
            ? updated.ResolveForMonitor(_selectedDisplayDevice)
            : updated;

        updated.Alignment = src.Alignment;
        updated.WidgetStyle = src.WidgetStyle;
        updated.WidgetLayout = src.WidgetLayout;
        updated.ControlMode = src.ControlMode;
        updated.WidgetWidth = src.WidgetWidth;
        updated.LeftOffsetPx = src.LeftOffsetPx;
        updated.VerticalOffsetPx = src.VerticalOffsetPx;
        updated.AutoAdaptDisplayScale = src.AutoAdaptDisplayScale;
        updated.WidgetScale = src.WidgetScale;

        foreach (var mon in _monitors)
        {
            bool active = IsDisplayActive(updated, mon, _monitors);
            if (active)
            {
                updated.RemoveMonitorProfile(mon.DeviceName);
            }
            else
            {
                var copy = MonitorWidgetProfile.FromGlobal(updated);
                copy.Enabled = false;
                updated.SetMonitorProfile(mon.DeviceName, copy);
            }
        }

        _settingsService.Save(updated);

        _loading = true;
        RebuildDisplayCards(_settingsService.Current);
        LoadDisplayControlsFromSettings(_settingsService.Current);
        UpdateControlAvailability(_settingsService.Current);
        _loading = false;
    }

    private void LoadDisplayControlsFromSettings(AppSettings s)
    {
        AppSettings effective = !string.IsNullOrWhiteSpace(_selectedDisplayDevice)
            ? s.ResolveForMonitor(_selectedDisplayDevice)
            : (!string.IsNullOrWhiteSpace(s.TargetMonitorDevice) && s.TargetMonitorDevice != AppSettings.AllMonitorsToken
                ? s.ResolveForMonitor(s.TargetMonitorDevice)
                : s);

        AlignmentCombo.SelectedIndex = effective.Alignment == TaskbarAlignment.Right ? 1 : 0;
        _selectedWidgetStyle = effective.WidgetStyle;
        _selectedWidgetLayout = effective.WidgetLayout;
        ControlModeCombo.SelectedIndex = effective.ControlMode switch
        {
            ControlDisplayMode.AlwaysVisible => 1,
            ControlDisplayMode.Minimal => 2,
            _ => 0
        };
        WidthSlider.Value = effective.WidgetWidth;
        LeftOffsetSlider.Value = effective.LeftOffsetPx;
        VertOffsetSlider.Value = effective.VerticalOffsetPx;
        if (ChkAutoDisplayScale is not null) ChkAutoDisplayScale.IsChecked = effective.AutoAdaptDisplayScale;
        if (WidgetScaleSlider is not null) WidgetScaleSlider.Value = Math.Round(Math.Clamp(effective.WidgetScale, 0.80, 1.30) * 100.0);
        SyncVisualOptionCards(effective.WidgetStyle, effective.WidgetLayout);
        UpdateSliderReadouts();
    }

    private void SyncVisualOptionCards(TaskbarWidgetStyle style, WidgetLayoutStyle layout)
    {
        if (CardStyleSeamless is not null) CardStyleSeamless.IsChecked = style == TaskbarWidgetStyle.Seamless;
        if (CardStyleGlass is not null) CardStyleGlass.IsChecked = style == TaskbarWidgetStyle.GlassPill;
        if (CardStyleSolid is not null) CardStyleSolid.IsChecked = style == TaskbarWidgetStyle.SolidCard;
        if (CardLayoutStandard is not null) CardLayoutStandard.IsChecked = layout == WidgetLayoutStyle.Standard;
        if (CardLayoutCompact is not null) CardLayoutCompact.IsChecked = layout == WidgetLayoutStyle.CompactSingleLine;
        if (CardLayoutArtOnly is not null) CardLayoutArtOnly.IsChecked = layout == WidgetLayoutStyle.ArtOnly;
    }

    private void BuildAccentSwatchRow()
    {
        if (AccentSwatchPanel is null) return;
        AccentSwatchPanel.Children.Clear();
        _accentSwatchButtons.Clear();

        var swatchStyle = TryFindResource("FluentAccentDot") as Style;
        for (int i = 0; i < ThemeService.AccentPresets.Length; i++)
        {
            int idx = i;
            var preset = ThemeService.AccentPresets[i];
            var dot = new RadioButton
            {
                GroupName = "AccentDotGroup",
                Style = swatchStyle,
                Background = CreateFrozenBrush(ThemeService.ParseHexOrDefault(preset.Hex, isDark: true)),
                ToolTip = $"{preset.NameTr} / {preset.NameEn}",
                Tag = idx
            };
            dot.Click += (_, _) =>
            {
                if (_loading) return;
                _loading = true;
                AccentModeCombo.SelectedIndex = 1; // Fixed custom color
                _selectedAccentPresetIndex = idx;
                _loading = false;
                SaveCurrentFromUi();
            };
            _accentSwatchButtons.Add(dot);
            AccentSwatchPanel.Children.Add(dot);
        }
    }

    private void StyleCard_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string tag } || !int.TryParse(tag, out int idx)) return;
        _selectedWidgetStyle = Math.Clamp(idx, 0, 2) switch
        {
            1 => TaskbarWidgetStyle.GlassPill,
            2 => TaskbarWidgetStyle.SolidCard,
            _ => TaskbarWidgetStyle.Seamless
        };
        SaveCurrentFromUi();
    }

    private void LayoutCard_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string tag } || !int.TryParse(tag, out int idx)) return;
        _selectedWidgetLayout = Math.Clamp(idx, 0, 2) switch
        {
            1 => WidgetLayoutStyle.CompactSingleLine,
            2 => WidgetLayoutStyle.ArtOnly,
            _ => WidgetLayoutStyle.Standard
        };
        SaveCurrentFromUi();
    }

    private void ClearHistoryBtn_Click(object sender, RoutedEventArgs e)
    {
        _historyService?.Clear();
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        ClearHistoryBtn.Content = tr ? "Temizlendi ✓" : "Cleared ✓";
    }

    private static IReadOnlyList<SettingsSearchItem> QuerySearchIndex(string? query)
    {
        string q = (query ?? string.Empty).Trim();
        if (q.Length == 0) return [];

        return SearchIndex
            .Where(item =>
                item.TitleTr.Contains(q, StringComparison.OrdinalIgnoreCase)
                || item.TitleEn.Contains(q, StringComparison.OrdinalIgnoreCase)
                || item.Keywords.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    private void SettingsSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (PageSearchResults is null || SearchResultsPanel is null) return;

        string query = SettingsSearchBox.Text.Trim();
        if (query.Length == 0)
        {
            PageSearchResults.Visibility = Visibility.Collapsed;
            UpdateVisiblePage();
            return;
        }

        PageGeneral.Visibility = Visibility.Collapsed;
        PageTaskbar.Visibility = Visibility.Collapsed;
        PageFlyout.Visibility = Visibility.Collapsed;
        PageVisualizer.Visibility = Visibility.Collapsed;
        PageNotifications.Visibility = Visibility.Collapsed;
        PageApps.Visibility = Visibility.Collapsed;
        PageSearchResults.Visibility = Visibility.Visible;

        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        var matches = QuerySearchIndex(query);
        SubSearchResults.Text = tr ? $"\"{query}\" için {matches.Count} sonuç" : $"{matches.Count} result(s) for \"{query}\"";
        SearchResultsPanel.Children.Clear();
        NoSearchResultsText.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var btnStyle = TryFindResource("FluentButton") as Style;
        foreach (var item in matches)
        {
            int targetPage = item.PageIndex;
            string label = tr ? item.TitleTr : item.TitleEn;
            var btn = new Button
            {
                Content = label,
                Style = btnStyle,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 6)
            };
            btn.Click += (_, _) =>
            {
                SettingsSearchBox.Text = string.Empty;
                SelectPage(targetPage);
            };
            SearchResultsPanel.Children.Add(btn);
        }
    }

    private void OnExternalSettingsChanged(object? sender, AppSettings s)
    {
        if (_savingFromSelf) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_loading) return;
            _loading = true;
            EnsureSelectedDisplayDevice(s);
            RebuildDisplayCards(s);
            LoadDisplayControlsFromSettings(s);
            ChkTaskbarLyrics.IsChecked = s.ShowLyricsOnTaskbar;
            ChkSyncedLyrics.IsChecked = s.EnableSyncedLyrics;
            ChkAutoStart.IsChecked = s.StartWithWindows;
            ChkAutoUpdate.IsChecked = s.AutoUpdateEnabled;
            UpdateControlAvailability(s);
            _loading = false;
        });
    }

    private void UpdateControlAvailability(AppSettings s)
    {
        bool floating = s.IsFloatingMode;
        var selectedMon = ResolveActiveMonitorForSettings(s);
        bool selectedDisplayActive = selectedMon is null || IsDisplayActive(s, selectedMon, _monitors);
        bool layoutEditable = !floating && selectedDisplayActive;
        bool isArtOnly = _selectedWidgetLayout == WidgetLayoutStyle.ArtOnly;

        // Disable controls that have no visible effect in ArtOnly mode to prevent confusing UX.
        WidthSlider.IsEnabled = layoutEditable && !isArtOnly;
        LeftOffsetSlider.IsEnabled = layoutEditable;
        VertOffsetSlider.IsEnabled = layoutEditable;
        bool editingAutoScale = ChkAutoDisplayScale?.IsChecked == true;
        if (ChkAutoDisplayScale is not null) ChkAutoDisplayScale.IsEnabled = layoutEditable;
        if (WidgetScaleSlider is not null) WidgetScaleSlider.IsEnabled = layoutEditable && !editingAutoScale;
        if (OptimizeDisplayBtn is not null) OptimizeDisplayBtn.IsEnabled = layoutEditable;
        UpdateDisplayProfileBanner(s, editingAutoScale);
        AlignmentCombo.IsEnabled = layoutEditable;
        ControlModeCombo.IsEnabled = layoutEditable && !isArtOnly;
        ChkScrollText.IsEnabled = layoutEditable && !isArtOnly;
        FloatOpacitySlider.IsEnabled = floating;
        HideDelayCombo.IsEnabled = s.IdleMode == IdleBehavior.AutoHide && !floating;
        FlyoutDismissSlider.IsEnabled = s.ShowFlyoutOnMediaKeys;
        ChkPreferAppVolume.IsEnabled = s.ShowVolumeSlider;
        VisualizerStyleCombo.IsEnabled = s.EnableVisualizer;
        VisualizerSensSlider.IsEnabled = s.EnableVisualizer;
        LockPosCombo.IsEnabled = s.EnableLockKeysOsd;
        VolumeOsdPosCombo.IsEnabled = s.EnableVolumeOsd;
        ChkTaskbarLyrics.IsEnabled = !floating && selectedDisplayActive && s.EnableSyncedLyrics;
        bool tr = s.Language == AppLanguage.Turkish;
        ChkTaskbarLyrics.ToolTip = !s.EnableSyncedLyrics
            ? (tr
                ? "Önce Medya Kartı sayfasından canlı şarkı sözlerini (LRCLIB) etkinleştirin."
                : "Enable live synced lyrics (LRCLIB) on the Media Flyout page first.")
            : (_selectedWidgetLayout != WidgetLayoutStyle.Standard
                ? (tr
                    ? "Şarkı sözleri yalnızca Standart (2 satır) yerleşimde görünür."
                    : "Taskbar lyrics are only shown in Standard (2-line) layout.")
                : (tr
                    ? "Standart (2 satır) yerleşimde sanatçı satırında canlı şarkı sözünü gösterir."
                    : "Displays the live lyric line on the artist row in Standard (2-line) layout."));
        if (CardStyleSeamless is not null) CardStyleSeamless.IsEnabled = layoutEditable;
        if (CardStyleGlass is not null) CardStyleGlass.IsEnabled = layoutEditable;
        if (CardStyleSolid is not null) CardStyleSolid.IsEnabled = layoutEditable;
        if (CardLayoutStandard is not null) CardLayoutStandard.IsEnabled = layoutEditable;
        if (CardLayoutCompact is not null) CardLayoutCompact.IsEnabled = layoutEditable;
        if (CardLayoutArtOnly is not null) CardLayoutArtOnly.IsEnabled = layoutEditable;
        UpdateActiveDisplayScopeBar(s);
        UpdateAccentSwatch(s);
        UpdateSafeZoneStatus(s);
    }

    private void UpdateAccentSwatch(AppSettings s)
    {
        int presetIdx = FindPresetIndex(s.CustomAccentHex);
        bool tr = s.Language == AppLanguage.Turkish;
        if (ValAccentPresetName is not null)
        {
            var preset = ThemeService.AccentPresets[presetIdx];
            ValAccentPresetName.Text = tr ? preset.NameTr : preset.NameEn;
            ValAccentPresetName.Opacity = s.AccentMode == AccentColorMode.Fixed ? 1.0 : 0.45;
        }

        for (int i = 0; i < _accentSwatchButtons.Count; i++)
        {
            _accentSwatchButtons[i].IsChecked = s.AccentMode == AccentColorMode.Fixed && i == presetIdx;
            _accentSwatchButtons[i].Opacity = s.AccentMode == AccentColorMode.Fixed ? 1.0 : 0.6;
        }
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
            string targetDev = !string.IsNullOrWhiteSpace(_selectedDisplayDevice)
                ? _selectedDisplayDevice
                : s.TargetMonitorDevice;
            var p = _taskbarTracker.ComputePlacementForMonitor(s, targetDev);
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

        ContentScrollViewer?.ScrollToTop();
        if (PageHostPanel is not null && PageSlideTransform is not null && IsLoaded)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            PageHostPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0.45, 1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
            PageSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6.0, 0.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void AnySlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        UpdateSliderReadouts();
        SaveCurrentFromUi(liveDebounce: true);
    }

    private void AnySetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var selectedLang = LanguageCombo.SelectedIndex == 1 ? AppLanguage.English : AppLanguage.Turkish;
        if (ReferenceEquals(sender, LanguageCombo) && selectedLang != _settingsService.Current.Language)
        {
            _loading = true;
            PopulateLocalizedCombos();
            var preview = _settingsService.Current.Clone();
            preview.Language = selectedLang;
            RebuildDisplayCards(preview);
            ApplyLocalization(selectedLang);
            _loading = false;
        }

        SaveCurrentFromUi();
    }

    private void SaveCurrentFromUi(bool liveDebounce = false)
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

        var chosenAlignment = AlignmentCombo.SelectedIndex == 1 ? TaskbarAlignment.Right : TaskbarAlignment.Left;
        var chosenStyle = _selectedWidgetStyle;
        var chosenLayout = _selectedWidgetLayout;
        var chosenControlMode = ControlModeCombo.SelectedIndex switch
        {
            1 => ControlDisplayMode.AlwaysVisible,
            2 => ControlDisplayMode.Minimal,
            _ => ControlDisplayMode.OnHover
        };
        double chosenWidth = Math.Round(WidthSlider.Value);
        int chosenLeftOffset = (int)Math.Round(LeftOffsetSlider.Value);
        int chosenVertOffset = (int)Math.Round(VertOffsetSlider.Value);
        bool chosenAutoScale = ChkAutoDisplayScale?.IsChecked != false;
        double chosenScale = WidgetScaleSlider is not null
            ? Math.Round(Math.Clamp(WidgetScaleSlider.Value / 100.0, 0.80, 1.30), 2)
            : 1.0;

        bool editingMultiDisplay = _monitors.Count > 1
                                   && updated.TargetMonitorDevice == AppSettings.AllMonitorsToken
                                   && !string.IsNullOrWhiteSpace(_selectedDisplayDevice);
        if (editingMultiDisplay && !string.IsNullOrWhiteSpace(_selectedDisplayDevice))
        {
            bool keepEnabled = updated.IsMonitorEnabled(_selectedDisplayDevice);
            if (keepEnabled)
            {
                updated.SetMonitorProfile(_selectedDisplayDevice, new MonitorWidgetProfile
                {
                    Enabled = true,
                    Alignment = chosenAlignment,
                    WidgetStyle = chosenStyle,
                    WidgetLayout = chosenLayout,
                    ControlMode = chosenControlMode,
                    WidgetWidth = chosenWidth,
                    LeftOffsetPx = chosenLeftOffset,
                    VerticalOffsetPx = chosenVertOffset,
                    AutoAdaptDisplayScale = chosenAutoScale,
                    WidgetScale = chosenScale
                });
            }
        }
        else
        {
            updated.Alignment = chosenAlignment;
            updated.WidgetStyle = chosenStyle;
            updated.WidgetLayout = chosenLayout;
            updated.ControlMode = chosenControlMode;
            updated.WidgetWidth = chosenWidth;
            updated.LeftOffsetPx = chosenLeftOffset;
            updated.VerticalOffsetPx = chosenVertOffset;
            updated.AutoAdaptDisplayScale = chosenAutoScale;
            updated.WidgetScale = chosenScale;

            // Keep an existing single-monitor profile in sync so edits made in single-display mode are never shadowed.
            if (!string.IsNullOrWhiteSpace(updated.TargetMonitorDevice)
                && updated.TargetMonitorDevice != AppSettings.AllMonitorsToken
                && updated.TryGetMonitorProfile(updated.TargetMonitorDevice, out var existingSingle)
                && existingSingle is not null)
            {
                var synced = existingSingle.Clone();
                synced.Alignment = chosenAlignment;
                synced.WidgetStyle = chosenStyle;
                synced.WidgetLayout = chosenLayout;
                synced.ControlMode = chosenControlMode;
                synced.WidgetWidth = chosenWidth;
                synced.LeftOffsetPx = chosenLeftOffset;
                synced.VerticalOffsetPx = chosenVertOffset;
                synced.AutoAdaptDisplayScale = chosenAutoScale;
                synced.WidgetScale = chosenScale;
                updated.SetMonitorProfile(updated.TargetMonitorDevice, synced);
            }
        }

        updated.IsFloatingMode = WindowModeCombo.SelectedIndex == 1;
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
        int presetIdx = Math.Clamp(_selectedAccentPresetIndex, 0, ThemeService.AccentPresets.Length - 1);
        updated.CustomAccentHex = ThemeService.AccentPresets[presetIdx].Hex;
        updated.Language = LanguageCombo.SelectedIndex == 1 ? AppLanguage.English : AppLanguage.Turkish;
        updated.FloatingOpacity = Math.Round(FloatOpacitySlider.Value) / 100.0;
        updated.ShowFlyoutOnMediaKeys = ChkMediaKeyFlyout.IsChecked == true;
        updated.FlyoutAutoDismissSeconds = (int)Math.Round(FlyoutDismissSlider.Value);
        updated.ShowShuffleRepeat = ChkShuffleRepeat.IsChecked == true;
        updated.ShowVolumeSlider = ChkVolumeSlider.IsChecked == true;
        updated.PreferAppVolume = ChkPreferAppVolume.IsChecked == true;
        updated.EnableSyncedLyrics = ChkSyncedLyrics.IsChecked == true;
        updated.EnablePlaybackHistory = ChkPlaybackHistory.IsChecked == true;
        updated.EnableGlobalHotkeys = ChkGlobalHotkeys.IsChecked == true;
        updated.EnableVisualizer = ChkEnableVisualizer.IsChecked == true;
        updated.VisualizerMode = VisualizerStyleCombo.SelectedIndex switch
        {
            1 => VisualizerStyle.Mirror,
            2 => VisualizerStyle.SubtleGlow,
            _ => VisualizerStyle.Bars
        };
        updated.VisualizerSensitivity = Math.Round(VisualizerSensSlider.Value, 2);
        updated.EnableLockKeysOsd = ChkEnableLockKeys.IsChecked == true;
        updated.LockKeysPosition = (OsdPosition)Math.Clamp(LockPosCombo.SelectedIndex, 0, 5);
        updated.EnableVolumeOsd = ChkEnableVolumeOsd.IsChecked == true;
        updated.VolumeOsdPosition = (OsdPosition)Math.Clamp(VolumeOsdPosCombo.SelectedIndex, 0, 5);
        updated.IgnoredApps = ignored;
        updated.ShowProgressBar = ChkProgressBar.IsChecked == true;
        updated.ScrollLongText = ChkScrollText.IsChecked == true;
        updated.EnableTrackChangeAnimation = ChkTrackChangeAnim.IsChecked == true;
        updated.ShowLyricsOnTaskbar = ChkTaskbarLyrics.IsChecked == true;
        updated.HideInFullscreen = ChkHideFullscreen.IsChecked == true;
        updated.StartWithWindows = ChkAutoStart.IsChecked == true;
        updated.AutoUpdateEnabled = ChkAutoUpdate.IsChecked == true;

        SyncVisualOptionCards(chosenStyle, chosenLayout);
        RebuildDisplayCards(updated);
        UpdateControlAvailability(updated);
        try
        {
            _savingFromSelf = true;
            if (liveDebounce)
            {
                _settingsService.SaveLive(updated);
            }
            else
            {
                _settingsService.Save(updated);
            }
        }
        finally
        {
            _savingFromSelf = false;
        }
    }

    private void PreviewLockBtn_Click(object sender, RoutedEventArgs e) => _previewLockKeys?.Invoke();
    private void PreviewVolumeBtn_Click(object sender, RoutedEventArgs e) => _previewVolumeOsd?.Invoke();

    private async void CheckUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        CheckUpdateBtn.IsEnabled = false;
        UpdateStatusText.Text = tr ? "Kontrol ediliyor..." : "Checking for updates...";

        if (_autoUpdateService is not null)
        {
            var progress = new Progress<string>(msg => UpdateStatusText.Text = msg);
            var (result, apply) = await _autoUpdateService.CheckAndInstallAsync(isManual: true, statusProgress: progress);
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
                if (apply.Started)
                {
                    UpdateStatusText.Text = tr
                        ? $"v{result.LatestVersion} kuruluyor..."
                        : $"Installing v{result.LatestVersion}...";
                    return;
                }

                if (!string.IsNullOrWhiteSpace(apply.ErrorMessage))
                {
                    UpdateStatusText.Text = tr
                        ? $"v{result.LatestVersion} indirilemedi ({apply.ErrorMessage})"
                        : $"v{result.LatestVersion} update failed ({apply.ErrorMessage})";
                    return;
                }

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
            return;
        }

        var fallbackResult = await UpdateCheckService.CheckForUpdatesAsync();
        CheckUpdateBtn.IsEnabled = true;

        if (!string.IsNullOrWhiteSpace(fallbackResult.ErrorMessage))
        {
            UpdateStatusText.Text = tr
                ? $"Kontrol edilemedi ({fallbackResult.ErrorMessage})"
                : $"Check failed ({fallbackResult.ErrorMessage})";
            return;
        }

        if (fallbackResult.UpdateAvailable)
        {
            UpdateStatusText.Text = tr
                ? $"Yeni sürüm mevcut: v{fallbackResult.LatestVersion} (açılıyor...)"
                : $"Update available: v{fallbackResult.LatestVersion} (opening...)";
            try
            {
                Process.Start(new ProcessStartInfo { FileName = fallbackResult.ReleaseUrl, UseShellExecute = true });
            }
            catch { }
        }
        else
        {
            UpdateStatusText.Text = tr
                ? $"Güncelsiniz! (v{fallbackResult.CurrentVersion})"
                : $"You're up to date! (v{fallbackResult.CurrentVersion})";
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

    private MonitorTaskbarInfo? ResolveActiveMonitorForSettings(AppSettings s)
    {
        string target = !string.IsNullOrWhiteSpace(_selectedDisplayDevice)
            ? _selectedDisplayDevice
            : s.TargetMonitorDevice;

        if (!string.IsNullOrWhiteSpace(target) && target != AppSettings.AllMonitorsToken)
        {
            var match = _monitors.FirstOrDefault(m => string.Equals(m.DeviceName, target, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }

        return _monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitors.FirstOrDefault();
    }

    private void UpdateDisplayProfileBanner(AppSettings s, bool isAutoScale)
    {
        if (DisplayProfileBannerText is null) return;
        var hw = DisplayProfileResolver.GetHardwareInfo();
        var mon = ResolveActiveMonitorForSettings(s);
        int w = mon?.MonitorRect.Width ?? 1920;
        int h = mon?.MonitorRect.Height ?? 1080;
        int tbH = mon?.TaskbarRect.Height ?? 48;
        double dpi = mon?.DpiScale ?? 1.0;

        var rec = DisplayProfileResolver.Recommend(w, h, tbH, dpi, hw.IsLaptop);
        double activeScale = isAutoScale
            ? rec.WidgetScale
            : Math.Clamp(WidgetScaleSlider is not null ? WidgetScaleSlider.Value / 100.0 : s.WidgetScale, 0.80, 1.30);
        DisplayProfileBannerText.Text = DisplayProfileResolver.FormatBannerText(hw, mon, rec, activeScale, isAutoScale, s.Language);
        if (ValWidgetScale is not null)
        {
            int pct = (int)Math.Round(activeScale * 100.0);
            bool tr = s.Language == AppLanguage.Turkish;
            ValWidgetScale.Text = isAutoScale
                ? (tr ? $"Otomatik ({pct}%)" : $"Auto ({pct}%)")
                : $"{pct}%";
        }
    }

    private void OptimizeDisplayBtn_Click(object sender, RoutedEventArgs e)
    {
        var current = _settingsService.Current;
        var hw = DisplayProfileResolver.GetHardwareInfo();
        var mon = ResolveActiveMonitorForSettings(current);
        int w = mon?.MonitorRect.Width ?? 1920;
        int h = mon?.MonitorRect.Height ?? 1080;
        int tbH = mon?.TaskbarRect.Height ?? 48;
        double dpi = mon?.DpiScale ?? 1.0;

        var rec = DisplayProfileResolver.Recommend(w, h, tbH, dpi, hw.IsLaptop);

        _loading = true;
        if (ChkAutoDisplayScale is not null) ChkAutoDisplayScale.IsChecked = true;
        if (WidgetScaleSlider is not null) WidgetScaleSlider.Value = Math.Round(rec.WidgetScale * 100.0);
        WidthSlider.Value = rec.RecommendedWidthDip;
        LeftOffsetSlider.Value = rec.RecommendedLeftOffsetDip;
        VertOffsetSlider.Value = 0;
        UpdateSliderReadouts();
        _loading = false;

        SaveCurrentFromUi();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
}

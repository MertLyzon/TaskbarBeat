using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;
using TaskbarBeat.Services;

namespace TaskbarBeat.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settingsService;
    private bool _loading;

    public SettingsWindow(SettingsService settingsService)
    {
        InitializeComponent();
        _settingsService = settingsService;

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyRoundedCorners(hwnd);
        };

        LoadValues(_settingsService.Current);
    }

    public void ApplyTheme(WidgetPalette palette)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.ApplyDarkTitleBar(hwnd, palette.IsDark);

        Background = palette.IsDark
            ? new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1E))
            : new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF8));

        var cardBg = palette.IsDark
            ? new SolidColorBrush(Color.FromRgb(0x25, 0x25, 0x29))
            : new SolidColorBrush(Colors.White);

        var cardBorder = palette.BorderBrush;
        var textPrimary = palette.PrimaryTextBrush;

        BehaviorCard.Background = cardBg;
        BehaviorCard.BorderBrush = cardBorder;
        PositionCard.Background = cardBg;
        PositionCard.BorderBrush = cardBorder;
        TogglesCard.Background = cardBg;
        TogglesCard.BorderBrush = cardBorder;
        TipCard.Background = palette.IsDark
            ? new SolidColorBrush(Color.FromArgb(0x2A, palette.AccentColor.R, palette.AccentColor.G, palette.AccentColor.B))
            : new SolidColorBrush(Color.FromArgb(0x1C, palette.AccentColor.R, palette.AccentColor.G, palette.AccentColor.B));

        Foreground = textPrimary;
        HeaderTitle.Foreground = textPrimary;
        HeaderSubtitle.Foreground = palette.SecondaryTextBrush;
        SecBehavior.Foreground = textPrimary;
        SecPosition.Foreground = textPrimary;
        SecOptions.Foreground = textPrimary;
        TipText.Foreground = textPrimary;

        LblControlMode.Foreground = textPrimary;
        LblIdleMode.Foreground = textPrimary;
        LblTheme.Foreground = textPrimary;
        LblLanguage.Foreground = textPrimary;
        LblWidth.Foreground = textPrimary;
        ValWidth.Foreground = palette.SecondaryTextBrush;
        LblLeftOffset.Foreground = textPrimary;
        ValLeftOffset.Foreground = palette.SecondaryTextBrush;
        LblVertOffset.Foreground = textPrimary;
        ValVertOffset.Foreground = palette.SecondaryTextBrush;

        ChkAlbumAccent.Foreground = textPrimary;
        ChkProgressBar.Foreground = textPrimary;
        ChkScrollText.Foreground = textPrimary;
        ChkHideFullscreen.Foreground = textPrimary;
        ChkAutoStart.Foreground = textPrimary;
    }

    private void LoadValues(AppSettings s)
    {
        _loading = true;
        PopulateLocalizedCombos(s.Language);
        ApplyLocalization(s.Language);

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
        UpdateSliderReadouts();

        ChkAlbumAccent.IsChecked = s.UseAlbumAccentColor;
        ChkProgressBar.IsChecked = s.ShowProgressBar;
        ChkScrollText.IsChecked = s.ScrollLongText;
        ChkHideFullscreen.IsChecked = s.HideInFullscreen;
        ChkAutoStart.IsChecked = s.StartWithWindows;

        _loading = false;
    }

    private void PopulateLocalizedCombos(AppLanguage lang)
    {
        bool tr = lang == AppLanguage.Turkish;

        int controlIdx = ControlModeCombo.SelectedIndex;
        ControlModeCombo.Items.Clear();
        ControlModeCombo.Items.Add(tr ? "Üzerine gelince göster" : "Show on hover");
        ControlModeCombo.Items.Add(tr ? "Her zaman görünür" : "Always visible");
        ControlModeCombo.Items.Add(tr ? "Minimal (gizli)" : "Minimal (hidden)");
        ControlModeCombo.SelectedIndex = controlIdx >= 0 ? controlIdx : 0;

        int idleIdx = IdleModeCombo.SelectedIndex;
        IdleModeCombo.Items.Clear();
        IdleModeCombo.Items.Add(tr ? "Otomatik gizle" : "Auto-hide");
        IdleModeCombo.Items.Add(tr ? "Duraklatılmış göster" : "Keep paused track");
        IdleModeCombo.Items.Add(tr ? "Yer tutucu göster" : "Show placeholder");
        IdleModeCombo.SelectedIndex = idleIdx >= 0 ? idleIdx : 0;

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
            ? "Değişiklikler görev çubuğunda anında uygulanır."
            : "Changes apply immediately on your taskbar.";

        SecBehavior.Text = tr ? "Davranış ve Görünüm" : "Behavior & Appearance";
        LblControlMode.Text = tr ? "Oynatma tuşları" : "Playback controls";
        LblIdleMode.Text = tr ? "Medya yokken" : "When idle";
        LblTheme.Text = tr ? "Tema" : "Theme";
        LblLanguage.Text = "Dil / Language";

        SecPosition.Text = tr ? "Konum ve Boyut" : "Position & Size";
        LblWidth.Text = tr ? "Genişlik" : "Width";
        LblLeftOffset.Text = tr ? "Sol kenar boşluğu" : "Left offset";
        LblVertOffset.Text = tr ? "Dikey ince ayar" : "Vertical offset";

        SecOptions.Text = tr ? "Seçenekler" : "Options";
        ChkAlbumAccent.Content = tr ? "Albüm kapağından vurgu rengi al" : "Adaptive accent color from album art";
        ChkProgressBar.Content = tr ? "Alt ilerleme çubuğunu göster" : "Show slim progress bar";
        ChkScrollText.Content = tr ? "Uzun şarkı başlıklarını kaydır" : "Scroll long track titles";
        ChkHideFullscreen.Content = tr ? "Tam ekran uygulama/oyunlarda gizle" : "Hide in fullscreen apps & games";
        ChkAutoStart.Content = tr ? "Windows ile otomatik başlat" : "Start with Windows";

        TipText.Text = tr
            ? "İpucu: Sol alt köşeyi tamamen TaskbarBeat için kullanmak isterseniz Ayarlar > Kişiselleştirme > Görev çubuğu bölümünden Araç takımları'nı kapatabilirsiniz."
            : "Tip: To use the full bottom-left slot for TaskbarBeat, turn off Widgets in Settings > Personalization > Taskbar.";

        ResetBtn.Content = tr ? "Varsayılana Sıfırla" : "Reset Defaults";
        CloseBtn.Content = tr ? "Kapat" : "Close";
    }

    private void UpdateSliderReadouts()
    {
        ValWidth.Text = $"{(int)Math.Round(WidthSlider.Value)} px";
        ValLeftOffset.Text = $"{(int)Math.Round(LeftOffsetSlider.Value)} px";
        ValVertOffset.Text = $"{(int)Math.Round(VertOffsetSlider.Value)} px";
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
            PopulateLocalizedCombos(selectedLang);
            ApplyLocalization(selectedLang);
            _loading = false;
        }

        SaveCurrentFromUi();
    }

    private void SaveCurrentFromUi()
    {
        var updated = new AppSettings
        {
            ControlMode = ControlModeCombo.SelectedIndex switch
            {
                1 => ControlDisplayMode.AlwaysVisible,
                2 => ControlDisplayMode.Minimal,
                _ => ControlDisplayMode.OnHover
            },
            IdleMode = IdleModeCombo.SelectedIndex switch
            {
                1 => IdleBehavior.ShowPaused,
                2 => IdleBehavior.ShowPlaceholder,
                _ => IdleBehavior.AutoHide
            },
            Theme = ThemeCombo.SelectedIndex switch
            {
                1 => ThemePreference.Dark,
                2 => ThemePreference.Light,
                _ => ThemePreference.Auto
            },
            Language = LanguageCombo.SelectedIndex == 1 ? AppLanguage.English : AppLanguage.Turkish,
            WidgetWidth = Math.Round(WidthSlider.Value),
            LeftOffsetPx = (int)Math.Round(LeftOffsetSlider.Value),
            VerticalOffsetPx = (int)Math.Round(VertOffsetSlider.Value),
            UseAlbumAccentColor = ChkAlbumAccent.IsChecked == true,
            ShowProgressBar = ChkProgressBar.IsChecked == true,
            ScrollLongText = ChkScrollText.IsChecked == true,
            HideInFullscreen = ChkHideFullscreen.IsChecked == true,
            StartWithWindows = ChkAutoStart.IsChecked == true
        };

        _settingsService.Save(updated);
    }

    private void ResetBtn_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.ResetDefaults();
        LoadValues(_settingsService.Current);
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
}

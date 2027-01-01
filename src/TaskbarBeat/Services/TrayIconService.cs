using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;

namespace TaskbarBeat.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _trackHeaderItem;
    private readonly ToolStripMenuItem _playPauseItem;
    private readonly ToolStripMenuItem _prevItem;
    private readonly ToolStripMenuItem _nextItem;
    private readonly ToolStripMenuItem _toggleVisibilityItem;
    private readonly ToolStripMenuItem _taskbarLyricsItem;
    private readonly ToolStripMenuItem _settingsItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly ToolStripMenuItem _exitItem;
    private IntPtr _iconHandle;
    private bool _disposed;

    public event EventHandler? PlayPauseRequested;
    public event EventHandler? PreviousRequested;
    public event EventHandler? NextRequested;
    public event EventHandler? ToggleVisibilityRequested;
    public event EventHandler? ToggleTaskbarLyricsRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ToggleStartupRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        var menu = new ContextMenuStrip();

        _trackHeaderItem = new ToolStripMenuItem("TaskbarBeat")
        {
            Enabled = false,
            Font = new Font(menu.Font, FontStyle.Bold)
        };

        _playPauseItem = new ToolStripMenuItem("Oynat / Duraklat", null, (_, _) => PlayPauseRequested?.Invoke(this, EventArgs.Empty));
        _prevItem = new ToolStripMenuItem("Önceki", null, (_, _) => PreviousRequested?.Invoke(this, EventArgs.Empty));
        _nextItem = new ToolStripMenuItem("Sonraki", null, (_, _) => NextRequested?.Invoke(this, EventArgs.Empty));
        _toggleVisibilityItem = new ToolStripMenuItem("Widget'ı Gizle", null, (_, _) => ToggleVisibilityRequested?.Invoke(this, EventArgs.Empty));
        _taskbarLyricsItem = new ToolStripMenuItem("Görev Çubuğunda Şarkı Sözü", null, (_, _) => ToggleTaskbarLyricsRequested?.Invoke(this, EventArgs.Empty));
        _settingsItem = new ToolStripMenuItem("Ayarlar...", null, (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty));
        _startupItem = new ToolStripMenuItem("Windows ile başlat", null, (_, _) => ToggleStartupRequested?.Invoke(this, EventArgs.Empty));
        _exitItem = new ToolStripMenuItem("Çıkış", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        menu.Items.Add(_trackHeaderItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_playPauseItem);
        menu.Items.Add(_prevItem);
        menu.Items.Add(_nextItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_toggleVisibilityItem);
        menu.Items.Add(_taskbarLyricsItem);
        menu.Items.Add(_settingsItem);
        menu.Items.Add(_startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = CreateTrayIcon(),
            Text = "TaskbarBeat",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateState(MediaSessionInfo media, AppSettings settings, bool isManuallyHidden)
    {
        bool tr = settings.Language == AppLanguage.Turkish;

        if (media.HasSession && media.HasTitle)
        {
            string display = string.IsNullOrWhiteSpace(media.Artist)
                ? media.Title
                : $"{media.Title} — {media.Artist}";
            _trackHeaderItem.Text = Truncate(display, 48);
            _notifyIcon.Text = Truncate($"TaskbarBeat • {display}", 63);
        }
        else
        {
            _trackHeaderItem.Text = tr ? "TaskbarBeat • Medya yok" : "TaskbarBeat • No media";
            _notifyIcon.Text = "TaskbarBeat";
        }

        _playPauseItem.Text = media.IsPlaying
            ? (tr ? "Duraklat" : "Pause")
            : (tr ? "Oynat" : "Play");
        _playPauseItem.Enabled = media.HasSession;
        _prevItem.Text = tr ? "Önceki" : "Previous";
        _prevItem.Enabled = media.HasSession;
        _nextItem.Text = tr ? "Sonraki" : "Next";
        _nextItem.Enabled = media.HasSession;

        _toggleVisibilityItem.Text = isManuallyHidden
            ? (tr ? "Widget'ı Göster" : "Show Widget")
            : (tr ? "Widget'ı Gizle" : "Hide Widget");

        _taskbarLyricsItem.Text = tr ? "Görev Çubuğunda Şarkı Sözü" : "Show Lyrics on Taskbar";
        _taskbarLyricsItem.Checked = settings.EnableSyncedLyrics && settings.ShowLyricsOnTaskbar;

        _settingsItem.Text = tr ? "Ayarlar..." : "Settings...";
        _startupItem.Text = tr ? "Windows ile başlat" : "Start with Windows";
        _startupItem.Checked = settings.StartWithWindows;
        _exitItem.Text = tr ? "Çıkış" : "Exit";
    }

    private Icon CreateTrayIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(255, 29, 185, 84));
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            using var barBrush = new SolidBrush(Color.White);
            // Stylized 3-bar equalizer icon
            g.FillRoundedRectangleCompat(barBrush, 8, 13, 4, 10, 2);
            g.FillRoundedRectangleCompat(barBrush, 14, 8, 4, 16, 2);
            g.FillRoundedRectangleCompat(barBrush, 20, 11, 4, 12, 2);
        }

        _iconHandle = bitmap.GetHicon();
        return Icon.FromHandle(_iconHandle);
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : string.Concat(value.AsSpan(0, maxLength - 1), "…");

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        if (_iconHandle != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
    }
}

file static class GraphicsExtensions
{
    public static void FillRoundedRectangleCompat(
        this Graphics g,
        Brush brush,
        float x,
        float y,
        float width,
        float height,
        float radius)
    {
        float diameter = radius * 2;
        using var path = new GraphicsPath();
        path.AddArc(x, y, diameter, diameter, 180, 90);
        path.AddArc(x + width - diameter, y, diameter, diameter, 270, 90);
        path.AddArc(x + width - diameter, y + height - diameter, diameter, diameter, 0, 90);
        path.AddArc(x, y + height - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        g.FillPath(brush, path);
    }
}

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GachaChecklist;

/// <summary>The tray icon: shows how many dailies are left, or a green tick when all are done.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon = new();
    private readonly ToolStripMenuItem _startup = new("Start with Windows");
    private int? _shownCount;

    public TrayIcon(AppData data)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open checklist", null, (_, _) => OpenRequested?.Invoke());
        menu.Items.Add("Update reset times now", null, (_, _) => RefreshRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings", null, (_, _) => SettingsRequested?.Invoke());
        _startup.Click += (_, _) => StartupToggled?.Invoke();
        menu.Items.Add(_startup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke());
        menu.Opening += (_, _) => _startup.Checked = data.StartWithWindows;
        menu.Opened += (_, _) => KeepOffTaskbar(menu);

        _icon.ContextMenuStrip = menu;
        _icon.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) Pressed?.Invoke(); };
        _icon.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) Clicked?.Invoke(); };
    }

    public event Action? Pressed;
    public event Action? Clicked;
    public event Action? OpenRequested;
    public event Action? RefreshRequested;
    public event Action? StartupToggled;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;

    public void Update(int remaining, int total)
    {
        _icon.Text = total == 0 ? "Gacha Checklist: no games yet"
            : remaining == 0 ? "All dailies done"
            : $"{remaining} of {total} dailies left";

        var count = total == 0 ? -1 : remaining;
        if (_shownCount != count)
        {
            _shownCount = count;
            var old = _icon.Icon;
            _icon.Icon = Draw(count);
            old?.Dispose();
        }
        _icon.Visible = true;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }

    // Windows Forms lets a tray menu overlap the taskbar, which can then cover the last item.
    private static void KeepOffTaskbar(ContextMenuStrip menu)
    {
        var area = Screen.FromControl(menu).WorkingArea;
        menu.Location = new Point(
            Math.Max(area.Left, Math.Min(menu.Left, area.Right - menu.Width)),
            Math.Max(area.Top, Math.Min(menu.Top, area.Bottom - menu.Height)));
    }

    private static Icon Draw(int count)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var color = count switch
            {
                < 0 => Color.FromArgb(110, 116, 130),
                0 => Color.FromArgb(34, 160, 94),
                _ => Color.FromArgb(214, 72, 72),
            };
            using var fill = new SolidBrush(color);
            g.FillEllipse(fill, 0, 0, 31, 31);

            if (count <= 0)
            {
                using var pen = new Pen(Color.White, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(pen, [new PointF(8.5f, 16.5f), new PointF(13.5f, 21.5f), new PointF(22.5f, 11)]);
            }
            else
            {
                var text = count > 99 ? "99" : count.ToString();
                using var font = new Font("Segoe UI", text.Length > 1 ? 17 : 22, FontStyle.Bold, GraphicsUnit.Pixel);
                using var format = new StringFormat(StringFormat.GenericTypographic)
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center,
                };
                g.DrawString(text, font, Brushes.White, new RectangleF(0, 0, 31, 32), format);
            }
        }

        // Icon.FromHandle does not own the handle, so take a copy that does and free the original.
        var handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}

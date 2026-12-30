using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using TinyRig.Core.Models;
using DrawingColor = System.Drawing.Color;
using DrawingFont = System.Drawing.Font;
using DrawingFontStyle = System.Drawing.FontStyle;
using DrawingGraphics = System.Drawing.Graphics;
using Forms = System.Windows.Forms;
using WpfApplication = System.Windows.Application;
using WpfMenuItem = System.Windows.Controls.MenuItem;
using WpfSeparator = System.Windows.Controls.Separator;

namespace TinyRig.App.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Action _showWindow;
    private readonly Func<FanControlMode, Task> _setModeAsync;
    private readonly Action _exit;
    private readonly Dispatcher _dispatcher;
    private readonly Dictionary<FanControlMode, WpfMenuItem> _modeItems = new();

    private ContextMenu? _menu;
    private WpfMenuItem? _headerItem;
    private Icon? _currentIcon;
    private string? _lastIconKey;
    private string? _lastTooltip;
    private string _extraPinnedSummary = string.Empty;
    private FanControlMode _mode = FanControlMode.BiosAuto;
    private bool _canSwitchModes = true;
    private bool _disposed;

    public TrayIconService(Action showWindow, Func<FanControlMode, Task> setModeAsync, Action exit)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _showWindow = showWindow;
        _setModeAsync = setModeAsync;
        _exit = exit;

        _notifyIcon = new Forms.NotifyIcon
        {
            Text = "TinyRig",
            Icon = TrayIconRenderer.Create(null, "Normal", hasData: false),
            Visible = true,
        };
        _currentIcon = _notifyIcon.Icon;
        _lastIconKey = "init";

        _notifyIcon.MouseUp += OnMouseUp;
        _notifyIcon.BalloonTipClicked += (_, _) => _showWindow();
        _notifyIcon.DoubleClick += (_, _) => _showWindow();
    }

    public void UpdatePinnedSummary(string summary)
    {
        _extraPinnedSummary = summary ?? string.Empty;
    }

    public void UpdateStatus(SystemStatus status, string temperatureState, bool canSwitchModes)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(new Action(() => UpdateStatus(status, temperatureState, canSwitchModes)));
            return;
        }

        _mode = status.Mode;
        _canSwitchModes = canSwitchModes;

        var severity = status.Protection != ProtectionReason.None || temperatureState == "Danger"
            ? "Danger"
            : temperatureState == "Warm" ? "Warm" : "Normal";
        SetTemperatureIcon(status.CoreTemperatureCelsius, severity);

        var tempText = status.CoreTemperatureCelsius.HasValue
            ? $"{status.CoreTemperatureCelsius.Value:0}°C"
            : "—°C";
        var rpmText = status.FanRpm.HasValue
            ? $"{status.FanRpm.Value.ToString("N0", CultureInfo.InvariantCulture)} RPM"
            : "— RPM";
        var protectionText = status.IsProtectionActive ? " · 保护" : string.Empty;
        var extra = string.IsNullOrWhiteSpace(_extraPinnedSummary) ? string.Empty : $" | {_extraPinnedSummary}";
        var tooltip = $"TinyRig | {tempText} · {rpmText} · {ModeName(status.Mode)}{protectionText}{extra}";
        UpdateTooltip(tooltip);
        UpdateMenuState();
    }

    public void ShowBalloon(string title, string message, bool isError)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(new Action(() => ShowBalloon(title, message, isError)));
            return;
        }

        try
        {
            _notifyIcon.BalloonTipTitle = Trim(title, 60);
            _notifyIcon.BalloonTipText = Trim(message, 240);
            _notifyIcon.BalloonTipIcon = isError ? Forms.ToolTipIcon.Error : Forms.ToolTipIcon.Warning;
            _notifyIcon.ShowBalloonTip(6000);
        }
        catch
        {
            // Ignore when notifications are suppressed by OS.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
        catch
        {
            // Ignore.
        }

        _currentIcon?.Dispose();
        _currentIcon = null;
        _menu = null;
    }

    private void SetTemperatureIcon(double? temperatureCelsius, string severity)
    {
        var rounded = temperatureCelsius.HasValue
            ? (int)Math.Round(temperatureCelsius.Value, MidpointRounding.AwayFromZero)
            : (int?)null;
        var key = $"{rounded?.ToString(CultureInfo.InvariantCulture) ?? "none"}|{severity}";
        if (key == _lastIconKey)
        {
            return;
        }

        var newIcon = TrayIconRenderer.Create(temperatureCelsius, severity, hasData: temperatureCelsius.HasValue);
        var oldIcon = _currentIcon;
        _notifyIcon.Icon = newIcon;
        _currentIcon = newIcon;
        _lastIconKey = key;
        oldIcon?.Dispose();
    }

    private void UpdateTooltip(string tooltip)
    {
        tooltip = Trim(tooltip, 120);
        if (string.Equals(tooltip, _lastTooltip, StringComparison.Ordinal))
        {
            return;
        }

        _lastTooltip = tooltip;
        try
        {
            _notifyIcon.Text = tooltip;
        }
        catch
        {
            _notifyIcon.Text = Trim(tooltip, 63);
        }
    }

    private void UpdateMenuState()
    {
        if (_headerItem is not null)
        {
            _headerItem.Header = string.IsNullOrWhiteSpace(_extraPinnedSummary)
                ? "TinyRig"
                : $"TinyRig · {_extraPinnedSummary}";
        }

        foreach (var (mode, item) in _modeItems)
        {
            item.IsChecked = mode == _mode;
            item.IsEnabled = mode == FanControlMode.BiosAuto || _canSwitchModes;
        }
    }

    private void OnMouseUp(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
        {
            _showWindow();
        }
        else if (e.Button == Forms.MouseButtons.Right)
        {
            ShowMenuAtCursor();
        }
    }

    public void ShowMenuAtCursor()
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(new Action(ShowMenuAtCursor));
            return;
        }

        _menu ??= BuildMenu();
        UpdateMenuState();
        _menu.IsOpen = false;
        _menu.IsOpen = true;
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu
        {
            Style = (Style)WpfApplication.Current.FindResource("TrayContextMenuStyle"),
            Placement = PlacementMode.MousePoint,
            StaysOpen = false,
        };

        _headerItem = new WpfMenuItem
        {
            Header = "TinyRig",
            IsEnabled = false,
            Style = (Style)WpfApplication.Current.FindResource("TrayMenuItemStyle"),
        };
        menu.Items.Add(_headerItem);
        menu.Items.Add(new WpfSeparator { Style = (Style)WpfApplication.Current.FindResource("TrayMenuSeparatorStyle") });

        var openItem = new WpfMenuItem
        {
            Header = "打开 TinyRig",
            Style = (Style)WpfApplication.Current.FindResource("TrayMenuItemStyle"),
        };
        openItem.Click += (_, _) => _showWindow();
        menu.Items.Add(openItem);
        menu.Items.Add(new WpfSeparator { Style = (Style)WpfApplication.Current.FindResource("TrayMenuSeparatorStyle") });

        foreach (var (mode, label) in new[]
                 {
                     (FanControlMode.BiosAuto, "BIOS 自动"),
                     (FanControlMode.Smart, "智能温控"),
                     (FanControlMode.Manual, "手动模式"),
                 })
        {
            var item = new WpfMenuItem
            {
                Header = label,
                IsCheckable = true,
                Style = (Style)WpfApplication.Current.FindResource("TrayMenuItemStyle"),
            };
            item.Click += async (_, _) => await InvokeModeFromMenuAsync(mode);
            _modeItems[mode] = item;
            menu.Items.Add(item);
        }

        menu.Items.Add(new WpfSeparator { Style = (Style)WpfApplication.Current.FindResource("TrayMenuSeparatorStyle") });
        var exitItem = new WpfMenuItem
        {
            Header = "退出（交还 BIOS）",
            Style = (Style)WpfApplication.Current.FindResource("TrayMenuItemStyle"),
        };
        exitItem.Click += (_, _) => _exit();
        menu.Items.Add(exitItem);

        return menu;
    }

    private async Task InvokeModeFromMenuAsync(FanControlMode mode)
    {
        try
        {
            await _setModeAsync(mode);
        }
        catch
        {
            // Handled by caller.
        }
    }

    private static string ModeName(FanControlMode mode) => mode switch
    {
        FanControlMode.BiosAuto => "BIOS",
        FanControlMode.Smart => "Smart",
        FanControlMode.Manual => "Manual",
        _ => "—",
    };

    private static string Trim(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value ?? string.Empty;
        }

        return value[..(maxLength - 1)] + "…";
    }
}

internal static class TrayIconRenderer
{
    public static Icon Create(double? temperatureCelsius, string severity, bool hasData)
    {
        const int size = 64;
        using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var graphics = DrawingGraphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.Clear(DrawingColor.Transparent);

            var background = severity switch
            {
                "Danger" => DrawingColor.FromArgb(185, 28, 28),
                "Warm" => DrawingColor.FromArgb(180, 83, 9),
                _ => DrawingColor.FromArgb(29, 78, 216),
            };
            if (!hasData)
            {
                background = DrawingColor.FromArgb(71, 85, 105);
            }

            using var path = RoundedRectangle(new RectangleF(1, 1, size - 2, size - 2), 16);
            using var backgroundBrush = new SolidBrush(background);
            graphics.FillPath(backgroundBrush, path);

            var text = temperatureCelsius.HasValue
                ? ((int)Math.Round(temperatureCelsius.Value, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture)
                : "—";
            if (text.Length > 3)
            {
                text = text[..3];
            }

            var fontSize = text.Length switch
            {
                1 => 38f,
                2 => 36f,
                3 => 26f,
                _ => 24f,
            };
            using var font = new DrawingFont("Segoe UI", fontSize, DrawingFontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };
            graphics.DrawString(text, font, Brushes.White, new RectangleF(0, 2, size, size - 2), format);
        }

        using var resized = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var graphics = DrawingGraphics.FromImage(resized))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.DrawImage(bitmap, new Rectangle(0, 0, 32, 32), new Rectangle(0, 0, size, size), GraphicsUnit.Pixel);
        }

        var handle = resized.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static GraphicsPath RoundedRectangle(RectangleF rectangle, float radius)
    {
        var path = new GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}

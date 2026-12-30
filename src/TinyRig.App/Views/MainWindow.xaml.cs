using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using TinyRig.App.Services;
using TinyRig.App.ViewModels;

namespace TinyRig.App.Views;

public partial class MainWindow : Window
{
    private const int WmPowerBroadcast = 0x0218;

    private readonly MainViewModel _viewModel;
    private HwndSource? _hwndSource;
    private bool _allowClose;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        SourceInitialized += OnSourceInitialized;
        Closing += OnClosing;
        Closed += OnClosed;
    }

    public void PrepareForExit() => _allowClose = true;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var app = Application.Current as App;
        TitleBarTheme.Apply(this, app?.IsDarkTheme ?? false);

        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            _hwndSource = source;
            _hwndSource.AddHook(WindowProc);
        }
    }

    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmPowerBroadcast && Application.Current is App app)
        {
            app.HandlePowerBroadcast(wParam.ToInt32());
        }

        return IntPtr.Zero;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose || (Application.Current is App { IsExiting: true }))
        {
            return;
        }

        if (_viewModel.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        e.Cancel = true;
        if (Application.Current is App app)
        {
            _ = app.ExitApplicationAsync();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WindowProc);
            _hwndSource = null;
        }
    }
}

namespace Kestrel.Views;

using System.ComponentModel;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Kestrel.Core.Models;
using Kestrel.Interop;
using Kestrel.Services;
using Kestrel.ViewModels;

/// <summary>
/// Interaction logic for OverlayWindow.xaml
/// </summary>
public partial class OverlayWindow : Window
{
    private readonly OverlayViewModel _viewModel;
    private readonly SettingsService _settingsService;
    private bool _isDragging;
    private bool _isUpdatingOffsetsFromDrag;
    private Point _dragStartScreenDip;
    private Point _windowStartPos;
    private EventHandler? _displaySettingsChangedHandler;

    public OverlayWindow(OverlayViewModel viewModel, SettingsService settingsService)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        DataContext = viewModel;

        InitializeComponent();
        InitializeDragHandling();
        InitializeHotkeyHandling();

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
        SizeChanged += OnOverlaySizeChanged;

        _displaySettingsChangedHandler = OnDisplaySettingsChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += _displaySettingsChangedHandler;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        InitializeWindowStyles();
        UpdatePosition();
    }

    private void InitializeWindowStyles()
    {
        nint hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        ApplyWindowStyles(hwnd);
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
    }

    private void ApplyWindowStyles(nint hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return;

        nint extendedStyle = Win32Native.GetWindowLong(hwnd, Win32Native.GWL_EXSTYLE);

        if (_viewModel.IsPositionUnlocked)
        {
            // Unlock mode: remove WS_EX_TRANSPARENT, keep WS_EX_TOPMOST and WS_EX_TOOLWINDOW
            extendedStyle &= ~Win32Native.WS_EX_TRANSPARENT;
            extendedStyle |= Win32Native.WS_EX_TOOLWINDOW;
            extendedStyle |= Win32Native.WS_EX_TOPMOST;
            UnlockBorder.Visibility = Visibility.Visible;
            Cursor = System.Windows.Input.Cursors.SizeAll;
        }
        else
        {
            // Locked mode: add WS_EX_TRANSPARENT for click-through
            extendedStyle |= Win32Native.WS_EX_TRANSPARENT;
            extendedStyle |= Win32Native.WS_EX_TOOLWINDOW;
            extendedStyle |= Win32Native.WS_EX_TOPMOST;
            UnlockBorder.Visibility = Visibility.Hidden;
            Cursor = System.Windows.Input.Cursors.Arrow;
        }

        Win32Native.SetWindowLong(hwnd, Win32Native.GWL_EXSTYLE, extendedStyle);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(OverlayViewModel.IsPositionUnlocked):
                nint hwnd = new WindowInteropHelper(this).Handle;
                ApplyWindowStyles(hwnd);
                if (_viewModel.IsPositionUnlocked && IsVisible)
                {
                    Activate();
                    Focus();
                }
                break;

            case nameof(OverlayViewModel.Anchor):
            case nameof(OverlayViewModel.CustomOffsetX):
            case nameof(OverlayViewModel.CustomOffsetY):
                if (!_isUpdatingOffsetsFromDrag)
                {
                    UpdatePosition();
                }
                break;

            case nameof(OverlayViewModel.EffectiveOverlayVisible):
                // Auto-hide: show/hide the overlay window according to the
                // effective (manual override AND auto-hide logic) visibility.
                if (_viewModel.EffectiveOverlayVisible)
                {
                    Show();
                }
                else
                {
                    Hide();
                }
                break;
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (!_isUpdatingOffsetsFromDrag)
        {
            Dispatcher.BeginInvoke(UpdatePosition);
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        // Display settings changed (monitor plug/unplug or DPI change):
        // reposition the overlay onto the window's dispatcher once the
        // layout/DPI settles.
        this.Dispatcher.BeginInvoke(UpdatePosition);
    }

    private void OnOverlaySizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_isDragging)
        {
            UpdatePosition();
        }
    }

    /// <summary>
    /// Recomputes window coordinates from the selected monitor, anchor, and custom offsets.
    /// </summary>
    public void UpdatePosition()
    {
        if (_isDragging)
            return;

        var (baseX, baseY) = GetAnchorBasePosition();
        Left = baseX + _viewModel.CustomOffsetX;
        Top = baseY + _viewModel.CustomOffsetY;
    }

    private (double BaseX, double BaseY) GetAnchorBasePosition()
    {
        var monitor = ResolveTargetScreen();
        var (monLeft, monTop, monWidth, monHeight) = ConvertBoundsToDips(monitor.Bounds);

        double width = ActualWidth > 0 ? ActualWidth : (Width > 0 && !double.IsNaN(Width) ? Width : 80);
        double height = ActualHeight > 0 ? ActualHeight : (Height > 0 && !double.IsNaN(Height) ? Height : 40);

        double x = _viewModel.Anchor switch
        {
            OverlayAnchor.TopCenter or OverlayAnchor.BottomCenter => monLeft + (monWidth - width) / 2.0,
            OverlayAnchor.TopRight or OverlayAnchor.BottomRight => monLeft + monWidth - width,
            _ => monLeft
        };

        double y = _viewModel.Anchor switch
        {
            OverlayAnchor.BottomLeft or OverlayAnchor.BottomCenter or OverlayAnchor.BottomRight => monTop + monHeight - height,
            _ => monTop
        };

        return (x, y);
    }

    private Screen ResolveTargetScreen()
    {
        var targetDevice = _settingsService.Settings.Monitor?.DeviceName;
        if (!string.IsNullOrEmpty(targetDevice))
        {
            foreach (Screen screen in Screen.AllScreens)
            {
                if (string.Equals(screen.DeviceName, targetDevice, StringComparison.OrdinalIgnoreCase))
                    return screen;
            }
        }

        // The saved monitor is unplugged (or its device name is unknown):
        // fall back to the primary screen without indexing an empty
        // collection.
        return Screen.PrimaryScreen ?? Screen.AllScreens.FirstOrDefault()
            ?? throw new InvalidOperationException("No screens are available.");
    }

    private (double Left, double Top, double Width, double Height) ConvertBoundsToDips(System.Drawing.Rectangle bounds)
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            Matrix transform = source.CompositionTarget.TransformFromDevice;
            Point topLeft = transform.Transform(new Point(bounds.Left, bounds.Top));
            Point bottomRight = transform.Transform(new Point(bounds.Right, bounds.Bottom));
            return (topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
        }

        return (bounds.Left, bounds.Top, bounds.Width, bounds.Height);
    }

    private Point TransformDeviceToDip(Point devicePoint)
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            return source.CompositionTarget.TransformFromDevice.Transform(devicePoint);
        }
        return devicePoint;
    }

    private void InitializeDragHandling()
    {
        MouseLeftButtonDown += OnMouseLeftButtonDown;
        MouseLeftButtonUp += OnMouseLeftButtonUp;
        MouseMove += OnMouseMove;
    }

    private void InitializeHotkeyHandling()
    {
        // Escape key to exit drag mode
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.IsPositionUnlocked)
        {
            _isDragging = true;
            _dragStartScreenDip = TransformDeviceToDip(PointToScreen(e.GetPosition(this)));
            _windowStartPos = new Point(Left, Top);
            CaptureMouse();
        }
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            _isDragging = false;
            ReleaseMouseCapture();
            SaveDraggedOffsets();
        }
    }

    private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isDragging)
        {
            Point currentScreenDip = TransformDeviceToDip(PointToScreen(e.GetPosition(this)));
            Left = _windowStartPos.X + (currentScreenDip.X - _dragStartScreenDip.X);
            Top = _windowStartPos.Y + (currentScreenDip.Y - _dragStartScreenDip.Y);
        }
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _viewModel.IsPositionUnlocked)
        {
            ExitDragMode();
            e.Handled = true;
        }
    }

    private void ExitDragMode()
    {
        if (_isDragging)
        {
            _isDragging = false;
            ReleaseMouseCapture();
        }

        SaveDraggedOffsets();
        _viewModel.IsPositionUnlocked = false;
    }

    private void SaveDraggedOffsets()
    {
        var (baseX, baseY) = GetAnchorBasePosition();
        int offsetX = (int)Math.Round(Left - baseX);
        int offsetY = (int)Math.Round(Top - baseY);

        _isUpdatingOffsetsFromDrag = true;
        try
        {
            _viewModel.CustomOffsetX = offsetX;
            _viewModel.CustomOffsetY = offsetY;
        }
        finally
        {
            _isUpdatingOffsetsFromDrag = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_ACTIVATE = 0x0006;
        const int WM_ACTIVATEAPP = 0x001C;
        const int WM_DPICHANGED = 0x02E0;

        if (msg == WM_DPICHANGED)
        {
            // DPI changed: the window's DPI transform changed. Reposition
            // the overlay onto the window's dispatcher once the layout
            // and DPI settle.
            this.Dispatcher.BeginInvoke(UpdatePosition);
        }

        if ((msg == WM_ACTIVATE || msg == WM_ACTIVATEAPP) && !_viewModel.IsPositionUnlocked)
        {
            // Re-apply transparent styles when window is activated
            ApplyWindowStyles(hwnd);
        }

        return IntPtr.Zero;
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        SizeChanged -= OnOverlaySizeChanged;

        if (_displaySettingsChangedHandler is not null)
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= _displaySettingsChangedHandler;
            _displaySettingsChangedHandler = null;
        }

        nint hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            HwndSource.FromHwnd(hwnd)?.RemoveHook(WndProc);
        }

        base.OnClosed(e);
    }
}

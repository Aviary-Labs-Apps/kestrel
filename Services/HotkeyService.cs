namespace Kestrel.Services;

using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Kestrel.Core.Models;
using Kestrel.Interop;

/// <summary>
/// Wraps Win32 RegisterHotKey/UnregisterHotKey via an HwndSource message hook.
/// Handles system-wide hotkey registration for toggling overlay visibility
/// and the benchmark capture. Supports multiple registered hotkey ids:
/// <see cref="ToggleOverlayHotkeyId"/> (overlay toggle) and
/// <see cref="BenchmarkToggleHotkeyId"/> (benchmark capture toggle).
/// </summary>
public class HotkeyService : IDisposable
{
    /// <summary>Hotkey id for the overlay toggle hotkey.</summary>
    public const int ToggleOverlayHotkeyId = 1;

    /// <summary>Hotkey id for the benchmark capture toggle hotkey.</summary>
    public const int BenchmarkToggleHotkeyId = 2;

    private const int WM_HOTKEY = 0x0312;

    private static readonly int[] RegisteredHotkeyIds = { ToggleOverlayHotkeyId, BenchmarkToggleHotkeyId };

    private readonly Window _ownerWindow;
    private readonly SettingsService _settingsService;
    private readonly HashSet<int> _registeredIds = new();
    private HwndSource? _hwndSource;
    private bool _isRegistered = false;

    /// <summary>
    /// Event triggered when the overlay toggle hotkey is pressed.
    /// </summary>
    public event Action? HotkeyPressed;

    /// <summary>
    /// Event triggered when the benchmark capture toggle hotkey is pressed.
    /// </summary>
    public event Action? BenchmarkHotkeyPressed;

    /// <summary>
    /// Initialize the hotkey service.
    /// </summary>
    /// <param name="ownerWindow">The owner WPF window for the HwndSource.</param>
    /// <param name="settingsService">Settings service to read hotkey configuration.</param>
    public HotkeyService(Window ownerWindow, SettingsService settingsService)
    {
        _ownerWindow = ownerWindow ?? throw new ArgumentNullException(nameof(ownerWindow));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
    }

    /// <summary>
    /// Register the hotkeys with the system.
    /// </summary>
    public void Register()
    {
        if (_isRegistered)
            return;

        try
        {
            nint hwnd = new WindowInteropHelper(_ownerWindow).EnsureHandle();
            _hwndSource = HwndSource.FromHwnd(hwnd);
            if (_hwndSource == null)
            {
                Trace.WriteLine("Failed to obtain HwndSource for hotkey registration.");
                return;
            }

            _hwndSource.AddHook(HwndHook);

            var settings = _settingsService.Settings;

            foreach (int hotkeyId in RegisteredHotkeyIds)
            {
                // Overlay hotkey uses the legacy hotkey settings; the benchmark
                // hotkey uses its own settings.
                int key = hotkeyId == ToggleOverlayHotkeyId ? settings.HotkeyKey : settings.BenchmarkHotkeyKey;
                HotkeyModifier modifiers = hotkeyId == ToggleOverlayHotkeyId ? settings.HotkeyModifiers : settings.BenchmarkHotkeyModifiers;

                if (key <= 0)
                {
                    Trace.WriteLine($"Hotkey id {hotkeyId} has an invalid key code; skipping registration.");
                    continue;
                }

                if (!Win32Native.RegisterHotKey(hwnd, hotkeyId, ToModifierMask(modifiers), (uint)key))
                {
                    Trace.WriteLine($"Failed to register hotkey {hotkeyId}. Key: {key}");
                    continue;
                }

                _registeredIds.Add(hotkeyId);
            }

            _isRegistered = _registeredIds.Count > 0;
            if (!_isRegistered)
            {
                _hwndSource.RemoveHook(HwndHook);
                _hwndSource = null;
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Failed to register hotkey: {ex.Message}");
        }
    }

    /// <summary>
    /// Unregister all registered hotkeys from the system.
    /// </summary>
    public void Unregister()
    {
        if (!_isRegistered && _registeredIds.Count == 0)
            return;

        try
        {
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(HwndHook);
                _hwndSource = null;
            }

            nint hwnd = new WindowInteropHelper(_ownerWindow).Handle;
            if (hwnd != IntPtr.Zero)
            {
                foreach (int hotkeyId in _registeredIds)
                {
                    Win32Native.UnregisterHotKey(hwnd, hotkeyId);
                }
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Failed to unregister hotkey: {ex.Message}");
        }

        _registeredIds.Clear();
        _isRegistered = false;
    }

    /// <summary>
    /// Re-register the hotkeys with updated settings.
    /// </summary>
    public void Reregister()
    {
        Unregister();
        Register();
    }

    /// <summary>
    /// Handle window messages including WM_HOTKEY.
    /// </summary>
    private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int hotkeyId = wParam.ToInt32();
            if (hotkeyId == ToggleOverlayHotkeyId)
            {
                HotkeyPressed?.Invoke();
                handled = true;
            }
            else if (hotkeyId == BenchmarkToggleHotkeyId)
            {
                BenchmarkHotkeyPressed?.Invoke();
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Convert hotkey modifier flags to a Win32 modifier mask.
    /// </summary>
    private static uint ToModifierMask(HotkeyModifier modifiers)
    {
        uint mask = 0;
        if (modifiers.HasFlag(HotkeyModifier.Ctrl))
            mask |= Win32Native.MOD_CONTROL;
        if (modifiers.HasFlag(HotkeyModifier.Shift))
            mask |= Win32Native.MOD_SHIFT;
        if (modifiers.HasFlag(HotkeyModifier.Alt))
            mask |= Win32Native.MOD_ALT;
        if (modifiers.HasFlag(HotkeyModifier.Win))
            mask |= Win32Native.MOD_WIN;
        return mask;
    }

    /// <summary>
    /// Dispose the service and unregister the hotkeys.
    /// </summary>
    public void Dispose()
    {
        Unregister();
        GC.SuppressFinalize(this);
    }
}

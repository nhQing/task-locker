using System.Runtime.InteropServices;
using TaskLocker.Core.Models;
using TaskLocker.Platform.Windows.Interop;

namespace TaskLocker.Platform.Windows.Input;

public enum HotkeyRegistrationResult
{
    Registered,
    /// <summary>Tổ hợp đã bị app khác (hoặc chính Windows) chiếm.</summary>
    Conflict,
    Failed,
}

/// <summary>
/// Đăng ký phím tắt toàn cục bằng RegisterHotKey. WM_HOTKEY đi tới HWND chủ; chủ sở hữu
/// gọi <see cref="TryGetHotkeyId"/> trong window procedure.
/// </summary>
public sealed class HotkeyRegistrar : IDisposable
{
    private readonly nint _hwnd;
    private readonly HashSet<int> _registered = [];

    public HotkeyRegistrar(nint hwnd) => _hwnd = hwnd;

    public HotkeyRegistrationResult Register(int id, HotkeyGesture gesture)
    {
        Unregister(id);

        var modifiers = (uint)gesture.Modifiers | User32.MOD_NOREPEAT;
        if (User32.RegisterHotKey(_hwnd, id, modifiers, (uint)gesture.VirtualKey))
        {
            _registered.Add(id);
            return HotkeyRegistrationResult.Registered;
        }

        return Marshal.GetLastPInvokeError() == Kernel32.ERROR_HOTKEY_ALREADY_REGISTERED
            ? HotkeyRegistrationResult.Conflict
            : HotkeyRegistrationResult.Failed;
    }

    public void Unregister(int id)
    {
        if (_registered.Remove(id))
        {
            User32.UnregisterHotKey(_hwnd, id);
        }
    }

    public static bool TryGetHotkeyId(uint msg, nint wParam, out int id)
    {
        id = (int)wParam;
        return msg == User32.WM_HOTKEY;
    }

    public void Dispose()
    {
        foreach (var id in _registered)
        {
            User32.UnregisterHotKey(_hwnd, id);
        }

        _registered.Clear();
    }
}

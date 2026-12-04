using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Delos.Models;
using Delos.Services;

namespace Delos.Connectors;

// Bloq Mayús: aviso al cambiar y una marca en la isla mientras esta prendido
public sealed class CapsLockConnector : Connector
{
    const string Id = "delos-mayus";
    const int WH_KEYBOARD_LL = 13;
    const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    const int VK_CAPITAL = 0x14;

    // la isla lo lee para la marca
    public static bool IsOn { get; private set; }
    public static event Action? Changed;

    HookProc? _proc;
    IntPtr _hook;
    bool _down;

    public CapsLockConnector(ActivityStore store) : base(store) { }

    protected override void Start()
    {
        IsOn = (GetKeyState(VK_CAPITAL) & 1) != 0;
        Changed?.Invoke();

        // un app en segundo plano no se entera del teclado; el hook de bajo nivel si
        _proc = HookCallback;
        using var module = Process.GetCurrentProcess().MainModule;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(module?.ModuleName), 0);
    }

    protected override void Stop()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _proc = null;
        IsOn = false;
        Changed?.Invoke();
        Store.Remove(Id);
    }

    // debe regresar rapido o Windows quita el hook
    IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && Marshal.ReadInt32(lParam) == VK_CAPITAL)
        {
            var msg = wParam.ToInt32();
            if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
            {
                // si la dejas apretada llegan muchos keydown; solo cuenta el primero
                if (!_down)
                {
                    _down = true;
                    Application.Current?.Dispatcher.BeginInvoke(Toggle);
                }
            }
            else if (msg is WM_KEYUP or WM_SYSKEYUP) _down = false;
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    void Toggle()
    {
        IsOn = !IsOn;
        Changed?.Invoke();
        Store.UpsertLocal(new ActivityRequest
        {
            Id = Id,
            Title = IsOn ? "Mayúsculas activadas" : "Mayúsculas desactivadas",
            Subtitle = "",
            Glyph = "E765",
            Source = "delos.teclado",
            Kind = ActivityKinds.Osd,
            Ttl = 2,
        }, null);
    }

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern short GetKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
}

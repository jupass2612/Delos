using System.Windows.Input;
using static Delos.Interop.NativeMethods;

namespace Delos.Services;

// atajos globales de Delos; se pueden cambiar en Ajustes → Atajos
// sin cambiar: si otra app ya tiene el de fabrica (Cronos usa Ctrl+Alt+Espacio) se prueba el siguiente
public static class Hotkeys
{
    public sealed record Combo(uint Mods, uint Vk, string Text);

    public sealed record Action(int Id, string Key, string Name, Combo[] Defaults);

    // ok: quedo el que pediste · fallback: se uso otro de fabrica · taken: otra app lo tiene · off: lo quitaste
    public enum Status { Ok, Fallback, Taken, Off }

    public const int ToggleExpand = 1, ToggleHidden = 2, OpenSettings = 3, Mic = 4, Color = 5, Password = 6;

    const uint Ca = MOD_CONTROL | MOD_ALT, Cas = MOD_CONTROL | MOD_ALT | MOD_SHIFT;

    public static readonly Action[] All =
    {
        new(ToggleExpand, "toggle", "Abrir y cerrar la isla",
            new[] { new Combo(Ca, VK_SPACE, "Ctrl+Alt+Espacio"), new Combo(Cas, VK_SPACE, "Ctrl+Alt+Shift+Espacio"), new Combo(Ca, VK_I, "Ctrl+Alt+I") }),
        new(ToggleHidden, "hide", "Ocultar o mostrar",
            new[] { new Combo(Ca, VK_D, "Ctrl+Alt+D"), new Combo(Cas, VK_D, "Ctrl+Alt+Shift+D") }),
        new(Mic, "mic", "Silenciar el micrófono",
            new[] { new Combo(Ca, VK_M, "Ctrl+Alt+M"), new Combo(Cas, VK_M, "Ctrl+Alt+Shift+M") }),
        new(Color, "color", "Tomar un color de la pantalla",
            new[] { new Combo(Ca, VK_C, "Ctrl+Alt+C"), new Combo(Cas, VK_C, "Ctrl+Alt+Shift+C") }),
        new(Password, "password", "Generar una contraseña",
            new[] { new Combo(Ca, VK_P, "Ctrl+Alt+P"), new Combo(Cas, VK_P, "Ctrl+Alt+Shift+P") }),
        new(OpenSettings, "settings", "Abrir Ajustes",
            new[] { new Combo(Ca, VK_OEM_COMMA, "Ctrl+Alt+,"), new Combo(Cas, VK_OEM_COMMA, "Ctrl+Alt+Shift+,") }),
    };

    static IntPtr _hwnd;
    static readonly Dictionary<int, (string? Text, Status Status)> _state = new();
    public static event System.Action? Changed;

    public static string? Text(int id) => _state.TryGetValue(id, out var s) ? Shown(s.Text) : null;

    // en ingles las teclas con nombre en español
    static string? Shown(string? text) => text is null || !Loc.En ? text
        : text.Replace("Espacio", "Space").Replace("RePág", "PgUp").Replace("AvPág", "PgDn").Replace("Inicio", "Home").Replace("Fin", "End");
    // solo si de verdad quedo registrado
    public static string? ActiveText(int id) => StatusOf(id) is Status.Ok or Status.Fallback ? Text(id) : null;
    public static Status StatusOf(int id) => _state.TryGetValue(id, out var s) ? s.Status : Status.Off;

    // el que eligio el usuario: null = de fabrica, "" = sin atajo
    public static string? Custom(string key) =>
        SettingsService.Current.Hotkeys is { } map && map.TryGetValue(key, out var v) ? v : null;

    // registra todo de nuevo (al arrancar y cada que cambias uno); regresa los que se movieron de su atajo de fabrica
    public static List<string> Apply(IntPtr hwnd)
    {
        _hwnd = hwnd;
        var moved = new List<string>();
        foreach (var a in All)
        {
            UnregisterHotKey(hwnd, a.Id);
            var custom = Custom(a.Key);

            if (custom == "")
            {
                _state[a.Id] = (null, Status.Off);
                continue;
            }

            if (custom != null)
            {
                var combo = Parse(custom);
                var ok = combo != null && RegisterHotKey(hwnd, a.Id, combo.Mods | MOD_NOREPEAT, combo.Vk);
                _state[a.Id] = ok ? (combo!.Text, Status.Ok) : (combo?.Text, Status.Taken);
                continue;
            }

            _state[a.Id] = (a.Defaults[0].Text, Status.Taken);
            for (var i = 0; i < a.Defaults.Length; i++)
            {
                var d = a.Defaults[i];
                if (!RegisterHotKey(hwnd, a.Id, d.Mods | MOD_NOREPEAT, d.Vk)) continue;
                _state[a.Id] = (d.Text, i == 0 ? Status.Ok : Status.Fallback);
                if (i > 0) moved.Add($"{Loc.T(a.Name)}: {Shown(d.Text)}");
                break;
            }
        }
        Changed?.Invoke();
        return moved;
    }

    // mientras eliges uno nuevo, los de Delos se sueltan para que la tecla llegue a Ajustes
    public static void Suspend()
    {
        if (_hwnd == IntPtr.Zero) return;
        foreach (var a in All) UnregisterHotKey(_hwnd, a.Id);
    }

    public static void Resume()
    {
        if (_hwnd != IntPtr.Zero) Apply(_hwnd);
    }

    public static void Release()
    {
        if (_hwnd == IntPtr.Zero) return;
        foreach (var a in All) UnregisterHotKey(_hwnd, a.Id);
    }

    // ---------- texto <-> combinacion ----------

    // se guarda como "Ctrl+Alt+Space" (el ultimo es el nombre de la tecla en WPF)
    public static string Save(ModifierKeys mods, Key key)
    {
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key.ToString());
        return string.Join("+", parts);
    }

    public static Combo? Parse(string saved)
    {
        var parts = saved.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || !Enum.TryParse<Key>(parts[^1], out var key)) return null;
        uint mods = 0;
        var shown = new List<string>();
        foreach (var p in parts[..^1])
        {
            switch (p)
            {
                case "Ctrl": mods |= MOD_CONTROL; shown.Add("Ctrl"); break;
                case "Alt": mods |= MOD_ALT; shown.Add("Alt"); break;
                case "Shift": mods |= MOD_SHIFT; shown.Add("Shift"); break;
                case "Win": mods |= MOD_WIN; shown.Add("Win"); break;
                default: return null;
            }
        }
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return null;
        shown.Add(KeyName(key));
        return new Combo(mods, vk, string.Join("+", shown));
    }

    // como se ve la tecla en Ajustes y en el menu
    public static string KeyName(Key key) => key switch
    {
        Key.Space => "Espacio",
        Key.Enter => "Enter",
        Key.Tab => "Tab",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemMinus => "-",
        Key.OemPlus => "+",
        Key.OemQuestion => "/",
        Key.OemSemicolon => "Ñ",
        Key.Oem3 => "`",
        Key.OemOpenBrackets => "[",
        Key.Oem6 => "]",
        Key.Oem5 => "\\",
        Key.OemQuotes => "'",
        Key.Up => "↑",
        Key.Down => "↓",
        Key.Left => "←",
        Key.Right => "→",
        Key.PageUp => "RePág",
        Key.PageDown => "AvPág",
        Key.Insert => "Insert",
        Key.Home => "Inicio",
        Key.End => "Fin",
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (int)(key - Key.NumPad0),
        _ => key.ToString(),
    };
}

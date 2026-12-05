namespace Delos.Services;

// atajos globales: si otra app ya tiene uno (Cronos usa Ctrl+Alt+Espacio) se prueba el siguiente
public static class Hotkeys
{
    // texto del atajo que si quedo, por id
    static readonly Dictionary<int, string> _active = new();
    public static event Action? Changed;

    public static string? Text(int id) => _active.GetValueOrDefault(id);

    // regresa el texto del atajo registrado y si fue la primera opcion
    public static (string? Text, bool First) Register(IntPtr hwnd, int id, params (uint Mods, uint Vk, string Text)[] options)
    {
        for (var i = 0; i < options.Length; i++)
        {
            var o = options[i];
            if (!Interop.NativeMethods.RegisterHotKey(hwnd, id, o.Mods | Interop.NativeMethods.MOD_NOREPEAT, o.Vk)) continue;
            _active[id] = o.Text;
            Changed?.Invoke();
            return (o.Text, i == 0);
        }
        _active.Remove(id);
        Changed?.Invoke();
        return (null, false);
    }
}

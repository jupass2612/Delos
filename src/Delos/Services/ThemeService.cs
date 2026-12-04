using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace Delos.Services;

// colores de un tema, todos en hex
public sealed record IslandTheme(
    string Key, string Name,
    string Bg, string Border, string Chip,
    string Text, string Sub, string Icon,
    string Accent, string Accent2, string Track,
    string Button, string ButtonFg,
    bool Shadow,
    // ventanas, menus y dialogos
    string Muted, string Surface2, string SecondaryBorder,
    string Danger, string DangerChip, string Desk);

public static class ThemeService
{
    public static readonly IReadOnlyList<IslandTheme> All = new[]
    {
        // gris carbon con oro solo en lo importante
        new IslandTheme("carbon", "Carbón",
            Bg: "#2D3436", Border: "#3F4749", Chip: "#3B4447",
            Text: "#FFFFFF", Sub: "#DFE6E9", Icon: "#D4AF37",
            Accent: "#D4AF37", Accent2: "#D4AF37", Track: "#4A5356",
            Button: "#D4AF37", ButtonFg: "#2D3436", Shadow: false,
            Muted: "#B2BEC3", Surface2: "#252B2D", SecondaryBorder: "#4A5356",
            Danger: "#F87171", DangerChip: "#4A3436", Desk: "#DFE6E9"),

        // night black, azul electrico para progreso y cian en iconos
        new IslandTheme("electrico", "Eléctrico",
            Bg: "#1E272E", Border: "#2C3842", Chip: "#26323B",
            Text: "#F5F6FA", Sub: "#B8C2CC", Icon: "#00CEC9",
            Accent: "#0984E3", Accent2: "#00CEC9", Track: "#2E3B46",
            Button: "#0984E3", ButtonFg: "#F5F6FA", Shadow: false,
            Muted: "#8C99A6", Surface2: "#192127", SecondaryBorder: "#2E3B46",
            Danger: "#F87171", DangerChip: "#3A2A30", Desk: "#E4E7EE"),

        // isla clara arena, texto verde bosque, acento terracota
        new IslandTheme("bosque", "Bosque",
            Bg: "#F5E6CC", Border: "#E3CFAB", Chip: "#EBD7B4",
            Text: "#2D4F1E", Sub: "#4A4A4A", Icon: "#B85A3E",
            Accent: "#E27D60", Accent2: "#2D4F1E", Track: "#E6D2AE",
            Button: "#2D4F1E", ButtonFg: "#F5E6CC", Shadow: true,
            Muted: "#6B6B6B", Surface2: "#EFDDBD", SecondaryBorder: "#D9C39C",
            Danger: "#B42318", DangerChip: "#F3D3C6", Desk: "#E9E2D6"),

        // pizarra con coral, morado y menta
        new IslandTheme("vivo", "Vivo",
            Bg: "#2F3640", Border: "#3C4450", Chip: "#6C5CE7",
            Text: "#FFFFFF", Sub: "#DCDDE1", Icon: "#FFFFFF",
            Accent: "#FF7675", Accent2: "#55E6C1", Track: "#444C58",
            Button: "#FF7675", ButtonFg: "#2F3640", Shadow: false,
            Muted: "#AEB3BD", Surface2: "#282E37", SecondaryBorder: "#444C58",
            Danger: "#F87171", DangerChip: "#4A3640", Desk: "#E6E7EB"),
    };

    static string ConfigPath => AppPaths.Settings;

    public static IslandTheme Current { get; private set; } = All[0];
    public static event Action<IslandTheme>? Changed;

    public static IslandTheme? Find(string? key) =>
        All.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));

    // aplica el tema guardado (o Carbón si no hay)
    public static void LoadSaved()
    {
        string? key = null;
        try
        {
            // se jala la config de la ruta vieja si existe
            if (!File.Exists(ConfigPath) && File.Exists(AppPaths.LegacySettings))
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                File.Copy(AppPaths.LegacySettings, ConfigPath);
            }

            if (File.Exists(ConfigPath))
                key = JsonDocument.Parse(File.ReadAllText(ConfigPath)).RootElement.GetProperty("theme").GetString();
        }
        catch { /* config rota, se usa el default */ }

        Apply(Find(key) ?? All[0], save: false);
    }

    public static void Apply(IslandTheme t, bool save = true)
    {
        var r = Application.Current.Resources;
        r["IslandBg"] = Brush(t.Bg);
        r["IslandBorder"] = Brush(t.Border);
        r["IslandChip"] = Brush(t.Chip);
        r["TextPrimary"] = Brush(t.Text);
        r["TextSecondary"] = Brush(t.Sub);
        r["IconBrush"] = Brush(t.Icon);
        r["Accent"] = Brush(t.Accent);
        r["Accent2"] = Brush(t.Accent2);
        r["Track"] = Brush(t.Track);
        r["ButtonBg"] = Brush(t.Button);
        r["ButtonFg"] = Brush(t.ButtonFg);
        r["Muted"] = Brush(t.Muted);
        r["Surface2"] = Brush(t.Surface2);
        r["SecondaryBorder"] = Brush(t.SecondaryBorder);
        r["Danger"] = Brush(t.Danger);
        r["DangerChip"] = Brush(t.DangerChip);

        Current = t;
        if (save) Save(t);
        Changed?.Invoke(t);
    }

    static void Save(IslandTheme t)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(new { theme = t.Key }));
        }
        catch { /* si no se puede guardar no pasa nada */ }
    }

    static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

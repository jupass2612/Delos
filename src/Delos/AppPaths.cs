using System.IO;

namespace Delos;

// rutas de datos del usuario
// ojo: no usar %LOCALAPPDATA%\Delos, ahi instala Velopack
internal static class AppPaths
{
    public static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Delos");

    public static string Settings => Path.Combine(DataDir, "settings.json");
    public static string CrashLog => Path.Combine(DataDir, "crash.log");
    public static string Shelf => Path.Combine(DataDir, "bandeja.json");

    // version vieja guardaba aqui y bloqueaba el instalador
    public static readonly string LegacySettings = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Delos", "settings.json");
}

using System.IO;
using System.Reflection;

namespace Delos.Services;

// lee CHANGELOG.md (va dentro del exe) para el aviso de novedades
public static class Changelog
{
    // los puntos "- ..." de la seccion "## x.y.z"
    public static List<string> For(string version)
    {
        var result = new List<string>();
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("CHANGELOG.md");
            if (stream is null) return result;
            using var reader = new StreamReader(stream);
            var inSection = false;
            while (reader.ReadLine() is { } line)
            {
                if (line.StartsWith("## "))
                {
                    if (inSection) break;
                    inSection = line[3..].Trim().TrimStart('v').StartsWith(version);
                    continue;
                }
                if (inSection && line.StartsWith("- ")) result.Add(line[2..].Trim());
            }
        }
        catch { }
        return result;
    }
}

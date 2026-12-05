using System.Text.RegularExpressions;
using System.Xml.Linq;
using Delos.Services;
using Xunit;

namespace Delos.Tests;

public class LocTests
{
    // textos que se quedan igual en ingles
    static readonly HashSet<string> Same = new()
    {
        "Delos", "Delos mini", "WidthAndHeight", "GitHub Actions", "Windows Update", "Bluetooth", "General", "Normal", "Español", "English",
    };

    static string SrcDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "Delos"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("src/Delos"), "src", "Delos");
    }

    // todo texto en español de las ventanas debe tener su traduccion
    [Fact]
    public void VentanasTraducidas()
    {
        var names = new[] { "Text", "Header", "Content", "ToolTip", "Title" };
        var missing = new List<string>();
        foreach (var file in Directory.GetFiles(SrcDir(), "*.xaml", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
            foreach (var attr in XDocument.Load(file).Descendants().Attributes())
            {
                var name = attr.Name.LocalName;
                if (!names.Contains(name) && attr.Name.ToString() != "{http://schemas.microsoft.com/winfx/2006/xaml/presentation}AutomationProperties.Name") continue;
                var v = attr.Value;
                if (v.StartsWith("{") || !Regex.IsMatch(v, "[a-záéíóúñ]{2}") || Same.Contains(v) || v.StartsWith("Ctrl+")) continue;
                if (!LocText.Has(v)) missing.Add($"{Path.GetFileName(file)}: {v}");
            }
        }
        Assert.True(missing.Count == 0, "Sin traducir:\n" + string.Join("\n", missing.Distinct()));
    }

    [Theory]
    [InlineData("Batería baja · 15 %", "Low battery · 15 %")]
    [InlineData("Memoria al 98 %", "Memory at 98 %")]
    [InlineData("CPU al 98 %", "CPU at 98 %")]
    [InlineData("hacia las 17:00 · 70 %", "around 17:00 · 70 %")]
    [InlineData("En llamada · 12:34", "On a call · 12:34")]
    [InlineData("Paso 3 de 8 · 2 min", "Step 3 of 8 · 2 min")]
    // lo que no esta en el diccionario se queda igual (nombres de canciones, archivos, servidores)
    [InlineData("Coming Up Roses", "Coming Up Roses")]
    [InlineData("SQROMX-IMESBE02", "SQROMX-IMESBE02")]
    public void Traduce(string es, string en) => Assert.Equal(en, LocText.Translate(es));
}

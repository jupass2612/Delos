using System.Globalization;

namespace Delos;

// iconos de Segoe Fluent Icons
internal static class Glyphs
{
    public const string Play = "";
    public const string Pause = "";
    public const string Previous = "";
    public const string Next = "";
    public const string Music = "";
    public const string Volume = "";
    public const string Activity = "";

    // acepta "E768" o el caracter directo
    public static string? FromCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        code = code.Trim();
        if (code.Length == 1) return code;
        if (code.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) code = code[2..];
        return int.TryParse(code, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var cp) && cp is > 0 and < 0x10000
            ? ((char)cp).ToString()
            : null;
    }
}

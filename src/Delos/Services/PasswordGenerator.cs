using System.Security.Cryptography;

namespace Delos.Services;

// contraseñas con el generador criptografico de Windows (no Random): cada caracter sale parejo, sin sesgo
// sin nada de WPF para poder probarlo
public static class PasswordGenerator
{
    const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    const string Lower = "abcdefghijklmnopqrstuvwxyz";
    const string Digits = "0123456789";
    // los que casi todos los sistemas aceptan
    const string Symbols = "!@#$%^&*-_=+?.:;~";
    // se confunden al leerlos o dictarlos
    const string Ambiguous = "0O1lI|";

    public sealed record Options(int Length = 20, bool Symbols = true, bool AvoidAmbiguous = true);

    static IEnumerable<string> Sets(Options o)
    {
        yield return Upper;
        yield return Lower;
        yield return Digits;
        if (o.Symbols) yield return Symbols;
    }

    static string Clean(string set, Options o) =>
        o.AvoidAmbiguous ? new string(set.Where(c => !Ambiguous.Contains(c)).ToArray()) : set;

    public static string Generate(Options o)
    {
        var sets = Sets(o).Select(s => Clean(s, o)).ToArray();
        var length = Math.Clamp(o.Length, sets.Length, 128);
        var pool = string.Concat(sets);

        var chars = new char[length];
        // al menos uno de cada tipo, para que la acepten las reglas tipicas
        for (var i = 0; i < sets.Length; i++) chars[i] = sets[i][RandomNumberGenerator.GetInt32(sets[i].Length)];
        for (var i = sets.Length; i < length; i++) chars[i] = pool[RandomNumberGenerator.GetInt32(pool.Length)];

        // se revuelve (Fisher-Yates) para que los obligatorios no queden siempre al inicio
        for (var i = length - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        var result = new string(chars);
        Array.Clear(chars);
        return result;
    }

    // bits de entropia: cuantas adivinadas harian falta (2^bits)
    public static int Bits(Options o)
    {
        var pool = Sets(o).Sum(s => Clean(s, o).Length);
        return (int)Math.Floor(Math.Clamp(o.Length, 4, 128) * Math.Log2(pool));
    }

    public static string Strength(int bits) => bits switch
    {
        >= 128 => "extrema",
        >= 100 => "muy segura",
        >= 72 => "segura",
        _ => "débil",
    };
}

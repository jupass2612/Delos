namespace Delos.Services;

// detecta claves y tokens para no enseñarlos en el historial del portapapeles
public static class SecretDetector
{
    // tokens y claves conocidos; tambien una sola "palabra" larga que mezcla mayusculas, minusculas y numeros
    static readonly System.Text.RegularExpressions.Regex SecretPattern = new(
        @"^(github_pat_|gh[pousr]_|glpat-|sk-|sk_live_|pk_live_|xox[abprs]-|AKIA|AIza|eyJ[\w-]+\.[\w-]+\.)|-----BEGIN [A-Z ]*PRIVATE KEY-----",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    public static bool LooksSecret(string text)
    {
        var t = text.Trim();
        if (SecretPattern.IsMatch(t)) return true;
        if (t.Length < 24 || t.Length > 200 || t.Any(char.IsWhiteSpace) || t.Contains("://")) return false;
        return t.Any(char.IsUpper) && t.Any(char.IsLower) && t.Any(char.IsDigit);
    }
}

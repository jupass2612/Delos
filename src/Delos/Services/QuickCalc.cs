using System.Globalization;
using System.Text.RegularExpressions;

namespace Delos.Services;

// calculadora de la isla: operaciones, porcentajes, tiempos y unidades
// ejemplos: 125*1.16 · 16% de 125 · 3 h 20 min en minutos · 5 km en millas · 30 c en f
public static class QuickCalc
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // unidad -> (tipo, factor a la base). La temperatura va aparte
    static readonly Dictionary<string, (string Kind, double Factor)> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        // tiempo en segundos
        ["s"] = ("t", 1), ["seg"] = ("t", 1), ["segundo"] = ("t", 1), ["segundos"] = ("t", 1),
        ["min"] = ("t", 60), ["mins"] = ("t", 60), ["minuto"] = ("t", 60), ["minutos"] = ("t", 60),
        ["h"] = ("t", 3600), ["hr"] = ("t", 3600), ["hrs"] = ("t", 3600), ["hora"] = ("t", 3600), ["horas"] = ("t", 3600),
        ["dia"] = ("t", 86400), ["dias"] = ("t", 86400), ["día"] = ("t", 86400), ["días"] = ("t", 86400),
        ["semana"] = ("t", 604800), ["semanas"] = ("t", 604800),
        // longitud en metros
        ["mm"] = ("l", 0.001), ["cm"] = ("l", 0.01), ["m"] = ("l", 1), ["metro"] = ("l", 1), ["metros"] = ("l", 1),
        ["km"] = ("l", 1000), ["in"] = ("l", 0.0254), ["pulgada"] = ("l", 0.0254), ["pulgadas"] = ("l", 0.0254),
        ["ft"] = ("l", 0.3048), ["pie"] = ("l", 0.3048), ["pies"] = ("l", 0.3048),
        ["mi"] = ("l", 1609.344), ["milla"] = ("l", 1609.344), ["millas"] = ("l", 1609.344),
        // masa en gramos
        ["g"] = ("m", 1), ["gr"] = ("m", 1), ["kg"] = ("m", 1000), ["lb"] = ("m", 453.59237), ["libra"] = ("m", 453.59237),
        ["libras"] = ("m", 453.59237), ["oz"] = ("m", 28.349523125), ["onza"] = ("m", 28.349523125), ["onzas"] = ("m", 28.349523125),
        // datos en bytes
        ["kb"] = ("d", 1024), ["mb"] = ("d", 1024d * 1024), ["gb"] = ("d", 1024d * 1024 * 1024), ["tb"] = ("d", 1024d * 1024 * 1024 * 1024),
    };

    static readonly Regex Convert = new(@"^(?<from>.+?)\s+(en|a|to|in)\s+(?<to>[\p{L}°]+)$", RegexOptions.IgnoreCase);
    static readonly Regex Amount = new(@"(?<n>\d+(?:[.,]\d+)?)\s*(?<u>[\p{L}°]+)", RegexOptions.IgnoreCase);

    // null = no se entendio (no se muestra nada)
    public static string? Evaluate(string input)
    {
        var text = input.Trim();
        if (text.Length == 0) return null;
        try
        {
            return Temperature(text) ?? Quantity(text) ?? Math(text);
        }
        catch { return null; }
    }

    // 30 c en f / 86 f en c
    static string? Temperature(string text)
    {
        var m = Regex.Match(text, @"^(-?\d+(?:[.,]\d+)?)\s*°?\s*([cf])\w*\s+(en|a|to|in)\s+°?([cf])\w*$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var v = Num(m.Groups[1].Value);
        var from = char.ToLowerInvariant(m.Groups[2].Value[0]);
        var to = char.ToLowerInvariant(m.Groups[4].Value[0]);
        var r = from == to ? v : from == 'c' ? v * 9 / 5 + 32 : (v - 32) * 5 / 9;
        return $"{Fmt(r)} °{char.ToUpperInvariant(to)}";
    }

    // 3 h 20 min (en minutos) / 5 km en millas
    static string? Quantity(string text)
    {
        string? target = null;
        var conv = Convert.Match(text);
        var body = text;
        if (conv.Success && Units.ContainsKey(conv.Groups["to"].Value))
        {
            target = conv.Groups["to"].Value;
            body = conv.Groups["from"].Value;
        }

        // todo el texto debe ser cantidades con unidad
        var parts = Amount.Matches(body);
        if (parts.Count == 0 || Amount.Replace(body, "").Trim().Length > 0) return null;

        string? kind = null;
        double total = 0;
        foreach (Match p in parts)
        {
            if (!Units.TryGetValue(p.Groups["u"].Value, out var u)) return null;
            if (kind != null && kind != u.Kind) return null;
            kind = u.Kind;
            total += Num(p.Groups["n"].Value) * u.Factor;
        }

        if (target != null)
        {
            var t = Units[target];
            if (t.Kind != kind) return null;
            return $"{Fmt(total / t.Factor)} {target}";
        }

        // sin destino: los tiempos se acomodan en h y min
        if (kind == "t") return Duration(total);
        return parts.Count > 1 ? $"{Fmt(total / Units[parts[0].Groups["u"].Value].Factor)} {parts[0].Groups["u"].Value}" : null;
    }

    static string Duration(double seconds)
    {
        var ts = TimeSpan.FromSeconds(seconds);
        var bits = new List<string>();
        if (ts.Days > 0) bits.Add($"{ts.Days} d");
        if (ts.Hours > 0) bits.Add($"{ts.Hours} h");
        if (ts.Minutes > 0) bits.Add($"{ts.Minutes} min");
        if (ts.Seconds > 0) bits.Add($"{ts.Seconds} s");
        return bits.Count == 0 ? "0 min" : string.Join(" ", bits) + $" · {Fmt(seconds / 60)} min";
    }

    // operaciones normales con + - * / ^ %, parentesis y "16% de 125"
    static string? Math(string text)
    {
        var expr = text.ToLowerInvariant()
            .Replace("×", "*").Replace("x", "*").Replace("÷", "/").Replace(",", "");
        expr = Regex.Replace(expr, @"%\s*de\s*", "%*");
        // solo numeros y operadores; si no, no es una cuenta
        if (!Regex.IsMatch(expr, @"^[\d\s.+\-*/^%()]+$") || !Regex.IsMatch(expr, @"\d")) return null;
        // un numero solo no es cuenta
        if (Regex.IsMatch(expr.Trim(), @"^\d+(\.\d+)?$")) return null;

        // "100 - 15%" como en las calculadoras: 85, no 99.85
        var pct = Regex.Match(expr, @"^(?<l>.+?)\s*(?<op>[+\-])\s*(?<p>\d+(\.\d+)?)\s*%$");
        if (pct.Success)
        {
            var left = new Parser(pct.Groups["l"].Value).Parse();
            var delta = left * double.Parse(pct.Groups["p"].Value, Inv) / 100;
            return Fmt(pct.Groups["op"].Value == "+" ? left + delta : left - delta);
        }

        var p = new Parser(expr);
        var v = p.Parse();
        return double.IsFinite(v) ? Fmt(v) : null;
    }

    static double Num(string s) => double.Parse(s.Replace(',', '.'), Inv);

    static string Fmt(double v)
    {
        v = System.Math.Round(v, 8);
        return v.ToString(System.Math.Abs(v) >= 1000 ? "#,0.########" : "0.########", Inv);
    }

    // descenso recursivo: suma > producto > potencia > unario > numero
    sealed class Parser
    {
        readonly string _s;
        int _i;

        public Parser(string s) => _s = s.Replace(" ", "");

        public double Parse()
        {
            var v = Sum();
            if (_i != _s.Length) throw new FormatException();
            return v;
        }

        double Sum()
        {
            var v = Product();
            while (_i < _s.Length && _s[_i] is '+' or '-')
            {
                var op = _s[_i++];
                var r = Product();
                v = op == '+' ? v + r : v - r;
            }
            return v;
        }

        double Product()
        {
            var v = Power();
            while (_i < _s.Length && _s[_i] is '*' or '/')
            {
                var op = _s[_i++];
                var r = Power();
                v = op == '*' ? v * r : v / r;
            }
            return v;
        }

        double Power()
        {
            var b = Unary();
            if (_i < _s.Length && _s[_i] == '^')
            {
                _i++;
                return System.Math.Pow(b, Power());
            }
            return b;
        }

        double Unary()
        {
            if (_i < _s.Length && _s[_i] == '-') { _i++; return -Unary(); }
            if (_i < _s.Length && _s[_i] == '+') { _i++; return Unary(); }
            var v = Atom();
            // 16% = 0.16
            while (_i < _s.Length && _s[_i] == '%') { _i++; v /= 100; }
            return v;
        }

        double Atom()
        {
            if (_i < _s.Length && _s[_i] == '(')
            {
                _i++;
                var v = Sum();
                if (_i >= _s.Length || _s[_i] != ')') throw new FormatException();
                _i++;
                return v;
            }
            var start = _i;
            while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.')) _i++;
            if (start == _i) throw new FormatException();
            return double.Parse(_s[start.._i], Inv);
        }
    }
}

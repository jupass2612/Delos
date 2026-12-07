using Delos.Services;
using Xunit;

namespace Delos.Tests;

public class PasswordTests
{
    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(32)]
    public void LargoCorrecto(int n) => Assert.Equal(n, PasswordGenerator.Generate(new(n)).Length);

    [Fact]
    public void TraeDeCadaTipo()
    {
        for (var i = 0; i < 200; i++)
        {
            var p = PasswordGenerator.Generate(new(16, Symbols: true));
            Assert.Contains(p, char.IsUpper);
            Assert.Contains(p, char.IsLower);
            Assert.Contains(p, char.IsDigit);
            Assert.Contains(p, c => !char.IsLetterOrDigit(c));
        }
    }

    [Fact]
    public void SinSimbolosSiSeApagan()
    {
        for (var i = 0; i < 200; i++)
            Assert.All(PasswordGenerator.Generate(new(24, Symbols: false)), c => Assert.True(char.IsLetterOrDigit(c)));
    }

    [Fact]
    public void SinParecidos()
    {
        for (var i = 0; i < 200; i++)
            Assert.DoesNotContain(PasswordGenerator.Generate(new(32, AvoidAmbiguous: true)), c => "0O1lI|".Contains(c));
    }

    [Fact]
    public void NoSeRepiten()
    {
        var seen = new HashSet<string>();
        for (var i = 0; i < 2000; i++) Assert.True(seen.Add(PasswordGenerator.Generate(new(20))));
    }

    [Fact]
    public void SegurasDeFabrica()
    {
        // 20 caracteres con simbolos y sin parecidos: mas de 100 bits
        var bits = PasswordGenerator.Bits(new());
        Assert.True(bits >= 100, $"{bits} bits");
        Assert.Equal("muy segura", PasswordGenerator.Strength(bits));
    }
}

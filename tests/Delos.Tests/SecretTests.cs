using Delos.Services;
using Xunit;

namespace Delos.Tests;

public class SecretTests
{
    [Theory]
    [InlineData("github_pat_11ABCDEFG0123456789_abcdefghijklmnopqrstuvwxyz")]
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("sk-proj-abcdefghijklmnopqrstuvwxyz")]
    [InlineData("AKIAABCDEFGHIJKLMNOP")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.abc123")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIB...")]
    [InlineData("Xk9pQ2rT7vW3yZ1aB4cD6eF8gH0jL5mN")]
    public void Oculta(string text) => Assert.True(SecretDetector.LooksSecret(text));

    [Theory]
    [InlineData("Hola, nos vemos a las 5")]
    [InlineData("https://github.com/jupass2612/Delos/actions/runs/12345")]
    [InlineData("C:\\Users\\solisj\\Downloads\\reporte.xlsx")]
    // numeros de serie: mayusculas y numeros, sin minusculas
    [InlineData("SNABC1234567890XYZ12345678")]
    [InlineData("SELECT * FROM LOT_HISTORY WHERE SERIAL = 'A1'")]
    public void NoOculta(string text) => Assert.False(SecretDetector.LooksSecret(text));
}

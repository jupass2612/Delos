using Delos.Services;
using Xunit;

namespace Delos.Tests;

public class CalcTests
{
    [Theory]
    [InlineData("125*1.16", "145")]
    [InlineData("16% de 125", "20")]
    [InlineData("100 - 15%", "85")]
    [InlineData("100 + 10%", "110")]
    [InlineData("2^10/(4-2)", "512")]
    [InlineData("-3+2", "-1")]
    [InlineData("1000*1500", "1,500,000")]
    [InlineData("3 h 20 min en minutos", "200 minutos")]
    [InlineData("5 km en millas", "3.10685596 millas")]
    [InlineData("30 c en f", "86 °F")]
    [InlineData("10 gb en mb", "10,240 mb")]
    public void Calcula(string input, string expected) => Assert.Equal(expected, QuickCalc.Evaluate(input));

    [Theory]
    [InlineData("hola")]
    [InlineData("42")]
    [InlineData("")]
    [InlineData("5 km en litros")]
    public void NoEsCuenta(string input) => Assert.Null(QuickCalc.Evaluate(input));
}

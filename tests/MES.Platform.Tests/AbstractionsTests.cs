using MES.Platform.Abstractions;
using Xunit;

public class AbstractionsTests
{
    [Fact]
    public void LoadParam_Defaults_UnitSn_Empty()
    {
        var p = new LoadParam();
        Assert.Equal("", p.UnitSN);
    }
}
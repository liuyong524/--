using MES.Platform.Scripts;
using Xunit;

namespace MES.Platform.Tests;

public class ScriptLoaderTests
{
    [Fact]
    public void Scan_EmptyDir_Returns_Zero_Types()
    {
        var loader = new ScriptLoader();
        var found = loader.ScanForStnTypes("c:/definitely-not-exist");
        Assert.Empty(found);
    }
}
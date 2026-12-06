using MES.Platform.Abstractions;
using MES.Platform.Devices;
using Xunit;

public class SimulatedPlcDeviceTests
{
    [Fact]
    public async Task ReadBarcode_AfterEnqueue_SameValue()
    {
        var dev = new SimulatedPlcDevice();
        dev.EnqueueLoad(new LoadParam { UnitSN = "Fan-0001" });
        var p = await dev.ReadLoadAsync();
        Assert.Equal("Fan-0001", p.UnitSN);
    }
}
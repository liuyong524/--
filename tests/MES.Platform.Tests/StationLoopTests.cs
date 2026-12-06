using MES.Platform.Abstractions;
using MES.Platform.Devices;
using MES.Platform.Hosting;
using Xunit;

public class StationLoopTests
{
    [Fact]
    public async Task Tick_EmptyLoad_NoThrow()
    {
        var dev = new SimulatedPlcDevice();
        LoadParam? captured = null;
        var loop = new StationLoop(p => { captured = p; return Task.CompletedTask; });
        await loop.TickAsync(dev);
        Assert.NotNull(loop);
    }

    [Fact]
    public async Task Tick_EnqueuedLoad_InvokesCallback()
    {
        var dev = new SimulatedPlcDevice();
        dev.EnqueueLoad(new LoadParam { UnitSN = "Fan-0001" });
        LoadParam? captured = null;
        var loop = new StationLoop(p => { captured = p; return Task.CompletedTask; });
        await loop.TickAsync(dev);
        Assert.NotNull(captured);
        Assert.Equal("Fan-0001", captured.UnitSN);
    }

    [Fact]
    public async Task Tick_AllThree_Stages_DispatchToCallbacks()
    {
        var dev = new SimulatedPlcDevice();
        dev.EnqueueLoad(new LoadParam { UnitSN = "Fan-L" });
        dev.EnqueueAssemble(new AssembleParam { UnitSN = "Fan-A" });
        dev.EnqueueUnload(new UnloadParam { UnitSN = "Fan-U", IsOk = true });

        LoadParam? load = null;
        AssembleParam? assemble = null;
        UnloadParam? unload = null;
        var loop = new StationLoop(
            p => { load = p; return Task.CompletedTask; },
            p => { assemble = p; return Task.CompletedTask; },
            p => { unload = p; return Task.CompletedTask; });

        await loop.TickAsync(dev);

        Assert.NotNull(load);
        Assert.NotNull(assemble);
        Assert.NotNull(unload);
        Assert.Equal("Fan-L", load!.UnitSN);
        Assert.Equal("Fan-A", assemble!.UnitSN);
        Assert.Equal("Fan-U", unload!.UnitSN);
    }

    [Fact]
    public async Task Tick_SingleCallback_IgnoresAssembleAndUnload()
    {
        var dev = new SimulatedPlcDevice();
        dev.EnqueueAssemble(new AssembleParam { UnitSN = "Fan-A" });
        dev.EnqueueUnload(new UnloadParam { UnitSN = "Fan-U" });
        int loadCalls = 0;
        var loop = new StationLoop(p => { loadCalls++; return Task.CompletedTask; });
        await loop.TickAsync(dev);
        Assert.Equal(0, loadCalls); // 无 Load 队列，不触发 Load 回调且不抛异常
    }
}
using MES.Platform.Abstractions;
using MES.Platform.Devices;

namespace MES.Platform.Hosting;

public class StationLoop
{
    private readonly Func<LoadParam, Task> _onLoad;
    private readonly Func<AssembleParam, Task> _onAssemble;
    private readonly Func<UnloadParam, Task> _onUnload;

    /// <summary>
    /// 构造：按 Load → Assemble → Unload 顺序分发给三组回调。
    /// NextStep 为"任何时间按条码查询下一站/机型"的独立查询，不走工站循环分发。
    /// </summary>
    public StationLoop(Func<LoadParam, Task> onLoad, Func<AssembleParam, Task>? onAssemble = null, Func<UnloadParam, Task>? onUnload = null)
    {
        _onLoad = onLoad ?? (_ => Task.CompletedTask);
        _onAssemble = onAssemble ?? (_ => Task.CompletedTask);
        _onUnload = onUnload ?? (_ => Task.CompletedTask);
    }

    public async Task TickAsync(IPlcDevice device)
    {
        var load = await device.ReadLoadAsync();
        if (!string.IsNullOrEmpty(load.UnitSN))
            await _onLoad(load);

        var assemble = await device.ReadAssembleAsync();
        if (!string.IsNullOrEmpty(assemble.UnitSN))
            await _onAssemble(assemble);

        var unload = await device.ReadUnloadAsync();
        if (!string.IsNullOrEmpty(unload.UnitSN))
            await _onUnload(unload);
    }
}
using MES.Platform.Abstractions;
using System.Collections.Concurrent;

namespace MES.Platform.Devices;

public class SimulatedPlcDevice : IPlcDevice
{
    private readonly ConcurrentQueue<LoadParam> _loads = new();
    private readonly ConcurrentQueue<AssembleParam> _assembles = new();
    private readonly ConcurrentQueue<UnloadParam> _unloads = new();

    public bool Connected { get; private set; }

    public Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        Connected = true;
        return Task.FromResult(true);
    }

    public void EnqueueLoad(LoadParam p) => _loads.Enqueue(p);
    public void EnqueueAssemble(AssembleParam p) => _assembles.Enqueue(p);
    public void EnqueueUnload(UnloadParam p) => _unloads.Enqueue(p);

    public Task<LoadParam> ReadLoadAsync()
    {
        return Task.FromResult(_loads.TryDequeue(out var p) ? p : new LoadParam());
    }

    public Task<AssembleParam> ReadAssembleAsync()
    {
        return Task.FromResult(_assembles.TryDequeue(out var p) ? p : new AssembleParam());
    }

    public Task<UnloadParam> ReadUnloadAsync()
    {
        return Task.FromResult(_unloads.TryDequeue(out var p) ? p : new UnloadParam());
    }

    public void Dispose()
    {
    }
}
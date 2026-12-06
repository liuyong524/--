using MES.Platform.Abstractions;

namespace MES.Platform.Devices;

public interface IPlcDevice : IDisposable
{
    Task<bool> ConnectAsync(CancellationToken ct = default);
    Task<LoadParam> ReadLoadAsync();
    Task<AssembleParam> ReadAssembleAsync();
    Task<UnloadParam> ReadUnloadAsync();
}
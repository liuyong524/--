namespace MES.EdgeGateway.Plc;

/// <summary>
/// PLC 读写抽象：模拟 PLC 与后续汇川 EIP 驱动都实现该接口。
/// </summary>
public interface IPlcClient
{
    bool IsConnected { get; }
    string Protocol { get; }

    Task ConnectAsync(CancellationToken cancellationToken);
    Task<string> ReadTagAsync(string name, CancellationToken cancellationToken);
    Task WriteTagAsync(string name, string value, CancellationToken cancellationToken);

    /// <summary>当前标签快照，供本地状态页显示。</summary>
    IReadOnlyDictionary<string, string> Snapshot();
}

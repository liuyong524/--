namespace MES.EdgeGateway.Plc;

/// <summary>PLC 触发运行状态快照，供本地状态页展示。</summary>
public record PlcRuntimeSnapshot(
    bool Connected,
    string Protocol,
    string State,
    string LastTrigger,
    string LastResult,
    string LastMessage,
    DateTime? LastAt,
    int OkCount,
    int NgCount,
    int ErrorCount);

/// <summary>线程安全的 PLC 运行状态。</summary>
public class PlcRuntimeState
{
    private readonly object _lock = new();
    private bool _connected;
    private string _protocol = "";
    private string _state = "未启动";
    private string _lastTrigger = "";
    private string _lastResult = "";
    private string _lastMessage = "";
    private DateTime? _lastAt;
    private int _okCount;
    private int _ngCount;
    private int _errorCount;

    public void SetConnected(bool connected, string protocol)
    {
        lock (_lock)
        {
            _connected = connected;
            if (!string.IsNullOrEmpty(protocol)) _protocol = protocol;
            _state = connected ? "已连接" : "未连接";
        }
    }

    public void SetState(string state)
    {
        lock (_lock) _state = state;
    }

    public void RecordTrigger(string trigger, bool ok, string message)
    {
        lock (_lock)
        {
            _lastTrigger = trigger;
            _lastResult = ok ? "OK" : "NG";
            _lastMessage = message;
            _lastAt = DateTime.Now;
            if (ok) _okCount++;
            else _ngCount++;
            _state = "等待复位";
        }
    }

    public void RecordError(string trigger, string message)
    {
        lock (_lock)
        {
            _lastTrigger = trigger;
            _lastResult = "ERROR";
            _lastMessage = message;
            _lastAt = DateTime.Now;
            _errorCount++;
            _state = "等待复位";
        }
    }

    public PlcRuntimeSnapshot Snapshot()
    {
        lock (_lock)
        {
            return new PlcRuntimeSnapshot(
                _connected, _protocol, _state, _lastTrigger, _lastResult,
                _lastMessage, _lastAt, _okCount, _ngCount, _errorCount);
        }
    }
}

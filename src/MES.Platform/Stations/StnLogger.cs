using System.Collections.Concurrent;

namespace MES.Platform.Stations;

public enum StnLogLevel
{
    Success,
    Warning,
    Error
}

public record StnLogRecord(string StationNo, string UnitSN, StnLogLevel Level, string Message, DateTime At);

/// <summary>站点事件日志：分级记录站点处理中的业务事件（与原 ACC StnEventLog 对齐）。</summary>
public interface IStnLogger
{
    void Log(string stationNo, string unitSn, StnLogLevel level, string message);
    IReadOnlyList<StnLogRecord> GetRecent(int take);
}

/// <summary>内存实现的站点日志，保留最近 200 条，供监控/调试读取。</summary>
public class StnLogger : IStnLogger
{
    private readonly ConcurrentQueue<StnLogRecord> _logs = new();
    private const int Max = 200;

    public void Log(string stationNo, string unitSn, StnLogLevel level, string message)
    {
        _logs.Enqueue(new StnLogRecord(stationNo, unitSn, level, message, DateTime.Now));
        while (_logs.Count > Max && _logs.TryDequeue(out _)) { }
    }

    public IReadOnlyList<StnLogRecord> GetRecent(int take)
        => _logs.Reverse().Take(take).ToList();
}
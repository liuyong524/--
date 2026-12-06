using System.Collections.Concurrent;

namespace MES.Server;

/// <summary>MES 自动循环最近一次执行结果的共享运行时状态（进程内少量数据，线程安全）。</summary>
public record MesRunRecord(string UnitSN, string StationNo, int Result, bool Saved, DateTime At);

public class MesRunState
{
    private readonly ConcurrentQueue<MesRunRecord> _records = new();
    private const int MaxRecords = 50;

    public void Add(MesRunRecord record)
    {
        _records.Enqueue(record);
        while (_records.Count > MaxRecords)
            _records.TryDequeue(out _);
    }

    public List<MesRunRecord> GetRecent(int take)
        => _records.Reverse().Take(take).ToList();
}
using System.Collections.Concurrent;

namespace MES.Platform.Line;

/// <summary>
/// 工站运行时统计（进程内共享，供 Monitor 页面实时展示；后台循环线程写、API 线程读，线程安全）。
/// 对齐原 ACC ACCStation 的 okcount/notokcount/lastloadunit/lastunloadunit/CurrUnits/WIPUnits 概念。
/// </summary>
public class StationRuntimeStat
{
    private int _okCount;
    private int _nokCount;
    private ConcurrentQueue<string> _currUnits = new();
    private readonly ConcurrentQueue<string> _wipUnits = new();

    /// <summary>当前机型（PartNo）。</summary>
    public string PartNo { get; set; } = "";

    /// <summary>最近上料工件条码。</summary>
    public string LastLoadUnit { get; set; } = "";

    /// <summary>最近下料工件条码。</summary>
    public string LastUnloadUnit { get; set; } = "";

    public int OkCount => Volatile.Read(ref _okCount);
    public int NokCount => Volatile.Read(ref _nokCount);

    /// <summary>上料成功：记录在站单元并更新机型/最近上料条码。</summary>
    public void OnLoad(string unitSn, string partNo)
    {
        PartNo = partNo;
        LastLoadUnit = unitSn;
        _currUnits.Enqueue(unitSn);
        while (_currUnits.Count > 20) _currUnits.TryDequeue(out _);
    }

    /// <summary>下料完成：按 OK/NOK 累计并记录在站 WIP 历史；下料后单元离开本工站（被下工序消费），从当前 WIP 移除，数量减一。</summary>
    public void OnUnload(string unitSn, bool isOk)
    {
        LastUnloadUnit = unitSn;
        if (isOk) Interlocked.Increment(ref _okCount);
        else Interlocked.Increment(ref _nokCount);
        // 下料后单元被下工序消费，不再占用本工站当前 WIP：重建队列剔除该条码
        var kept = new ConcurrentQueue<string>();
        while (_currUnits.TryDequeue(out var u))
        {
            if (u != unitSn) kept.Enqueue(u);
        }
        _currUnits = kept;
        _wipUnits.Enqueue(unitSn);
        while (_wipUnits.Count > 200) _wipUnits.TryDequeue(out _);
    }

    public IReadOnlyList<string> CurrUnits => _currUnits.ToArray();
    public IReadOnlyList<string> WipUnits => _wipUnits.ToArray();
}
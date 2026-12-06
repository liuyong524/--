namespace MES.Platform.Data;

public class WipUnit
{
    public long Id { get; set; }
    public string UnitSN { get; set; } = "";
    public string PartNo { get; set; } = "";
    /// <summary>在站位置（当前上料的工站号，非空=在产线中；下料 OK 后清空）。</summary>
    public string CurrentOp { get; set; } = "";
    public int Status { get; set; }
    public DateTime? LastLoadTime { get; set; }
    public DateTime? LastUnloadTime { get; set; }
    /// <summary>最近一次 Unload OK 的工序(OP)：路由进度标记，决定下次允许上料的工序。</summary>
    public string LastUnloadOp { get; set; } = "";

    public List<UnitId> UnitIds { get; set; } = new();
}
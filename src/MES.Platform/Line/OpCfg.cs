namespace MES.Platform.Line;

/// <summary>
/// 工序(OP)定义：一条产线按 Sequence 有序排列的工序，工站挂载在工序下。
/// 对齐原 ACC acc_lineop_cfg（line + op + description + sequence）。
/// </summary>
public class OpCfg
{
    public string Line { get; set; } = "";
    public string Op { get; set; } = "";
    public string Description { get; set; } = "";
    public int Sequence { get; set; }
}

/// <summary>
/// 机型工艺路线：机型(PartNo) 关联工艺路线名(RouteName) 与有序工序序列。
/// 对齐原 ACC acc_line_partno_cfg.routename 机制。
/// </summary>
public class PartRoute
{
    public string Line { get; set; } = "";
    public string PartNo { get; set; } = "";
    public string RouteName { get; set; } = "";
    public List<string> Ops { get; set; } = new();
}
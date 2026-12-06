namespace MES.Platform.Data;

/// <summary>
/// 工序(OP)持久化配置：一条产线按 Sequence 有序排列的工序。
/// 对齐原 ACC acc_lineop_cfg（line + op + description + sequence）。
/// </summary>
public class OpCfgEntity
{
    public long Id { get; set; }
    public string Line { get; set; } = "";
    public string Op { get; set; } = "";
    public string Description { get; set; } = "";
    public int Sequence { get; set; }
}

/// <summary>
/// 工站挂载工序持久化配置：工站归属到具体工序，用于工艺路由定位。
/// 对齐原 ACC acc_line_stn_cfg（line + stn + op）。
/// </summary>
public class StationOpCfg
{
    public long Id { get; set; }
    public string Line { get; set; } = "";
    public string StationNo { get; set; } = "";
    public string Op { get; set; } = "";
}

/// <summary>
/// 机型工艺路线持久化配置：机型(PartNo) 关联工艺路线名(RouteName)。
/// 对齐原 ACC acc_line_partno_cfg（line + partno + routename + status）。
/// </summary>
public class PartRouteCfg
{
    public long Id { get; set; }
    public string Line { get; set; } = "";
    public string PartNo { get; set; } = "";
    public string RouteName { get; set; } = "";
    public string Rev { get; set; } = "";
    /// <summary>路由启用状态：0 停用；非 0 启用。</summary>
    public int Status { get; set; } = 1;
}

/// <summary>
/// 工艺路线(定义)持久化配置：产线下的路线名与版本。
/// 对齐原 ACC acc_routing_cfg（line + routename + rev）。
/// </summary>
public class LineRoutingCfg
{
    public long Id { get; set; }
    public string Line { get; set; } = "";
    public string RouteName { get; set; } = "";
    public string Rev { get; set; } = "";
}

/// <summary>
/// 工艺路线步骤持久化配置：每个工序在路线中的前置/后置工序、状态与所属线体段。
/// PreOp/NextOp 按原 ACC 规则以 ";" 或 ":" 分隔多工序；PreOpState 与 PreOp 一一对应
/// （0=NotPass, 1=Pass, 2=N/A）。Status 枚举：0=Start, 1=WIP, 2=LastOP, 3=Standalone, 4=InterFinish。
/// 对齐原 ACC acc_routingstep_cfg。
/// </summary>
public class RoutingStepCfg
{
    public long Id { get; set; }
    public string Line { get; set; } = "";
    public string RouteName { get; set; } = "";
    public string Rev { get; set; } = "";
    public string Op { get; set; } = "";
    public string PreOp { get; set; } = "";
    public string PreOpState { get; set; } = "";
    public string NextOp { get; set; } = "";
    public string Description { get; set; } = "";
    public int Status { get; set; } = 1;
    public bool Enable { get; set; } = true;
    public string SegmentCode { get; set; } = "";
}

/// <summary>
/// 线体段持久化配置：产线切分的段，路由步骤可归属到段（用于分段路由/取放料校验）。
/// 对齐原 ACC acc_line_segment_cfg（segment_code + segment_name）。
/// </summary>
public class LineSegmentCfg
{
    public long Id { get; set; }
    public string Line { get; set; } = "";
    public string SegmentCode { get; set; } = "";
    public string SegmentName { get; set; } = "";
}
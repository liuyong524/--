namespace MES.Platform.Line;

/// <summary>
/// 工艺路线(定义)：产线下的路线名与版本，包含按序排列的路由步骤。
/// 对齐原 ACC acc_routing_cfg + acc_routingstep_cfg。
/// </summary>
public class LineRouting
{
    public string Line { get; set; } = "";
    public string RouteName { get; set; } = "";
    public string Rev { get; set; } = "";
    public List<RoutingStep> Steps { get; set; } = new();

    /// <summary>路线包含的工序(OP)有序序列。</summary>
    public List<string> Ops => Steps.Select(s => s.Op).ToList();
}

/// <summary>
/// 工艺路线步骤：每个工序在路线中的前置/后置工序、状态与所属线体段。
/// PreOp/NextOp 为解析后的工序列表（原 ACC 以 ";" 或 ":" 分隔）。
/// Status 枚举：0=Start, 1=WIP, 2=LastOP, 3=Standalone, 4=InterFinish。
/// </summary>
public class RoutingStep
{
    public string Op { get; set; } = "";
    public List<string> PreOp { get; set; } = new();
    public List<string> NextOp { get; set; } = new();
    public string Description { get; set; } = "";
    public int Status { get; set; } = 1;
    public bool Enable { get; set; } = true;
    public string SegmentCode { get; set; } = "";
}

/// <summary>
/// 线体段：产线切分的段，路由步骤可归属到段（用于分段路由/取放料校验）。
/// 对齐原 ACC acc_line_segment_cfg。
/// </summary>
public class LineSegment
{
    public string Line { get; set; } = "";
    public string SegmentCode { get; set; } = "";
    public string SegmentName { get; set; } = "";
}

/// <summary>路由配置解析辅助。</summary>
public static class RouteParse
{
    /// <summary>按原 ACC 规则以 ";" 或 ":" 分隔工序字符串，剔除空项。</summary>
    public static List<string> SplitOps(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return new List<string>();
        return s.Split(';', ':', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .ToList();
    }
}
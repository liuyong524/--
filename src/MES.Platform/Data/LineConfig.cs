namespace MES.Platform.Data;

/// <summary>
/// 产线持久化配置：产线基础信息。
/// 对齐原 ACC acc_line_cfg（line 唯一）。产线重启后从本表恢复。
/// </summary>
public class LineCfgEntity
{
    public long Id { get; set; }
    public string Line { get; set; } = "";
}

/// <summary>
/// 工站(工位)持久化配置：产线下工站及其脚本类型与启停状态。
/// 对齐原 ACC acc_line_stn_cfg（line + stn + script + running）；
/// 挂载工序 OP 由 StationOpCfg 单独管理。工站重启后从本表恢复。
/// </summary>
public class StationCfgEntity
{
    public long Id { get; set; }
    public string Line { get; set; } = "";
    public string StationNo { get; set; } = "";
    /// <summary>脚本类型全名；空表示平台内置默认脚本(DefaultStnProcess)。</summary>
    public string ScriptTypeFullName { get; set; } = "";
    /// <summary>启停状态：重启后按此恢复 Running。</summary>
    public bool Running { get; set; } = true;
}

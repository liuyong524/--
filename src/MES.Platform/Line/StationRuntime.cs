using System;

namespace MES.Platform.Line;

public class StationRuntime
{
    public string Line { get; set; } = "";
    public string StationNo { get; set; } = "";
    public Type ScriptType { get; set; } = null!;
    public bool Running { get; set; }

    /// <summary>所属工序(OP)：用于工艺路由，未挂载时为空。</summary>
    public string Op { get; set; } = "";
}
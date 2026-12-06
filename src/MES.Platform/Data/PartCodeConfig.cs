namespace MES.Platform.Data;

/// <summary>机型条码定义类型常量：产品主码 / 托盘码 / 零件码。</summary>
public static class PartCodeTypes
{
    public const string Main = "Main";
    public const string Pallet = "Pallet";
    public const string Part = "Part";
}

/// <summary>
/// 机型条码定义持久化配置：一个机型(PartNo)下定义产品主码、可选托盘码与多条可选零件码。
/// Pattern 为条码匹配正则，供 Load/Assemble 与托盘绑定校验使用。
/// </summary>
public class PartCodeCfg
{
    public long Id { get; set; }
    public string Line { get; set; } = "";
    public string PartNo { get; set; } = "";
    /// <summary>条码类型：Main=产品主码，Pallet=托盘码，Part=零件码。</summary>
    public string CodeType { get; set; } = PartCodeTypes.Main;
    /// <summary>显示名称：主码/托盘码使用固定名称，零件码为用户自定义名称。</summary>
    public string Name { get; set; } = "";
    /// <summary>条码匹配正则表达式；为空表示不校验。</summary>
    public string Pattern { get; set; } = "";
    /// <summary>是否必填：零件码可标记必填，装配时校验其存在。</summary>
    public bool Required { get; set; }
    /// <summary>同类型下的显示与校验顺序。</summary>
    public int Sequence { get; set; }
}

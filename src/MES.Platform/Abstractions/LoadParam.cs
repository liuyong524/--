using MES.Platform.Data;

namespace MES.Platform.Abstractions;

public class LoadParam
{
    public string UnitSN { get; set; } = "";
    public List<string> ComponentSN { get; set; } = new();
    public string PartNo { get; set; } = "";
    public string PartTypeID { get; set; } = "";
    /// <summary>托盘码（可选）：由条码分类器识别或请求显式传入。</summary>
    public string PalletSN { get; set; } = "";
    /// <summary>原始主输入条码（未解析前），供脚本追溯。</summary>
    public string ScannedSN { get; set; } = "";
    /// <summary>主输入条码被识别出的类型（Main/Pallet/Part），供脚本参考。</summary>
    public string CodeType { get; set; } = "";
    /// <summary>条码分类结果；为 null 时脚本按原有逻辑解析。</summary>
    public BarCodePlan? Plan { get; set; }
    /// <summary>是否已由服务端完成条码识别；true 时脚本不再重复做托盘/子码解析。</summary>
    public bool IsPreResolved { get; set; }
}

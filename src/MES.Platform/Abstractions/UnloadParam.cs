using MES.Platform.Data;

namespace MES.Platform.Abstractions;

/// <summary>
/// 过程数据值：对齐原 ACC ACCDevice.ProcDataValue，Unload 时随工件保存的测试参数。
/// DataCfgName 为数据配置名，Value 为实测值，Low/UpLimit 为判定的上下限（Has* 标记是否启用）。
/// </summary>
public class ProcDataValue
{
    public string DataCfgName { get; set; } = "";
    public double Value { get; set; }
    public bool HasLowLimit { get; set; }
    public double LowLimit { get; set; }
    public bool HasUpLimit { get; set; }
    public double UpLimit { get; set; }
}

public class UnloadParam
{
    public string UnitSN { get; set; } = "";
    public List<string> ComponentSN { get; set; } = new();
    public string PartNo { get; set; } = "";
    public bool IsOk { get; set; }
    public uint StatusBits { get; set; }
    public uint FailureBits { get; set; }

    /// <summary>托盘码（可选）：Unload 时由脚本决定是否绑定/上载。</summary>
    public string PalletSN { get; set; } = "";
    /// <summary>是否要求主码已在本工站 Load OK；false 时允许直接 Unload。</summary>
    public bool RequireLoadOk { get; set; } = true;
    /// <summary>条码分类结果；为 null 时脚本按原有逻辑解析。</summary>
    public BarCodePlan? Plan { get; set; }
    /// <summary>是否已由服务端完成条码识别；true 时脚本不再重复做托盘/子码解析。</summary>
    public bool IsPreResolved { get; set; }

    /// <summary>过程数据：键为数据配置名，值为实测值与上下限（对齐原 ACC UnloadParam.N_Real）。</summary>
    public Dictionary<string, ProcDataValue> NReal { get; set; } = new();
}

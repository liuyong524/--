using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace MES.Platform.Stations;

/// <summary>
/// BOM 物料条目：定义某机型 Load/Unload 时应绑定的副条码/物料语义。
/// 对齐原 ACC BomItemCfg：IDPattern 为条码规则正则，供按条码反查物料条目。
/// </summary>
public class BomItemCfg
{
    /// <summary>物料语义名（如"风扇总成码"/"转子轴"），Load/Unload 绑定组件时作为 IdName 使用。</summary>
    public string IdName { get; set; } = "";

    /// <summary>物料编码标识（对齐原 BomItemCfg.BomId，用于报工 MaterialCode 映射）。</summary>
    public string? BomId { get; set; }

    /// <summary>条码规则正则表达式：匹配该物料条码格式；为空时不校验（任意条码均匹配）。</summary>
    public string? IDPattern { get; set; }

    /// <summary>物料编码（报工用，对齐原 BomItemCfg.ItemPartNo）。</summary>
    public string? ItemPartNo { get; set; }

    /// <summary>物料版本（报工用，对齐原 BomItemCfg.ItemRev）。</summary>
    public string? ItemRev { get; set; }

    /// <summary>单件用量（报工用，对齐原 BomItemCfg.QtyPer）。</summary>
    public double QtyPer { get; set; } = 1;

    /// <summary>本地描述/条码类型数字串（报工用，对齐原 BomItemCfg.DescLocal）。</summary>
    public string? DescLocal { get; set; }

    /// <summary>验证条码是否匹配本条目规则；IDPattern 为空视为全匹配。</summary>
    public bool IsMatch(string componentSn)
    {
        if (string.IsNullOrEmpty(componentSn)) return false;
        if (string.IsNullOrEmpty(IDPattern)) return true;
        try
        {
            return Regex.IsMatch(componentSn, IDPattern);
        }
        catch (ArgumentException)
        {
            // 非法正则按不匹配处理，避免中断主流程
            return false;
        }
    }
}

/// <summary>
/// 单个机型 BOM：按 PartTypeID 索引，PartNo 为显示型号名。
/// 对齐原 ACC BomCfg：支持按 IDName 查询条目、按条码规则(IDPattern)反查物料、按标签名读机型标签。
/// </summary>
public class BomCfg
{
    public string PartTypeID { get; set; } = "";
    public string PartNo { get; set; } = "";
    public List<BomItemCfg> Components { get; set; } = new();

    /// <summary>机型标签（对齐原 ACC PartTypeTagProcess 配置）：键为标签名（如 Name/Model/Number/PrintBarCodeLabel），值为标签值。</summary>
    public Dictionary<string, string> Tags { get; set; } = new();

    /// <summary>按物料语义名(IDName)查询 BOM 条目；未找到返回 null（对齐原 ACC BomCfg.GetBomItemCfgByIDName）。</summary>
    public BomItemCfg? GetBomItemCfgByIDName(string idName)
    {
        if (string.IsNullOrEmpty(idName)) return null;
        return Components.FirstOrDefault(c => c.IdName == idName);
    }

    /// <summary>按条码匹配 BOM 条目：用 IDPattern 正则顺序匹配，取最后一个命中项（对齐原 ACC 报工/绑码的取法）。</summary>
    public BomItemCfg? GetBomItemByBarcode(string componentSn)
    {
        if (string.IsNullOrEmpty(componentSn)) return null;
        return Components.LastOrDefault(c => c.IsMatch(componentSn));
    }

    /// <summary>读机型标签值；未找到返回 null（对齐原 ACC PartTypeTagProcess.GetPartTypeTagValue）。</summary>
    public string? GetTagValue(string tagName)
    {
        if (string.IsNullOrEmpty(tagName)) return null;
        return Tags.TryGetValue(tagName, out var v) ? v : null;
    }
}

/// <summary>
/// BOM 配置库（进程级单例）：脚本库经 IServerInit.Init 注册默认机型，站点脚本只读查询。
/// 与原 ACC 的 BomCfgByID 语义对齐，PartTypeID 用 string 与新 MES 参数模型一致。
/// </summary>
public class BomConfig
{
    public static BomConfig Instance { get; } = new();

    private readonly ConcurrentDictionary<string, BomCfg> _byId = new();

    public void Register(BomCfg cfg) => _byId[cfg.PartTypeID] = cfg;

    public BomCfg? Get(string partTypeId)
        => string.IsNullOrEmpty(partTypeId) ? null : _byId.TryGetValue(partTypeId, out var c) ? c : null;

    public bool Contains(string partTypeId) => Get(partTypeId) != null;

    public IReadOnlyCollection<BomCfg> All => _byId.Values.ToArray();
}
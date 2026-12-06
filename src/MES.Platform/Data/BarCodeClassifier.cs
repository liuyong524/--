namespace MES.Platform.Data;

/// <summary>条码自动识别结果类型。</summary>
public enum BarCodeKind
{
    Unknown,
    Main,
    Pallet,
    Part,
    Ambiguous
}

/// <summary>单个扫描码的分类结果。</summary>
public sealed record ScannedCode(string Code, BarCodeKind Kind, string PartName, int Sequence);

/// <summary>
/// 一次 Load/Unload 的条码识别计划：主码、托盘码、零件码与辅助码。
/// MainSN 为解析后的产品主码；PalletSN 为原始托盘码；ComponentCodes 为除主码外的全部扫描码。
/// </summary>
public sealed class BarCodePlan
{
    public bool Ok { get; set; } = true;
    public string Error { get; set; } = "";
    public string MainSN { get; set; } = "";
    public string PalletSN { get; set; } = "";
    /// <summary>是否使用了机型码定义进行识别；false 表示走旧语义回退。</summary>
    public bool UsedDefinitions { get; set; }
    public List<ScannedCode> Parts { get; set; } = new();
    public List<ScannedCode> Auxiliary { get; set; } = new();
    public List<string> ComponentCodes { get; set; } = new();
    public List<string> Duplicates { get; set; } = new();
    public List<string> Warnings { get; set; } = new();

    public static BarCodePlan Fail(string error) => new() { Ok = false, Error = error };
}

/// <summary>
/// 条码自动识别器：按机型码定义把扫描码识别为主码、托盘码、零件码或辅助码。
/// 托盘码会通过 PalletBindings 解析为已装载的工件主码；识别过程不写入任何绑定数据。
/// </summary>
public class BarCodeClassifier
{
    private readonly PartCodeService _codes;
    private readonly IPalletRepository _pallet;

    public BarCodeClassifier(PartCodeService codes, IPalletRepository pallet)
    {
        _codes = codes;
        _pallet = pallet;
    }

    /// <summary>
    /// 识别一次上料/下料涉及的扫描码。primary 与 pallet 为界面上的主输入和托盘输入，
    /// components 为零件码/副码；系统不依赖字段名，按机型码定义重新分类。
    /// </summary>
    public async Task<BarCodePlan> ClassifyAsync(
        string line,
        string partNo,
        string? primary,
        string? pallet,
        IEnumerable<string>? components)
    {
        var defs = await _codes.GetAsync(line, partNo);
        var input = new List<string>();
        var duplicates = new List<string>();
        AddDistinct(input, primary, duplicates);
        AddDistinct(input, pallet, duplicates);
        if (components is not null)
        {
            foreach (var c in components) AddDistinct(input, c, duplicates);
        }

        if (defs.Count == 0)
        {
            // 未配置机型码定义：保持旧语义，主码/托盘码由请求字段直接决定
            var fallback = new BarCodePlan
            {
                UsedDefinitions = false,
                MainSN = (primary ?? "").Trim(),
                PalletSN = (pallet ?? "").Trim(),
                Duplicates = duplicates
            };
            var seq = 0;
            foreach (var c in components ?? Enumerable.Empty<string>())
            {
                var code = (c ?? "").Trim();
                if (code.Length == 0 || code == fallback.PalletSN) continue;
                fallback.Parts.Add(new ScannedCode(code, BarCodeKind.Part, "", seq++));
                fallback.ComponentCodes.Add(code);
            }
            return fallback;
        }

        var mainDef = defs.FirstOrDefault(x => x.CodeType == PartCodeTypes.Main);
        var palletDef = defs.FirstOrDefault(x => x.CodeType == PartCodeTypes.Pallet);
        var partDefs = defs.Where(x => x.CodeType == PartCodeTypes.Part).OrderBy(x => x.Sequence).ToList();

        var plan = new BarCodePlan { UsedDefinitions = true, Duplicates = duplicates };
        var mains = new List<string>();
        var pallets = new List<string>();

        foreach (var code in input)
        {
            var partHit = partDefs.FirstOrDefault(x => PartCodeService.Matches(x.Pattern, code));
            var isMain = mainDef is not null && PartCodeService.Matches(mainDef.Pattern, code);
            var isPallet = palletDef is not null && PartCodeService.Matches(palletDef.Pattern, code);

            var hits = (isMain ? 1 : 0) + (isPallet ? 1 : 0) + (partHit is not null ? 1 : 0);
            if (hits > 1)
                return BarCodePlan.Fail($"条码 {code} 同时命中多种码定义，无法自动识别，请检查机型码规则。");
            if (hits == 0)
            {
                plan.Auxiliary.Add(new ScannedCode(code, BarCodeKind.Unknown, "", 0));
                continue;
            }

            if (isMain) mains.Add(code);
            else if (isPallet) pallets.Add(code);
            else if (partHit is not null) plan.Parts.Add(new ScannedCode(code, BarCodeKind.Part, partHit.Name, partHit.Sequence));
        }

        if (mains.Count > 1)
            return BarCodePlan.Fail($"识别到多个产品主码：{string.Join(",", mains)}。");
        if (pallets.Count > 1)
            return BarCodePlan.Fail($"识别到多个托盘码：{string.Join(",", pallets)}。");

        plan.PalletSN = pallets.FirstOrDefault() ?? "";
        if (mains.Count == 1)
        {
            plan.MainSN = mains[0];
        }
        else if (pallets.Count == 1)
        {
            plan.MainSN = await _pallet.GetUnitSnAsync(line, plan.PalletSN) ?? "";
            if (string.IsNullOrEmpty(plan.MainSN))
                return BarCodePlan.Fail($"托盘码 {plan.PalletSN} 尚未绑定产品主码，无法上料。");
        }
        else
        {
            return BarCodePlan.Fail("未识别到产品主码，请检查扫描码与机型码定义。");
        }

        // 主码与托盘码同时存在时，校验托盘没有绑定到其他主码
        if (mains.Count == 1 && pallets.Count == 1)
        {
            var bound = await _pallet.GetUnitSnAsync(line, plan.PalletSN) ?? "";
            if (!string.IsNullOrEmpty(bound) && bound != plan.MainSN)
                return BarCodePlan.Fail($"托盘码 {plan.PalletSN} 已绑定其他主码 {bound}，不能绑定到 {plan.MainSN}。");
        }

        // 除主码外的全部扫描码都保留给脚本，便于处理跨线托盘等辅助码
        foreach (var code in input)
        {
            if (code != plan.MainSN) plan.ComponentCodes.Add(code);
        }

        return plan;
    }

    /// <summary>去重并记录重复扫描码。</summary>
    private static void AddDistinct(List<string> codes, string? value, List<string> duplicates)
    {
        var code = (value ?? "").Trim();
        if (code.Length == 0) return;
        if (codes.Contains(code))
        {
            if (!duplicates.Contains(code)) duplicates.Add(code);
            return;
        }
        codes.Add(code);
    }
}

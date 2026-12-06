using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace MES.Platform.Data;

/// <summary>条码校验结果：Ok=false 时 Error 为可直接展示的中文原因。</summary>
public record PartCodeCheckResult(bool Ok, string Error)
{
    public static readonly PartCodeCheckResult Success = new(true, "");
    public static PartCodeCheckResult Fail(string error) => new(false, error);
}

/// <summary>
/// 机型条码定义服务：读取并校验产品主码、托盘码与零件码。
/// 未配置码定义的机型不做任何拦截，保持原有流程兼容。
/// </summary>
public class PartCodeService
{
    private readonly MesDbContext _ctx;

    public PartCodeService(MesDbContext ctx)
    {
        _ctx = ctx;
    }

    /// <summary>读取某产线某机型的全部码定义（主码、托盘码、零件码）。</summary>
    public async Task<List<PartCodeCfg>> GetAsync(string line, string partNo)
    {
        if (string.IsNullOrWhiteSpace(line) || string.IsNullOrWhiteSpace(partNo))
            return new List<PartCodeCfg>();
        return await _ctx.PartCodeCfgs.AsNoTracking()
            .Where(x => x.Line == line && x.PartNo == partNo)
            .OrderBy(x => x.CodeType)
            .ThenBy(x => x.Sequence)
            .ToListAsync();
    }

    /// <summary>校验产品主码：仅当机型配置了主码规则时生效。</summary>
    public async Task<PartCodeCheckResult> ValidateMainAsync(string line, string partNo, string unitSn)
    {
        if (string.IsNullOrWhiteSpace(unitSn)) return PartCodeCheckResult.Success;
        var main = (await GetAsync(line, partNo)).FirstOrDefault(x => x.CodeType == PartCodeTypes.Main);
        if (main is null || string.IsNullOrWhiteSpace(main.Pattern)) return PartCodeCheckResult.Success;
        return Matches(main.Pattern, unitSn)
            ? PartCodeCheckResult.Success
            : PartCodeCheckResult.Fail($"产品主码 {unitSn} 不符合机型 {partNo} 的规则 {main.Pattern}。");
    }

    /// <summary>校验托盘码：托盘码为可选输入，仅当传入且机型配置了托盘码规则时生效。</summary>
    public async Task<PartCodeCheckResult> ValidatePalletAsync(string line, string partNo, string? palletSn)
    {
        if (string.IsNullOrWhiteSpace(palletSn)) return PartCodeCheckResult.Success;
        var pallet = (await GetAsync(line, partNo)).FirstOrDefault(x => x.CodeType == PartCodeTypes.Pallet);
        if (pallet is null || string.IsNullOrWhiteSpace(pallet.Pattern)) return PartCodeCheckResult.Success;
        return Matches(pallet.Pattern, palletSn)
            ? PartCodeCheckResult.Success
            : PartCodeCheckResult.Fail($"托盘码 {palletSn} 不符合机型 {partNo} 的规则 {pallet.Pattern}。");
    }

    /// <summary>
    /// 校验零件码：每个传入条码须匹配托盘码规则或任一零件码规则。
    /// enforceRequired=true 时还会检查必填零件码是否全部出现（装配阶段使用）。
    /// 机型未配置任何托盘码/零件码规则时不拦截。
    /// </summary>
    public async Task<PartCodeCheckResult> ValidateComponentsAsync(
        string line, string partNo, IEnumerable<string>? components, bool enforceRequired)
    {
        var list = (components ?? Enumerable.Empty<string>())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .ToList();
        if (list.Count == 0 && !enforceRequired) return PartCodeCheckResult.Success;

        var codes = await GetAsync(line, partNo);
        var parts = codes.Where(x => x.CodeType == PartCodeTypes.Part).ToList();
        var pallet = codes.FirstOrDefault(x => x.CodeType == PartCodeTypes.Pallet);
        if (parts.Count == 0 && pallet is null) return PartCodeCheckResult.Success;

        foreach (var sn in list)
        {
            if (pallet is not null && Matches(pallet.Pattern, sn)) continue;
            if (parts.Any(p => Matches(p.Pattern, sn))) continue;
            return PartCodeCheckResult.Fail($"零件码 {sn} 不符合机型 {partNo} 的零件码定义。");
        }

        if (enforceRequired)
        {
            foreach (var part in parts.Where(p => p.Required))
            {
                if (!list.Any(sn => Matches(part.Pattern, sn)))
                    return PartCodeCheckResult.Fail($"缺少必填零件码：{part.Name}（{part.Pattern}）。");
            }
        }

        return PartCodeCheckResult.Success;
    }

    /// <summary>判断正则是否合法（保存配置时使用）。</summary>
    public static bool IsValidPattern(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return false;
        try
        {
            _ = new Regex(pattern);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>条码匹配；规则为空视为通过，非法正则视为不匹配。</summary>
    public static bool Matches(string? pattern, string value)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return true;
        if (string.IsNullOrWhiteSpace(value)) return false;
        try
        {
            return Regex.IsMatch(value, pattern);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

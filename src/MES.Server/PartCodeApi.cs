using MES.Platform.Contracts;
using MES.Platform.Data;
using Microsoft.EntityFrameworkCore;

namespace MES.Server;

/// <summary>
/// 机型条码定义 API：产品主码（必填）、托盘码（可选）、零件码（可选多条）。
/// 保存时整体替换该机型下的码定义，并校验正则合法性。
/// </summary>
public static class PartCodeApi
{
    public static void MapPartCodeApi(WebApplication app)
    {
        var group = app.MapGroup("/api/part-codes").WithTags("PartCodes");

        group.MapGet("/{line}/{partNo}", async (string line, string partNo, MesDbContext ctx) =>
        {
            var rows = await LoadAsync(ctx, line, partNo);
            return Results.Ok(rows.Select(ToDto));
        });

        group.MapPost("/{line}/{partNo}", async (string line, string partNo, PartCodesBody body, MesDbContext ctx) =>
        {
            if (!await ctx.PartRouteCfgs.AnyAsync(x => x.Line == line && x.PartNo == partNo))
                return Results.BadRequest(new { message = $"机型 {partNo} 尚未配置工艺路线，请先保存机型。" });

            var inputs = body.Codes ?? new List<PartCodeInput>();
            var normalized = new List<PartCodeCfg>();
            foreach (var input in inputs)
            {
                var type = NormalizeType(input.CodeType);
                if (type.Length == 0)
                    return Results.BadRequest(new { message = $"未知的条码类型：{input.CodeType}。" });
                if (!PartCodeService.IsValidPattern(input.Pattern))
                    return Results.BadRequest(new { message = $"{TypeLabel(type)}的条码规则不是合法正则：{input.Pattern}。" });

                var name = type switch
                {
                    PartCodeTypes.Main => "产品主码",
                    PartCodeTypes.Pallet => "托盘码",
                    _ => (input.Name ?? "").Trim()
                };
                if (type == PartCodeTypes.Part && name.Length == 0)
                    return Results.BadRequest(new { message = "零件码名称不能为空。" });

                normalized.Add(new PartCodeCfg
                {
                    Line = line,
                    PartNo = partNo,
                    CodeType = type,
                    Name = name,
                    Pattern = (input.Pattern ?? "").Trim(),
                    // 主码必填；托盘码可选；零件码按界面勾选
                    Required = type == PartCodeTypes.Main || (type == PartCodeTypes.Part && input.Required),
                    Sequence = 0
                });
            }

            var mainCount = normalized.Count(x => x.CodeType == PartCodeTypes.Main);
            if (mainCount != 1)
                return Results.BadRequest(new { message = "产品主码定义必须且只能有一条。" });
            if (normalized.Count(x => x.CodeType == PartCodeTypes.Pallet) > 1)
                return Results.BadRequest(new { message = "托盘码定义最多只能有一条。" });

            var duplicatePart = normalized
                .Where(x => x.CodeType == PartCodeTypes.Part)
                .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(g => g.Count() > 1);
            if (duplicatePart is not null)
                return Results.BadRequest(new { message = $"零件码名称重复：{duplicatePart.Key}。" });

            // 统一顺序：主码 → 托盘码 → 零件码，保持界面录入顺序
            var ordered = normalized
                .Where(x => x.CodeType == PartCodeTypes.Main)
                .Concat(normalized.Where(x => x.CodeType == PartCodeTypes.Pallet))
                .Concat(normalized.Where(x => x.CodeType == PartCodeTypes.Part))
                .ToList();
            for (var i = 0; i < ordered.Count; i++) ordered[i].Sequence = i;

            var oldRows = await ctx.PartCodeCfgs
                .Where(x => x.Line == line && x.PartNo == partNo)
                .ToListAsync();
            ctx.PartCodeCfgs.RemoveRange(oldRows);
            ctx.PartCodeCfgs.AddRange(ordered);
            await ctx.SaveChangesAsync();

            var rows = await LoadAsync(ctx, line, partNo);
            return Results.Ok(rows.Select(ToDto));
        });
    }

    private static async Task<List<PartCodeCfg>> LoadAsync(MesDbContext ctx, string line, string partNo)
        => await ctx.PartCodeCfgs.AsNoTracking()
            .Where(x => x.Line == line && x.PartNo == partNo)
            .OrderBy(x => x.Sequence)
            .ToListAsync();

    private static PartCodeDto ToDto(PartCodeCfg x)
        => new(x.Line, x.PartNo, x.CodeType, x.Name, x.Pattern, x.Required, x.Sequence);

    private static string NormalizeType(string? codeType)
        => (codeType ?? "").Trim().ToLowerInvariant() switch
        {
            "main" => PartCodeTypes.Main,
            "pallet" => PartCodeTypes.Pallet,
            "part" => PartCodeTypes.Part,
            _ => ""
        };

    private static string TypeLabel(string type) => type switch
    {
        PartCodeTypes.Main => "产品主码",
        PartCodeTypes.Pallet => "托盘码",
        _ => "零件码"
    };
}

/// <summary>单条码定义请求：CodeType 为 Main/Pallet/Part，Pattern 为正则。</summary>
public record PartCodeInput(string? CodeType, string? Name, string? Pattern, bool Required);
public record PartCodesBody(List<PartCodeInput>? Codes);

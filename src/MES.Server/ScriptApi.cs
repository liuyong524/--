using MES.Platform.Contracts;

namespace MES.Server;

/// <summary>
/// 只读脚本浏览 API：列出 MES.Scripts.* 源码目录下的 .cs 文件并返回内容。
/// 仅允许访问配置的脚本根目录，禁止路径穿越；不提供在线编辑或保存。
/// </summary>
public static class ScriptApi
{
    private const long MaxFileSize = 512 * 1024;

    public static void MapScriptApi(WebApplication app)
    {
        var group = app.MapGroup("/api/scripts").WithTags("Scripts");

        group.MapGet("/", (IWebHostEnvironment env, IConfiguration cfg) =>
        {
            var files = new List<ScriptFileDto>();
            foreach (var (category, root) in GetRoots(env, cfg))
            {
                foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.TopDirectoryOnly))
                {
                    var info = new FileInfo(path);
                    files.Add(new ScriptFileDto(
                        category,
                        info.Name,
                        info.Length,
                        info.LastWriteTime,
                        info.Name.Contains("Template", StringComparison.OrdinalIgnoreCase)));
                }
            }
            return Results.Ok(files.OrderBy(x => x.Category).ThenBy(x => x.FileName));
        });

        group.MapGet("/{category}/{fileName}", async (string category, string fileName,
            IWebHostEnvironment env, IConfiguration cfg) =>
        {
            var roots = GetRoots(env, cfg);
            if (!roots.TryGetValue(category, out var root))
                return Results.NotFound(new { message = $"脚本分类 {category} 不存在。" });
            if (!TryResolve(root, fileName, out var path))
                return Results.BadRequest(new { message = "文件名不合法或文件不存在。" });

            var info = new FileInfo(path);
            if (info.Length > MaxFileSize)
                return Results.BadRequest(new { message = "脚本文件过大，无法在线浏览。" });

            var content = await File.ReadAllTextAsync(path);
            return Results.Ok(new ScriptContentDto(category, info.Name, content, info.Length, info.LastWriteTime));
        });
    }

    /// <summary>
    /// 解析脚本源码根目录：优先读取配置 ScriptSourceRoots（分号分隔），
    /// 未配置时按开发目录结构推断 src/MES.Scripts.*。
    /// </summary>
    private static Dictionary<string, string> GetRoots(IWebHostEnvironment env, IConfiguration cfg)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var configured = cfg["ScriptSourceRoots"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            foreach (var raw in configured.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!Directory.Exists(raw)) continue;
                var full = Path.GetFullPath(raw);
                result[Path.GetFileName(full)] = full;
            }
            if (result.Count > 0) return result;
        }

        // dotnet run 时 ContentRootPath 为 src/MES.Server，上一级为 src 目录
        var scriptRoot = Path.GetFullPath(Path.Combine(env.ContentRootPath, ".."));
        foreach (var name in new[] { "MES.Scripts.FanLine", "MES.Scripts.BydC" })
        {
            var dir = Path.Combine(scriptRoot, name);
            if (!Directory.Exists(dir)) continue;
            result[name.Replace("MES.Scripts.", "", StringComparison.OrdinalIgnoreCase)] = dir;
        }
        return result;
    }

    /// <summary>校验文件名仅允许根目录下的 .cs 文件，防止路径穿越。</summary>
    private static bool TryResolve(string root, string fileName, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        if (fileName.IndexOfAny(new[] { '/', '\\' }) >= 0) return false;
        if (!fileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) return false;

        var rootFull = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(root, fileName));
        if (!candidate.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return false;
        if (!File.Exists(candidate)) return false;

        fullPath = candidate;
        return true;
    }
}

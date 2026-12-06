using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;

namespace MES.UI.Components.Monitor;

/// <summary>
/// JSON 语法高亮工具：先 HTML 转义防注入；键名与字符串值先用占位符保护，再对数字/布尔/null 逐类着色，最后恢复键与字符串。
/// 仅用于展示、不改动报文原文。供 ApiJsonView 与工站弹窗接口样例共用。
/// </summary>
internal static class JsonHighlight
{
    public static MarkupString Highlight(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new MarkupString("");
        var esc = json.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        var keys = new List<string>();
        var strs = new List<string>();
        // 1) 保护键名（"键":），替换为占位符
        esc = Regex.Replace(esc, "\"[^\"]*\"(\\s*:)", m =>
        {
            keys.Add(m.Value);
            return "\u0001" + (keys.Count - 1) + "\u0002";
        });
        // 2) 保护字符串值，替换为占位符
        esc = Regex.Replace(esc, "\"[^\"]*\"", m =>
        {
            strs.Add(m.Value);
            return "\u0001k" + (strs.Count - 1) + "\u0002";
        });
        // 3) 数字
        esc = Regex.Replace(esc, "\\b(-?\\d+(?:\\.\\d+)?)\\b", "<span class=\"j-n\">$1</span>");
        // 4) 布尔 / null
        esc = Regex.Replace(esc, "\\b(true|false|null)\\b", "<span class=\"j-b\">$1</span>");
        // 5) 恢复字符串值
        for (var i = 0; i < strs.Count; i++)
            esc = esc.Replace("\u0001k" + i + "\u0002", "<span class=\"j-s\">" + strs[i] + "</span>");
        // 6) 恢复键名
        for (var i = 0; i < keys.Count; i++)
            esc = esc.Replace("\u0001" + i + "\u0002", "<span class=\"j-k\">" + keys[i] + "</span>");
        return new MarkupString(esc);
    }
}
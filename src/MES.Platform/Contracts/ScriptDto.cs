namespace MES.Platform.Contracts;

/// <summary>只读脚本浏览的文件条目。</summary>
public record ScriptFileDto(
    string Category,
    string FileName,
    long Size,
    DateTime LastWriteTime,
    bool IsTemplate);

/// <summary>只读脚本浏览的文件内容。</summary>
public record ScriptContentDto(
    string Category,
    string FileName,
    string Content,
    long Size,
    DateTime LastWriteTime);

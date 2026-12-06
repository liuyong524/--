namespace MES.EdgeGateway.Plc;

/// <summary>PLC 标签定义：Address 为协议地址，模拟模式仅用于展示/记录。</summary>
public class PlcTagDefinition
{
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string Type { get; set; } = "String";
    public int Length { get; set; }
    public string InitialValue { get; set; } = "";
}

/// <summary>PLC 触发规则：请求位上升沿 -> 调用 ACCComm 命令 -> 写回 Ack/Result/ErrorCode。</summary>
public class PlcTriggerDefinition
{
    public string Name { get; set; } = "";
    /// <summary>请求触发标签，例如 LoadRequest。</summary>
    public string RequestTag { get; set; } = "";
    /// <summary>ACCComm 命令名，例如 Load、Unload。</summary>
    public string Command { get; set; } = "";
    /// <summary>请求参数模板，值支持 ${TagName} 占位符。</summary>
    public Dictionary<string, string> Params { get; set; } = new();
    public string AckTag { get; set; } = "";
    public string ResultTag { get; set; } = "";
    public string ErrorCodeTag { get; set; } = "";
    public int TimeoutMs { get; set; } = 5000;
}

/// <summary>PLC 接入配置。</summary>
public class PlcOptions
{
    public bool Enabled { get; set; }
    public string Protocol { get; set; } = "Simulated";
    public int PollMs { get; set; } = 200;
    public string AccCommBaseUrl { get; set; } = "http://localhost:55129";
    public List<PlcTagDefinition> Tags { get; set; } = new();
    public List<PlcTriggerDefinition> Triggers { get; set; } = new();
}

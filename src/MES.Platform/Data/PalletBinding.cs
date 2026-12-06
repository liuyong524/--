namespace MES.Platform.Data;

/// <summary>托盘/治具与工件的绑定关系：按产线 + 托盘号定位所装载的工件条码。</summary>
public class PalletBinding
{
    public long Id { get; set; }
    public string LineNo { get; set; } = "";
    public string PalletNo { get; set; } = "";
    public string SN3 { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
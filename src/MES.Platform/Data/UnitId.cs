namespace MES.Platform.Data;

public class UnitId
{
    public long Id { get; set; }
    public long UnitIdRef { get; set; }
    public string IdValue { get; set; } = "";
    public string IdName { get; set; } = "";
    public string Sn { get; set; } = "";
    public DateTime CTime { get; set; }

    public WipUnit? Unit { get; set; }
}
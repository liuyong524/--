namespace MES.Platform.Data;

/// <summary>托盘绑定仓储：绑定/查询/解绑托盘与工件条码。</summary>
public interface IPalletRepository
{
    Task BindPalletAsync(string lineNo, string palletNo, string sn3);
    Task<string?> GetUnitSnAsync(string lineNo, string palletNo);
    Task<bool> UnbindAsync(string lineNo, string palletNo);
}
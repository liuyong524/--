namespace MES.Platform.Data;

public interface IUnitRepository
{
    Task<WipUnit?> GetByUnitSnAsync(string unitSn);
    Task<WipUnit?> GetByComponentSnAsync(string componentSn);
    Task SaveUnitAsync(WipUnit unit);
    Task BindComponentAsync(long unitRef, string idName, string idValue);
    Task CommitAsync();
    Task<List<WipUnit>> GetRecentUnitsAsync(int take);

    /// <summary>按当前工序集合查询在产单元（Monitor 产线/工站页展示，按最近上料排序）。</summary>
    Task<List<WipUnit>> GetUnitsByOpsAsync(IEnumerable<string> ops, int take);
}
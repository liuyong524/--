namespace MES.Platform.Contracts;

public record RunRecordDto(string UnitSN, string StationNo, int Result, bool Saved, DateTime At);
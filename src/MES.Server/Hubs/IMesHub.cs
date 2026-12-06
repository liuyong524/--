using MES.Platform.Contracts;

namespace MES.Server.Hubs;

public interface IMesHub
{
    Task RunRecord(RunRecordDto record);
    Task StationStateChanged(StationDto station);
}
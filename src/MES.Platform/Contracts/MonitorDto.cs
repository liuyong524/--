using System;
using System.Collections.Generic;

namespace MES.Platform.Contracts;

/// <summary>Monitor 产线监控页数据（对齐原 ACC PGLine 的四个面板）。</summary>
public record MonitorLineDto(
    string Line,
    IEnumerable<MonitorStationDto> Stations,
    IEnumerable<string> RunningPartNos,
    IEnumerable<MonitorUnitDto> Units,
    IEnumerable<MonitorLogDto> StationLogs,
    IEnumerable<string> PartNos,
    string CurrentPartNo);

/// <summary>Monitor 工站行（对齐原 ACC ACCStation 字段）。</summary>
public record MonitorStationDto(
    string Line,
    string StationNo,
    string Op,
    string ScriptType,
    bool Running,
    string PartNo,
    int OkCount,
    int NokCount,
    string LastLoadUnit,
    string LastUnloadUnit,
    IEnumerable<string> CurrUnits,
    IEnumerable<string> WipUnits);

/// <summary>Monitor WIP 单元行（对齐原 ACC ACCUnit 字段）。</summary>
public record MonitorUnitDto(
    string UnitSN,
    string PartNo,
    string CurrentOp,
    int Status,
    DateTime? LastLoadTime,
    DateTime? LastUnloadTime);

/// <summary>Monitor 站点事件日志行（对齐原 ACC StnEventLog）。</summary>
public record MonitorLogDto(
    string StationNo,
    string UnitSN,
    string Level,
    string Message,
    DateTime At);

/// <summary>Monitor 工站详情页数据（对齐原 ACC PGStation）。</summary>
public record MonitorStationDetailDto(
    string Line,
    string StationNo,
    string Op,
    string PartNo,
    bool Running,
    string ScriptType,
    int OkCount,
    int NokCount,
    string LastLoadUnit,
    string LastUnloadUnit,
    IEnumerable<string> CurrUnits,
    IEnumerable<string> WipUnits,
    IEnumerable<MonitorUnitDto> StationUnits);

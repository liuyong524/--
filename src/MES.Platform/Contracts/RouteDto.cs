using System.Collections.Generic;

namespace MES.Platform.Contracts;

public record OpDto(string Line, string Op, string Description, int Sequence);
public record PartRouteDto(string Line, string PartNo, string RouteName, IEnumerable<string> Ops);
public record RouteDto(string Line, IEnumerable<OpDto> Ops, IEnumerable<StationDto> Stations, IEnumerable<PartRouteDto> PartRoutes);

/// <summary>工站路由配置 DTO（含挂载工序 OP，供 Config 工站配置窗展示）。</summary>
public record StationOpDto(string Line, string StationNo, string Op, string ScriptType, bool Running);

/// <summary>工艺路线步骤 DTO：PreOp/NextOp 为已解析的工序列表。</summary>
public record RoutingStepDto(string Op, IEnumerable<string> PreOp, IEnumerable<string> NextOp, string Description, int Status, bool Enable, string SegmentCode);

/// <summary>工艺路线 DTO（定义 + 步骤）。</summary>
public record LineRoutingDto(string Line, string RouteName, string Rev, IEnumerable<RoutingStepDto> Steps);

/// <summary>线体段 DTO。</summary>
public record LineSegmentDto(string Line, string SegmentCode, string SegmentName);

/// <summary>机型条码定义 DTO：CodeType 为 Main/Pallet/Part，Pattern 为条码正则。</summary>
public record PartCodeDto(string Line, string PartNo, string CodeType, string Name, string Pattern, bool Required, int Sequence);

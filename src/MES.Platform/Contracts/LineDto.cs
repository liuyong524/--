using System.Collections.Generic;

namespace MES.Platform.Contracts;

public record LineDto(string Line, IEnumerable<StationDto> Stations);
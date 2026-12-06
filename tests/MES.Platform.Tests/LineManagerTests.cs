using MES.Platform.Data;
using MES.Platform.Line;
using MES.Platform.Stations;
using Xunit;

namespace MES.Platform.Tests;

public class LineManagerTests
{
    public class DefaultStn : DefaultStnProcess
    {
        public DefaultStn(StnRunningData data, IUnitRepository repo) : base(data, repo)
        {
        }
    }

    [Fact]
    public void RegisterStation_ThenStart_Adds_Runtime()
    {
        var mgr = new LineManager();
        mgr.RegisterStation("10", typeof(DefaultStn));
        mgr.StartLine("LineA", new[] { "10" });
        Assert.True(mgr.HasStation("LineA", "10"));
    }

    [Fact]
    public void StartLine_MultipleStations_HasAllAndListed()
    {
        var mgr = new LineManager();
        mgr.RegisterStation("10", typeof(DefaultStn));
        mgr.RegisterStation("20", typeof(DefaultStn));
        mgr.StartLine("LineA", new[] { "10", "20" });
        Assert.True(mgr.HasStation("LineA", "10"));
        Assert.True(mgr.HasStation("LineA", "20"));
        Assert.Equal(2, mgr.GetRunning("LineA").Count());
        Assert.False(mgr.HasStation("LineA", "99"));
    }

    [Fact]
    public void AddStation_NoScriptType_Binds_DefaultStnProcess()
    {
        var mgr = new LineManager();
        mgr.AddLine("LineB");
        mgr.AddStation("LineB", "10");
        var station = mgr.GetStations("LineB").Single();
        Assert.Equal(typeof(DefaultStnProcess), station.ScriptType);
    }

    [Fact]
    public void AddStation_WithType_Sets_ScriptType()
    {
        var mgr = new LineManager();
        mgr.AddStation("LineC", "20", typeof(DefaultStn));
        var station = mgr.GetStations("LineC").Single();
        Assert.Equal(typeof(DefaultStn), station.ScriptType);
    }

    [Fact]
    public void AddStation_Then_GetStationsAndRunningAll()
    {
        var mgr = new LineManager();
        mgr.AddStation("LineD", "30");
        var stations = mgr.GetStations("LineD").ToList();
        Assert.Single(stations);
        Assert.Equal("30", stations[0].StationNo);
        Assert.True(stations[0].Running);
        Assert.Contains(stations[0], mgr.GetRunningAll());
    }

    [Fact]
    public void AddLine_IsIdempotent()
    {
        var mgr = new LineManager();
        mgr.AddLine("LineE");
        mgr.AddLine("LineE");
        mgr.AddLine("LineE");
        Assert.Single(mgr.GetLines());
    }

    [Fact]
    public void GetStations_ForEmptyOrMissingLine_ReturnsEmpty_NoThrow()
    {
        var mgr = new LineManager();
        Assert.Empty(mgr.GetStations("NoSuchLine"));
        mgr.AddLine("LineF");
        Assert.Empty(mgr.GetStations("LineF"));
    }

    [Fact]
    public void SetRunning_Toggles_RunningState_Without_Removing()
    {
        var lm = new LineManager();
        lm.AddLine("L");
        lm.AddStation("L", "ST-1");
        Assert.True(lm.GetStations("L").Single().Running);
        lm.SetRunning("L", "ST-1", false);
        Assert.False(lm.GetStations("L").Single().Running);
        Assert.Empty(lm.GetRunning("L"));
        Assert.Single(lm.GetStations("L"));
        lm.SetRunning("L", "ST-1", true);
        Assert.True(lm.GetStations("L").Single().Running);
    }
}
using MES.Platform.Scripts;
using MES.Platform.Stations;

namespace MES.Scripts.FanLine;

/// <summary>
/// FanLine 产线插件初始化：注册本产线示例机型 BOM 配置，供工站脚本演示 BOM 校验/自动换型/绑码。
/// 由宿主 MesHostedService 启动时扫描 plugins 目录调用 Init（对齐原 ACC ServerInit 机制）。
/// </summary>
public class ServerInit : IServerInit
{
    public void Init()
    {
        // 示例机型 A：物料条目带条码规则(IDPattern)，供按条码反查物料、按规则绑码演示。
        BomConfig.Instance.Register(new BomCfg
        {
            PartTypeID = "FAN-A",
            PartNo = "FAN-A",
            Tags =
            {
                { "Name", "示例机型A" },
            },
            Components =
            {
                new BomItemCfg { IdName = "风扇总成码", BomId = "FAN_ASSY", IDPattern = "^FA" },
                new BomItemCfg { IdName = "扇叶码", BomId = "BLADE", IDPattern = "^BL" },
                new BomItemCfg { IdName = "托盘", BomId = "PALLET", IDPattern = "^PL" },
            },
        });

        // 示例机型 B：用于演示自动换型（ChangePartNo）路径。
        BomConfig.Instance.Register(new BomCfg
        {
            PartTypeID = "FAN-B",
            PartNo = "FAN-B",
            Components =
            {
                new BomItemCfg { IdName = "风扇总成码", BomId = "FAN_ASSY", IDPattern = "^FA" },
                new BomItemCfg { IdName = "扇叶码", BomId = "BLADE", IDPattern = "^BL" },
            },
        });
    }
}
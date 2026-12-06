using MES.Platform.Scripts;
using MES.Platform.Stations;

namespace MES.Scripts.BydC;

/// <summary>
/// BYD-C 产线插件初始化：注册本产线机型 BOM 配置。
/// 对齐原 ACC ServerInit + LineCfg.BomCfgByID 机制，由宿主 MesHostedService 启动时扫描调用。
/// </summary>
public class BydCInit : IServerInit
{
    public void Init()
    {
        // 机型 A：完整物料集（转子轴/铁芯/前箱端盖/定子壳体/托盘）
        BomConfig.Instance.Register(new BomCfg
        {
            PartTypeID = "BYD-C-A",
            PartNo = "BYD-C-A",
            Components =
            {
                new BomItemCfg { IdName = "转子轴", BomId = "ROTOR_SHAFT" },
                new BomItemCfg { IdName = "铁芯", BomId = "IRON_CORE" },
                new BomItemCfg { IdName = "前箱端盖", BomId = "FRONT_COVER" },
                new BomItemCfg { IdName = "定子壳体", BomId = "STATOR_HOUSING" },
                new BomItemCfg { IdName = "托盘", BomId = "PALLET" },
            }
        });

        // 机型 B：用于验证自动换型（ChangePartNo）路径
        BomConfig.Instance.Register(new BomCfg
        {
            PartTypeID = "BYD-C-B",
            PartNo = "BYD-C-B",
            Components =
            {
                new BomItemCfg { IdName = "转子轴", BomId = "ROTOR_SHAFT" },
                new BomItemCfg { IdName = "铁芯", BomId = "IRON_CORE" },
                new BomItemCfg { IdName = "前箱端盖", BomId = "FRONT_COVER" },
                new BomItemCfg { IdName = "定子壳体", BomId = "STATOR_HOUSING" },
                new BomItemCfg { IdName = "托盘", BomId = "PALLET" },
            }
        });
    }
}
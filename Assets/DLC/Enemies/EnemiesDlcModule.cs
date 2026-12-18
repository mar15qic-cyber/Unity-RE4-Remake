using GameArchitecture;

namespace DlcEnemies
{
    /// <summary>
    /// 敌人扩展包 DLC 热更新入口模块：
    /// 加载时向主包 DlcContentRegistry 注册草叉、投斧、十字弩与爆虫相关敌人模板描述。
    /// </summary>
    public sealed class EnemiesDlcModule : IDlcModule
    {
        public const string ModuleDlcId = "dlc_enemies";
        public const string ModuleVersion = "1.0.0";

        private IDlcServiceContext serviceContext;

        public string DlcId
        {
            get
            {
                return ModuleDlcId;
            }
        }

        public string DisplayName
        {
            get
            {
                return "Phase 4 敌人扩展包（草叉/投斧/十字弩/爆虫）";
            }
        }

        public string Version
        {
            get
            {
                return ModuleVersion;
            }
        }

        public void OnLoad(IDlcServiceContext context)
        {
            serviceContext = context;
            if (serviceContext == null || serviceContext.Registry == null)
            {
                return;
            }

            serviceContext.Registry.RegisterEnemy(new DlcEnemyRegistration(
                "p4_ganado_pitchfork",
                ModuleDlcId,
                "草叉村民",
                "DLC/Enemies/Assets/Pitchfork/P4_GanadoPitchfork.prefab",
                string.Empty,
                false,
                true,
                true));

            serviceContext.Registry.RegisterEnemy(new DlcEnemyRegistration(
                "p4_ganado_axe",
                ModuleDlcId,
                "投斧村民",
                "DLC/Enemies/Assets/Axe/P4_GanadoAxe.prefab",
                "DLC/Enemies/Assets/AI/P4_RangedEnemyTree.asset",
                true,
                true,
                true));

            serviceContext.Registry.RegisterEnemy(new DlcEnemyRegistration(
                "p4_ganado_crossbow",
                ModuleDlcId,
                "十字弩村民",
                "DLC/Enemies/Assets/Crossbow/P4_GanadoCrossbow.prefab",
                "DLC/Enemies/Assets/AI/P4_RangedEnemyTree.asset",
                true,
                true,
                false));

            serviceContext.Registry.RegisterEnemy(new DlcEnemyRegistration(
                "p4_ganado_plaga_che2",
                ModuleDlcId,
                "镰刀触手虫村民（che2）",
                "DLC/Enemies/Assets/PlagaChe2/P4_GanadoPlagaChe2.prefab",
                string.Empty,
                false,
                true,
                false));

            serviceContext.Registry.RegisterEnemy(new DlcEnemyRegistration(
                "p4_ganado_plaga_che3",
                ModuleDlcId,
                "大嘴吞头虫村民（che3）",
                "DLC/Enemies/Assets/PlagaChe3/P4_GanadoPlagaChe3.prefab",
                string.Empty,
                false,
                true,
                false));

            serviceContext.Registry.SetDiagnosticBanner(ModuleDlcId, "DLC_Enemies 已热加载 | v" + ModuleVersion);
            serviceContext.LogInfo("DLC_Enemies 已注册草叉、投斧、十字弩与 che2/che3 爆虫村民模板。");
            serviceContext.LogInfo("DLC_Enemies 已热加载 | v" + ModuleVersion);
        }

        public void OnUnload()
        {
            if (serviceContext != null)
            {
                serviceContext.LogInfo("DLC_Enemies 已卸载。");
                serviceContext = null;
            }
        }
    }
}

using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;

namespace DlcMercenaries
{
    /// <summary>
    /// 佣兵模式 DLC 热更新入口模块：
    /// 加载时向主包 DlcContentRegistry 注册「佣兵模式」入口与 ISceneModeBootstrapper 启动策略，
    /// 使 SceneStartupEntry 在佣兵模式下自动跳过第一章波次/仓库/教学/主线结算 UI。
    /// </summary>
    public sealed class MercenariesDlcModule : IDlcModule, ISceneModeBootstrapper
    {
        public const string ModuleDlcId = "dlc_mercenaries";
        public const string ModuleVersion = "1.0.0";

        private IDlcServiceContext serviceContext;
        private MercenaryModeController activeController;
        private MercenaryMenuFlowHost menuFlowHost;

        public string DlcId
        {
            get
            {
                return ModuleDlcId;
            }
        }

        public string OwnerDlcId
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
                return "佣兵模式（The Mercenaries）";
            }
        }

        public string Version
        {
            get
            {
                return ModuleVersion;
            }
        }

        public GameModeKind ModeKind
        {
            get
            {
                return GameModeKind.Mercenaries;
            }
        }

        public void OnLoad(IDlcServiceContext context)
        {
            serviceContext = context;
            if (serviceContext == null || serviceContext.Registry == null)
            {
                return;
            }

            serviceContext.Registry.RegisterGameMode(new DlcGameModeRegistration(
                "mercenaries_village",
                ModuleDlcId,
                DisplayName,
                "Assets/RE4ChapterOneVillage/Lighting/VillageBattleLighting.unity",
                "单角色里昂 + 复用村庄主场景的 RE4R 佣兵模式（倒计时 / 连击 / 双菱格狂攻 / 100 击杀 / B~S++ 评级）。"));

            if (menuFlowHost == null)
            {
                menuFlowHost = MercenaryMenuFlowHost.CreateControllerObject();
            }

            serviceContext.Registry.RegisterMercenaryMenuFlow(menuFlowHost);
            serviceContext.Registry.RegisterSceneModeBootstrapper(this);
            serviceContext.Registry.SetDiagnosticBanner(ModuleDlcId, "佣兵模式 DLC 已热加载 | v" + ModuleVersion);
            serviceContext.LogInfo("佣兵模式 DLC 已注册游戏模式、菜单流转与场景启动策略。");
        }

        public void OnUnload()
        {
            ShutdownMode();
            if (menuFlowHost != null)
            {
                Object.Destroy(menuFlowHost.gameObject);
                menuFlowHost = null;
            }

            if (serviceContext != null)
            {
                serviceContext.LogInfo("佣兵模式 DLC 已卸载。");
                serviceContext = null;
            }
        }

        public string ValidateModeConfiguration(object startupEntryHost)
        {
            if (startupEntryHost == null)
            {
                return "佣兵模式启动宿主为空";
            }

            return null;
        }

        public bool PrepareMode(object startupEntryHost)
        {
            Component hostComponent = startupEntryHost as Component;
            if (hostComponent == null)
            {
                return false;
            }

            if (activeController != null)
            {
                Object.Destroy(activeController.gameObject);
                activeController = null;
            }

            GameObject controllerObj = new GameObject("佣兵模式主控_MercenaryModeController");
            activeController = controllerObj.AddComponent<MercenaryModeController>();

            Transform playerTransform = null;
            GameObject taggedPlayer = GameObject.FindWithTag("Player");
            if (taggedPlayer != null)
            {
                playerTransform = taggedPlayer.transform;
            }
            else
            {
                MonoBehaviour[] sceneBehaviours = Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
                for (int index = 0; index < sceneBehaviours.Length; index++)
                {
                    MonoBehaviour behaviour = sceneBehaviours[index];
                    if (behaviour != null && string.Equals(behaviour.GetType().Name, "LeonController", System.StringComparison.Ordinal))
                    {
                        playerTransform = behaviour.transform;
                        break;
                    }
                }
            }

            ApplyInitialCharacterLoadout();
            IMercenaryBattlefieldBridge battlefieldBridge = startupEntryHost as IMercenaryBattlefieldBridge;
            activeController.InitializeSession(playerTransform, battlefieldBridge);
            return true;
        }

        private static void ApplyInitialCharacterLoadout()
        {
            IMercenaryInventoryLoadoutHost loadoutHost = null;
            MonoBehaviour[] behaviours = Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
            for (int index = 0; index < behaviours.Length; index++)
            {
                IMercenaryInventoryLoadoutHost candidate = behaviours[index] as IMercenaryInventoryLoadoutHost;
                if (candidate != null)
                {
                    loadoutHost = candidate;
                    break;
                }
            }

            if (loadoutHost == null)
            {
                return;
            }

            IReadOnlyList<MercenaryCharacterProfile> profiles = MercenaryCharacterCatalog.CreateDefaultCharacters();
            MercenaryCharacterProfile matched = null;
            string targetId = GameModeLaunchContext.SelectedCharacterId;
            for (int index = 0; index < profiles.Count; index++)
            {
                MercenaryCharacterProfile profile = profiles[index];
                if (string.Equals(profile.CharacterId, targetId, System.StringComparison.Ordinal))
                {
                    matched = profile;
                    break;
                }
            }

            if (matched == null && profiles.Count > 0)
            {
                matched = profiles[0];
            }

            if (matched != null && matched.InitialLoadoutSlots != null)
            {
                loadoutHost.ApplyMercenaryLoadout(matched.InitialLoadoutSlots);
            }
        }

        public bool OpenMode(object startupEntryHost)
        {
            if (activeController == null)
            {
                return false;
            }

            activeController.BeginSession();
            return true;
        }

        public void ShutdownMode()
        {
            if (activeController != null)
            {
                Object.Destroy(activeController.gameObject);
                activeController = null;
            }
        }
    }
}

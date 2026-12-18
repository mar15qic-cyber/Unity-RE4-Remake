using System;
using System.Collections.Generic;
using GameArchitecture;

/// <summary>
/// 全局 DLC 内容注册中心（归属 01_Core，无 Update 循环）：
/// 统一托管已加载的热更 DLC 模块、玩法模式、扩展武器、扩展敌人及诊断横幅，
/// 并在卸载或重置时按归属 DlcId 完整清理，杜绝跨局脏数据残留。
/// </summary>
public sealed class DlcContentRegistry : IDlcContentRegistry
{
    private static readonly DlcContentRegistry sharedInstance = new DlcContentRegistry();

    public static DlcContentRegistry Shared
    {
        get
        {
            return sharedInstance;
        }
    }

    private readonly List<DlcPackageDescriptor> loadedPackages = new List<DlcPackageDescriptor>();
    private readonly List<IDlcModule> loadedModules = new List<IDlcModule>();
    private readonly List<DlcGameModeRegistration> gameModes = new List<DlcGameModeRegistration>();
    private readonly List<DlcWeaponRegistration> weapons = new List<DlcWeaponRegistration>();
    private readonly List<DlcEnemyRegistration> enemies = new List<DlcEnemyRegistration>();
    private readonly Dictionary<GameModeKind, ISceneModeBootstrapper> modeBootstrappers = new Dictionary<GameModeKind, ISceneModeBootstrapper>();
    private readonly Dictionary<string, string> diagnosticBanners = new Dictionary<string, string>(StringComparer.Ordinal);
    private IMercenaryMenuFlowController mercenaryMenuFlow;

    public event Action RegistryChanged;

    public IReadOnlyList<DlcPackageDescriptor> LoadedPackages
    {
        get
        {
            return loadedPackages;
        }
    }

    public IReadOnlyList<DlcGameModeRegistration> GameModes
    {
        get
        {
            return gameModes;
        }
    }

    public IReadOnlyList<DlcWeaponRegistration> Weapons
    {
        get
        {
            return weapons;
        }
    }

    public IReadOnlyList<DlcEnemyRegistration> Enemies
    {
        get
        {
            return enemies;
        }
    }

    public bool IsDlcLoaded(string dlcId)
    {
        if (string.IsNullOrWhiteSpace(dlcId))
        {
            return false;
        }

        for (int index = 0; index < loadedPackages.Count; index++)
        {
            if (string.Equals(loadedPackages[index].DlcId, dlcId, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public bool TryGetDiagnosticBanner(string dlcId, out string bannerText)
    {
        if (string.IsNullOrWhiteSpace(dlcId))
        {
            bannerText = null;
            return false;
        }

        return diagnosticBanners.TryGetValue(dlcId, out bannerText);
    }

    public void SetDiagnosticBanner(string dlcId, string bannerText)
    {
        if (string.IsNullOrWhiteSpace(dlcId))
        {
            return;
        }

        string normalizedText;
        if (bannerText != null)
        {
            normalizedText = bannerText;
        }
        else
        {
            normalizedText = string.Empty;
        }

        diagnosticBanners[dlcId] = normalizedText;
        NotifyRegistryChanged();
    }

    public bool RegisterLoadedModule(DlcPackageDescriptor descriptor, IDlcModule module)
    {
        if (string.IsNullOrWhiteSpace(descriptor.DlcId) || module == null)
        {
            return false;
        }

        if (IsDlcLoaded(descriptor.DlcId))
        {
            UnregisterDlc(descriptor.DlcId);
        }

        loadedPackages.Add(descriptor);
        loadedModules.Add(module);
        NotifyRegistryChanged();
        return true;
    }

    public bool RegisterGameMode(DlcGameModeRegistration registration)
    {
        if (string.IsNullOrWhiteSpace(registration.ModeId) || string.IsNullOrWhiteSpace(registration.OwnerDlcId))
        {
            return false;
        }

        for (int index = 0; index < gameModes.Count; index++)
        {
            if (string.Equals(gameModes[index].ModeId, registration.ModeId, StringComparison.Ordinal))
            {
                gameModes[index] = registration;
                NotifyRegistryChanged();
                return true;
            }
        }

        gameModes.Add(registration);
        NotifyRegistryChanged();
        return true;
    }

    public bool RegisterWeapon(DlcWeaponRegistration registration)
    {
        if (string.IsNullOrWhiteSpace(registration.WeaponId) || string.IsNullOrWhiteSpace(registration.OwnerDlcId))
        {
            return false;
        }

        for (int index = 0; index < weapons.Count; index++)
        {
            if (string.Equals(weapons[index].WeaponId, registration.WeaponId, StringComparison.Ordinal))
            {
                weapons[index] = registration;
                NotifyRegistryChanged();
                return true;
            }
        }

        weapons.Add(registration);
        NotifyRegistryChanged();
        return true;
    }

    public bool RegisterEnemy(DlcEnemyRegistration registration)
    {
        if (string.IsNullOrWhiteSpace(registration.EnemyId) || string.IsNullOrWhiteSpace(registration.OwnerDlcId))
        {
            return false;
        }

        for (int index = 0; index < enemies.Count; index++)
        {
            if (string.Equals(enemies[index].EnemyId, registration.EnemyId, StringComparison.Ordinal))
            {
                enemies[index] = registration;
                NotifyRegistryChanged();
                return true;
            }
        }

        enemies.Add(registration);
        NotifyRegistryChanged();
        return true;
    }

    public bool RegisterSceneModeBootstrapper(ISceneModeBootstrapper bootstrapper)
    {
        if (bootstrapper == null || string.IsNullOrWhiteSpace(bootstrapper.OwnerDlcId))
        {
            return false;
        }

        modeBootstrappers[bootstrapper.ModeKind] = bootstrapper;
        NotifyRegistryChanged();
        return true;
    }

    public bool TryGetSceneModeBootstrapper(GameModeKind modeKind, out ISceneModeBootstrapper bootstrapper)
    {
        return modeBootstrappers.TryGetValue(modeKind, out bootstrapper);
    }

    public bool RegisterMercenaryMenuFlow(IMercenaryMenuFlowController controller)
    {
        if (controller == null || string.IsNullOrWhiteSpace(controller.OwnerDlcId))
        {
            return false;
        }

        mercenaryMenuFlow = controller;
        NotifyRegistryChanged();
        return true;
    }

    public bool TryGetMercenaryMenuFlow(out IMercenaryMenuFlowController controller)
    {
        controller = mercenaryMenuFlow;
        return controller != null;
    }

    public bool UnregisterDlc(string dlcId)
    {
        if (string.IsNullOrWhiteSpace(dlcId))
        {
            return false;
        }

        bool removedAny = false;

        for (int index = loadedModules.Count - 1; index >= 0; index--)
        {
            IDlcModule module = loadedModules[index];
            if (module != null && string.Equals(module.DlcId, dlcId, StringComparison.Ordinal))
            {
                module.OnUnload();
                loadedModules.RemoveAt(index);
                removedAny = true;
            }
        }

        for (int index = loadedPackages.Count - 1; index >= 0; index--)
        {
            if (string.Equals(loadedPackages[index].DlcId, dlcId, StringComparison.Ordinal))
            {
                loadedPackages.RemoveAt(index);
                removedAny = true;
            }
        }

        for (int index = gameModes.Count - 1; index >= 0; index--)
        {
            if (string.Equals(gameModes[index].OwnerDlcId, dlcId, StringComparison.Ordinal))
            {
                gameModes.RemoveAt(index);
                removedAny = true;
            }
        }

        for (int index = weapons.Count - 1; index >= 0; index--)
        {
            if (string.Equals(weapons[index].OwnerDlcId, dlcId, StringComparison.Ordinal))
            {
                weapons.RemoveAt(index);
                removedAny = true;
            }
        }

        for (int index = enemies.Count - 1; index >= 0; index--)
        {
            if (string.Equals(enemies[index].OwnerDlcId, dlcId, StringComparison.Ordinal))
            {
                enemies.RemoveAt(index);
                removedAny = true;
            }
        }

        if (diagnosticBanners.Remove(dlcId))
        {
            removedAny = true;
        }

        List<GameModeKind> modesToRemove = new List<GameModeKind>();
        foreach (KeyValuePair<GameModeKind, ISceneModeBootstrapper> pair in modeBootstrappers)
        {
            if (pair.Value != null && string.Equals(pair.Value.OwnerDlcId, dlcId, StringComparison.Ordinal))
            {
                modesToRemove.Add(pair.Key);
            }
        }

        for (int index = 0; index < modesToRemove.Count; index++)
        {
            modeBootstrappers.Remove(modesToRemove[index]);
            removedAny = true;
        }

        if (mercenaryMenuFlow != null && string.Equals(mercenaryMenuFlow.OwnerDlcId, dlcId, StringComparison.Ordinal))
        {
            mercenaryMenuFlow.CloseMercenariesFlow();
            mercenaryMenuFlow = null;
            removedAny = true;
        }

        if (removedAny)
        {
            NotifyRegistryChanged();
        }

        return removedAny;
    }

    public void ClearAll()
    {
        for (int index = loadedModules.Count - 1; index >= 0; index--)
        {
            IDlcModule module = loadedModules[index];
            if (module != null)
            {
                module.OnUnload();
            }
        }

        loadedModules.Clear();
        loadedPackages.Clear();
        gameModes.Clear();
        weapons.Clear();
        enemies.Clear();
        modeBootstrappers.Clear();
        diagnosticBanners.Clear();
        if (mercenaryMenuFlow != null)
        {
            mercenaryMenuFlow.CloseMercenariesFlow();
            mercenaryMenuFlow = null;
        }
        NotifyRegistryChanged();
    }

    private void NotifyRegistryChanged()
    {
        Action listeners = RegistryChanged;
        if (listeners != null)
        {
            listeners.Invoke();
        }
    }
}

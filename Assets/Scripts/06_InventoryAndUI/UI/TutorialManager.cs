using UnityEngine;

/// <summary>
/// 教学提示总控，只订阅事件，不在每帧检查玩家状态。
/// </summary>
public class TutorialManager : Singleton<TutorialManager>, IManualSingleton
{
    protected override bool Persistent => false;

    [Header("界面引用")]
    public TutorialPromptUI promptUI;
    [Header("玩家引用")]
    public LeonInputBridge inputBridge;
    /// <summary>管理当前装备与武器切换的组件。</summary>
    public LeonWeaponHandler weaponHandler;
    [Header("显示时长")]
    [Min(0.1f)]
    public float moveCompleteVisibleSeconds = 1.5f;
    [Min(0.1f)]
    public float aimShootVisibleSeconds = 4f;
    [Min(0.1f)]
    public float reloadVisibleSeconds = 3.5f;
    [Header("调试")]
    public bool resetProgressOnStart;
    private const string MoveTutorialKey = "教学_移动_完成";
    private const string AimShootTutorialKey = "教学_举枪射击_完成";
    private const string ReloadTutorialKey = "教学_换弹_完成";
    private LeonInputBridge boundInputBridge;
    private LeonWeaponHandler boundWeaponHandler;
    [System.Obsolete("请在场景中显式绑定教学引用")]
    public void AutoWireMissingReferences()
    {
        if (promptUI == null)
        {
            promptUI = SceneStartupEntry.QueryHasHasReference<TutorialPromptUI>(this);
        }

        if (inputBridge == null)
        {
            inputBridge = SceneStartupEntry.QueryHasHasReference<LeonInputBridge>(this);
        }

        if (weaponHandler == null && inputBridge != null)
        {
            weaponHandler = inputBridge.GetComponent<LeonWeaponHandler>();
        }
    }

    internal void ConnectTutorial()
    {
        if (resetProgressOnStart)
        {
            ResetTutorialProgress();
        }

        BindEvents();
        TryShowMoveTutorial();
    }

    /// <summary>实现基类的 OnDestroy 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void OnDestroy()
    {
        UnbindEvents();
        base.OnDestroy();
    }

    public bool TryShowMoveTutorial()
    {
        if (IsCompleted(MoveTutorialKey))
        {
            return false;
        }

        if (promptUI == null)
        {
            return false;
        }

        promptUI.ShowPrompt(new[] { "W", "A", "S", "D" }, "移动", -1f, false);
        return true;
    }

    public void CompleteMoveTutorial()
    {
        if (IsCompleted(MoveTutorialKey))
        {
            return;
        }

        MarkCompleted(MoveTutorialKey);
        if (promptUI != null)
        {
            promptUI.HideAfter(moveCompleteVisibleSeconds);
        }
    }

    public bool TryShowAimShootTutorial()
    {
        if (IsCompleted(AimShootTutorialKey))
        {
            return false;
        }

        if (promptUI == null)
        {
            return false;
        }

        MarkCompleted(AimShootTutorialKey);
        promptUI.ShowPrompt(new[] { "右键", "左键" }, "举枪 / 射击", aimShootVisibleSeconds, true);
        return true;
    }

    public bool TryShowReloadTutorial()
    {
        if (IsCompleted(ReloadTutorialKey))
        {
            return false;
        }

        if (promptUI == null)
        {
            return false;
        }

        MarkCompleted(ReloadTutorialKey);
        promptUI.ShowPrompt(new[] { "R" }, "换弹", reloadVisibleSeconds, false);
        return true;
    }

    public bool HasCompletedMoveTutorial()
    {
        return IsCompleted(MoveTutorialKey);
    }

    public bool HasCompletedAimShootTutorial()
    {
        return IsCompleted(AimShootTutorialKey);
    }

    public bool HasCompletedReloadTutorial()
    {
        return IsCompleted(ReloadTutorialKey);
    }

    [ContextMenu("重置教学进度")]
    public void ResetTutorialProgress()
    {
        ResetSavedProgress();
    }

    public static void ResetSavedProgress()
    {
        PlayerPrefs.DeleteKey(MoveTutorialKey);
        PlayerPrefs.DeleteKey(AimShootTutorialKey);
        PlayerPrefs.DeleteKey(ReloadTutorialKey);
        PlayerPrefs.Save();
    }

    private void BindEvents()
    {
        if (boundInputBridge != inputBridge)
        {
            if (boundInputBridge != null)
            {
                boundInputBridge.OnPlayerMoved -= HandlePlayerMoved;
            }

            boundInputBridge = inputBridge;
            if (boundInputBridge != null)
            {
                boundInputBridge.OnPlayerMoved += HandlePlayerMoved;
            }
        }

        if (boundWeaponHandler != weaponHandler)
        {
            if (boundWeaponHandler != null)
            {
                boundWeaponHandler.OnCurrentWeaponLowAmmo -= HandleCurrentWeaponLowAmmo;
            }

            boundWeaponHandler = weaponHandler;
            if (boundWeaponHandler != null)
            {
                boundWeaponHandler.OnCurrentWeaponLowAmmo += HandleCurrentWeaponLowAmmo;
            }
        }
    }

    private void UnbindEvents()
    {
        if (boundInputBridge != null)
        {
            boundInputBridge.OnPlayerMoved -= HandlePlayerMoved;
        }

        if (boundWeaponHandler != null)
        {
            boundWeaponHandler.OnCurrentWeaponLowAmmo -= HandleCurrentWeaponLowAmmo;
        }

        boundInputBridge = null;
        boundWeaponHandler = null;
    }

    private void HandlePlayerMoved()
    {
        CompleteMoveTutorial();
    }

    private void HandleCurrentWeaponLowAmmo(WeaponType weaponType, int currentAmmo, int magazineSize)
    {
        if (weaponType == WeaponType.Knife)
        {
            return;
        }

        TryShowReloadTutorial();
    }

    private static bool IsCompleted(string key)
    {
        return PlayerPrefs.GetInt(key, 0) == 1;
    }

    private static void MarkCompleted(string key)
    {
        PlayerPrefs.SetInt(key, 1);
        PlayerPrefs.Save();
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 选项面板操控与按键重绑定子模块：负责镜头灵敏度、纵轴反转、瞄准模式及 InputSystem 交互式改键。
/// </summary>
public sealed class OptionsControlsRebindModule
{
    private readonly OptionsTabManager owner;
    private readonly OptionsViewReferences view;
    private readonly Action playSettingAdjustment;
    private readonly Func<bool> isHiding;

    private RE4CameraController cameraController;
    private InputActionRebindingExtensions.RebindingOperation rebindOperation;
    private int lastRebindCancelFrame = -1;

    /// <summary>当前是否正在等待按键重绑定输入。</summary>
    public bool IsRebinding
    {
        get { return rebindOperation != null; }
    }

    /// <summary>本帧是否应屏蔽退格/ESC 关闭（正在重绑定或刚通过 ESC 取消重绑定）。</summary>
    public bool ShouldSuppressEscapeThisFrame
    {
        get { return rebindOperation != null || lastRebindCancelFrame == Time.frameCount; }
    }

    /// <summary>
    /// 构造操控与改键子模块。
    /// </summary>
    public OptionsControlsRebindModule(
        OptionsTabManager owner,
        OptionsViewReferences view,
        Action playSettingAdjustment,
        Func<bool> isHiding)
    {
        this.owner = owner;
        this.view = view;
        this.playSettingAdjustment = playSettingAdjustment;
        this.isHiding = isHiding;
    }

    /// <summary>
    /// 绑定操控页签动态控件的值变更监听。
    /// </summary>
    public void BindEvents()
    {
        view.sensitivitySliderX.onValueChanged.AddListener(OnSensitivityChanged);
        view.sensitivitySliderY.onValueChanged.AddListener(OnSensitivityChanged);
        view.aimSensitivitySlider.onValueChanged.AddListener(OnSensitivityChanged);
        view.invertYToggle.onValueChanged.AddListener(OnInvertYChanged);
    }

    /// <summary>
    /// 从场景玩家输入桥接组件解析 InputActionAsset。
    /// </summary>
    public InputActionAsset ResolveInputActionAssetFromPlayer()
    {
        LeonInputBridge[] bridges = UnityEngine.Object.FindObjectsByType<LeonInputBridge>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        if (bridges.Length == 0)
        {
            return null;
        }

        System.Reflection.FieldInfo[] fields = typeof(LeonInputBridge).GetFields(
            System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic);
        for (int i = 0; i < fields.Length; i++)
        {
            if (fields[i].FieldType != typeof(InputActionAsset))
            {
                continue;
            }

            InputActionAsset asset = fields[i].GetValue(bridges[0]) as InputActionAsset;
            if (asset != null)
            {
                return asset;
            }
        }

        return null;
    }

    /// <summary>
    /// 查找动作下对应键盘或鼠标槽位的绑定索引。
    /// </summary>
    public int FindBindingIndex(InputAction action, string compositePart)
    {
        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding binding = action.bindings[i];
            if (binding.isComposite)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(compositePart))
            {
                if (binding.isPartOfComposite
                    && string.Equals(binding.name, compositePart, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }

                continue;
            }

            if (!binding.isPartOfComposite && IsKeyboardOrMouse(binding.effectivePath))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 加载操控设置并刷新 UI 显示。
    /// </summary>
    public void LoadSettings()
    {
        view.invertYToggle.SetIsOnWithoutNotify(GameSettingsData.ReadInteger("InvertY", 0) == 1);
        UpdateAimModeUI(GameSettingsData.ReadInteger("AimMode", 0));

        float horizontalSensitivity = GameSettingsData.ReadSmallCount(
            RE4RThirdPersonCamera.HorizontalSensitivityPreferenceKey,
            RE4RThirdPersonCamera.DefaultHorizontalSensitivity);
        float verticalSensitivity = GameSettingsData.ReadSmallCount(
            RE4RThirdPersonCamera.VerticalSensitivityPreferenceKey,
            RE4RThirdPersonCamera.DefaultVerticalSensitivity);
        float aimSensitivity = GameSettingsData.ReadSmallCount(
            RE4RThirdPersonCamera.AimSensitivityPreferenceKey,
            RE4RThirdPersonCamera.DefaultAimSensitivity);

        view.sensitivitySliderX.SetValueWithoutNotify(horizontalSensitivity);
        view.sensitivitySliderY.SetValueWithoutNotify(verticalSensitivity);
        view.aimSensitivitySlider.SetValueWithoutNotify(aimSensitivity);
        UpdateSensitivityValues();

        ResolveCameraController();
        SettingsApplicationAdapter.ApplyHasSaveSensitivity(
            horizontalSensitivity,
            verticalSensitivity,
            aimSensitivity,
            cameraController);
        RefreshBindingLabels();
    }

    /// <summary>
    /// 设置瞄准操作方式（0=长按，1=切换）。
    /// </summary>
    public void SetAimMode(int mode)
    {
        NotifyAdjustment();
        SettingsApplicationAdapter.ModifyAimMode(mode);
        UpdateAimModeUI(mode);

        if (mode == 1)
        {
            view.statusText.text = "瞄准模式已切换为切换模式。";
        }
        else
        {
            view.statusText.text = "瞄准模式已切换为长按模式。";
        }
    }

    /// <summary>
    /// 开始指定绑定行的交互式改键流程。
    /// </summary>
    public void BeginRebinding(OptionsBindingRow row)
    {
        if (row == null || row.action == null || rebindOperation != null)
        {
            return;
        }

        SetInteractable(false);
        InputBinding oldBinding = row.action.bindings[row.bindingIndex];
        string oldOverridePath = oldBinding.overridePath;
        bool actionWasEnabled = row.action.enabled;
        if (actionWasEnabled)
        {
            row.action.Disable();
        }

        AudioManager.PlayInterface(AudioEventNames.UISettingsConfirm);
        row.valueText.text = "等待输入…";
        view.statusText.text = "请按下[" + row.displayName + "]的新按键；按退出键取消。";

        rebindOperation = row.action.PerformInteractiveRebinding(row.bindingIndex)
            .WithControlsExcluding("<Mouse>/position")
            .WithControlsExcluding("<Mouse>/delta")
            .WithControlsExcluding("<Mouse>/scroll")
            .WithCancelingThrough("<Keyboard>/escape")
            .OnCancel(_ =>
            {
                lastRebindCancelFrame = Time.frameCount;
                FinishRebinding(row, actionWasEnabled);
                view.statusText.text = "已取消按键修改。";
                if (!IsHidingNow())
                {
                    AudioManager.PlayInterface(AudioEventNames.UISettingsCancel);
                }
            })
            .OnComplete(_ =>
            {
                string newPath = row.action.bindings[row.bindingIndex].effectivePath;
                OptionsBindingRow conflict = FindConflict(row, newPath);
                if (conflict != null)
                {
                    if (string.IsNullOrEmpty(oldOverridePath))
                    {
                        row.action.RemoveBindingOverride(row.bindingIndex);
                    }
                    else
                    {
                        row.action.ApplyBindingOverride(row.bindingIndex, oldOverridePath);
                    }

                    AudioManager.PlayInterface(AudioEventNames.UISettingsError);
                    view.statusText.text = "该按键已用于[" + conflict.displayName + "]，本次修改未保存。";
                }
                else
                {
                    InputBindingPersistence.SaveValue(owner.inputActionAsset);
                    LeonInputBridge.ReloadAllBindingOverrides();
                    AudioManager.PlayInterface(AudioEventNames.UISettingsConfirm);
                    view.statusText.text = "[" + row.displayName + "]按键已更新。";
                }

                FinishRebinding(row, actionWasEnabled);
            });
        rebindOperation.Start();
    }

    /// <summary>
    /// 取消当前正在进行的改键流程。
    /// </summary>
    public void CancelRebinding()
    {
        if (rebindOperation == null)
        {
            return;
        }

        rebindOperation.Cancel();
    }

    /// <summary>
    /// 刷新所有按键绑定行的当前按键文本。
    /// </summary>
    public void RefreshBindingLabels()
    {
        foreach (OptionsBindingRow row in view.bindingRows)
        {
            string path = row.action.bindings[row.bindingIndex].effectivePath;
            string label = InputControlPath.ToHumanReadableString(
                path,
                InputControlPath.HumanReadableStringOptions.OmitDevice);
            if (string.IsNullOrEmpty(label))
            {
                row.valueText.text = "未设置";
            }
            else
            {
                row.valueText.text = label;
            }
        }
    }

    /// <summary>
    /// 恢复操控页签的默认配置与按键绑定。
    /// </summary>
    public void ApplyControlsDefaults()
    {
        view.invertYToggle.isOn = false;
        SetAimMode(0);
        view.sensitivitySliderX.value = RE4RThirdPersonCamera.DefaultHorizontalSensitivity;
        view.sensitivitySliderY.value = RE4RThirdPersonCamera.DefaultVerticalSensitivity;
        view.aimSensitivitySlider.value = RE4RThirdPersonCamera.DefaultAimSensitivity;
        InputBindingPersistence.RestoreDefault(owner.inputActionAsset);
        LeonInputBridge.ReloadAllBindingOverrides();
        RefreshBindingLabels();
        view.statusText.text = "操控按键、纵轴方向和镜头灵敏度已恢复为默认值。";
    }

    /// <summary>
    /// 返回与标题设置页一致的最新默认按键绑定清单。
    /// </summary>
    public static List<OptionsTabManager.BindingConfig> CreateDefaultBindingConfigs()
    {
        return new List<OptionsTabManager.BindingConfig>
        {
            new OptionsTabManager.BindingConfig { displayName = "向前移动", actionName = "Move", compositePart = "Up" },
            new OptionsTabManager.BindingConfig { displayName = "向后移动", actionName = "Move", compositePart = "Down" },
            new OptionsTabManager.BindingConfig { displayName = "向左移动", actionName = "Move", compositePart = "Left" },
            new OptionsTabManager.BindingConfig { displayName = "向右移动", actionName = "Move", compositePart = "Right" },
            new OptionsTabManager.BindingConfig { displayName = "瞄准", actionName = "Aim" },
            new OptionsTabManager.BindingConfig { displayName = "射击", actionName = "Shoot" },
            new OptionsTabManager.BindingConfig { displayName = "装填", actionName = "Reload" },
            new OptionsTabManager.BindingConfig { displayName = "招架", actionName = "Parry" },
            new OptionsTabManager.BindingConfig { displayName = "武器快捷槽 1", actionName = "QuickSelect1" },
            new OptionsTabManager.BindingConfig { displayName = "武器快捷槽 2", actionName = "QuickSelect2" },
            new OptionsTabManager.BindingConfig { displayName = "武器快捷槽 3", actionName = "QuickSelect3" },
            new OptionsTabManager.BindingConfig { displayName = "武器快捷槽 4", actionName = "QuickSelect4" },
            new OptionsTabManager.BindingConfig { displayName = "武器快捷槽 5", actionName = "QuickSelect5" },
            new OptionsTabManager.BindingConfig { displayName = "武器快捷槽 6", actionName = "QuickSelect6" },
            new OptionsTabManager.BindingConfig { displayName = "武器快捷槽 7", actionName = "QuickSelect7" },
            new OptionsTabManager.BindingConfig { displayName = "武器快捷槽 8", actionName = "QuickSelect8" },
            new OptionsTabManager.BindingConfig { displayName = "互动／拾取", actionName = "Interact" },
            new OptionsTabManager.BindingConfig { displayName = "奔跑", actionName = "Sprint" },
            new OptionsTabManager.BindingConfig { displayName = "蹲伏", actionName = "Crouch" },
            new OptionsTabManager.BindingConfig { displayName = "自由视角", actionName = "FreeLook" },
            new OptionsTabManager.BindingConfig { displayName = "打开背包", actionName = "Inventory" },
            new OptionsTabManager.BindingConfig { displayName = "整理背包", actionName = "Sort" },
            new OptionsTabManager.BindingConfig { displayName = "暂停", actionName = "Pause" }
        };
    }

    private static bool IsKeyboardOrMouse(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return path.StartsWith("<Keyboard>", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("<Mouse>", StringComparison.OrdinalIgnoreCase);
    }

    private void OnInvertYChanged(bool inverted)
    {
        NotifyAdjustment();
        ResolveCameraController();
        SettingsApplicationAdapter.ModifyVerticalAxis(inverted, cameraController);
        if (inverted)
        {
            view.statusText.text = "纵轴方向已反转。";
        }
        else
        {
            view.statusText.text = "纵轴方向已恢复默认。";
        }
    }

    private void OnSensitivityChanged(float value)
    {
        NotifyAdjustment();
        ResolveCameraController();
        SettingsApplicationAdapter.ModifySensitivity(
            view.sensitivitySliderX.value,
            view.sensitivitySliderY.value,
            view.aimSensitivitySlider.value,
            cameraController);
        UpdateSensitivityValues();
        view.statusText.text = "镜头灵敏度已更新。";
    }

    private void ResolveCameraController()
    {
        if (cameraController != null)
        {
            return;
        }

        cameraController = UnityEngine.Object.FindFirstObjectByType<RE4CameraController>(FindObjectsInactive.Include);
    }

    private void UpdateSensitivityValues()
    {
        if (view.sensitivityValueX != null)
        {
            view.sensitivityValueX.text = view.sensitivitySliderX.value.ToString("0.0");
        }

        if (view.sensitivityValueY != null)
        {
            view.sensitivityValueY.text = view.sensitivitySliderY.value.ToString("0.0");
        }

        if (view.aimSensitivityValue != null)
        {
            view.aimSensitivityValue.text = view.aimSensitivitySlider.value.ToString("0.0");
        }
    }

    private void UpdateAimModeUI(int mode)
    {
        if (view.aimModeHoldButton != null)
        {
            Image holdImg = view.aimModeHoldButton.image;
            if (mode == 0)
            {
                holdImg.color = new Color(.80f, .82f, .76f, .23f);
            }
            else
            {
                holdImg.color = new Color(1f, 1f, 1f, .035f);
            }

            Text label = view.aimModeHoldButton.GetComponentInChildren<Text>();
            if (label != null)
            {
                if (mode == 0)
                {
                    label.text = "● 长按";
                }
                else
                {
                    label.text = "长按";
                }
            }
        }

        if (view.aimModeToggleButton != null)
        {
            Image toggleImg = view.aimModeToggleButton.image;
            if (mode == 1)
            {
                toggleImg.color = new Color(.80f, .82f, .76f, .23f);
            }
            else
            {
                toggleImg.color = new Color(1f, 1f, 1f, .035f);
            }

            Text label = view.aimModeToggleButton.GetComponentInChildren<Text>();
            if (label != null)
            {
                if (mode == 1)
                {
                    label.text = "● 切换";
                }
                else
                {
                    label.text = "切换";
                }
            }
        }
    }

    private void SetInteractable(bool interactable)
    {
        foreach (Button tab in view.tabButtons)
        {
            if (tab != null)
            {
                tab.interactable = interactable;
            }
        }

        foreach (OptionsBindingRow row in view.bindingRows)
        {
            if (row.button != null)
            {
                row.button.interactable = interactable;
            }
        }
    }

    private OptionsBindingRow FindConflict(OptionsBindingRow source, string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (OptionsBindingRow row in view.bindingRows)
        {
            if (row == source)
            {
                continue;
            }

            if (string.Equals(
                row.action.bindings[row.bindingIndex].effectivePath,
                path,
                StringComparison.OrdinalIgnoreCase))
            {
                return row;
            }
        }

        return null;
    }

    private void FinishRebinding(OptionsBindingRow row, bool actionWasEnabled)
    {
        if (rebindOperation != null)
        {
            rebindOperation.Dispose();
        }

        rebindOperation = null;
        if (actionWasEnabled)
        {
            row.action.Enable();
        }

        RefreshBindingLabels();
        SetInteractable(true);
    }

    private void NotifyAdjustment()
    {
        if (playSettingAdjustment != null)
        {
            playSettingAdjustment.Invoke();
        }
    }

    private bool IsHidingNow()
    {
        if (isHiding != null)
        {
            return isHiding.Invoke();
        }

        return false;
    }
}

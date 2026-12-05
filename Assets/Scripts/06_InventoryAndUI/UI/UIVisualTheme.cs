using UnityEngine;

/// <summary>
/// 集中保存界面视觉素材。
/// 创建资源后可在检视面板中直接拖入图片，逻辑脚本无需依赖具体美术文件路径。
/// </summary>
[CreateAssetMenu(fileName = "界面视觉主题", menuName = "游戏界面/视觉主题")]
public class UIVisualTheme : ScriptableObject
{
    [Header("原版菜单素材")]
    public Sprite originalSelectionBand;
    public Material originalSelectionMaterial;
    public Material originalBackdropMaterial;
    public Sprite originalConfirmKey;
    public Sprite originalBackKey;
    [Header("章节加载界面")]
    [Tooltip("开始游戏与结算重开进入村庄时显示的章节加载背景图。")]
    public Texture2D chapterLoadingBackdrop;
    [Header("统一菜单排版")]
    public Font interfaceFont;
    public Color menuText = new Color(0.88f, 0.86f, 0.80f, 1f);
    public Color menuMuted = new Color(0.51f, 0.53f, 0.50f, 1f);
    public Color menuPanel = new Color(0.027f, 0.032f, 0.030f, 0.88f);
    public Color menuSelection = new Color(0.55f, 0.59f, 0.53f, 0.22f);
    public Color menuLine = new Color(0.64f, 0.65f, 0.59f, 0.3f);
    public float menuTransition = 0.2f;
    public float rowHeight = 58f;
    [Header("战斗界面")]
    public Sprite combatHudFrame;
    public Sprite healthFrame;
    public Sprite healthFill;
    public Sprite ammoFrame;
    public Sprite weaponFrame;
    public Sprite crosshair;
    public Sprite damageVignette;
    [Header("通用面板")]
    public Sprite pauseBackground;
    public Sprite panelBackground;
    public Sprite dialogBackground;
    public Sprite selectionIndicator;
    [Header("按钮")]
    public Sprite buttonNormal;
    public Sprite buttonHighlighted;
    public Sprite buttonPressed;
    public Sprite buttonDisabled;
    [Header("背包与存储")]
    public Sprite inventoryBackground;
    public Sprite inventorySlot;
    public Sprite inventorySlotSelected;
    public Sprite storageBackground;
    [Header("光标")]
    public Texture2D cursorDefault;
    public Texture2D cursorHighlighted;
    [Header("主题颜色")]
    public Color primaryColor = new Color(0.72f, 0.78f, 0.72f, 1f);
    public Color accentColor = new Color(0.52f, 0.08f, 0.06f, 1f);
    public Color disabledColor = new Color(0.35f, 0.35f, 0.35f, 0.65f);
    public Sprite GetSprite(UIVisualRole role)
    {
        switch (role)
        {
            case UIVisualRole.CombatHudFrame:
                return combatHudFrame;
            case UIVisualRole.HealthFrame:
                return healthFrame;
            case UIVisualRole.HealthFill:
                return healthFill;
            case UIVisualRole.AmmoFrame:
                return ammoFrame;
            case UIVisualRole.WeaponFrame:
                return weaponFrame;
            case UIVisualRole.Crosshair:
                return crosshair;
            case UIVisualRole.DamageVignette:
                return damageVignette;
            case UIVisualRole.PauseBackground:
                return pauseBackground;
            case UIVisualRole.PanelBackground:
                return panelBackground;
            case UIVisualRole.DialogBackground:
                return dialogBackground;
            case UIVisualRole.SelectionIndicator:
                return selectionIndicator;
            case UIVisualRole.ButtonNormal:
                return buttonNormal;
            case UIVisualRole.ButtonHighlighted:
                return buttonHighlighted;
            case UIVisualRole.ButtonPressed:
                return buttonPressed;
            case UIVisualRole.ButtonDisabled:
                return buttonDisabled;
            case UIVisualRole.InventoryBackground:
                return inventoryBackground;
            case UIVisualRole.InventorySlot:
                return inventorySlot;
            case UIVisualRole.InventorySlotSelected:
                return inventorySlotSelected;
            case UIVisualRole.StorageBackground:
                return storageBackground;
            default:
                return null;
        }
    }
}

/// <summary>界面视觉主题角色标识（决定配图与配色槽位）。</summary>
public enum UIVisualRole
{
    None,
    CombatHudFrame,
    HealthFrame,
    HealthFill,
    AmmoFrame,
    WeaponFrame,
    Crosshair,
    DamageVignette,
    PauseBackground,
    PanelBackground,
    DialogBackground,
    SelectionIndicator,
    ButtonNormal,
    ButtonHighlighted,
    ButtonPressed,
    ButtonDisabled,
    InventoryBackground,
    InventorySlot,
    InventorySlotSelected,
    StorageBackground
}

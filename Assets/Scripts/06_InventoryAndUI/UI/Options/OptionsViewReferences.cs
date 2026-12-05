using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 选项面板单条按键绑定行的运行时引用。
/// </summary>
public sealed class OptionsBindingRow
{
    /// <summary>对应的输入动作。</summary>
    public InputAction action;
    /// <summary>绑定槽位索引。</summary>
    public int bindingIndex;
    /// <summary>界面显示名称。</summary>
    public string displayName;
    /// <summary>行按钮。</summary>
    public Button button;
    /// <summary>当前按键文案。</summary>
    public Text valueText;
}

/// <summary>
/// 选项面板动态构建出的 UI 控件集合，由视图构建器生成并交给门面与各页签模块读取。
/// </summary>
public sealed class OptionsViewReferences
{
    /// <summary>顶部页签按钮集合。</summary>
    public readonly List<Button> tabButtons = new List<Button>();
    /// <summary>顶部页签文字集合。</summary>
    public readonly List<Text> tabTexts = new List<Text>();
    /// <summary>三个分页根节点。</summary>
    public readonly List<UnityEngine.GameObject> pages = new List<UnityEngine.GameObject>();
    /// <summary>按键绑定行集合。</summary>
    public readonly List<OptionsBindingRow> bindingRows = new List<OptionsBindingRow>();

    /// <summary>总音量滑块。</summary>
    public Slider masterVolumeSlider;
    /// <summary>总音量百分比文本。</summary>
    public Text masterVolumeValue;
    /// <summary>音量图标。</summary>
    public Image volumeIcon;

    /// <summary>分辨率下拉框。</summary>
    public Dropdown resolutionDropdown;
    /// <summary>画质预设下拉框。</summary>
    public Dropdown qualityDropdown;
    /// <summary>帧率上限下拉框。</summary>
    public Dropdown frameRateDropdown;
    /// <summary>抗锯齿下拉框。</summary>
    public Dropdown antiAliasingDropdown;
    /// <summary>图形接口下拉框。</summary>
    public Dropdown graphicsApiDropdown;
    /// <summary>垂直同步开关。</summary>
    public Toggle vSyncToggle;
    /// <summary>全屏显示开关。</summary>
    public Toggle fullscreenToggle;

    /// <summary>反转纵轴开关。</summary>
    public Toggle invertYToggle;
    /// <summary>横向灵敏度滑块。</summary>
    public Slider sensitivitySliderX;
    /// <summary>纵向灵敏度滑块。</summary>
    public Slider sensitivitySliderY;
    /// <summary>瞄准灵敏度滑块。</summary>
    public Slider aimSensitivitySlider;
    /// <summary>横向灵敏度数值文本。</summary>
    public Text sensitivityValueX;
    /// <summary>纵向灵敏度数值文本。</summary>
    public Text sensitivityValueY;
    /// <summary>瞄准灵敏度数值文本。</summary>
    public Text aimSensitivityValue;
    /// <summary>瞄准长按模式按钮。</summary>
    public Button aimModeHoldButton;
    /// <summary>瞄准切换模式按钮。</summary>
    public Button aimModeToggleButton;

    /// <summary>右侧说明标题。</summary>
    public Text descriptionTitle;
    /// <summary>右侧说明正文。</summary>
    public Text descriptionBody;
    /// <summary>右侧底部状态提示文本。</summary>
    public Text statusText;
    /// <summary>恢复默认按钮。</summary>
    public Button restoreButton;
}

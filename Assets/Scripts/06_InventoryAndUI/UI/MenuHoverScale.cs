using UnityEngine;
using UnityEngine.EventSystems;
using System.Collections.Generic;

/// <summary>
/// Mac Dock 风格菜单联动缩放
/// 鼠标悬停某个菜单项时，该项放大、其他项同步缩小，移出后全部恢复
/// 纯 UGUI 实现，不依赖第三方插件
/// </summary>
public class MenuHoverScale : MonoBehaviour
{
    [Header("菜单项（按顺序赋值）")]
    public RectTransform[] menuItems;
    [Header("缩放参数")]
    public float hoverScale = 1.18f;
    public float shrinkScale = 0.88f;
    public float defaultScale = 1f;
    [Header("透明度参数")]
    [Range(0f, 1f)]
    public float hoverAlpha = 1f;
    [Range(0f, 1f)]
    public float shrinkAlpha = 0.4f;
    [Range(0f, 1f)]
    public float defaultAlpha = 0.7f;
    [Header("过渡")]
    public float transitionDuration = 0.25f;
    public AnimationCurve easingCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    /// <summary>当前悬停索引，-1 表示无悬停</summary>
    private int hoveredIndex = -1;
    /// <summary>每个项关联的 CanvasGroup（透明度控制）</summary>
    private CanvasGroup[] canvasGroups;
    /// <summary>每个项的原始缩放（缓存）</summary>
    private Vector3[] originalScales;
    /// <summary>每个项当前过渡的开始缩放</summary>
    private float[] fromScales;
    /// <summary>每个项当前过渡的目标缩放</summary>
    private float[] toScales;
    /// <summary>每个项当前过渡的开始透明度</summary>
    private float[] fromAlphas;
    /// <summary>每个项当前过渡的目标透明度</summary>
    private float[] toAlphas;
    /// <summary>过渡计时器</summary>
    private float transitionTimer;
    /// <summary>是否正在过渡</summary>
    private bool isTransitioning;
    void Start()
    {
        if (menuItems == null || menuItems.Length == 0)
        {
            // 自动收集子节点
            menuItems = new RectTransform[transform.childCount];
            for (int i = 0; i < transform.childCount; i++)
            {
                menuItems[i] = transform.GetChild(i) as RectTransform;
            }
        }

        int count = menuItems.Length;
        canvasGroups = new CanvasGroup[count];
        originalScales = new Vector3[count];
        fromScales = new float[count];
        toScales = new float[count];
        fromAlphas = new float[count];
        toAlphas = new float[count];
        for (int i = 0; i < count; i++)
        {
            if (menuItems[i] == null)
            {
                continue;
            }

            originalScales[i] = menuItems[i].localScale;
            // 获取或添加 CanvasGroup
            canvasGroups[i] = menuItems[i].GetComponent<CanvasGroup>();
            if (canvasGroups[i] == null)
            {
                canvasGroups[i] = menuItems[i].gameObject.AddComponent<CanvasGroup>();
            }

            // 获取或添加事件触发器
            EventTrigger trigger = menuItems[i].GetComponent<EventTrigger>();
            if (trigger == null)
            {
                trigger = menuItems[i].gameObject.AddComponent<EventTrigger>();
            }

            // 绑定 PointerEnter
            EventTrigger.Entry enterEntry = new EventTrigger.Entry();
            enterEntry.eventID = EventTriggerType.PointerEnter;
            int capturedIndex = i;
            enterEntry.callback.AddListener(( /* 中文含义：当前基础事件配置。 */data) => OnItemHover(capturedIndex));
            trigger.triggers.Add(enterEntry);
            // 绑定 PointerExit
            EventTrigger.Entry exitEntry = new EventTrigger.Entry();
            exitEntry.eventID = EventTriggerType.PointerExit;
            exitEntry.callback.AddListener(( /* 中文含义：当前基础事件配置。 */data) => OnItemUnhover(capturedIndex));
            trigger.triggers.Add(exitEntry);
            // 初始状态
            fromScales[i] = defaultScale;
            toScales[i] = defaultScale;
            fromAlphas[i] = defaultAlpha;
            toAlphas[i] = defaultAlpha;
        }
    }

    void Update()
    {
        if (!isTransitioning)
        {
            return;
        }

        transitionTimer += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(transitionTimer / transitionDuration);
        float curvedT = easingCurve.Evaluate(t);
        for (int i = 0; i < menuItems.Length; i++)
        {
            if (menuItems[i] == null)
            {
                continue;
            }

            float s = Mathf.Lerp(fromScales[i], toScales[i], curvedT);
            menuItems[i].localScale = originalScales[i] * s;
            if (canvasGroups[i] != null)
            {
                canvasGroups[i].alpha = Mathf.Lerp(fromAlphas[i], toAlphas[i], curvedT);
            }
        }

        if (t >= 1f)
        {
            isTransitioning = false;
        }
    }

    /// <summary>鼠标进入某个菜单项</summary>
    void OnItemHover(int index)
    {
        // 如果已在同目标过渡中，不重复触发
        if (hoveredIndex == index)
        {
            return;
        }

        hoveredIndex = index;
        StartTransition(index);
    }

    /// <summary>鼠标离开某个菜单项</summary>
    void OnItemUnhover(int index)
    {
        // 只有当离开的是当前悬停项时，才取消悬停
        if (hoveredIndex != index)
        {
            return;
        }

        hoveredIndex = -1;
        StartTransition(-1);
    }

    /// <summary>开始过渡到新状态</summary>
    void StartTransition(int newHovered)
    {
        // 记录当前值作为起点
        for (int i = 0; i < menuItems.Length; i++)
        {
            if (menuItems[i] == null)
            {
                continue;
            }

            fromScales[i] = menuItems[i].localScale.x / originalScales[i].x;
            // 赋值前保存的目标来源透明度集合。
            float[] assignmentReceiver1 = fromAlphas;
            int assignmentIndex2 = i;
            if (canvasGroups[i] != null)
            {
                assignmentReceiver1[assignmentIndex2] = canvasGroups[i].alpha;
            }
            else
            {
                assignmentReceiver1[assignmentIndex2] = defaultAlpha;
            }
        }

        // 设定目标值
        if (newHovered >= 0)
        {
            for (int i = 0; i < menuItems.Length; i++)
            {
                if (i == newHovered)
                {
                    toScales[i] = hoverScale;
                    toAlphas[i] = hoverAlpha;
                }
                else
                {
                    toScales[i] = shrinkScale;
                    toAlphas[i] = shrinkAlpha;
                }
            }
        }
        else
        {
            // 全部恢复默认
            for (int i = 0; i < menuItems.Length; i++)
            {
                toScales[i] = defaultScale;
                toAlphas[i] = defaultAlpha;
            }
        }

        transitionTimer = 0f;
        isTransitioning = true;
    }

    /// <summary>外部强制设置悬停项（用于键盘导航联动）</summary>
    public void SetHoveredIndex(int index)
    {
        if (hoveredIndex == index)
        {
            return;
        }

        hoveredIndex = index;
        StartTransition(index);
    }

    /// <summary>外部清除悬停</summary>
    public void ClearHover()
    {
        if (hoveredIndex == -1)
        {
            return;
        }

        hoveredIndex = -1;
        StartTransition(-1);
    }

    /// <summary>重新初始化（菜单结构变化时调用）</summary>
    public void RefreshItems()
    {
        Start();
    }
}

using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;

/// <summary>标题与章节名逐字打印演出组件。</summary>
[DefaultExecutionOrder(100)]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "标题逐字演出")]
public class TitleTypewriterPresentation : MonoBehaviour
{
    [Header("标题资源")]
    [UnityEngine.Serialization.FormerlySerializedAs("标题容器")]
    [UnityEngine.InspectorName("标题容器")]
    public Text titleContainer;
    [UnityEngine.Serialization.FormerlySerializedAs("标题字体")]
    [UnityEngine.InspectorName("标题字体")]
    public Font titleFont;
    [UnityEngine.Serialization.FormerlySerializedAs("字面材质")]
    [UnityEngine.InspectorName("字面材质")]
    public Material textFaceMaterial;
    [Header("演出节奏")]
    [UnityEngine.Serialization.FormerlySerializedAs("起始延迟")]
    [UnityEngine.InspectorName("起始延迟")]
    public float startingDelay = 0.25f;
    /// <summary>逐字显示时两个字符之间的等待时间。</summary>
    [UnityEngine.Serialization.FormerlySerializedAs("字间延迟")]
    [UnityEngine.InspectorName("字间延迟")]
    public float characterSpacingDelay = 0.105f;
    /// <summary>逐字显示时每个字符的出现时长。</summary>
    [UnityEngine.Serialization.FormerlySerializedAs("单字时长")]
    [UnityEngine.InspectorName("单字时长")]
    public float singleCharacterDuration = 0.65f;
    [UnityEngine.Serialization.FormerlySerializedAs("提示延迟")]
    [UnityEngine.InspectorName("提示延迟")]
    public float promptDelay = 0.3f;
    public bool Complete { get; private set; }

    readonly List<Text> character = new List<Text>();
    readonly List<Material> materialValue = new List<Material>();
    readonly List<Outline> characterEdge = new List<Outline>();
    readonly List<float> characterWidth = new List<float>();
    float timer;
    Vector2 lastSize;
    const string lettering = "RESIDENT EVIL 4";
    void Start()
    {
        if (titleContainer == null || titleFont == null)
        {
            Complete = true;
            return;
        }

        titleContainer.text = "ResidentEvil4";
        titleContainer.enabled = false;
        for (int i = 0; i < lettering.Length; i++)
        {
            var objectValue = new GameObject("标题字符" + i, typeof(RectTransform));
            objectValue.transform.SetParent(titleContainer.transform, false);
            var textValue = objectValue.AddComponent<Text>();
            textValue.font = titleFont;
            textValue.fontSize = 180;
            textValue.fontStyle = FontStyle.Bold;
            textValue.text = lettering[i].ToString();
            textValue.alignment = TextAnchor.MiddleCenter;
            textValue.horizontalOverflow = HorizontalWrapMode.Overflow;
            textValue.verticalOverflow = VerticalWrapMode.Overflow;
            textValue.raycastTarget = false;
            textValue.color = new Color(1, 1, 1, 0);
            var transformValue = textValue.rectTransform;
            transformValue.anchorMin = transformValue.anchorMax = new Vector2(0, .5f);
            transformValue.sizeDelta = new Vector2(240, 300);
            character.Add(textValue);
            var addThick = objectValue.AddComponent<Outline>();
            addThick.effectDistance = new Vector2(2.5f, .3f);
            addThick.useGraphicAlpha = false;
            characterEdge.Add(addThick);
            global::System.Collections.Generic.List<float> callReceiver2 = characterWidth;
            // 分支选出的48。
            float selectedValue1;
            if (lettering[i] == ' ')
            {
                selectedValue1 = 48;
            }
            else
            {
                selectedValue1 = textValue.preferredWidth + 4;
            }

            callReceiver2.Add(selectedValue1);
            if (textFaceMaterial != null)
            {
                var instance = new Material(textFaceMaterial);
                instance.SetFloat("_Seed", i * 3.17f);
                textValue.material = instance;
                materialValue.Add(instance);
            }
        }

        Typography();
    }

    void Typography()
    {
        var sizeValue = titleContainer.rectTransform.rect.size;
        lastSize = sizeValue;
        float totalWidth = 0;
        foreach (var width in characterWidth)
        {
            totalWidth += width;
        }

        float horizontalDirectionRatio = sizeValue.x / Mathf.Max(1, totalWidth);
        float verticalDirectionRatio = sizeValue.y / 136f;
        float position = 0;
        for (int i = 0; i < character.Count; i++)
        {
            character[i].rectTransform.anchoredPosition = new Vector2((position + characterWidth[i] * .5f) * horizontalDirectionRatio, 0);
            character[i].rectTransform.localScale = new Vector3(horizontalDirectionRatio, verticalDirectionRatio, 1);
            position += characterWidth[i];
        }
    }

    void Update()
    {
        if (character.Count == 0)
        {
            return;
        }

        timer += Time.unscaledDeltaTime;
        if (titleContainer.rectTransform.rect.size != lastSize)
        {
            Typography();
        }

        float totalWidth = 0;
        foreach (var width in characterWidth)
        {
            totalWidth += width;
        }

        float horizontalDirectionRatio = lastSize.x / Mathf.Max(1, totalWidth);
        float verticalDirectionRatio = lastSize.y / 136f;
        for (int i = 0; i < character.Count; i++)
        {
            float progress = Mathf.Clamp01((timer - startingDelay - i * characterSpacingDelay) / singleCharacterDuration);
            float ease = progress * progress * (3 - 2 * progress);
            Color colorValue;
            if (i == 0 || i == 9)
            {
                colorValue = new Color(.71f, .12f, .13f);
            }
            else
            {
                colorValue = new Color(.87f, .86f, .81f);
            }

            float firstAppearance = Mathf.Clamp01(timer / Mathf.Max(.01f, startingDelay));
            colorValue *= Mathf.Lerp(.27f, 1, ease);
            colorValue.a = Mathf.Lerp(.28f, 1, ease) * firstAppearance;
            character[i].color = colorValue;
            characterEdge[i].effectColor = colorValue;
            character[i].rectTransform.localScale = new Vector3(horizontalDirectionRatio * Mathf.Lerp(.91f, 1, ease), verticalDirectionRatio * Mathf.Lerp(.96f, 1, ease), 1);
            if (i < materialValue.Count)
            {
                materialValue[i].SetFloat("_Progress", ease);
            }
        }

        Complete = timer >= startingDelay + (character.Count - 1) * characterSpacingDelay + singleCharacterDuration + promptDelay;
    }

    public void Skip()
    {
        timer = 100;
    }

    void OnDestroy()
    {
        foreach (var instance in materialValue)
        {
            if (instance != null)
            {
                Destroy(instance);
            }
        }
    }
}

using UnityEngine;

/// <summary>菜单环境仅运行展示动态，计时不受暂停影响。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "村庄菜单氛围")]
public class VillageMenuAtmosphere : MonoBehaviour
{
    [Header("环境动态")]
    [UnityEngine.Serialization.FormerlySerializedAs("火光")]
    [UnityEngine.InspectorName("火光")]
    public Light[] firelight;
    [UnityEngine.Serialization.FormerlySerializedAs("基础亮度")]
    [UnityEngine.InspectorName("基础亮度")]
    public float baseBrightness = .65f;
    [UnityEngine.Serialization.FormerlySerializedAs("波动幅度")]
    [UnityEngine.InspectorName("波动幅度")]
    public float oscillationAmplitude = .16f;
    [Header("街道横移")]
    [UnityEngine.Serialization.FormerlySerializedAs("展示相机")]
    [UnityEngine.InspectorName("展示相机")]
    public Camera presentationCamera;
    [UnityEngine.Serialization.FormerlySerializedAs("横移幅度")]
    [UnityEngine.InspectorName("横移幅度")]
    public float strafeAmplitude = 1.1f;
    /// <summary>效果往返变化一轮的持续时间。</summary>
    [UnityEngine.Serialization.FormerlySerializedAs("往返周期")]
    [UnityEngine.InspectorName("往返周期")]
    public float roundTripCycle = 100f;
    Vector3 startingPosition;
    float timer;
    void Start()
    {
        if (presentationCamera != null)
        {
            startingPosition = presentationCamera.transform.position;
        }
    }

    void Update()
    {
        timer += Time.unscaledDeltaTime;
        if (presentationCamera != null)
        {
            presentationCamera.transform.position = startingPosition + presentationCamera.transform.right * (Mathf.Sin(timer * Mathf.PI * 2 / Mathf.Max(10, roundTripCycle)) * strafeAmplitude);
        }

        if (firelight == null)
        {
            return;
        }

        for (int i = 0; i < firelight.Length; i++)
        {
            if (firelight[i] != null)
            {
                firelight[i].intensity = baseBrightness + Mathf.Sin(timer * 3.1f + i) * oscillationAmplitude + Mathf.Sin(timer * 7.7f + i * 2f) * oscillationAmplitude * .35f;
            }
        }
    }
}

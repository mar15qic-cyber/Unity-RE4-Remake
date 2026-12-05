using UnityEngine;

/// <summary>启动时将共享村庄日间光照配置应用到场景主平行光。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "村庄日间应用")]
public class VillageDaylightApplier : MonoBehaviour
{
    [Header("共享日间配置")]
    [UnityEngine.Serialization.FormerlySerializedAs("配置")]
    [UnityEngine.InspectorName("配置")]
    public VillageDaylightConfiguration configuration;
    [UnityEngine.Serialization.FormerlySerializedAs("日光")]
    [UnityEngine.InspectorName("日光")]
    public Light sunlight;
    void Start()
    {
        if (configuration != null)
        {
            configuration.Apply(sunlight);
        }
    }
}

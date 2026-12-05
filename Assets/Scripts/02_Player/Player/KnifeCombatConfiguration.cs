using System;
using UnityEngine;
using GameArchitecture;

[Serializable]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "小刀片段配置")]
public sealed class KnifeActionConfiguration
{
    [Header("制作源与拆分起点")]
    public AnimationClip sourceClip;
    [Tooltip("前刺确认命中敌人后采样的配对攻击姿态")]
    public AnimationClip confirmedHitClip;
    public float sourceStart;
    [Tooltip("格挡起手和收势的动画倍率。命中、弹反窗口与前刺收招沿用各自时序。")]
    [Min(0.1f)]
    public float guardPlaybackSpeed = 1f;
    [Header("动作与片段")]
    [UnityEngine.Serialization.FormerlySerializedAs("动作")]
    [UnityEngine.InspectorName("动作")]
    [Newtonsoft.Json.JsonProperty("动作")]
    public KnifeAction action;
    [UnityEngine.Serialization.FormerlySerializedAs("片段")]
    [UnityEngine.InspectorName("片段")]
    [Newtonsoft.Json.JsonProperty("片段")]
    public AnimationClip clip;
    [UnityEngine.Serialization.FormerlySerializedAs("时序")]
    [UnityEngine.InspectorName("时序")]
    [Newtonsoft.Json.JsonProperty("时序")]
    public KnifeActionTiming timing;
    [Header("实际刀刃采样")]
    [UnityEngine.Serialization.FormerlySerializedAs("刀根轨迹")]
    [UnityEngine.InspectorName("刀根轨迹")]
    [Newtonsoft.Json.JsonProperty("刀根轨迹")]
    public Vector3[] bladeBaseTrajectory;
    [UnityEngine.Serialization.FormerlySerializedAs("刀尖轨迹")]
    [UnityEngine.InspectorName("刀尖轨迹")]
    [Newtonsoft.Json.JsonProperty("刀尖轨迹")]
    public Vector3[] bladeTipTrajectory;
    [UnityEngine.Serialization.FormerlySerializedAs("采样间隔")]
    [UnityEngine.InspectorName("采样间隔")]
    [Newtonsoft.Json.JsonProperty("采样间隔")]
    public float sampleInterval = 1f / 120f;
    public Vector3[] planarRootTrajectory;

    internal float PlaybackSpeed
    {
        get
        {
            if (guardPlaybackSpeed > 0f && action is (KnifeAction.EnterGuard or KnifeAction.LowerGuard))
            {
                return guardPlaybackSpeed;
            }
            return 1f;
        }
    }

    internal float SourceTimeAt(double elapsed)
    {
        return sourceStart + (float)elapsed * PlaybackSpeed;
    }

    internal bool HasPlanarRoot => planarRootTrajectory != null && planarRootTrajectory.Length > 1;

    internal Vector3 PlanarRootAt(double time)
    {
        float sample = Mathf.Clamp((float)time / sampleInterval, 0f, planarRootTrajectory.Length - 1);
        int index = Mathf.Min(Mathf.FloorToInt(sample), planarRootTrajectory.Length - 2);
        return Vector3.Lerp(planarRootTrajectory[index], planarRootTrajectory[index + 1], sample - index);
    }
    public string StateName
    {
        get
        {
            return "KnifeAction_" + (int)action;
        }
    }

    public string StatePath => "Weapon Action SM.小刀重构." + StateName;

    public bool GetTrajectory(double time, out Vector3 root, out Vector3 tip)
    {
        root = tip = default;
        if (bladeBaseTrajectory == null || bladeTipTrajectory == null || bladeBaseTrajectory.Length < 2 || bladeBaseTrajectory.Length != bladeTipTrajectory.Length)
        {
            return false;
        }

        float position = Mathf.Clamp((float)time / sampleInterval, 0, bladeBaseTrajectory.Length - 1);
        int left = Mathf.Min(Mathf.FloorToInt(position), bladeBaseTrajectory.Length - 2);
        root = Vector3.Lerp(bladeBaseTrajectory[left], bladeBaseTrajectory[left + 1], position - left);
        tip = Vector3.Lerp(bladeTipTrajectory[left], bladeTipTrajectory[left + 1], position - left);
        return true;
    }
}

/// <summary>玩家控制、动作与运动使用的共享配置资产 KnifeCombatConfiguration；通过序列化引用交给宿主读取，不在此说明中推断实例状态归属。</summary>
[CreateAssetMenu(menuName = "战斗/小刀战斗配置", fileName = "小刀战斗配置")]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "小刀战斗配置")]
public sealed class KnifeCombatConfiguration : ScriptableObject
{
    [Header("已验收预览求值")]
    public GameObject poseSkeleton;
    public AnimationClip previewIdle;
    public AnimationClip previewLocomotionIdle;
    public AnimationClip[] previewLocomotion;

    [Tooltip("站定持刀格挡时的左转下半身片段。")]
    public AnimationClip guardTurnLeft;

    [Tooltip("站定持刀格挡时的右转下半身片段。")]
    public AnimationClip guardTurnRight;
    [Header("动作时序")]
    [UnityEngine.Serialization.FormerlySerializedAs("动作片段")]
    [UnityEngine.InspectorName("动作片段")]
    public KnifeActionConfiguration[] actionClip;
    [Header("招架规则")]
    [UnityEngine.Serialization.FormerlySerializedAs("完美窗口")]
    [UnityEngine.InspectorName("完美窗口")]
    public float perfectWindow = .11f;
    [UnityEngine.Serialization.FormerlySerializedAs("短按窗口")]
    [UnityEngine.InspectorName("短按窗口")]
    public float tapWindow = .34f;

    internal float EffectiveTapWindow => Mathf.Max(tapWindow, .34f);
    [UnityEngine.Serialization.FormerlySerializedAs("防守总角度")]
    [UnityEngine.InspectorName("防守总角度")]
    public float guardTotalAngle = 120f;
    [UnityEngine.Serialization.FormerlySerializedAs("普通停顿")]
    [UnityEngine.InspectorName("普通停顿")]
    public float normalHitStop = .035f;
    [UnityEngine.Serialization.FormerlySerializedAs("完美停顿")]
    [UnityEngine.InspectorName("完美停顿")]
    public float perfectHitStop = .065f;
    [Header("过渡")]
    [UnityEngine.Serialization.FormerlySerializedAs("常规混合")]
    [UnityEngine.InspectorName("常规混合")]
    public float normalBlend = .08f;
    [UnityEngine.Serialization.FormerlySerializedAs("接触混合")]
    [UnityEngine.InspectorName("接触混合")]
    public float contactBlend = .04f;
    [Header("移动与辅助")]
    [UnityEngine.Serialization.FormerlySerializedAs("防守步速比例")]
    [UnityEngine.InspectorName("防守步速比例")]
    public float guardWalkSpeedRatio = .7f;
    [UnityEngine.Serialization.FormerlySerializedAs("攻击步速比例")]
    [UnityEngine.InspectorName("攻击步速比例")]
    public float attackWalkSpeedRatio = .45f;
    [UnityEngine.Serialization.FormerlySerializedAs("有效段步速比例")]
    [UnityEngine.InspectorName("有效段步速比例")]
    public float activePhaseWalkSpeedRatio = .25f;
    [UnityEngine.Serialization.FormerlySerializedAs("辅助距离")]
    [UnityEngine.InspectorName("辅助距离")]
    public float assistDistance = 1.4f;
    [UnityEngine.Serialization.FormerlySerializedAs("辅助总角度")]
    [UnityEngine.InspectorName("辅助总角度")]
    public float assistTotalAngle = 30f;
    [UnityEngine.Serialization.FormerlySerializedAs("最大修正角度")]
    [UnityEngine.InspectorName("最大修正角度")]
    public float maximumCorrectionAngle = 12f;
    [Header("刀刃与耐久")]
    [UnityEngine.Serialization.FormerlySerializedAs("刀刃检测半径")]
    [UnityEngine.InspectorName("刀刃检测半径")]
    public float bladeDetectRadius = .035f;
    [UnityEngine.Serialization.FormerlySerializedAs("命中遮罩")]
    [UnityEngine.InspectorName("命中遮罩")]
    public LayerMask hitMask = ~0;
    [UnityEngine.Serialization.FormerlySerializedAs("攻击消耗")]
    [UnityEngine.InspectorName("攻击消耗")]
    public int attackConsumption = 2;
    [UnityEngine.Serialization.FormerlySerializedAs("普通招架消耗")]
    [UnityEngine.InspectorName("普通招架消耗")]
    public int normalParryConsumption = 10;
    [UnityEngine.Serialization.FormerlySerializedAs("完美招架消耗")]
    [UnityEngine.InspectorName("完美招架消耗")]
    public int perfectParryConsumption = 5;

    [Tooltip("一次成功暗杀或倒地补刀消耗的耐久。")]
    [Min(1)]
    public int finisherConsumption = 25;
    [Header("握柄标定")]
    [UnityEngine.Serialization.FormerlySerializedAs("原握心")]
    [UnityEngine.InspectorName("原握心")]
    public Vector3 originalGripCenter = new Vector3(.012f, .078f, .027f);
    [UnityEngine.Serialization.FormerlySerializedAs("联合握心")]
    [UnityEngine.InspectorName("联合握心")]
    public Vector3 combinedGripCenter = new Vector3(.008308525f, .07232714f, .04972449f);
    [UnityEngine.Serialization.FormerlySerializedAs("联合旋转")]
    [UnityEngine.InspectorName("联合旋转")]
    public Quaternion combinedRotation = new Quaternion(.02562066f, .13881227f, -.02048905f, .9897752f);
    [UnityEngine.Serialization.FormerlySerializedAs("刀根局部")]
    [UnityEngine.InspectorName("刀根局部")]
    public Vector3 bladeBaseLocal;
    [UnityEngine.Serialization.FormerlySerializedAs("刀尖局部")]
    [UnityEngine.InspectorName("刀尖局部")]
    public Vector3 bladeTipLocal;
    [UnityEngine.Serialization.FormerlySerializedAs("指骨名称")]
    [UnityEngine.InspectorName("指骨名称")]
    public string[] fingerBoneName;
    [UnityEngine.Serialization.FormerlySerializedAs("指骨旋转")]
    [UnityEngine.InspectorName("指骨旋转")]
    public Quaternion[] fingerBoneRotation;
    [Header("独立声音")]
    [UnityEngine.Serialization.FormerlySerializedAs("挥空声音")]
    [UnityEngine.InspectorName("挥空声音")]
    public AudioClip whiffSound;
    [UnityEngine.Serialization.FormerlySerializedAs("切入声音")]
    [UnityEngine.InspectorName("切入声音")]
    public AudioClip sliceIntoSound;
    [UnityEngine.Serialization.FormerlySerializedAs("硬物声音")]
    [UnityEngine.InspectorName("硬物声音")]
    public AudioClip hardSurfaceSound;
    [UnityEngine.Serialization.FormerlySerializedAs("普通招架声音")]
    [UnityEngine.InspectorName("普通招架声音")]
    public AudioClip normalParrySound;
    [UnityEngine.Serialization.FormerlySerializedAs("完美招架声音")]
    [UnityEngine.InspectorName("完美招架声音")]
    public AudioClip perfectParrySound;
    [UnityEngine.Serialization.FormerlySerializedAs("断刀声音")]
    [UnityEngine.InspectorName("断刀声音")]
    public AudioClip knifeBreakSound;

    [Header("村庄战斗音频")]
    [Tooltip("挥砍和前刺动作各自的破风声")]
    public AudioEventData slashSwingEvent;
    public AudioEventData thrustSwingEvent;
    [Tooltip("按动作和命中部位选择接触声")]
    public AudioEventData slashBodyImpactEvent;
    public AudioEventData slashHeadImpactEvent;
    public AudioEventData thrustBodyImpactEvent;
    public AudioEventData thrustHeadImpactEvent;
    [Tooltip("普通弹反与完美弹反的接触声")]
    public AudioEventData normalParryEvent;
    public AudioEventData perfectParryEvent;
    public KnifeActionConfiguration Find(KnifeAction action)
    {
        if (actionClip != null)
        {
            foreach (var item in actionClip)
            {
                if (item != null && item.action == action)
                {
                    return item;
                }
            }
        }

        return null;
    }

    public KnifeCombatRules CreateRules()
    {
        var rules = new KnifeCombatRules
        {
            PerfectWindow = perfectWindow,
            TapWindow = EffectiveTapWindow
        };
        if (actionClip != null)
        {
            foreach (var item in actionClip)
            {
                if (item != null)
                {
                    var timing = item.timing;
                    timing.duration /= item.PlaybackSpeed;
                    rules.Configuration(item.action, timing);
                }
            }
        }

        return rules;
    }
}

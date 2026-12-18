using System;
using UnityEngine;

/// <summary>第一章通用战斗与打击特效类型枚举。</summary>
public enum ChapterOneEffect
{
    None, PistolMuzzle, ShotgunMuzzle, RifleMuzzle,
    PistolCase, ShotgunCase, RifleCase,
    StoneImpact, WoodImpact, MetalImpact, DirtImpact, GlassImpact, WaterImpact,
    HandgunBlood, ShotgunBlood, RifleBlood, SlashBlood, StabBlood, ChainsawBlood,
    Parry, PerfectParry, CrateBreak, Assassination,
    HandgunImpactBurst, ShotgunImpactBurst, OtherImpact, KickImpact, PairLandingDust, KnifeWood, KnifeHardSurface,
    FragGrenadeBlast, HeavyGrenadeBlast, FlashGrenadeBurst,
    PlayerHitBlood, GrabReleaseBlood, ThrowableLanding, BlastScorch
}

public sealed class ChapterOneEffects : ScriptableObject
{
    [Serializable]
    public struct Entry
    {
        public ChapterOneEffect kind;
        public GameObject prefab;
        public float lifetime;
        public int prewarm;
    }

    [SerializeField] private Entry[] effects = Array.Empty<Entry>();
    private Entry[] effectsByKind;
    private static ChapterOneEffects loaded;
    private static bool loadAttempted;
    private static GameObjectPoolManager warmedPool;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRuntime()
    {
        loaded = null;
        loadAttempted = false;
        warmedPool = null;
    }

    private static ChapterOneEffects GetBank()
    {
        if (!loadAttempted)
        {
            loaded = Resources.Load<ChapterOneEffects>("Combat/ChapterOneEffects");
            if (loaded != null)
            {
                loaded.BuildEffectIndex();
            }
            loadAttempted = true;
        }
        return loaded;
    }

    private void BuildEffectIndex()
    {
        effectsByKind = new Entry[(int)ChapterOneEffect.BlastScorch + 1];
        foreach (Entry entry in effects)
        {
            int index = (int)entry.kind;
            if (index >= 0 && index < effectsByKind.Length && entry.prefab != null && effectsByKind[index].prefab == null)
            {
                effectsByKind[index] = entry;
            }
        }
    }

    public static void Prewarm()
    {
        var pool = GameObjectPoolManager.Instance;
        var bank = GetBank();
        if (pool == null || bank == null || pool == warmedPool)
        {
            return;
        }
        foreach (var effect in bank.effects)
        {
            if (effect.prefab != null && effect.prewarm > 0)
            {
                pool.GetVisualPool(effect.prefab).Prewarm(effect.prewarm);
            }
        }
        warmedPool = pool;
    }

    public static bool TryPlay(ChapterOneEffect kind, Vector3 point, Vector3 direction)
    {
        Quaternion rotation = Quaternion.identity;
        if (direction.sqrMagnitude > 0.000001f)
        {
            rotation = Quaternion.LookRotation(direction);
        }
        bool blood = (kind >= ChapterOneEffect.HandgunBlood && kind <= ChapterOneEffect.ChainsawBlood)
            || kind == ChapterOneEffect.PlayerHitBlood || kind == ChapterOneEffect.GrabReleaseBlood;
        if (blood)
        {
            // 仅改变喷溅截面，不消耗玩法随机序列。
            float roll = Mathf.Repeat(Time.frameCount * 137.5f + point.x * 91f + point.z * 67f, 360f);
            rotation *= Quaternion.AngleAxis(roll, Vector3.forward);
        }
        return Spawn(kind, point, rotation) != null;
    }

    internal static void PlayMuzzle(ChapterOneEffect kind, Transform muzzle)
    {
        var effect = Spawn(kind, muzzle.position, muzzle.rotation);
        if (effect != null && effect.TryGetComponent<MuzzleFlashBillboard>(out var billboard))
        {
            billboard.Follow(muzzle);
        }
    }

    public static void PlayCase(ChapterOneEffect kind, Transform joint, Vector3 offsetMeters, Vector3 velocity, Vector3 spin)
    {
        if (joint == null)
        {
            return;
        }

        // 弹壳偏移以米计，原生枪体骨骼的导入缩放不参与换算。
        var position = joint.position + joint.TransformDirection(offsetMeters);
        var effect = Spawn(kind, position, joint.rotation);
        if (effect != null && effect.TryGetComponent<Rigidbody>(out var body))
        {
            body.linearVelocity = joint.TransformDirection(velocity);
            body.angularVelocity = joint.TransformDirection(spin * Mathf.Deg2Rad);
        }
    }

    private static GameObject Spawn(ChapterOneEffect kind, Vector3 point, Quaternion rotation)
    {
        var bank = GetBank();
        if (bank == null)
        {
            return null;
        }
        int index = (int)kind;
        if (index < 0 || index >= bank.effectsByKind.Length)
        {
            return null;
        }
        Entry entry = bank.effectsByKind[index];
        if (entry.prefab == null)
        {
            return null;
        }

        var pool = GameObjectPoolManager.Instance;
        if (pool == null)
        {
            var clone = Instantiate(entry.prefab, point, rotation);
            Destroy(clone, entry.lifetime);
            return clone;
        }

        var effect = pool.GetVisualPool(entry.prefab).Get(point, rotation, null);
        if (effect != null)
        {
            pool.ReturnDelayed(effect, entry.lifetime);
        }
        return effect;
    }
}

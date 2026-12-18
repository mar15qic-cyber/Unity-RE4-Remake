using System.Collections.Generic;
using UnityEngine;

public enum ThrowablePayloadKind
{
    FragGrenade = 0,
    FlashGrenade = 1,
    HeavyGrenade = 2
}

/// <summary>拥有投掷物飞行、引信、一次性效果提交和回池生命周期。</summary>
[RequireComponent(typeof(Rigidbody))]
public sealed class ProjectileBase : MonoBehaviour, IPoolable
{
    internal const int HolsterAction = 61;
    internal const int EquipAction = 62;
    internal const int ThrowAction = 63;

    public static bool IsThrowable(WeaponType weapon)
    {
        return weapon == WeaponType.FragGrenade || weapon == WeaponType.HeavyGrenade || weapon == WeaponType.FlashGrenade;
    }

    [SerializeField] private ThrowablePayloadKind payloadKind;
    [SerializeField] private float fuseSeconds = 2.6f;
    [SerializeField] private float effectRadius = 5f;
    [SerializeField] private float maxExplosionDamage = 160f;
    [SerializeField] private float flashBlindDuration = 4f;
    [SerializeField] private float launchSpeed = 13f;
    [SerializeField] private float collisionRadius = 0.055f;
    [SerializeField] private LayerMask targetLayerMask = ~0;
    [SerializeField] private LayerMask occlusionLayerMask;
    [SerializeField] private AudioEventData detonationAudio;
    [SerializeField] private AudioEventData flashListenerAudio;
    [SerializeField] private AudioEventData throwAudio;
    [SerializeField] private AudioEventData bounceAudio;
    [Tooltip("达到高档角动量时播放的碰撞事件，未配置时沿用原碰撞事件")]
    [SerializeField] private AudioEventData strongBounceAudio;

    // 白盒以质量 1、半径 0.05 米的实心球惯量为单位。原生单位换算尚待验证。
    private const float ReferenceInertia = 0.001f;
    private const float BounceThreshold = 6f;
    private const float StrongBounceThreshold = 12f;
    private const float BounceInterval = 0.2f;

    private readonly HashSet<VillagerController> enemies = new HashSet<VillagerController>();
    private readonly HashSet<DestructibleWoodenBox> boxes = new HashSet<DestructibleWoodenBox>();
    private readonly List<Collider> ignoredOwnerColliders = new List<Collider>();
    private Rigidbody cachedBody;
    private SphereCollider flightCollider;
    private float fuseRemaining;
    private float lastBounceAudioTime;
    private bool armed;
    private bool detonated;

    internal float LaunchSpeed => launchSpeed;
    internal float FuseSeconds => fuseSeconds;
    internal float CollisionRadius => collisionRadius;
    internal LayerMask PreviewMask => occlusionLayerMask.value | LayerMask.GetMask("Enemy");

    private void Awake()
    {
        cachedBody = GetComponent<Rigidbody>();
        flightCollider = GetComponent<SphereCollider>();
    }

    internal void PrepareOwner(LeonController owner)
    {
        if (owner == null || flightCollider == null)
        {
            return;
        }

        foreach (Collider candidate in owner.GetComponentsInChildren<Collider>())
        {
            if (!candidate.enabled || !candidate.gameObject.activeInHierarchy)
            {
                continue;
            }

            Physics.IgnoreCollision(flightCollider, candidate);
            ignoredOwnerColliders.Add(candidate);
        }
    }

    internal void Launch(Vector3 initialVelocity)
    {
        Launch(payloadKind, transform.position, initialVelocity, fuseSeconds);
    }

    public void Launch(ThrowablePayloadKind kind, Vector3 startPos, Vector3 initialVelocity, float customFuseSeconds)
    {
        payloadKind = kind;
        cachedBody.position = startPos;
        fuseRemaining = fuseSeconds;
        if (customFuseSeconds > 0f)
        {
            fuseRemaining = customFuseSeconds;
        }

        armed = true;
        detonated = false;
        lastBounceAudioTime = -10f;
        cachedBody.isKinematic = false;
        // 推测接触会提前一帧触发落地，使用连续扫掠确认实际接触。
        cachedBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        cachedBody.linearVelocity = initialVelocity;
        cachedBody.angularVelocity = transform.right * 7f;
        if (throwAudio != null && AudioManager.HasInstance)
        {
            AudioManager.Instance.Play3D(throwAudio, startPos);
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!armed || detonated)
        {
            return;
        }

        if (collision == null || collision.contactCount == 0 || cachedBody == null)
        {
            return;
        }

        Vector3 impactSpin = cachedBody.angularVelocity;
        // 落地响应独立于音效节流。墙面、陡坡和动态物体继续由物理系统处理。
        for (int index = 0; index < collision.contactCount; index++)
        {
            ContactPoint ground = collision.GetContact(index);
            if (ground.normal.y >= 0.75f && ground.otherCollider.attachedRigidbody == null)
            {
                SettleOnGround(ground.point + ground.normal * collisionRadius);
                break;
            }
        }

        ContactPoint contact = collision.GetContact(0);
        PlayImpact(contact.point, contact.normal, contact.otherCollider.attachedRigidbody == null,
            collision.relativeVelocity.magnitude, impactSpin);
    }

    private void SettleOnGround(Vector3 center)
    {
        // 休眠前同步本步命中点，避免画面和后续特效停留在前一物理帧。
        cachedBody.position = center;
        transform.position = center;
        cachedBody.linearVelocity = Vector3.zero;
        cachedBody.angularVelocity = Vector3.zero;
        cachedBody.Sleep();
    }

    private void PlayImpact(Vector3 point, Vector3 normal, bool staticSurface, float speed, Vector3 impactSpin)
    {
        AudioEventData selected = bounceAudio;
        if (strongBounceAudio != null)
        {
            if (Time.time - lastBounceAudioTime < BounceInterval)
            {
                return;
            }

            Quaternion axes = cachedBody.rotation * cachedBody.inertiaTensorRotation;
            Vector3 spin = Quaternion.Inverse(axes) * impactSpin;
            float momentum = Vector3.Scale(cachedBody.inertiaTensor, spin).magnitude / ReferenceInertia;
            if (momentum < BounceThreshold)
            {
                return;
            }
            if (momentum >= StrongBounceThreshold)
            {
                selected = strongBounceAudio;
            }
        }
        else if (Time.time - lastBounceAudioTime < 0.14f || speed < 1.2f)
        {
            return;
        }

        lastBounceAudioTime = Time.time;
        if (selected != null && AudioManager.HasInstance)
        {
            AudioManager.Instance.Play3D(selected, point);
        }
        if (normal.y > .55f && staticSurface)
        {
            ChapterOneEffects.TryPlay(ChapterOneEffect.ThrowableLanding, point + .035f * normal, Vector3.forward);
        }
    }

    private void FixedUpdate()
    {
        if (!armed)
        {
            return;
        }

        fuseRemaining -= Time.fixedDeltaTime;
        if (fuseRemaining <= 0f)
        {
            Detonate();
            return;
        }

        if (cachedBody.IsSleeping())
        {
            return;
        }

        // 只在本步首个接触面为静态地面时收住，避免越过预览终点后才响应。
        float step = Time.fixedDeltaTime;
        Vector3 nextVelocity = cachedBody.linearVelocity + Physics.gravity * step;
        Vector3 delta = nextVelocity * step;
        if (nextVelocity.y < 0f && Physics.SphereCast(cachedBody.position, collisionRadius,
            delta.normalized, out RaycastHit hit, delta.magnitude, PreviewMask, QueryTriggerInteraction.Ignore)
            && hit.rigidbody == null && hit.normal.y >= 0.75f)
        {
            Vector3 spin = cachedBody.angularVelocity;
            SettleOnGround(hit.point + hit.normal * collisionRadius);
            PlayImpact(hit.point, hit.normal, true, nextVelocity.magnitude, spin);
        }
    }

    public void Detonate()
    {
        if (!armed || detonated)
        {
            return;
        }

        detonated = true;
        armed = false;
        Vector3 center = transform.position;

        if (payloadKind == ThrowablePayloadKind.FlashGrenade)
        {
            ApplyFlash(center);
            ChapterOneEffects.TryPlay(ChapterOneEffect.FlashGrenadeBurst, center, Vector3.forward);
        }
        else
        {
            ApplyDamage(center);
            ChapterOneEffect effect = ChapterOneEffect.FragGrenadeBlast;
            if (payloadKind == ThrowablePayloadKind.HeavyGrenade)
            {
                effect = ChapterOneEffect.HeavyGrenadeBlast;
            }

            ChapterOneEffects.TryPlay(effect, center, Vector3.forward);
            PresentBlastSurface(center);
        }

        if (detonationAudio != null && AudioManager.HasInstance)
        {
            AudioManager.Instance.Play3D(detonationAudio, center);
        }

        if (GameObjectPoolManager.HasInstance && GameObjectPoolManager.Instance.Return(gameObject))
        {
            return;
        }

        gameObject.SetActive(false);
    }

    private void ApplyDamage(Vector3 center)
    {
        enemies.Clear();
        boxes.Clear();
        bool playerProcessed = false;
        foreach (Collider hit in Physics.OverlapSphere(center, effectRadius, targetLayerMask, QueryTriggerInteraction.Collide))
        {
            EnemyHitbox hitbox = hit.GetComponentInParent<EnemyHitbox>();
            VillagerController enemy = hit.GetComponentInParent<VillagerController>();
            if (hitbox != null && hitbox.Owner != null)
            {
                enemy = hitbox.Owner;
            }

            if (enemy != null && enemies.Add(enemy))
            {
                Bounds bounds = ThrowableCombatModule.ReadTargetBounds(enemy.transform);
                float strength = ReadStrength(center, bounds);
                if (strength > 0f)
                {
                    DamageResolutionModule.CommitBlast(enemy, maxExplosionDamage * strength, center, bounds.center,
                        strength, payloadKind == ThrowablePayloadKind.HeavyGrenade);
                }
            }

            LeonController player = hit.GetComponentInParent<LeonController>();
            if (player != null && !playerProcessed)
            {
                playerProcessed = true;
                Bounds bounds = ThrowableCombatModule.ReadTargetBounds(player.transform);
                float strength = ReadStrength(center, bounds);
                if (strength > 0f)
                {
                    player.TakeDamageFrom(maxExplosionDamage * strength * 0.35f, center, bounds.center, LeonHitIntensity.Medium);
                }
            }

            DestructibleWoodenBox box = hit.GetComponentInParent<DestructibleWoodenBox>();
            if (box != null && boxes.Add(box) && ThrowableCombatModule.HasExposure(center, hit.bounds.ClosestPoint(center), occlusionLayerMask))
            {
                float damage = ThrowableCombatModule.ComputeExplosionDamage(maxExplosionDamage, effectRadius,
                    Vector3.Distance(center, hit.bounds.center));
                if (damage > 0f)
                {
                    DamageResolutionModule.CommitNormalHit(box, damage, hit.bounds.center);
                }
            }
        }
    }

    private void PresentBlastSurface(Vector3 center)
    {
        // 仅在附近连续地面上留下焦痕，避免悬空和跨台阶。
        if (ExecutionBlood.FindSurface(center + Vector3.up * .12f, Vector3.down, 1.35f, out var hit)
            && hit.normal.y > .58f)
        {
            Vector3 tangent = Vector3.Cross(hit.normal,Vector3.right).normalized;
            bool supported = true;
            for (int i = 0; i < 4; i++)
            {
                Vector3 edge = hit.point + tangent * .68f + hit.normal * .06f;
                if (!ExecutionBlood.FindSurface(edge,-hit.normal,.12f,out var sample)
                    || Vector3.Dot(hit.normal,sample.normal) < .96f)
                {
                    supported = false;
                    break;
                }
                tangent = Vector3.Cross(hit.normal,tangent);
            }
            if (supported)
            {
                ChapterOneEffects.TryPlay(ChapterOneEffect.BlastScorch,hit.point + hit.normal * .009f,-hit.normal);
            }
        }
        var player = LeonController.Instance;
        if (player == null || player.CameraController == null)
        {
            return;
        }
        float distance = Vector3.Distance(player.transform.position,center);
        float weight = 1f - Mathf.SmoothStep(0f,1f,distance / 19f);
        if (weight <= 0f)
        {
            return;
        }
        if (payloadKind == ThrowablePayloadKind.HeavyGrenade)
        {
            player.CameraController.CameraShake(.48f * weight,.39f);
        }
        else
        {
            player.CameraController.CameraShake(.27f * weight,.24f);
        }
    }

    private void ApplyFlash(Vector3 center)
    {
        ThrowableCombatModule.DispatchFlashbangReactions(center, effectRadius, flashBlindDuration,
            targetLayerMask, occlusionLayerMask);
        CombatEventDispatcher.PublishThrowableFlash(center, effectRadius * 0.5f, occlusionLayerMask, flashListenerAudio);
    }

    private float ReadStrength(Vector3 center, Bounds bounds)
    {
        float distance = Vector3.Distance(center, bounds.center);
        float strength = ThrowableCombatModule.ComputeExplosionDamage(1f, effectRadius, distance);
        if (strength <= 0f)
        {
            return 0f;
        }

        Vector3 offset = Vector3.up * bounds.extents.y * 0.8f;
        int visible = 0;
        if (ThrowableCombatModule.HasExposure(center, bounds.center + offset, occlusionLayerMask))
        {
            visible++;
        }
        if (ThrowableCombatModule.HasExposure(center, bounds.center, occlusionLayerMask))
        {
            visible++;
        }
        if (ThrowableCombatModule.HasExposure(center, bounds.center - offset * 0.5f, occlusionLayerMask))
        {
            visible++;
        }

        return strength * (visible / 3f);
    }

    public void OnPoolGet()
    {
        armed = false;
        detonated = false;
        fuseRemaining = fuseSeconds;
    }

    public void OnPoolReturn()
    {
        armed = false;
        detonated = false;
        fuseRemaining = 0f;
        if (flightCollider != null)
        {
            foreach (Collider ignored in ignoredOwnerColliders)
            {
                if (ignored != null)
                {
                    Physics.IgnoreCollision(flightCollider, ignored, false);
                }
            }
        }

        ignoredOwnerColliders.Clear();
        enemies.Clear();
        boxes.Clear();
        if (cachedBody != null && !cachedBody.isKinematic)
        {
            cachedBody.linearVelocity = Vector3.zero;
            cachedBody.angularVelocity = Vector3.zero;
            cachedBody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            cachedBody.isKinematic = true;
        }
    }
}

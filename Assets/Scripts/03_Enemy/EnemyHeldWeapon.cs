using UnityEngine;

/// <summary>持械敌人手持武器装配组件：处理武器模型握持、打掉武器时的脱手切换与掉落生成。</summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(10030)]
[RequireComponent(typeof(VillagerController))]
public sealed class EnemyHeldWeapon : MonoBehaviour
{
    [SerializeField] private BoxCollider droppedCollider;
    [SerializeField] private RuntimeAnimatorController unarmedController;
    [SerializeField] private AnimationClip disarmMotion;
    [Tooltip("持械敌人成功命中时的原版武器声")]
    public AudioEventData hitAudio;

    private VillagerController owner;
    private Animator animator;
    private bool pendingDisarmRelease;
    private PooledObject droppedVisual;
    private GameObject standaloneDrop;
    private int visualRental;
    private bool initialStateCaptured;
    private BoxCollider initialWeaponCollider;
    private Transform initialWeaponParent;
    private Vector3 initialWeaponLocalPosition;
    private Quaternion initialWeaponLocalRotation;
    private Vector3 initialWeaponLocalScale;
    private RuntimeAnimatorController initialAnimatorController;
    private float initialStandingWeaponRange;
    private bool initialWeaponActiveSelf;

    internal bool IsHeld => droppedCollider != null;
    internal Transform WeaponTransform
    {
        get
        {
            if (droppedCollider != null)
            {
                return droppedCollider.transform;
            }
            return null;
        }
    }

    internal void PlayHitAudio(Vector3 position)
    {
        if (IsHeld && hitAudio != null && AudioManager.Instance != null)
        {
            AudioManager.Instance.Play3D(hitAudio, position);
        }
    }
    private Vector3 lastPosition;
    private Vector3 velocity;
    private bool hasPosition;

#if UNITY_EDITOR
    internal void Configure(BoxCollider weaponCollider, RuntimeAnimatorController emptyController, AnimationClip disarm)
    {
        droppedCollider = weaponCollider;
        unarmedController = emptyController;
        disarmMotion = disarm;
    }
#endif

    private void OnEnable()
    {
        owner = GetComponent<VillagerController>();
        animator = GetComponent<Animator>();
        if (!initialStateCaptured)
        {
            initialStateCaptured = true;
            initialWeaponCollider = droppedCollider;
            if (droppedCollider != null)
            {
                Transform weaponTransform = droppedCollider.transform;
                initialWeaponParent = weaponTransform.parent;
                initialWeaponLocalPosition = weaponTransform.localPosition;
                initialWeaponLocalRotation = weaponTransform.localRotation;
                initialWeaponLocalScale = weaponTransform.localScale;
                initialWeaponActiveSelf = droppedCollider.gameObject.activeSelf;
            }

            if (animator != null)
            {
                initialAnimatorController = animator.runtimeAnimatorController;
            }

            if (owner != null && owner.combatModule != null)
            {
                initialStandingWeaponRange = owner.combatModule.ReadStandingWeaponAttackStartRange();
            }
        }

        owner.Died += Drop;
        pendingDisarmRelease = false;
        hasPosition = false;
        velocity = Vector3.zero;
    }

    internal void ReleaseForTransformation()
    {
        if (!IsHeld || owner == null)
        {
            return;
        }

        pendingDisarmRelease = false;
        Drop(owner);
        if (unarmedController != null && animator != null)
        {
            animator.runtimeAnimatorController = unarmedController;
        }
        if (owner.combatModule != null)
        {
            owner.combatModule.SwitchToUnarmedAttacks();
        }
        if (owner.animationPresenter != null)
        {
            owner.animationPresenter.SwitchToUnarmedGanadoGait();
        }
    }

    private void OnDisable()
    {
        if (owner != null)
        {
            owner.Died -= Drop;
        }
    }

    public void OnDisarmRelease(AnimationEvent marker)
    {
        if (droppedCollider != null && marker.isFiredByAnimator && marker.animatorClipInfo.clip == disarmMotion
            && CanReleaseDisarm())
        {
            pendingDisarmRelease = true;
        }
    }

    private bool CanReleaseDisarm()
    {
        return !owner.IsDead && !owner.IsQTEControlled && owner.CurrentState == VillagerState.Staggered
            && owner.combatModule.ReadPendingHit
            && owner.combatModule.ReadPendingHitDirection == EnemyCombatModule.ArmedDisarmHitDirection;
    }

    private void LateUpdate()
    {
        if (droppedCollider == null || Time.deltaTime <= 0f)
        {
            return;
        }

        Vector3 position = droppedCollider.transform.position;
        if (hasPosition)
        {
            velocity = (position - lastPosition) / Time.deltaTime;
        }
        lastPosition = position;
        hasPosition = true;

        if (!pendingDisarmRelease)
        {
            return;
        }
        pendingDisarmRelease = false;
        if (CanReleaseDisarm())
        {
            ReleaseForTransformation();
        }
    }

    private void Drop(VillagerController deadOwner)
    {
        if (droppedCollider == null)
        {
            return;
        }

        BoxCollider released = droppedCollider;
        droppedCollider = null;

        bool isPooled = GetComponent<PooledObject>() != null;
        // 可重置宿主也可能由场景直接创建。只让副本携带刚体与延迟销毁，保留原挂点供重租。
        if (isPooled || TryGetComponent<EnemyPoolResetter>(out _))
        {
            GameObject visual;
            bool usePool = isPooled && GameObjectPoolManager.HasInstance;
            ReturnDroppedVisual();
            if (usePool)
            {
                // 每个池化宿主最多一份掉落表现，旧延时回收由租用版本隔离。
                PrefabPool pool = GameObjectPoolManager.Instance.GetVisualPool(released.gameObject);
                visual = pool.Get(released.transform.position, released.transform.rotation, null);
            }
            else
            {
                visual = Instantiate(released.gameObject, released.transform.position, released.transform.rotation);
                visual.SetActive(true);
            }

            released.gameObject.SetActive(false);
            if (visual == null)
            {
                return;
            }

            visual.transform.localScale = released.transform.lossyScale;
            BoxCollider item = visual.GetComponent<BoxCollider>();
            item.enabled = true;
            if (!visual.TryGetComponent<Rigidbody>(out var visualBody))
            {
                visualBody = visual.AddComponent<Rigidbody>();
            }

            visualBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            visualBody.linearVelocity = Vector3.ClampMagnitude(velocity, 3f);
            visualBody.angularVelocity = Vector3.zero;
            if (!visual.TryGetComponent<RigidbodyReset>(out var reset))
            {
                reset = visual.AddComponent<RigidbodyReset>();
            }
            reset.IgnoreOwnerForRental(item, deadOwner.GetComponentsInChildren<Collider>());
            if (usePool)
            {
                droppedVisual = visual.GetComponent<PooledObject>();
                droppedVisual.InvalidatePoolableCache();
                visualRental = droppedVisual.RentalVersion;
                droppedVisual.Manager.ReturnDelayed(visual, 18f);
            }
            else
            {
                standaloneDrop = visual;
                Destroy(visual, 18f);
            }
            return;
        }

        released.transform.SetParent(null, true);
        released.enabled = true;
        foreach (Collider ownerCollider in deadOwner.GetComponentsInChildren<Collider>())
        {
            if (ownerCollider.enabled && !ownerCollider.isTrigger)
            {
                Physics.IgnoreCollision(released, ownerCollider);
            }
        }

        var body = released.gameObject.AddComponent<Rigidbody>();
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        body.linearVelocity = Vector3.ClampMagnitude(velocity, 3f);
        Destroy(released.gameObject, 18f);
    }

    private void ReturnDroppedVisual()
    {
        if (standaloneDrop != null)
        {
            standaloneDrop.SetActive(false);
            Destroy(standaloneDrop);
            standaloneDrop = null;
        }
        if (droppedVisual != null && droppedVisual.IsActive && droppedVisual.RentalVersion == visualRental
            && droppedVisual.Manager != null)
        {
            droppedVisual.Manager.Return(droppedVisual.gameObject);
        }

        droppedVisual = null;
        visualRental = 0;
    }

    /// <summary>供对象池回收前恢复持械初始状态，兼容缴械与死亡掉落后的二次复用。</summary>
    internal void ResetForPool()
    {
        ReturnDroppedVisual();
        if (!initialStateCaptured)
        {
            return;
        }

        pendingDisarmRelease = false;
        hasPosition = false;
        velocity = Vector3.zero;
        droppedCollider = initialWeaponCollider;

        if (initialWeaponCollider != null)
        {
            Transform weaponTransform = initialWeaponCollider.transform;
            if (weaponTransform.parent != initialWeaponParent)
            {
                weaponTransform.SetParent(initialWeaponParent, false);
            }

            weaponTransform.localPosition = initialWeaponLocalPosition;
            weaponTransform.localRotation = initialWeaponLocalRotation;
            weaponTransform.localScale = initialWeaponLocalScale;
            initialWeaponCollider.enabled = false;
            initialWeaponCollider.gameObject.SetActive(initialWeaponActiveSelf);
        }

        if (animator != null && initialAnimatorController != null)
        {
            animator.runtimeAnimatorController = initialAnimatorController;
        }

        if (owner != null && owner.combatModule != null && initialStandingWeaponRange > 0f)
        {
            owner.combatModule.RestoreStandingWeaponAttackStartRange(initialStandingWeaponRange);
        }

        if (owner != null && owner.animationPresenter != null && initialWeaponCollider != null)
        {
            owner.animationPresenter.RestoreNativeArmedGait(initialStandingWeaponRange > 0f);
        }
    }
}

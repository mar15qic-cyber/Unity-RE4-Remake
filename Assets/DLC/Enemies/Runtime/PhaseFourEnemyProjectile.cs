using GameArchitecture;
using UnityEngine;

namespace DlcEnemies
{
    /// <summary>
    /// 敌人投射物类别（投斧 / 普通弩箭）。
    /// </summary>
    public enum PhaseFourProjectileKind
    {
        ThrowingAxe = 0,
        CrossbowBolt = 1,
        Acid = 2
    }

    /// <summary>
    /// Phase 4 敌方投射物运行组件（归属 DLC.Enemies）。
    /// 严禁声明 Update/FixedUpdate/LateUpdate，由所属敌人组件或后续池管理器驱动；
    /// 实现 IParryableProjectile 以便 4B 阶段直接接入里昂小刀弹反与枪击击落。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PhaseFourEnemyProjectile : MonoBehaviour, IParryableProjectile
    {
        [Header("投射物基础配置")]
        [SerializeField] private PhaseFourProjectileKind kind = PhaseFourProjectileKind.ThrowingAxe;
        [SerializeField] private bool canBeParriedByKnife = true;
        [SerializeField] private bool canBeShotDown = true;

        [Tooltip("投斧金属弹开事件的随机变体，普通和完美弹反共用材质分支。")]
        [SerializeField] private AudioClip[] metalRepelClips;

        public AudioClip SelectParrySound()
        {
            if (kind != PhaseFourProjectileKind.ThrowingAxe || metalRepelClips == null || metalRepelClips.Length == 0)
            {
                return null;
            }
            return metalRepelClips[UnityEngine.Random.Range(0, metalRepelClips.Length)];
        }

        private TrailRenderer flightTrail;
        private bool inFlight;
        private bool falling;
        private bool settled;
        private float dropAge;
        internal bool NeedsSimulation => inFlight || falling || settled;
        private int rentalVersion;
        private long actionId;
        private long ownerLeaseVersion;
        private Vector3 velocity;
        private float gravityAcceleration;
        private float spinDegreesPerSecond;
        private float elapsedSeconds;
        private float maxLifetimeSeconds;
        private string lastResolution = "None";
        private Transform ownerRootTransform;
        private Vector3 launchOrigin;
        private float projectileDamage = 18f;

        public PhaseFourProjectileKind Kind
        {
            get
            {
                return kind;
            }
        }

        public bool InFlight
        {
            get
            {
                return inFlight;
            }
        }

        public int ProjectileRentalVersion
        {
            get
            {
                return rentalVersion;
            }
        }

        public bool CanBeParriedByKnife
        {
            get
            {
                return inFlight && canBeParriedByKnife;
            }
        }

        public bool CanBeShotDown
        {
            get
            {
                return inFlight && canBeShotDown;
            }
        }

        public long ActionId
        {
            get
            {
                return actionId;
            }
        }

        public long OwnerLeaseVersion
        {
            get
            {
                return ownerLeaseVersion;
            }
        }

        public float ElapsedSeconds
        {
            get
            {
                return elapsedSeconds;
            }
        }

        public Vector3 Velocity
        {
            get
            {
                return velocity;
            }
        }

        public string LastResolution
        {
            get
            {
                return lastResolution;
            }
        }

        public void ConfigureKind(PhaseFourProjectileKind targetKind, bool parryable, bool shootable)
        {
            kind = targetKind;
            canBeParriedByKnife = parryable;
            canBeShotDown = shootable;
            EnsureTriggerCollider();
        }

        public void ConfigureCombatSource(Transform ownerRoot, float damage)
        {
            ownerRootTransform = ownerRoot;
            if (damage > 0f)
            {
                projectileDamage = damage;
            }
        }

        public void Launch(
            int nextRentalVersion,
            long sourceActionId,
            long sourceOwnerLease,
            Vector3 worldPosition,
            Quaternion worldRotation,
            Vector3 initialVelocity,
            float gravityAccel,
            float spinDegPerSec,
            float lifetimeSeconds)
        {
            falling = false;
            settled = false;
            EnsureTriggerCollider().enabled = true;
            rentalVersion = nextRentalVersion;
            actionId = sourceActionId;
            ownerLeaseVersion = sourceOwnerLease;
            velocity = initialVelocity;
            gravityAcceleration = gravityAccel;
            spinDegreesPerSecond = spinDegPerSec;
            elapsedSeconds = 0f;
            launchOrigin = worldPosition;
            if (lifetimeSeconds > 0f)
            {
                maxLifetimeSeconds = lifetimeSeconds;
            }
            else
            {
                maxLifetimeSeconds = 4f;
            }

            EnsureTriggerCollider();
            transform.position = worldPosition;
            transform.rotation = worldRotation;
            gameObject.SetActive(true);
            if (kind == PhaseFourProjectileKind.CrossbowBolt)
            {
                flightTrail = GetComponent<TrailRenderer>();
                if (flightTrail != null)
                {
                    flightTrail.Clear();
                    flightTrail.emitting = true;
                    flightTrail.AddPosition(worldPosition);
                }
            }
            inFlight = true;
            lastResolution = "InFlight";
        }

        public void TickProjectile(float deltaTime, bool isPaused)
        {
            if (!isPaused && deltaTime > 0f && (falling || settled))
            {
                TickDrop(deltaTime);
                return;
            }

            if (!inFlight || isPaused || deltaTime <= 0f)
            {
                return;
            }

            elapsedSeconds += deltaTime;
            if (elapsedSeconds >= maxLifetimeSeconds)
            {
                lastResolution = "Expired";
                FinishFlight();
                return;
            }

            Vector3 prevPosition = transform.position;
            float gravityTime = deltaTime;
            if (kind == PhaseFourProjectileKind.Acid)
            {
                // 原生酸液配置的前 2.5 米忽略重力，跨过界限只积分剩余时间。
                gravityTime = Mathf.Clamp(elapsedSeconds - 2.5f / 15f, 0f, deltaTime);
            }
            velocity.y -= gravityAcceleration * gravityTime;
            Vector3 nextPosition = prevPosition + velocity * deltaTime;
            if (kind == PhaseFourProjectileKind.Acid)
            {
                nextPosition.y += gravityAcceleration * gravityTime * (deltaTime - gravityTime * 0.5f);
            }
            Vector3 displacement = nextPosition - prevPosition;
            float stepDist = displacement.magnitude;
            float sweepRadius;
            if (kind == PhaseFourProjectileKind.ThrowingAxe)
            {
                sweepRadius = 0.24f;
            }
            else
            {
                sweepRadius = 0.055f;
            }

            if (stepDist > 0.0001f)
            {
                Vector3 stepDir = displacement / stepDist;
                RaycastHit[] hits = Physics.SphereCastAll(
                    prevPosition,
                    sweepRadius,
                    stepDir,
                    stepDist,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);

                if (hits != null && hits.Length > 0)
                {
                    System.Array.Sort(hits, CompareHitDistance);
                    for (int index = 0; index < hits.Length; index++)
                    {
                        Collider col = hits[index].collider;
                        if (col == null || col.transform.IsChildOf(transform))
                        {
                            continue;
                        }

                        if (ownerRootTransform != null && col.transform.IsChildOf(ownerRootTransform))
                        {
                            continue;
                        }

                        transform.position = prevPosition + stepDir * hits[index].distance;
                        IPlayerProjectileImpactReceiver playerReceiver = col.GetComponentInParent<IPlayerProjectileImpactReceiver>();
                        if (playerReceiver != null)
                        {
                            if (kind != PhaseFourProjectileKind.Acid && playerReceiver.TryDeflectIncomingProjectile(this, launchOrigin, hits[index].point, velocity))
                            {
                                return;
                            }

                            playerReceiver.ReceiveProjectileHit(projectileDamage, hits[index].point, -stepDir, launchOrigin);
                            lastResolution = "HitPlayer";
                            FinishFlight();
                            return;
                        }

                        lastResolution = "HitWorld";
                        FinishFlight();
                        return;
                    }
                }
            }

            transform.position = nextPosition;

            if (kind == PhaseFourProjectileKind.ThrowingAxe)
            {
                transform.Rotate(Vector3.right, spinDegreesPerSecond * deltaTime, Space.Self);
            }
            else if (velocity.sqrMagnitude > 0.0001f)
            {
                transform.rotation = Quaternion.LookRotation(velocity.normalized, Vector3.up);
            }
        }

        private SphereCollider EnsureTriggerCollider()
        {
            SphereCollider sc = GetComponent<SphereCollider>();
            if (sc == null)
            {
                sc = gameObject.AddComponent<SphereCollider>();
            }

            sc.isTrigger = true;
            if (kind == PhaseFourProjectileKind.ThrowingAxe)
            {
                sc.radius = 0.24f;
            }
            else if (kind == PhaseFourProjectileKind.Acid)
            {
                sc.radius = 0.055f;
            }
            else
            {
                sc.radius = 0.20f;
            }

            return sc;
        }

        private static int CompareHitDistance(RaycastHit a, RaycastHit b)
        {
            return a.distance.CompareTo(b.distance);
        }

        public bool TryParryByKnife()
        {
            if (!inFlight || !canBeParriedByKnife)
            {
                return false;
            }

            rentalVersion++;
            lastResolution = "ParriedByKnife";
            FinishFlight();
            return true;
        }

        public bool TryShootDown()
        {
            if (!inFlight || !canBeShotDown)
            {
                return false;
            }

            rentalVersion++;
            lastResolution = "ShotDown";
            FinishFlight();
            return true;
        }

        // 命中结算后立即失去伤害和弹反资格，保留同一个模型直到落地展示结束。
        private void FinishFlight()
        {
            if (flightTrail != null)
            {
                flightTrail.emitting = false;
            }
            if (kind == PhaseFourProjectileKind.Acid)
            {
                DeactivateAndReturnToPool();
                return;
            }
            inFlight = false;
            falling = true;
            dropAge = 0f;
            EnsureTriggerCollider().enabled = false;
            Vector3 planar = Vector3.ProjectOnPlane(velocity, Vector3.up).normalized;
            velocity = -planar * 0.55f;
            if (lastResolution == "ParriedByKnife" || lastResolution == "ShotDown")
            {
                velocity = -planar * 2.2f + Vector3.up * 1.8f;
            }
        }

        private void TickDrop(float deltaTime)
        {
            dropAge += deltaTime;
            if ((settled && dropAge >= 3f) || dropAge >= 6f)
            {
                DeactivateAndReturnToPool();
                return;
            }
            if (settled)
            {
                return;
            }

            velocity += Physics.gravity * deltaTime;
            Vector3 step = velocity * deltaTime;
            if (step.sqrMagnitude < 0.0000001f)
            {
                return;
            }
            RaycastHit[] hits = Physics.SphereCastAll(transform.position, 0.055f, step.normalized,
                step.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, CompareHitDistance);
            foreach (RaycastHit hit in hits)
            {
                if (hit.collider.GetComponentInParent<IPlayerProjectileImpactReceiver>() != null
                    || (ownerRootTransform != null && hit.transform.IsChildOf(ownerRootTransform)))
                {
                    continue;
                }
                transform.position += step.normalized * hit.distance;
                if (hit.normal.y > 0.55f)
                {
                    transform.rotation = Quaternion.FromToRotation(transform.right, hit.normal) * transform.rotation;
                    // 扫掠球略大于模型，按实际网格厚度消除落地悬空。
                    Renderer visual = GetComponentInChildren<MeshRenderer>();
                    if (visual == null)
                    {
                        visual = GetComponentInChildren<SkinnedMeshRenderer>();
                    }
                    if (visual != null && hit.normal.y > 0.995f)
                    {
                        float gap = visual.bounds.min.y - hit.point.y;
                        transform.position -= Vector3.up * Mathf.Clamp(gap, -0.055f, 0.055f);
                    }
                    settled = true;
                    falling = false;
                    dropAge = 0f;
                    velocity = Vector3.zero;
                }
                else
                {
                    velocity = Vector3.Reflect(velocity, hit.normal) * 0.35f;
                }
                return;
            }
            transform.position += step;
            transform.Rotate(Vector3.right, spinDegreesPerSecond * 0.6f * deltaTime, Space.Self);
        }

        public void DeactivateAndReturnToPool()
        {
            inFlight = false;
            falling = false;
            settled = false;
            velocity = Vector3.zero;
            gameObject.SetActive(false);
        }

        public void ResetForPool(int nextRentalVersion)
        {
            inFlight = false;
            falling = false;
            settled = false;
            rentalVersion = nextRentalVersion;
            actionId = 0;
            ownerLeaseVersion = 0;
            velocity = Vector3.zero;
            elapsedSeconds = 0f;
            lastResolution = "PoolReset";
            gameObject.SetActive(false);
        }
    }
}

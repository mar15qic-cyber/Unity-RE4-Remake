using UnityEngine;

/// <summary>三号屋入口门洞、一二楼拐点与楼梯中心线的基准几何配置组件。</summary>
[DefaultExecutionOrder(-12000)]
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "三号屋通行几何")]
public class HouseThreeTraversalGeometry : MonoBehaviour
{
    private static HouseThreeTraversalGeometry activeRoute;
    [Header("入口")]
    public DoorController entranceDoor;
    public Transform exteriorGate;
    public Transform doorGate;
    public Transform interiorGate;
    [Min(0.2f)]
    public float entranceHalfWidth = 0.48f;
    [Min(0.3f)]
    public float entranceQueueSpacing = 0.8f;
    [Header("室内通道")]
    public Transform roomTurn;
    public Transform lowerEntry;
    [Min(0.2f)]
    public float interiorHalfWidth = 0.5f;
    [Header("楼梯中心线")]
    public Transform lowerJunction;
    public Transform upperJunction;
    public Transform upperExit;
    public Transform upperLandingTurn;
    public Transform upperPlatformRelease;
    [Header("楼梯与门槛碰撞")]
    [Tooltip("村庄门口实际承重的原版地面碰撞。")]
    public Collider nativeDoorThreshold;

    public bool HasEntranceSupport => nativeDoorThreshold != null && nativeDoorThreshold.enabled &&
        !nativeDoorThreshold.isTrigger && nativeDoorThreshold.gameObject.activeInHierarchy &&
        nativeDoorThreshold.gameObject.scene == gameObject.scene;

    [Tooltip("原版楼梯的踏板和立板。敌人步行时沿已验证的楼梯走向越过立板，脚底仍采样原碰撞。")]
    [SerializeField] private Collider[] nativeStairTreads = System.Array.Empty<Collider>();

    [Tooltip("玩家胶囊由脚底已达到的踏板承重，立面及尚未迈上的高阶交给楼梯辅助。")]
    [SerializeField] private CapsuleCollider nativeStairPlayer;
    [SerializeField] private Collider nativeStairLandingSupport;
    private readonly System.Collections.Generic.HashSet<Collider> nativePlayerIgnoredTreads = new();

    private void FixedUpdate()
    {
        if (nativeStairPlayer == null || !nativeStairPlayer.enabled || !nativeStairPlayer.gameObject.activeInHierarchy)
        {
            return;
        }

        if (lowerEntry != null && (nativeStairPlayer.transform.position - lowerEntry.position).sqrMagnitude > 100f)
        {
            return;
        }

        float soleHeight = nativeStairPlayer.bounds.min.y;
        foreach (Collider tread in nativeStairTreads)
        {
            if (tread == null || tread == nativeStairLandingSupport || !tread.enabled ||
                !tread.gameObject.activeInHierarchy)
            {
                continue;
            }

            Bounds bounds = tread.bounds;
            bool horizontalBoard = bounds.size.y < Mathf.Min(bounds.size.x, bounds.size.z);
            bool owned = nativePlayerIgnoredTreads.Contains(tread);
            float clearance = 0.075f;
            if (owned)
            {
                clearance = 0.04f;
            }
            if (horizontalBoard && bounds.max.y <= soleHeight + clearance)
            {
                if (owned)
                {
                    Physics.IgnoreCollision(nativeStairPlayer, tread, false);
                    nativePlayerIgnoredTreads.Remove(tread);
                }
            }
            else if (!Physics.GetIgnoreCollision(nativeStairPlayer, tread))
            {
                Physics.IgnoreCollision(nativeStairPlayer, tread);
                nativePlayerIgnoredTreads.Add(tread);
            }
        }
    }

    internal bool IsNativeStairTread(Collider collider)
    {
        return System.Array.IndexOf(nativeStairTreads, collider) >= 0;
    }

    internal bool RaycastNativeStairTread(Ray ray, out RaycastHit hit, float distance)
    {
        hit = default;
        bool found = false;
        foreach (Collider tread in nativeStairTreads)
        {
            if (tread != null && tread.enabled && tread.gameObject.activeInHierarchy &&
                tread.Raycast(ray, out RaycastHit candidate, distance) &&
                candidate.normal.y >= .63f)
            {
                hit = candidate;
                distance = candidate.distance;
                found = true;
            }
        }

        return found;
    }

    public static HouseThreeTraversalGeometry Active
    {
        get
        {
            if (activeRoute == null && !Application.isPlaying)
            {
                activeRoute = FindFirstObjectByType<HouseThreeTraversalGeometry>(FindObjectsInactive.Include);
            }

            return activeRoute;
        }
    }

    public bool IsReady => isActiveAndEnabled && entranceDoor != null && exteriorGate != null && doorGate != null && interiorGate != null && roomTurn != null && lowerEntry != null && lowerJunction != null && upperJunction != null && upperExit != null && upperLandingTurn != null && upperPlatformRelease != null;
    public Vector3 ExteriorGate => exteriorGate.position;
    public Vector3 DoorGate => doorGate.position;
    public Vector3 InteriorGate => interiorGate.position;
    public Vector3 RoomTurn => roomTurn.position;
    public Vector3 LowerEntry => lowerEntry.position;
    public Vector3 LowerJunction => lowerJunction.position;
    public Vector3 UpperJunction => upperJunction.position;
    public Vector3 UpperExit => upperExit.position;
    public Vector3 UpperLandingTurn => upperLandingTurn.position;
    public Vector3 UpperPlatformRelease => upperPlatformRelease.position;

    private void OnEnable()
    {
        activeRoute = this;
    }

    private void OnDisable()
    {
        if (nativeStairPlayer != null && nativeStairPlayer.enabled && nativeStairPlayer.gameObject.activeInHierarchy)
        {
            foreach (Collider tread in nativePlayerIgnoredTreads)
            {
                if (tread != null && tread.enabled && tread.gameObject.activeInHierarchy)
                {
                    Physics.IgnoreCollision(nativeStairPlayer, tread, false);
                }
            }
        }

        nativePlayerIgnoredTreads.Clear();
        if (activeRoute == this)
        {
            activeRoute = null;
        }
    }

    public bool IsOnInteriorSide(Vector3 position, float margin = 0.12f)
    {
        if (!IsReady)
        {
            return false;
        }

        Vector3 inward = InteriorGate - DoorGate;
        inward.y = 0f;
        if (inward.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        inward.Normalize();
        Vector3 offset = position - DoorGate;
        offset.y = 0f;
        return Vector3.Dot(offset, inward) >= margin;
    }

    public bool IsOnExteriorSide(Vector3 position, float margin = 0.12f)
    {
        if (!IsReady)
        {
            return false;
        }

        Vector3 inward = InteriorGate - DoorGate;
        inward.y = 0f;
        if (inward.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        inward.Normalize();
        Vector3 offset = position - DoorGate;
        offset.y = 0f;
        return Vector3.Dot(offset, inward) <= -Mathf.Abs(margin);
    }

    public bool IsNearEntrance(Vector3 position, float padding = 0f)
    {
        if (!IsReady)
        {
            return false;
        }

        return DistanceToSegmentHorizontal(position, ExteriorGate, InteriorGate) <= entranceHalfWidth + Mathf.Max(0f, padding);
    }

    public bool TryResolveStairHeight(Vector3 position, out float height)
    {
        height = position.y;
        if (!IsReady)
        {
            return false;
        }

        float nearestDistance = float.MaxValue;
        bool found = false;
        ResolveSegmentHeight(position, LowerEntry, LowerJunction, ref nearestDistance, ref height, ref found);
        ResolveSegmentHeight(position, LowerJunction, UpperJunction, ref nearestDistance, ref height, ref found);
        ResolveSegmentHeight(position, UpperJunction, UpperExit, ref nearestDistance, ref height, ref found);
        return found && nearestDistance <= interiorHalfWidth + 0.2f;
    }

    private static void ResolveSegmentHeight(Vector3 position, Vector3 start, Vector3 end, ref float nearestDistance, ref float height, ref bool found)
    {
        // 点2距离。
        Vector2 point2D = new Vector2(position.x, position.z);
        // 起始2距离。
        Vector2 start2D = new Vector2(start.x, start.z);
        // 结束2距离。
        Vector2 end2D = new Vector2(end.x, end.z);
        Vector2 segment = end2D - start2D;
        float lengthSquared = segment.sqrMagnitude;
        float progress;
        if (lengthSquared > 0.0001f)
        {
            progress = Mathf.Clamp01(Vector2.Dot(point2D - start2D, segment) / lengthSquared);
        }
        else
        {
            progress = 0f;
        }

        Vector2 nearest = Vector2.Lerp(start2D, end2D, progress);
        float distance = Vector2.Distance(point2D, nearest);
        if (distance >= nearestDistance)
        {
            return;
        }

        nearestDistance = distance;
        height = Mathf.Lerp(start.y, end.y, progress);
        found = true;
    }

    private static float DistanceToSegmentHorizontal(Vector3 point, Vector3 start, Vector3 end)
    {
        // 点2距离。
        Vector2 point2D = new Vector2(point.x, point.z);
        // 起始2距离。
        Vector2 start2D = new Vector2(start.x, start.z);
        // 结束2距离。
        Vector2 end2D = new Vector2(end.x, end.z);
        Vector2 segment = end2D - start2D;
        if (segment.sqrMagnitude <= 0.0001f)
        {
            return Vector2.Distance(point2D, start2D);
        }

        float progress = Mathf.Clamp01(Vector2.Dot(point2D - start2D, segment) / segment.sqrMagnitude);
        return Vector2.Distance(point2D, Vector2.Lerp(start2D, end2D, progress));
    }
}

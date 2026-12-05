using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 严格敌人寻路烘焙中的局部高层合法区域。
/// 边界模式只为已有的真实碰撞表面提供白名单，不生成任何承载几何。
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public class EnemyNavigationElevatedWalkableVolume : MonoBehaviour
{
    private static readonly List<EnemyNavigationElevatedWalkableVolume> activeVolumes = new List<EnemyNavigationElevatedWalkableVolume>();
    [Header("区域标识")]
    public string regionId = "二楼外平台";
    [Header("合法寻路范围")]
    public Vector3 centerOffset;
    public Vector3 size = new Vector3(3f, 0.5f, 3f);
    [Min(0f)]
    public float horizontalPadding = 0.08f;
    [Header("真实表面边界")]
    public bool useBoundaryPolygon;
    public Transform[] boundaryPoints;
    [Min(0f)]
    public float boundaryPadding = 0.12f;
    [Min(0.05f)]
    public float boundaryVerticalTolerance = 0.7f;
    [Header("木板细缝的导航采样（只生成烘焙输入，不生成物理地面）")]
    [UnityEngine.Serialization.FormerlySerializedAs("烘焙木板细缝")]
    [UnityEngine.InspectorName("烘焙木板细缝")]
    public bool bakeWoodPlankFineSeams;
    public static IReadOnlyList<EnemyNavigationElevatedWalkableVolume> ActiveVolumes => activeVolumes;

    void OnEnable()
    {
        if (!activeVolumes.Contains(this))
        {
            activeVolumes.Add(this);
        }
    }

    void OnDisable()
    {
        activeVolumes.Remove(this);
    }

    public Bounds GetWorldBounds(float additionalHorizontalPadding = 0f)
    {
        float padding = Mathf.Max(0f, horizontalPadding + additionalHorizontalPadding);
        if (useBoundaryPolygon && TryGetBoundaryBounds(padding, out Bounds /* 边界包围盒。 */ boundaryBounds))
        {
            return boundaryBounds;
        }

        Vector3 worldCenter = transform.TransformPoint(centerOffset);
        Vector3 scale = transform.lossyScale;
        Vector3 worldSize = new Vector3(Mathf.Abs(size.x * scale.x) + padding * 2f, Mathf.Abs(size.y * scale.y), Mathf.Abs(size.z * scale.z) + padding * 2f);
        return new Bounds(worldCenter, worldSize);
    }

    public bool ContainsNavigationPoint(Vector3 point, float additionalHorizontalPadding = 0f)
    {
        if (!useBoundaryPolygon)
        {
            return GetWorldBounds(additionalHorizontalPadding).Contains(point);
        }

        if (!TryGetBoundarySample(point, out float /* 水平距离。 */ horizontalDistance, out float /* 采样高度。 */ sampleHeight))
        {
            return false;
        }

        float allowedPadding = Mathf.Max(0f, boundaryPadding + horizontalPadding + additionalHorizontalPadding);
        return horizontalDistance <= allowedPadding && Mathf.Abs(point.y - sampleHeight) <= boundaryVerticalTolerance;
    }

    public bool ContainsHorizontalPoint(Vector3 point)
    {
        if (!useBoundaryPolygon)
        {
            Bounds bounds = GetWorldBounds();
            point.y = bounds.center.y;
            return bounds.Contains(point);
        }

        if (!TryGetBoundarySample(point, out float /* 水平距离。 */ horizontalDistance, out _))
        {
            return false;
        }

        return horizontalDistance <= boundaryPadding + horizontalPadding;
    }

    private bool TryGetBoundarySample(Vector3 point, out float horizontalDistance, out float sampleHeight)
    {
        horizontalDistance = float.PositiveInfinity;
        sampleHeight = 0f;
        if (boundaryPoints == null || boundaryPoints.Length < 3)
        {
            return false;
        }

        Transform first = boundaryPoints[0];
        if (first == null)
        {
            return false;
        }

        Vector2 horizontalPoint = new Vector2(point.x, point.z);
        for (int i = 1; i < boundaryPoints.Length - 1; i++)
        {
            Transform second = boundaryPoints[i];
            Transform third = boundaryPoints[i + 1];
            if (second == null || third == null)
            {
                continue;
            }

            if (!TryGetTriangleCoordinates(horizontalPoint, first.position, second.position, third.position, out Vector3 /* 坐标集合。 */ coordinates))
            {
                continue;
            }

            horizontalDistance = 0f;
            sampleHeight = first.position.y * coordinates.x + second.position.y * coordinates.y + third.position.y * coordinates.z;
            return true;
        }

        float nearestSqrDistance = float.PositiveInfinity;
        for (int i = 0; i < boundaryPoints.Length; i++)
        {
            Transform start = boundaryPoints[i];
            Transform end = boundaryPoints[(i + 1) % boundaryPoints.Length];
            if (start == null || end == null)
            {
                continue;
            }

            Vector2 startHorizontal = new Vector2(start.position.x, start.position.z);
            Vector2 endHorizontal = new Vector2(end.position.x, end.position.z);
            Vector2 segment = endHorizontal - startHorizontal;
            float segmentSqrLength = segment.sqrMagnitude;
            float progress;
            if (segmentSqrLength > 0.0001f)
            {
                progress = Mathf.Clamp01(Vector2.Dot(horizontalPoint - startHorizontal, segment) / segmentSqrLength);
            }
            else
            {
                progress = 0f;
            }

            Vector2 closest = startHorizontal + segment * progress;
            float sqrDistance = (horizontalPoint - closest).sqrMagnitude;
            if (sqrDistance >= nearestSqrDistance)
            {
                continue;
            }

            nearestSqrDistance = sqrDistance;
            sampleHeight = Mathf.Lerp(start.position.y, end.position.y, progress);
        }

        if (float.IsPositiveInfinity(nearestSqrDistance))
        {
            return false;
        }

        horizontalDistance = Mathf.Sqrt(nearestSqrDistance);
        return true;
    }

    private static bool TryGetTriangleCoordinates(Vector2 point, Vector3 first, Vector3 second, Vector3 third, out Vector3 coordinates)
    {
        // a（起点（二维向量））：使用位置：EnemyNavigationElevatedWalkableVolume.TryGetTriangleCoordinates(Vector2, Vector3, Vector3, Vector3, out Vector3)。
        Vector2 a = new Vector2(first.x, first.z);
        // b（终点（二维向量））：使用位置：EnemyNavigationElevatedWalkableVolume.TryGetTriangleCoordinates(Vector2, Vector3, Vector3, Vector3, out Vector3)。
        Vector2 b = new Vector2(second.x, second.z);
        // c（候选值（二维向量））：使用位置：EnemyNavigationElevatedWalkableVolume.TryGetTriangleCoordinates(Vector2, Vector3, Vector3, Vector3, out Vector3)。
        Vector2 c = new Vector2(third.x, third.z);
        float denominator = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
        if (Mathf.Abs(denominator) <= 0.0001f)
        {
            coordinates = default;
            return false;
        }

        float firstWeight = ((b.y - c.y) * (point.x - c.x) + (c.x - b.x) * (point.y - c.y)) / denominator;
        float secondWeight = ((c.y - a.y) * (point.x - c.x) + (a.x - c.x) * (point.y - c.y)) / denominator;
        float thirdWeight = 1f - firstWeight - secondWeight;
        const float tolerance = 0.001f;
        if (firstWeight < -tolerance || secondWeight < -tolerance || thirdWeight < -tolerance)
        {
            coordinates = default;
            return false;
        }

        coordinates = new Vector3(firstWeight, secondWeight, thirdWeight);
        return true;
    }

    private bool TryGetBoundaryBounds(float padding, out Bounds bounds)
    {
        bounds = default;
        if (boundaryPoints == null)
        {
            return false;
        }

        bool found = false;
        Vector3 minimum = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 maximum = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        for (int i = 0; i < boundaryPoints.Length; i++)
        {
            Transform boundaryPoint = boundaryPoints[i];
            if (boundaryPoint == null)
            {
                continue;
            }

            minimum = Vector3.Min(minimum, boundaryPoint.position);
            maximum = Vector3.Max(maximum, boundaryPoint.position);
            found = true;
        }

        if (!found)
        {
            return false;
        }

        float horizontalExpansion = Mathf.Max(0f, boundaryPadding + padding);
        minimum -= new Vector3(horizontalExpansion, boundaryVerticalTolerance, horizontalExpansion);
        maximum += new Vector3(horizontalExpansion, boundaryVerticalTolerance, horizontalExpansion);
        bounds = new Bounds((minimum + maximum) * 0.5f, maximum - minimum);
        return true;
    }

    public static bool ContainsBoundaryNavigationPoint(Vector3 point)
    {
        for (int i = 0; i < activeVolumes.Count; i++)
        {
            EnemyNavigationElevatedWalkableVolume volume = activeVolumes[i];
            if (volume != null && volume.isActiveAndEnabled && volume.useBoundaryPolygon && volume.ContainsNavigationPoint(point))
            {
                return true;
            }
        }

        return false;
    }

    public static bool ContainsNavigationPointInAny(Vector3 point, float additionalHorizontalPadding = 0f)
    {
        for (int i = 0; i < activeVolumes.Count; i++)
        {
            EnemyNavigationElevatedWalkableVolume volume = activeVolumes[i];
            if (volume != null && volume.isActiveAndEnabled && volume.ContainsNavigationPoint(point, additionalHorizontalPadding))
            {
                return true;
            }
        }

        return false;
    }

    public static bool ContainsRegionHorizontalPoint(string targetRegionId, Vector3 point)
    {
        if (string.IsNullOrWhiteSpace(targetRegionId))
        {
            return false;
        }

        for (int i = 0; i < activeVolumes.Count; i++)
        {
            EnemyNavigationElevatedWalkableVolume volume = activeVolumes[i];
            if (volume == null || !volume.isActiveAndEnabled || volume.regionId != targetRegionId)
            {
                continue;
            }

            if (volume.ContainsHorizontalPoint(point))
            {
                return true;
            }
        }

        return false;
    }

    public static bool ContainsRegionPoint(string targetRegionId, Vector3 point)
    {
        if (string.IsNullOrWhiteSpace(targetRegionId))
        {
            return false;
        }

        for (int i = 0; i < activeVolumes.Count; i++)
        {
            EnemyNavigationElevatedWalkableVolume volume = activeVolumes[i];
            if (volume == null || !volume.isActiveAndEnabled || volume.regionId != targetRegionId)
            {
                continue;
            }

            if (volume.ContainsNavigationPoint(point))
            {
                return true;
            }
        }

        return false;
    }

    public static bool ContainsBoundaryRegionPoint(string targetRegionId, Vector3 point)
    {
        if (string.IsNullOrWhiteSpace(targetRegionId))
        {
            return false;
        }

        for (int i = 0; i < activeVolumes.Count; i++)
        {
            EnemyNavigationElevatedWalkableVolume volume = activeVolumes[i];
            if (volume == null || !volume.isActiveAndEnabled || !volume.useBoundaryPolygon || volume.regionId != targetRegionId)
            {
                continue;
            }

            if (volume.ContainsNavigationPoint(point))
            {
                return true;
            }
        }

        return false;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.1f, 0.85f, 0.95f, 0.75f);
        if (useBoundaryPolygon && boundaryPoints != null && boundaryPoints.Length >= 3)
        {
            for (int i = 0; i < boundaryPoints.Length; i++)
            {
                Transform start = boundaryPoints[i];
                Transform end = boundaryPoints[(i + 1) % boundaryPoints.Length];
                if (start != null && end != null)
                {
                    Gizmos.DrawLine(start.position, end.position);
                }
            }

            return;
        }

        Bounds bounds = GetWorldBounds();
        Gizmos.DrawWireCube(bounds.center, bounds.size);
    }
}

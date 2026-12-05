using UnityEngine;

/// <summary>
/// 通用摄像机视口范围与射线遮挡检测工具，消除敌群调度对 QTE 交互提示模块的跨层静态依赖。
/// 调用方各自传入独立的视口边距阈值。
/// </summary>
internal static class CameraTargetVisibilityUtility
{
    private static readonly HitQueryBuffer visibilityHits = new HitQueryBuffer();

    /// <summary>
    /// 检测目标世界坐标点是否落在相机视口安全边距内且与相机之间无非宿主几何遮挡。
    /// </summary>
    internal static bool IsTargetVisibleFromCamera(
        Camera camera,
        Transform targetRoot,
        Vector3 worldPoint,
        Transform ignoredRoot,
        float viewportMargin)
    {
        if (camera == null || targetRoot == null)
        {
            return false;
        }

        Vector3 viewport = camera.WorldToViewportPoint(worldPoint);
        float maxEdge = 1f - viewportMargin;
        if (viewport.z <= 0f
            || viewport.x < viewportMargin
            || viewport.x > maxEdge
            || viewport.y < viewportMargin
            || viewport.y > maxEdge)
        {
            return false;
        }

        Vector3 cameraPosition = camera.transform.position;
        Vector3 direction = worldPoint - cameraPosition;
        float distance = direction.magnitude;
        if (distance <= 0.0001f)
        {
            return true;
        }

        int hitCount;
        RaycastHit[] hits = visibilityHits.Raycast(
            cameraPosition,
            direction / distance,
            distance,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore,
            out hitCount);

        for (int index = 0; index < hitCount; index++)
        {
            Transform hitTransform = hits[index].transform;
            if (hitTransform == null)
            {
                continue;
            }

            if (hitTransform.IsChildOf(targetRoot) || targetRoot.IsChildOf(hitTransform))
            {
                continue;
            }

            if (ignoredRoot != null && (hitTransform.IsChildOf(ignoredRoot) || ignoredRoot.IsChildOf(hitTransform)))
            {
                continue;
            }

            return false;
        }

        return true;
    }
}

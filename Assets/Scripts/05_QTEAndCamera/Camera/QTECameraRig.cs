using Unity.Cinemachine;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Splines;

/// <summary>QTE 配对镜头轨道实体：绑定主/备 Spline 轨道、焦点目标及 Cinemachine 虚拟相机组件。</summary>
[DisallowMultipleComponent]
public sealed class QTECameraRig : MonoBehaviour
{
    [Header("运行结构")]
    public Transform pairRoot;
    public Transform focusTarget;
    public Transform resultOffsetRoot;
    [Header("可视轨迹")]
    public SplineContainer primaryPath;
    public SplineContainer fallbackPath;
    [Header("电影机组件")]
    public CinemachineCamera qteCamera;
    public CinemachineSplineDolly splineDolly;
    public CinemachineRotationComposer rotationComposer;
    public CinemachineDeoccluder deoccluder;
    public SplineContainer SelectedPath { get; private set; }

    public float SplinePosition
    {
        get
        {
            if (splineDolly != null)
            {
                return splineDolly.CameraPosition;
            }
            else
            {
                return 0f;
            }
        }
    }

    public bool IsConfigured => pairRoot != null && focusTarget != null && resultOffsetRoot != null && primaryPath != null && fallbackPath != null && qteCamera != null && splineDolly != null && rotationComposer != null && deoccluder != null;

    public void Prepare(float initialFieldOfView)
    {
        resultOffsetRoot.localPosition = Vector3.zero;
        resultOffsetRoot.localRotation = Quaternion.identity;
        SelectPath(primaryPath);
        // 轨道在接管镜头前已经完成环境碰撞评分，禁止再次实时推镜。
        // 近距离抓取时，实时推镜可能把镜头推到观察点并产生零长度方向，
        // 继而污染摄像机矩阵并触发大量非有限数值断言。
        if (deoccluder != null)
        {
            deoccluder.enabled = false;
        }

        splineDolly.PositionUnits = PathIndexUnit.Normalized;
        splineDolly.CameraPosition = 0f;
        qteCamera.LookAt = focusTarget;
        qteCamera.Lens.FieldOfView = initialFieldOfView;
        qteCamera.Priority = 0;
        ResetCameraFeedback();
        qteCamera.enabled = false;
    }

    public void SelectPath(SplineContainer path)
    {
        if (path != null)
        {
            SelectedPath = path;
        }
        else
        {
            SelectedPath = primaryPath;
        }

        splineDolly.Spline = SelectedPath;
    }

    public void ConfigureDynamicEntry(Vector3 cameraPosition, float tangentScale)
    {
        ConfigurePathStart(primaryPath, cameraPosition, tangentScale);
        ConfigurePathStart(fallbackPath, cameraPosition, tangentScale);
    }

    public float GetNormalizedPositionAtKnot(int knotIndex)
    {
        if (SelectedPath == null || SelectedPath.Spline == null || SelectedPath.Spline.Count <= 1)
        {
            return 1f;
        }

        int clampedIndex = Mathf.Clamp(knotIndex, 0, SelectedPath.Spline.Count - 1);
        return SplineUtility.GetNormalizedInterpolation(SelectedPath.Spline, clampedIndex, PathIndexUnit.Knot);
    }

    public void SetSplinePosition(float normalizedPosition)
    {
        splineDolly.CameraPosition = Mathf.Clamp01(normalizedPosition);
    }

    public void SetFieldOfView(float fieldOfView)
    {
        qteCamera.Lens.FieldOfView = fieldOfView;
    }

    public void SetCameraFeedback(Vector3 splineOffset, float dutch)
    {
        splineDolly.SplineOffset = splineOffset;
        qteCamera.Lens.Dutch = dutch;
    }

    public void ResetCameraFeedback()
    {
        splineDolly.SplineOffset = Vector3.zero;
        qteCamera.Lens.Dutch = 0f;
    }

    private static void ConfigurePathStart(SplineContainer path, Vector3 cameraPosition, float tangentScale)
    {
        if (path == null || path.Spline == null || path.Spline.Count < 2)
        {
            return;
        }

        Vector3 localPosition = path.transform.InverseTransformPoint(cameraPosition);
        BezierKnot nextKnot = path.Spline[1];
        float3 direction = nextKnot.Position - (float3)localPosition;
        float3 tangent = direction * Mathf.Clamp(tangentScale, 0f, 0.75f);
        path.Spline[0] = new BezierKnot(localPosition, float3.zero, tangent, quaternion.identity);
    }
}

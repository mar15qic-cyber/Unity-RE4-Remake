using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 单个IK姿势数据：记录左右手 target 的 localPosition/localRotation
/// </summary>
[Serializable]
public class IKPoseData
{
    public string poseName = "New Pose";
    public Vector3 rightHandLocalPos;
    public Vector3 rightHandLocalRot;
    public Vector3 leftHandLocalPos;
    public Vector3 leftHandLocalRot;
}

/// <summary>
/// IK 姿势预设：ScriptableObject，存储左右手 target 的 localPosition/localRotation。
/// 运行时修改会持久化到磁盘，退出 Play 模式后数据保留。
/// </summary>
[CreateAssetMenu(menuName = "IK/IK Pose Preset", fileName = "IKPosePreset")]
public class IKPosePreset : ScriptableObject
{
    public List<IKPoseData> poses = new List<IKPoseData>();
    void OnValidate()
    {
        if (poses.Count == 0)
        {
            poses.Add(new IKPoseData { poseName = "Idle" });
            poses.Add(new IKPoseData { poseName = "Aim" });
        }
    }

    public IKPoseData GetPose(string poseName)
    {
        return poses.Find( /* 中文含义：当前反向动力学姿态数据。 */p => p.poseName == poseName);
    }

    public void SavePose(string poseName, Vector3 rPos, Vector3 rRot, Vector3 lPos, Vector3 lRot)
    {
        var pose = poses.Find( /* 中文含义：当前反向动力学姿态数据。 */p => p.poseName == poseName);
        if (pose == null)
        {
            pose = new IKPoseData
            {
                poseName = poseName
            };
            poses.Add(pose);
        }

        pose.rightHandLocalPos = rPos;
        pose.rightHandLocalRot = rRot;
        pose.leftHandLocalPos = lPos;
        pose.leftHandLocalRot = lRot;
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(this);
#endif
        Debug.Log($"IKPosePreset: 姿势 '{poseName}' 已保存 " + $"(右手 pos={rPos}, rot={rRot} | 左手 pos={lPos}, rot={lRot})");
    }
}

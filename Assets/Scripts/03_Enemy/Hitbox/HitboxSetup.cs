#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;

/// <summary>
/// 在 Villager Prefab 的骨骼上自动创建 Hitbox Collider + EnemyHitbox 组件。
/// 菜单：Tools/Enemy/创建骨骼 Hitbox
/// 注意：此菜单会保存 Villager.prefab，但不会保存场景。
/// </summary>
public class HitboxSetup : EditorWindow
{
    const float ARM_RADIUS = 0.10f;
    const float HAND_RADIUS = 0.09f;
    [MenuItem("Tools/Enemy/创建骨骼 Hitbox")]
    static void Setup()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Villager.prefab");
        if (prefab == null)
        {
            Debug.LogError("Villager.prefab not found");
            return;
        }

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        var anim = instance.GetComponent<Animator>();
        if (anim == null || !anim.isHuman)
        {
            Debug.LogError("No humanoid animator");
            DestroyImmediate(instance);
            return;
        }

        int hitboxLayer = LayerMask.NameToLayer("EnemyHitbox");
        if (hitboxLayer < 0)
        {
            Debug.LogError("Layer 'EnemyHitbox' not found");
            DestroyImmediate(instance);
            return;
        }

        // 只清除 EnemyHitbox 自己管理的碰撞体和组件，不删除其他系统的触发器
        ClearEnemyHitboxes(instance);
        // 在骨骼上创建 Hitbox
        CreateHitbox(anim, HumanBodyBones.Head, HitboxType.Head, hitboxLayer, "Sphere");
        CreateHitbox(anim, HumanBodyBones.Chest, HitboxType.Chest, hitboxLayer, "Capsule");
        CreateHitbox(anim, HumanBodyBones.Hips, HitboxType.Pelvis, hitboxLayer, "Capsule");
        // 手臂：沿骨骼到下一节骨骼的实际局部方向布置胶囊
        CreateArmHitbox(anim, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HitboxType.LeftArm, hitboxLayer);
        CreateArmHitbox(anim, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HitboxType.LeftArm, hitboxLayer);
        CreateArmHitbox(anim, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HitboxType.RightArm, hitboxLayer);
        CreateArmHitbox(anim, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, HitboxType.RightArm, hitboxLayer);
        // 手掌：球形碰撞体
        CreateHandHitbox(anim, HumanBodyBones.LeftHand, HitboxType.LeftArm, hitboxLayer);
        CreateHandHitbox(anim, HumanBodyBones.RightHand, HitboxType.RightArm, hitboxLayer);
        CreateHitbox(anim, HumanBodyBones.LeftUpperLeg, HitboxType.LeftLeg, hitboxLayer, "Capsule");
        CreateHitbox(anim, HumanBodyBones.LeftLowerLeg, HitboxType.LeftLeg, hitboxLayer, "Capsule");
        CreateHitbox(anim, HumanBodyBones.RightUpperLeg, HitboxType.RightLeg, hitboxLayer, "Capsule");
        CreateHitbox(anim, HumanBodyBones.RightLowerLeg, HitboxType.RightLeg, hitboxLayer, "Capsule");
        // 保存 Prefab（不保存场景）
        PrefabUtility.SaveAsPrefabAsset(instance, "Assets/Prefab/Villager.prefab");
        DestroyImmediate(instance);
        // 同步场景中的实例（不保存场景）
        foreach (var vc in Object.FindObjectsByType<VillagerController>(FindObjectsSortMode.None))
        {
            SetupOnSceneObject(vc.gameObject, hitboxLayer);
            Debug.Log($"场景 {vc.name}: Hitbox 已创建");
        }

        Debug.Log("[HitboxSetup] 完成！未保存场景。");
    }

    /// <summary>
    /// 只删除带有 EnemyHitbox 组件的对象上的 Collider 和 EnemyHitbox，
    /// 不得删除攻击范围、QTE 或其他系统的触发器。
    /// </summary>
    static void ClearEnemyHitboxes(GameObject root)
    {
        foreach (var hitbox in root.GetComponentsInChildren<EnemyHitbox>(true))
        {
            var go = hitbox.gameObject;
            DestroyImmediate(hitbox);
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                DestroyImmediate(col);
            }
        }
    }

    static void CreateHitbox(Animator anim, HumanBodyBones bone, HitboxType type, int layer, string colliderType)
    {
        var boneTransform = anim.GetBoneTransform(bone);
        if (boneTransform == null)
        {
            Debug.LogWarning($"骨骼 {bone} 未找到");
            return;
        }

        Collider col;
        if (colliderType == "Sphere")
        {
            var sc = boneTransform.GetComponent<SphereCollider>();
            if (sc == null)
            {
                sc = boneTransform.gameObject.AddComponent<SphereCollider>();
            }

            sc.radius = GetRadius(type);
            sc.center = GetCenter(type);
            sc.isTrigger = true;
            col = sc;
        }
        else
        {
            var cc = boneTransform.GetComponent<CapsuleCollider>();
            if (cc == null)
            {
                cc = boneTransform.gameObject.AddComponent<CapsuleCollider>();
            }

            cc.radius = GetRadius(type);
            cc.height = GetHeight(type);
            cc.center = GetCenter(type);
            cc.direction = 1; // Y
            cc.isTrigger = true;
            col = cc;
        }

        var hitbox = boneTransform.GetComponent<EnemyHitbox>();
        if (hitbox == null)
        {
            hitbox = boneTransform.gameObject.AddComponent<EnemyHitbox>();
        }

        hitbox.hitboxType = type;
        boneTransform.gameObject.layer = layer;
        Debug.Log($"  ✓ {bone} → {type} ({colliderType}, r={GetRadius(type)})");
    }

    static void CreateArmHitbox(Animator anim, HumanBodyBones bone, HumanBodyBones nextBone, HitboxType type, int layer)
    {
        var current = anim.GetBoneTransform(bone);
        var next = anim.GetBoneTransform(nextBone);
        if (current == null || next == null)
        {
            Debug.LogWarning($"骨骼 {bone} 或 {nextBone} 未找到");
            return;
        }

        Vector3 localOffset = current.InverseTransformPoint(next.position);
        float boneLength = localOffset.magnitude;
        if (boneLength < 0.001f)
        {
            Debug.LogWarning($"骨骼 {bone} 到 {nextBone} 的长度为零");
            return;
        }

        Vector3 center = localOffset * 0.5f;
        float absX = Mathf.Abs(localOffset.x);
        float absY = Mathf.Abs(localOffset.y);
        float absZ = Mathf.Abs(localOffset.z);
        int direction;
        if (absX >= absY && absX >= absZ)
        {
            direction = 0;
        }
        else
        {
            // 分支选出的1。
            int selectedValue1;
            if (absY >= absZ)
            {
                selectedValue1 = 1;
            }
            else
            {
                selectedValue1 = 2;
            }

            direction = (selectedValue1);
        }

        float height = boneLength + ARM_RADIUS * 2f * 0.5f;
        var cc = current.GetComponent<CapsuleCollider>();
        if (cc == null)
        {
            cc = current.gameObject.AddComponent<CapsuleCollider>();
        }

        cc.radius = ARM_RADIUS;
        cc.height = Mathf.Max(height, ARM_RADIUS * 2f);
        cc.center = center;
        cc.direction = direction;
        cc.isTrigger = true;
        var hitbox = current.GetComponent<EnemyHitbox>();
        if (hitbox == null)
        {
            hitbox = current.gameObject.AddComponent<EnemyHitbox>();
        }

        hitbox.hitboxType = type;
        current.gameObject.layer = layer;
        Debug.Log($"  ✓ {bone} → {type} (Capsule, r={ARM_RADIUS}, h={height:F3}, dir={direction}, center=({center.x:F3},{center.y:F3},{center.z:F3}))");
    }

    static void CreateHandHitbox(Animator anim, HumanBodyBones bone, HitboxType type, int layer)
    {
        var boneTransform = anim.GetBoneTransform(bone);
        if (boneTransform == null)
        {
            Debug.LogWarning($"骨骼 {bone} 未找到");
            return;
        }

        var sc = boneTransform.GetComponent<SphereCollider>();
        if (sc == null)
        {
            sc = boneTransform.gameObject.AddComponent<SphereCollider>();
        }

        sc.radius = HAND_RADIUS;
        sc.center = Vector3.zero;
        sc.isTrigger = true;
        var hitbox = boneTransform.GetComponent<EnemyHitbox>();
        if (hitbox == null)
        {
            hitbox = boneTransform.gameObject.AddComponent<EnemyHitbox>();
        }

        hitbox.hitboxType = type;
        boneTransform.gameObject.layer = layer;
        Debug.Log($"  ✓ {bone} → {type} (Sphere, r={HAND_RADIUS})");
    }

    static void SetupOnSceneObject(GameObject go, int layer)
    {
        var anim = go.GetComponent<Animator>();
        if (anim == null || !anim.isHuman)
        {
            return;
        }

        ClearEnemyHitboxes(go);
        CreateHitbox(anim, HumanBodyBones.Head, HitboxType.Head, layer, "Sphere");
        CreateHitbox(anim, HumanBodyBones.Chest, HitboxType.Chest, layer, "Capsule");
        CreateHitbox(anim, HumanBodyBones.Hips, HitboxType.Pelvis, layer, "Capsule");
        CreateArmHitbox(anim, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HitboxType.LeftArm, layer);
        CreateArmHitbox(anim, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HitboxType.LeftArm, layer);
        CreateArmHitbox(anim, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HitboxType.RightArm, layer);
        CreateArmHitbox(anim, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, HitboxType.RightArm, layer);
        CreateHandHitbox(anim, HumanBodyBones.LeftHand, HitboxType.LeftArm, layer);
        CreateHandHitbox(anim, HumanBodyBones.RightHand, HitboxType.RightArm, layer);
        CreateHitbox(anim, HumanBodyBones.LeftUpperLeg, HitboxType.LeftLeg, layer, "Capsule");
        CreateHitbox(anim, HumanBodyBones.LeftLowerLeg, HitboxType.LeftLeg, layer, "Capsule");
        CreateHitbox(anim, HumanBodyBones.RightUpperLeg, HitboxType.RightLeg, layer, "Capsule");
        CreateHitbox(anim, HumanBodyBones.RightLowerLeg, HitboxType.RightLeg, layer, "Capsule");
    }

    static float GetRadius(HitboxType type)
    {
        switch (type)
        {
            case HitboxType.Head:
                return 0.12f;
            case HitboxType.Chest:
                return 0.18f;
            case HitboxType.Pelvis:
                return 0.16f;
            case HitboxType.LeftLeg:
            case HitboxType.RightLeg:
                return 0.1f;
            default:
                return 0.1f;
        }
    }

    static float GetHeight(HitboxType type)
    {
        switch (type)
        {
            case HitboxType.Chest:
                return 0.35f;
            case HitboxType.Pelvis:
                return 0.25f;
            case HitboxType.LeftLeg:
            case HitboxType.RightLeg:
                return 0.35f;
            default:
                return 0.2f;
        }
    }

    static Vector3 GetCenter(HitboxType type)
    {
        switch (type)
        {
            case HitboxType.Head:
                return new Vector3(0, 0, 0);
            case HitboxType.Chest:
                return new Vector3(0, 0.1f, 0);
            case HitboxType.Pelvis:
                return new Vector3(0, 0, 0);
            case HitboxType.LeftLeg:
            case HitboxType.RightLeg:
                return new Vector3(0, -0.1f, 0);
            default:
                return Vector3.zero;
        }
    }
}
#endif

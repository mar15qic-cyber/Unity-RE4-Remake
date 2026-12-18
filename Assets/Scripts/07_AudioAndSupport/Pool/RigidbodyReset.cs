using UnityEngine;

/// <summary>
/// Rigidbody 池化重置组件。
/// 自动添加到含 Rigidbody 的池化实例上。
/// 在取出和回收时清零速度和角速度，防止物理状态残留。
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class RigidbodyReset : MonoBehaviour, IPoolable
{
    private Rigidbody rb;
    private Collider rentedCollider;
    private Collider[] ignoredColliders;

    internal void IgnoreOwnerForRental(Collider item, Collider[] ownerColliders)
    {
        RestoreCollisions();
        rentedCollider = item;
        ignoredColliders = ownerColliders;
        for (int index = 0; index < ignoredColliders.Length; index++)
        {
            Collider other = ignoredColliders[index];
            if (other == null || !other.enabled || other.isTrigger || other == item
                || Physics.GetIgnoreCollision(item, other))
            {
                ignoredColliders[index] = null;
                continue;
            }

            Physics.IgnoreCollision(item, other);
        }
    }

    private void RestoreCollisions()
    {
        if (rentedCollider != null && ignoredColliders != null)
        {
            foreach (Collider other in ignoredColliders)
            {
                if (other != null)
                {
                    Physics.IgnoreCollision(rentedCollider, other, false);
                }
            }
        }

        rentedCollider = null;
        ignoredColliders = null;
    }
    void Awake()
    {
        rb = GetComponent<Rigidbody>();
    }

    public void OnPoolGet()
    {
        if (rb == null || rb.isKinematic)
        {
            return;
        }

        // 清零速度和角速度，确保不携带上一次租用的物理状态
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
    }

    public void OnPoolReturn()
    {
        RestoreCollisions();
        if (rb == null || rb.isKinematic)
        {
            return;
        }

        // 回收时清零速度和角速度
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
    }
}

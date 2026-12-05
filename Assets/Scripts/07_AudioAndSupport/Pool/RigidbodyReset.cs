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
    void Awake()
    {
        rb = GetComponent<Rigidbody>();
    }

    public void OnPoolGet()
    {
        if (rb == null)
        {
            return;
        }

        // 清零速度和角速度，确保不携带上一次租用的物理状态
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
    }

    public void OnPoolReturn()
    {
        if (rb == null)
        {
            return;
        }

        // 回收时清零速度和角速度
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
    }
}

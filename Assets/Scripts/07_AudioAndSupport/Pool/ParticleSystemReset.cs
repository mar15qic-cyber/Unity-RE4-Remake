using UnityEngine;

/// <summary>
/// ParticleSystem 池化重置组件。
/// 自动添加到含 ParticleSystem 的池化实例上。
/// 在初始化时将所有粒子系统的 StopAction 改为 None（防止自行销毁池对象），
/// 在取出时清空并重新播放，在回收时停止并清空。
/// </summary>
public class ParticleSystemReset : MonoBehaviour, IPoolable
{
    private ParticleSystem[] allParticleSystems;
    void Awake()
    {
        // 收集所有粒子系统（包括子级）
        allParticleSystems = GetComponentsInChildren<ParticleSystem>(true);
        // 将所有粒子系统的 StopAction 改为 None
        // 防止 ParticleSystem.StopAction.Destroy 销毁池对象
        for (int i = 0; i < allParticleSystems.Length; i++)
        {
            if (allParticleSystems[i] == null)
            {
                continue;
            }

            var main = allParticleSystems[i].main;
            main.stopAction = ParticleSystemStopAction.None;
        }
    }

    public void OnPoolGet()
    {
        if (allParticleSystems == null)
        {
            return;
        }

        for (int i = 0; i < allParticleSystems.Length; i++)
        {
            if (allParticleSystems[i] == null)
            {
                continue;
            }

            allParticleSystems[i].Clear();
            allParticleSystems[i].Play();
        }
    }

    public void OnPoolReturn()
    {
        if (allParticleSystems == null)
        {
            return;
        }

        for (int i = 0; i < allParticleSystems.Length; i++)
        {
            if (allParticleSystems[i] == null)
            {
                continue;
            }

            allParticleSystems[i].Stop();
            allParticleSystems[i].Clear();
        }
    }
}

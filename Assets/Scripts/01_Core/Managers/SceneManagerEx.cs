using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 场景管理器（扩展版）：统一管理场景加载、异步切换、重新加载、退出游戏
/// 封装Unity原生SceneManager，提供项目级场景管理接口
/// </summary>
public class SceneManagerEx : Singleton<SceneManagerEx>
{
#region ===== 场景名称常量（按项目实际场景维护） =====
    /// <summary>主游戏场景名称</summary>
    public const string MAIN_SCENE = "VillageBattleLighting";
    public const string MainScenePath = "Assets/RE4ChapterOneVillage/Lighting/" + MAIN_SCENE + ".unity";
#endregion
#region ===== 属性 =====
    /// <summary>当前活动场景名称</summary>
    public string CurrentSceneName
    {
        get
        {
            return SceneManager.GetActiveScene().name;
        }
    }

    /// <summary>当前是否正在加载场景（异步加载中）</summary>
    public bool IsLoading { get; private set; }
    /// <summary>异步加载进度（0~1），仅在IsLoading为true时有意义</summary>
    public float LoadingProgress { get; private set; }

#endregion
#region ===== 场景加载 =====
    /// <summary>
    /// 同步加载场景（会卡帧，仅用于小场景或加载画面）
    /// </summary>
    /// <param name="sceneName">目标场景名称</param>
    public void LoadScene(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName))
        {
            return;
        }

        SceneManager.LoadScene(sceneName);
    }

    /// <summary>
    /// 异步加载场景（推荐，不卡帧）
    /// </summary>
    /// <param name="sceneName">目标场景名称</param>
    public void LoadSceneAsync(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName))
        {
            return;
        }

        StartCoroutine(LoadSceneCoroutine(sceneName));
    }

    /// <summary>
    /// 异步加载场景的协程实现
    /// </summary>
    private IEnumerator LoadSceneCoroutine(string sceneName)
    {
        IsLoading = true;
        LoadingProgress = 0f;
        AsyncOperation asyncOp = SceneManager.LoadSceneAsync(sceneName);
        if (asyncOp != null)
        {
            // 加载完成前不允许自动切换（可在此显示加载进度条）
            asyncOp.allowSceneActivation = true;
            while (!asyncOp.isDone)
            {
                // Unity的progress在0.9时即表示加载完成，等待allowSceneActivation
                LoadingProgress = Mathf.Clamp01(asyncOp.progress / 0.9f);
                yield return null;
            }
        }

        IsLoading = false;
        LoadingProgress = 1f;
    }

#endregion
#region ===== 便捷方法 =====
    /// <summary>
    /// 重新加载当前场景（常用于玩家死亡后重来）
    /// </summary>
    public void ReloadCurrentScene()
    {
        LoadScene(CurrentSceneName);
    }

    /// <summary>
    /// 异步重新加载当前场景
    /// </summary>
    public void ReloadCurrentSceneAsync()
    {
        LoadSceneAsync(CurrentSceneName);
    }

    /// <summary>
    /// 加载主游戏场景
    /// </summary>
    public void LoadMainScene()
    {
        LoadScene(MainScenePath);
    }

#endregion
#region ===== 退出游戏 =====
    /// <summary>
    /// 退出游戏（编辑器中停止运行，构建后退出应用）
    /// </summary>
    public void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
#endregion
}

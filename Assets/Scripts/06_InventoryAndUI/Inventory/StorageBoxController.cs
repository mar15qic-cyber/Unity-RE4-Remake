using UnityEngine;
using UnityEngine.SceneManagement;
using System.Collections;

/// <summary>
/// RE4存档箱控制器：管理箱盖开合动画与玩家交互。
/// 实现 IInteractable 接口，通过 InteractionSystem 统一调度。
/// 交互后加载 StorageBoxScene（Additive），打开寄存箱 UI。
/// </summary>
[RequireComponent(typeof(Collider))]
public class StorageBoxController : MonoBehaviour, IInteractable
{
    [Header("引用")]
    public Animator animator;
    [Header("交互")]
    [Min(0.25f)]
    public float interactionRange = 0.9f;
    [Header("音效")]
    public string openSfx = "box_open";
    public string closeSfx = "box_close";
    [Header("场景")]
    public string storageSceneName = "StorageBoxScene";
    private static readonly int IsOpenHash = Animator.StringToHash("isOpen");
    private bool isOpen = false;
    private bool uiOpen = false;
    private Collider col;
    private Camera gameMainCamera;
    [Header("游戏界面引用")]
    public Canvas gameCanvas;
    private Coroutine openCoroutine;
    private Coroutine closeCoroutine;
    private bool isClosing;
    private static StorageBoxController activeController;
    public static bool IsAnyBoxBusy => activeController != null && (activeController.uiOpen || activeController.isClosing);
    public float InteractRange => interactionRange;

    void Start()
    {
        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        col = GetComponent<Collider>();
        gameMainCamera = Camera.main;
        if (gameCanvas == null && InventorySceneLoader.Instance != null)
        {
            gameCanvas = InventorySceneLoader.Instance.gameCanvas;
        }

        if (gameCanvas == null)
        {
            Debug.LogError("[寄存箱控制器] 未设置游戏主画布引用，请在检查器中指定。", this);
        }
    }

    void OnEnable()
    {
        InteractionSystem.Register(this);
    }

    void OnDisable()
    {
        InteractionSystem.Unregister(this);
        if (activeController == this)
        {
            activeController = null;
            isClosing = false;
            uiOpen = false;
        }
    }

    internal Vector3 GetInteractionPoint(Vector3 playerPosition)
    {
        if (col == null)
        {
            return transform.position;
        }

        Vector3 probe = new Vector3(playerPosition.x, col.bounds.center.y, playerPosition.z);
        return col.ClosestPoint(probe);
    }

    internal Vector3 PromptPosition
    {
        get
        {
            if (col != null)
            {
                return new Vector3(col.bounds.center.x, col.bounds.max.y + .12f, col.bounds.center.z);
            }
            return transform.position + Vector3.up;
        }
    }

    public bool CanInteract(Transform interactor)
    {
        return interactor != null && Mathf.Abs(interactor.position.y + .65f - PromptPosition.y) <= 1f
            && !uiOpen && !isClosing && (!IsAnyBoxBusy || activeController == this)
            && (!GameManager.HasInstance || GameManager.Instance.Permission.Current.AllowInput);
    }

    public void Interact()
    {
        if (VillageBellSequence.IsPresenting || uiOpen || isClosing || (IsAnyBoxBusy && activeController != this))
        {
            return;
        }

        OpenBox();
    }

    public string GetPromptText()
    {
        if (uiOpen)
        {
            return "";
        }
        else
        {
            return "打开寄存箱";
        }
    }

    void OpenBox()
    {
        if (isOpen || uiOpen || isClosing)
        {
            return;
        }

        if (IsAnyBoxBusy && activeController != this)
        {
            return;
        }

        activeController = this;
        isOpen = true;
        uiOpen = true;
        if (animator != null && animator.runtimeAnimatorController != null)
        {
            animator.SetBool(IsOpenHash, true);
        }
        global::AudioManager receiverValue2 = AudioManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue2, null))
        {
            receiverValue2.PlaySfx(openSfx);
        }

        openCoroutine = StartCoroutine(OpenUIWhenAnimationDone());
    }

    /// <summary>
    /// 等待开盖动画播放到 85% 再加载 UI 场景
    /// </summary>
    IEnumerator OpenUIWhenAnimationDone()
    {
        if (animator != null && animator.runtimeAnimatorController != null)
        {
            float deadline = Time.unscaledTime + 1.6f;
            while (Time.unscaledTime < deadline)
            {
                AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
                if (state.IsName("Open") || state.IsName("Opening") && state.normalizedTime >= .85f)
                {
                    break;
                }
                yield return null;
            }
        }

        if (VillageBellSequence.IsPresenting || !Application.CanStreamedLevelBeLoaded(storageSceneName))
        {
            openCoroutine = null;
            CloseBox();
            yield break;
        }

        Scene scene = SceneManager.GetSceneByName(storageSceneName);
        if (!scene.IsValid() || !scene.isLoaded)
        {
            yield return SceneManager.LoadSceneAsync(storageSceneName, LoadSceneMode.Additive);
        }

        openCoroutine = null;
        var storageView = StorageBoxUI.Instance;
        if (VillageBellSequence.IsPresenting || storageView == null || !storageView.TryShow(this))
        {
            CloseBox();
            yield break;
        }
        if (gameMainCamera != null)
        {
            gameMainCamera.enabled = false;
        }
        if (gameCanvas != null)
        {
            gameCanvas.enabled = false;
        }
    }

    /// <summary>关闭寄存箱 UI 并卸载场景（由 StorageBoxUI.Close 调用）</summary>
    public void CloseBox()
    {
        if (isClosing)
        {
            return;
        }

        uiOpen = false;
        isClosing = true;
        if (openCoroutine != null)
        {
            StopCoroutine(openCoroutine);
            openCoroutine = null;
        }

        if (closeCoroutine != null)
        {
            StopCoroutine(closeCoroutine);
        }

        closeCoroutine = StartCoroutine(CloseRoutine());
    }

    IEnumerator CloseRoutine()
    {
        if (gameMainCamera != null)
        {
            gameMainCamera.enabled = true;
        }

        if (gameCanvas != null)
        {
            gameCanvas.enabled = true;
        }

        // op（操作）：保存 SceneManager.UnloadSceneAsync(string) 的返回结果，供当前步骤使用。使用位置：StorageBoxController.CloseRoutine()。
        Scene scene = SceneManager.GetSceneByName(storageSceneName);
        if (scene.IsValid() && scene.isLoaded)
        {
            yield return SceneManager.UnloadSceneAsync(scene);
        }

        // 先结束动画状态，再释放全局忙碌锁，避免关闭瞬间被背包抢占。
        isOpen = false;
        if (animator != null && animator.runtimeAnimatorController != null)
        {
            animator.SetBool(IsOpenHash, false);
        }
        global::AudioManager receiverValue4 = AudioManager.Instance;
        if (!global::System.Object.ReferenceEquals(receiverValue4, null))
        {
            receiverValue4.PlaySfx(closeSfx);
        }

        isClosing = false;
        if (activeController == this)
        {
            activeController = null;
        }

        closeCoroutine = null;
    }

    public bool IsOpen => isOpen;
}

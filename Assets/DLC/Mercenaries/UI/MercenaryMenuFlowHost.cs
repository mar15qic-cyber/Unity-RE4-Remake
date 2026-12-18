using System;
using System.Collections;
using GameArchitecture;
using UnityEngine;
using UnityEngine.UI;

namespace DlcMercenaries
{
    /// <summary>
    /// 佣兵模式标题、选关、选人三段全屏界面流转宿主管家（归属 DLC.Mercenaries）：
    /// 独占黑幕渐隐渐显转场（0.35s 淡黑 -> 0.45s 缓慢淡入）、设置面板透传恢复与进入关卡加载衔接。
    /// 严禁修改 Time.timeScale，退出或销毁时完整清理所有贴图句柄。
    /// </summary>
    public sealed class MercenaryMenuFlowHost : MonoBehaviour, IMercenaryMenuFlowController
    {
        private readonly MercenaryUiAtlasCache atlasCache = new MercenaryUiAtlasCache();

        private Canvas rootCanvas;
        private MercenaryTitleView titleView;
        private MercenaryStageSelectView stageView;
        private MercenaryCharacterSelectView characterView;
        private UnityEngine.UI.Image blackCurtain;
        private Coroutine activeTransition;

        private IMercenaryItemPreviewProvider cachedPreviewProvider;
        private Action onExitToMainTitle;
        private Action<Action> onOpenOptions;
        private Action<string, Texture2D> onLaunchStageScene;
        private AudioSource menuBgmSource;
        private AudioClip menuBgmClip;
        private bool isFlowOpen;

        public string OwnerDlcId
        {
            get
            {
                return MercenariesDlcModule.ModuleDlcId;
            }
        }

        public bool IsFlowOpen
        {
            get
            {
                return isFlowOpen;
            }
        }

        public static MercenaryMenuFlowHost CreateControllerObject()
        {
            GameObject hostObj = new GameObject("佣兵模式菜单流转总控");
            UnityEngine.Object.DontDestroyOnLoad(hostObj);
            return hostObj.AddComponent<MercenaryMenuFlowHost>();
        }

        public void OpenMercenariesFlow(
            IMercenaryItemPreviewProvider previewProvider,
            Action exitCallback,
            Action<Action> optionsCallback,
            Action<string, Texture2D> launchStageCallback)
        {
            cachedPreviewProvider = previewProvider;
            atlasCache.SetPreviewProvider(previewProvider);
            onExitToMainTitle = exitCallback;
            onOpenOptions = optionsCallback;
            onLaunchStageScene = launchStageCallback;

            EnsureUiBuilt();
            isFlowOpen = true;
            rootCanvas.gameObject.SetActive(true);
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            StartMenuBgm();

            ShowViewWithBlackFade(true, false, false, false);
        }

        public void CloseMercenariesFlow()
        {
            StopMenuBgm();
            if (activeTransition != null)
            {
                StopCoroutine(activeTransition);
                activeTransition = null;
            }

            isFlowOpen = false;
            if (rootCanvas != null)
            {
                rootCanvas.gameObject.SetActive(false);
            }

            if (cachedPreviewProvider != null)
            {
                cachedPreviewProvider.ReleaseAttacheCase3DPreview();
            }
        }

        private void OnDestroy()
        {
            CloseMercenariesFlow();
            atlasCache.Dispose();
        }

        private void EnsureUiBuilt()
        {
            if (rootCanvas != null)
            {
                return;
            }

            GameObject canvasObj = new GameObject("佣兵菜单画布");
            canvasObj.transform.SetParent(transform, false);
            rootCanvas = canvasObj.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            rootCanvas.sortingOrder = 25000;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasObj.AddComponent<GraphicRaycaster>();

            GameObject titleObj = CreateFullscreenPanel("佣兵主标题页", canvasObj.transform);
            titleView = titleObj.AddComponent<MercenaryTitleView>();
            titleView.Initialize(atlasCache, HandleTitleStartClicked, HandleTitleOptionsClicked, HandleTitleExitClicked);

            GameObject stageObj = CreateFullscreenPanel("佣兵选关页", canvasObj.transform);
            stageView = stageObj.AddComponent<MercenaryStageSelectView>();
            stageView.Initialize(atlasCache, HandleStageConfirmed, HandleStageBackToTitle);
            stageObj.SetActive(false);

            GameObject charObj = CreateFullscreenPanel("佣兵选人页", canvasObj.transform);
            characterView = charObj.AddComponent<MercenaryCharacterSelectView>();
            characterView.Initialize(
                atlasCache,
                cachedPreviewProvider,
                HandleCharacterLaunchConfirmed,
                HandleCharacterBackToStage);
            charObj.SetActive(false);

            GameObject curtainObj = CreateFullscreenPanel("黑幕转场遮罩", canvasObj.transform);
            blackCurtain = curtainObj.AddComponent<UnityEngine.UI.Image>();
            blackCurtain.color = new Color(0f, 0f, 0f, 0f);
            blackCurtain.raycastTarget = false;
            curtainObj.transform.SetAsLastSibling();
        }

        private void HandleTitleStartClicked()
        {
            stageView.RefreshRecords();
            ShowViewWithBlackFade(false, true, false, false);
        }

        private void HandleTitleOptionsClicked()
        {
            if (onOpenOptions == null)
            {
                return;
            }

            titleView.SetInputLocked(true);
            rootCanvas.gameObject.SetActive(false);
            onOpenOptions.Invoke(HandleOptionsReturned);
        }

        private void HandleOptionsReturned()
        {
            if (rootCanvas != null)
            {
                rootCanvas.gameObject.SetActive(true);
            }

            titleView.SetInputLocked(false);
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        private void HandleTitleExitClicked()
        {
            ShowViewWithBlackFade(false, false, false, true);
        }

        private void HandleStageBackToTitle()
        {
            ShowViewWithBlackFade(true, false, false, false);
        }

        private void HandleStageConfirmed(MercenaryStageProfile stage)
        {
            characterView.SetStageAndReset(stage);
            ShowViewWithBlackFade(false, false, true, false);
        }

        private void HandleCharacterBackToStage()
        {
            stageView.RefreshRecords();
            ShowViewWithBlackFade(false, true, false, false);
        }

        private void HandleCharacterLaunchConfirmed(MercenaryStageProfile stage, MercenaryCharacterProfile character)
        {
            if (activeTransition != null)
            {
                StopCoroutine(activeTransition);
            }

            activeTransition = StartCoroutine(LaunchRoutine(stage, character));
        }

        private IEnumerator LaunchRoutine(MercenaryStageProfile stage, MercenaryCharacterProfile character)
        {
            SetAllInputsLocked(true);
            yield return FadeCurtain(0f, 1f, 0.30f);

            GameModeLaunchContext.ConfigureForMercenaries(character.CharacterId, stage.StageId);
            Texture2D backdrop = atlasCache.GetTexture(stage.LoadingBackdropAssetAddress);
            CloseMercenariesFlow();

            if (onLaunchStageScene != null)
            {
                onLaunchStageScene.Invoke(stage.ScenePath, backdrop);
            }

            activeTransition = null;
        }

        private void ShowViewWithBlackFade(bool showTitle, bool showStage, bool showChar, bool exitToMainTitle)
        {
            if (activeTransition != null)
            {
                StopCoroutine(activeTransition);
            }

            activeTransition = StartCoroutine(TransitionRoutine(showTitle, showStage, showChar, exitToMainTitle));
        }

        private IEnumerator TransitionRoutine(bool showTitle, bool showStage, bool showChar, bool exitToMainTitle)
        {
            SetAllInputsLocked(true);
            blackCurtain.raycastTarget = true;
            yield return FadeCurtain(0f, 1f, 0.30f);

            if (exitToMainTitle)
            {
                CloseMercenariesFlow();
                if (onExitToMainTitle != null)
                {
                    onExitToMainTitle.Invoke();
                }

                activeTransition = null;
                yield break;
            }

            titleView.gameObject.SetActive(showTitle);
            stageView.gameObject.SetActive(showStage);
            characterView.gameObject.SetActive(showChar);

            yield return FadeCurtain(1f, 0f, 0.45f);
            blackCurtain.raycastTarget = false;
            SetAllInputsLocked(false);
            activeTransition = null;
        }

        private IEnumerator FadeCurtain(float fromAlpha, float toAlpha, float duration)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                blackCurtain.color = new Color(0f, 0f, 0f, Mathf.Lerp(fromAlpha, toAlpha, t));
                yield return null;
            }

            blackCurtain.color = new Color(0f, 0f, 0f, toAlpha);
        }

        private void SetAllInputsLocked(bool locked)
        {
            if (titleView != null)
            {
                titleView.SetInputLocked(locked);
            }

            if (stageView != null)
            {
                stageView.SetInputLocked(locked);
            }

            if (characterView != null)
            {
                characterView.SetInputLocked(locked);
            }
        }

        private void StartMenuBgm()
        {
            if (menuBgmClip == null)
            {
                menuBgmClip = Resources.Load<AudioClip>("MercenariesAudio/bgm_mercenaries_title");
            }

            if (menuBgmClip == null)
            {
                return;
            }

            if (menuBgmSource == null)
            {
                menuBgmSource = gameObject.AddComponent<AudioSource>();
                menuBgmSource.playOnAwake = false;
                menuBgmSource.loop = true;
                menuBgmSource.spatialBlend = 0f;
                menuBgmSource.volume = 0.48f;
            }

            if (menuBgmSource.clip != menuBgmClip)
            {
                menuBgmSource.clip = menuBgmClip;
            }

            if (!menuBgmSource.isPlaying)
            {
                menuBgmSource.Play();
            }
        }

        private void StopMenuBgm()
        {
            if (menuBgmSource != null && menuBgmSource.isPlaying)
            {
                menuBgmSource.Stop();
            }
        }

        private static GameObject CreateFullscreenPanel(string objName, Transform parent)
        {
            GameObject obj = new GameObject(objName, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            RectTransform rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return obj;
        }
    }
}

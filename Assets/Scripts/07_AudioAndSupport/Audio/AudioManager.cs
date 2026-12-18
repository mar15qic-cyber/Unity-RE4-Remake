using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

/// <summary>
/// 音频管理器：统一管理背景音乐和音效的播放、停止、音量控制
/// 实现数据驱动模式，通过 AudioEventData 配置资产播放音效
/// 实现 IAudioVolumeService 接口供界面模块统一控制音量
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class AudioManager : Singleton<AudioManager>, IAudioVolumeService, IManualSingleton
{
#region ===== 配置引用 =====
    [Header("配置")]
    [Tooltip("全局音频设置资产")]
    public AudioGlobalSettings settings;
    [Tooltip("音频事件库资产")]
    public AudioLibrary library;
    [Tooltip("开启后在控制台输出音频预热调试日志")]
    [SerializeField]
    private bool enableDebugLog;
#endregion
#region ===== 内部音源 =====
    private AudioSource bgmSource;
    private AudioSourcePool pool3D;
    private AudioSourcePool pool2D;
    private Transform poolRoot;
#endregion
#region ===== 混音器缓存 =====
    private Dictionary<string, AudioMixerGroup> groupLookup;
    private readonly HashSet<string> warnedMissing = new HashSet<string>();
    /// <summary>音量设置与混音器参数模块。</summary>
    private readonly AudioVolumeSettingsModule volumeSettings = new AudioVolumeSettingsModule();
    internal AudioVolumeSettingsModule VolumeSettings => volumeSettings;
    private Coroutine bgmFadeCoroutine;
    private bool bgmFadingOut;
    private AudioEventData currentBgmEvent;
    private float currentBgmTargetVolume;
    private readonly Dictionary<AudioCategory, float> pausedCategoryVolumes = new Dictionary<AudioCategory, float>();
    private bool audioCategoriesPaused;
    private bool isAudioPaused;
    /// <summary>背景音乐之前是否播放中之前暂停。</summary>
    private bool bgmWasPlayingBeforePause;
    private readonly List<AudioSource> registeredExternalSources = new List<AudioSource>();
    private readonly List<AudioSource> pausedExternalSources = new List<AudioSource>();
    private Scene mainAudioScene;
    private readonly Dictionary<AudioEventData, AudioClip> lastSuccessfulClips = new Dictionary<AudioEventData, AudioClip>();
    private readonly Dictionary<string, AudioEventData> contactEvents = new Dictionary<string, AudioEventData>();

    internal AudioEventData FindContactEvent(string key)
    {
        if (!contactEvents.TryGetValue(key, out AudioEventData sound))
        {
            sound = Resources.Load<AudioEventData>("VillageContact/" + key);
            contactEvents.Add(key, sound);
        }
        return sound;
    }

    internal bool PlayContact(string key, Vector3 position, float volume = 1f)
    {
        if (IsAudioPaused)
        {
            return false;
        }
        AudioEventData sound = FindContactEvent(key);
        if (sound == null)
        {
            return false;
        }
        return Play3D(sound, position, volume).IsValid;
    }

    internal bool PlayMeleeContact(string kind, bool head, string severity, Vector3 point)
    {
        string region = "Body";
        if (head)
        {
            region = "Head";
        }
        string key = kind + region + severity;
        bool main = PlayContact(key, point);
        bool layer = PlayContact(key + "Contact", point, 0.8f);
        return main || layer;
    }

    internal bool PlayBodyGround(Transform actor, bool followUp, LayerMask mask)
    {
        if (IsAudioPaused || !FootstepSurface.TryFindGround(actor, 0.9f, mask, out RaycastHit hit))
        {
            return false;
        }
        SurfaceType surface = FootstepSurface.Resolve(hit);
        if (surface == SurfaceType.Default)
        {
            surface = SurfaceType.Mud;
        }
        if (followUp)
        {
            return PlayContact("LandRoll" + surface, hit.point, 0.65f);
        }
        else
        {
            return PlayContact("LandHeavy" + surface, hit.point);
        }
    }

#endregion
#region ===== 句柄系统 =====
    private static int nextHandleId = 1;
    private static readonly HashSet<int> validHandles = new HashSet<int>();
    /// <summary>
    /// 检查句柄是否有效
    /// </summary>
    public static bool IsValidHandle(int handleId)
    {
        return handleId > 0 && validHandles.Contains(handleId);
    }

    /// <summary>音频是否处于暂停状态（非界面音源已被暂停，新非界面播放请求被抑制）</summary>
    public bool IsAudioPaused => isAudioPaused;

    /// <summary>
    /// 注册外部直接 AudioSource（如电锯备用音源），暂停/恢复时一并处理。
    /// </summary>
    public void RegisterExternalSource(AudioSource source)
    {
        if (source != null && !registeredExternalSources.Contains(source))
        {
            registeredExternalSources.Add(source);
        }
    }

    /// <summary>
    /// 注销外部 AudioSource。
    /// </summary>
    public void UnregisterExternalSource(AudioSource source)
    {
        if (source == null)
        {
            return;
        }

        registeredExternalSources.Remove(source);
        if (pausedExternalSources.Remove(source))
        {
            source.UnPause();
        }
    }

    /// <summary>
    /// 分配新句柄
    /// </summary>
    private int AllocateHandle()
    {
        int id = nextHandleId++;
        validHandles.Add(id);
        return id;
    }

    /// <summary>
    /// 使句柄失效
    /// </summary>
    private void InvalidateHandle(int id)
    {
        validHandles.Remove(id);
    }

#endregion
#region ===== IAudioVolumeService 实现 =====
    /// <summary>当前总音量</summary>
    public float MasterVolume => GetCategoryVolume(AudioCategory.Master);

    private readonly List<int> activeEventHandles = new();

    /// <summary>总音量变化事件</summary>
    public event System.Action<float> MasterVolumeChanged;
    /// <summary>分类音量变化事件</summary>
    public event System.Action<AudioCategory, float> CategoryVolumeChanged;
    /// <summary>
    /// 设置总音量（0~1），立即影响所有音频
    /// </summary>
    public void SetMasterVolume(float value)
    {
        volumeSettings.SetMasterVolume(
            value,
            settings,
            bgmSource,
            currentBgmTargetVolume,
            MasterVolumeChanged);
    }

    /// <summary>
    /// 保存音量设置，供界面模块通过接口调用。
    /// </summary>
    public void SaveVolumeSettings()
    {
        volumeSettings.SaveVolumeSettings();
    }

    /// <summary>
    /// 获取分类音量
    /// </summary>
    public float GetCategoryVolume(AudioCategory category)
    {
        return volumeSettings.GetCategoryVolume(category);
    }

    /// <summary>
    /// 设置分类音量
    /// </summary>
    public void SetCategoryVolume(AudioCategory category, float value)
    {
        volumeSettings.SetCategoryVolume(
            category,
            value,
            settings,
            bgmSource,
            currentBgmTargetVolume,
            MasterVolumeChanged,
            CategoryVolumeChanged,
            RefreshActiveVolumes);
    }

#endregion
#region ===== 兼容字段（旧接口） =====
    /// <summary>全局总音量（旧接口，实际由混音器控制）。</summary>
    [Header("兼容设置（旧接口保留）")]
    [Range(0f, 1f)]
    [Tooltip("全局总音量（旧接口，实际由混音器控制）")]
    public float masterVolume = 1f;
    /// <summary>背景音乐音量（旧接口，实际由混音器控制）。</summary>
    [Range(0f, 1f)]
    [Tooltip("背景音乐音量（旧接口，实际由混音器控制）")]
    public float bgmVolume = 1f;
    /// <summary>音效音量（旧接口，实际由混音器控制）。</summary>
    [Range(0f, 1f)]
    [Tooltip("音效音量（旧接口，实际由混音器控制）")]
    public float sfxVolume = 1f;
#endregion
#region ===== 初始化 =====
    /// <summary>实现基类的 Awake 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void Awake()
    {
        base.Awake();
        // 场景切换时重复实例由基类销毁，不再创建音源或注册回调。
        if (Instance != this)
        {
            return;
        }

        bgmSource = gameObject.AddComponent<AudioSource>();
        bgmSource.loop = true;
        bgmSource.playOnAwake = false;
        // 音效2距离来源。
        var sfx2DSource = GetComponent<AudioSource>();
        if (sfx2DSource == null)
        {
            sfx2DSource = gameObject.AddComponent<AudioSource>();
        }

        sfx2DSource.loop = false;
        sfx2DSource.playOnAwake = false;
        poolRoot = new GameObject("AudioPool_Root").transform;
        poolRoot.SetParent(transform, false);
        poolRoot.localPosition = Vector3.zero;
        int initialSize;
        if (settings != null)
        {
            initialSize = settings.poolInitialSize;
        }
        else
        {
            initialSize = 16;
        }

        int maxSize;
        if (settings != null)
        {
            maxSize = settings.poolMaxSize;
        }
        else
        {
            maxSize = 64;
        }

        pool3D = new AudioSourcePool(poolRoot, initialSize, maxSize, InvalidateHandle);
        pool2D = new AudioSourcePool(poolRoot, initialSize / 2, maxSize / 2, InvalidateHandle);
        InitializeMixerGroups();
        if (library != null)
        {
            library.Initialize();
            library.ResetRuntimeState();
            PreloadWeaponAudio();
        }

        LoadAndApplyVolumes();
        mainAudioScene = SceneManager.GetActiveScene();
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    void Start()
    {
        if (settings != null && settings.autoPlayBGM && settings.bgmEvent != null)
        {
            PlayBGM(settings.bgmEvent);
        }
    }

    /// <summary>实现基类的 OnDestroy 重写入口；框架调用后按本方法分支执行，并通过下游成员完成协作。</summary>
    protected override void OnDestroy()
    {
        SaveVolumeSettings();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        global::AudioSourcePool receiverValue19 = pool3D;
        if (!global::System.Object.ReferenceEquals(receiverValue19, null))
        {
            receiverValue19.Dispose();
        }

        global::AudioSourcePool receiverValue20 = pool2D;
        if (!global::System.Object.ReferenceEquals(receiverValue20, null))
        {
            receiverValue20.Dispose();
        }

        if (HasInstance && Instance == this)
        {
            validHandles.Clear();
        }

        base.OnDestroy();
    }

    void OnApplicationPause(bool pause)
    {
        if (pause)
        {
            SaveVolumeSettings();
        }
    }

    void Update()
    {
        global::AudioSourcePool receiverValue21 = pool3D;
        if (!global::System.Object.ReferenceEquals(receiverValue21, null))
        {
            receiverValue21.RecycleFinished();
        }

        global::AudioSourcePool receiverValue22 = pool2D;
        if (!global::System.Object.ReferenceEquals(receiverValue22, null))
        {
            receiverValue22.RecycleFinished();
        }
    }

#endregion
#region ===== 混音器初始化 =====
    private void InitializeMixerGroups()
    {
        groupLookup = new Dictionary<string, AudioMixerGroup>();
        if (settings == null || settings.masterMixer == null)
        {
            return;
        }

        AudioMixerGroup[] groups = settings.masterMixer.FindMatchingGroups(string.Empty);
        for (int i = 0; i < groups.Length; i++)
        {
            if (groups[i] != null && !groupLookup.ContainsKey(groups[i].name))
            {
                groupLookup[groups[i].name] = groups[i];
            }
        }
    }

    /// <summary>
    /// 一次性预热武器分类音效片段：在事件库初始化后遍历所有 Weapon 分类事件，
    /// 对尚未加载的 AudioClip 调用 LoadAudioData，避免开枪瞬间才异步加载导致听觉延迟。
    /// 仅在 Awake（启动/场景准备阶段）调用，禁止在每次开枪时调用。
    /// </summary>
    private void PreloadWeaponAudio()
    {
        if (library == null || library.entries == null)
        {
            return;
        }

        int preloaded = 0;
        for (int i = 0; i < library.entries.Count; i++)
        {
            var entry = library.entries[i];
            if (entry == null || entry.eventData == null)
            {
                continue;
            }

            if (entry.eventData.category != AudioCategory.Weapon)
            {
                continue;
            }

            var clips = entry.eventData.clips;
            if (clips == null)
            {
                continue;
            }

            for (int j = 0; j < clips.Length; j++)
            {
                if (clips[j] == null || !clips[j].enabled || clips[j].clip == null)
                {
                    continue;
                }

                var clip = clips[j].clip;
                if (clip.loadState == AudioDataLoadState.Unloaded)
                {
                    clip.LoadAudioData();
                    preloaded++;
                }
            }
        }

        if (enableDebugLog && preloaded > 0)
        {
            Debug.Log($"[音频] 武器音效预热完成，已发起 {preloaded} 个片段的加载请求。");
        }
    }

    private AudioMixerGroup GetMixerGroup(AudioEventData eventData)
    {
        if (eventData == null)
        {
            return null;
        }

        return GetMixerGroupByPath(eventData.GetMixerGroupPath());
    }

    private AudioMixerGroup GetMixerGroupByPath(string path)
    {
        if (string.IsNullOrEmpty(path) || groupLookup == null)
        {
            return null;
        }

        if (settings != null && settings.masterMixer != null)
        {
            AudioMixerGroup[] matched = settings.masterMixer.FindMatchingGroups(path);
            if (matched != null && matched.Length > 0)
            {
                return matched[0];
            }
        }

        string groupName = path;
        int lastSlash = path.LastIndexOf('/');
        if (lastSlash >= 0 && lastSlash < path.Length - 1)
        {
            groupName = path.Substring(lastSlash + 1);
        }

        if (groupLookup.TryGetValue(groupName, out AudioMixerGroup /* 分组。 */ group))
        {
            return group;
        }

        return null;
    }

#endregion
#region ===== 音量管理 =====
    private void LoadAndApplyVolumes()
    {
        volumeSettings.LoadAndApplyVolumes(
            settings,
            bgmSource,
            currentBgmTargetVolume,
            MasterVolumeChanged,
            CategoryVolumeChanged,
            RefreshActiveVolumes,
            out float master,
            out float bgm,
            out float sfx);
        masterVolume = master;
        bgmVolume = bgm;
        sfxVolume = sfx;
    }

    private string GetVolumeParameter(AudioCategory category)
    {
        return volumeSettings.GetVolumeParameter(settings, category);
    }

    private bool IsMixerParameterAvailable(AudioCategory category)
    {
        return volumeSettings.IsMixerParameterAvailable(settings, category);
    }

    private float GetSourceVolume(AudioCategory category, float eventVolume)
    {
        return volumeSettings.GetSourceVolume(settings, category, eventVolume);
    }

    private void RefreshActiveVolumes(AudioCategory category)
    {
        if (settings != null && settings.masterMixer != null && IsMixerParameterAvailable(category))
        {
            return;
        }

        System.Action<AudioSourcePool.PooledSource> refresh = /* 中文含义：池化的。 */ pooled =>
        {
            if (pooled != null && pooled.category == category && pooled.source != null)
            {
                pooled.source.volume = pooled.eventVolume * GetCategoryVolume(category);
            }
        };
        global::AudioSourcePool receiverValue33 = pool2D;
        if (!global::System.Object.ReferenceEquals(receiverValue33, null))
        {
            receiverValue33.ForEachActive(refresh);
        }

        global::AudioSourcePool receiverValue34 = pool3D;
        if (!global::System.Object.ReferenceEquals(receiverValue34, null))
        {
            receiverValue34.ForEachActive(refresh);
        }
    }

    // 旧接口兼容
    public void SetBGMVolume(float volume)
    {
        SetCategoryVolume(AudioCategory.BGM, volume);
    }

    public void SetSFXVolume(float volume)
    {
        SetCategoryVolume(AudioCategory.SFX, volume);
    }

#endregion
#region ===== 新接口：通过事件数据播放 =====
    /// <summary>
    /// 播放二维音效（通过事件数据，使用对象池保证并发独立）
    /// </summary>
    public AudioPlayHandle Play(AudioEventData eventData)
    {
        if (eventData == null)
        {
            return default;
        }

        if (isAudioPaused && eventData.category != AudioCategory.UI)
        {
            return default;
        }

        if (!eventData.CanPlay(eventData.voicePriority))
        {
            return default;
        }

        lastSuccessfulClips.TryGetValue(eventData, out AudioClip previousClip);
        AudioClip clip = eventData.SelectClip(previousClip);
        if (clip == null)
        {
            WarnMissing(eventData.name, eventData);
            return default;
        }

        int handleId = AllocateHandle();
        float eventVolume = eventData.GetVolume();
        float pitch = eventData.GetPitch();
        AudioMixerGroup group = GetMixerGroup(eventData);
        var ps = pool2D.Acquire(Vector3.zero, eventData, handleId);
        if (ps == null)
        {
            InvalidateHandle(handleId);
            return default;
        }

        ps.source.transform.SetParent(poolRoot, false);
        ps.source.spatialBlend = 0f;
        ps.source.outputAudioMixerGroup = group;
        ps.source.clip = clip;
        ps.eventVolume = eventVolume;
        ps.category = eventData.category;
        ps.source.volume = GetSourceVolume(eventData.category, eventVolume);
        ps.source.pitch = pitch;
        ps.source.priority = eventData.priority;
        ps.source.loop = eventData.loop;
        ps.source.Play();
        eventData.OnPlayStarted();
        if (eventData.avoidImmediateRepeat)
        {
            lastSuccessfulClips[eventData] = clip;
        }
        if (!eventData.loop)
        {
            float duration = clip.length / Mathf.Max(0.01f, Mathf.Abs(pitch));
            StartCoroutine(ReleaseAfterHandle(handleId, duration, pool2D, eventData.category == AudioCategory.UI));
        }

        return new AudioPlayHandle(handleId, ps.source, eventData);
    }

    /// <summary>
    /// 播放三维音效（通过事件数据，在世界空间定位）
    /// </summary>
    public AudioPlayHandle Play3D(AudioEventData eventData, Vector3 position)
    {
        if (eventData == null)
        {
            return default;
        }

        return Play3D(eventData, position, 1f);
    }

    /// <summary>
    /// 播放三维音效并附加调用方音量倍率。
    /// </summary>
    public AudioPlayHandle Play3D(AudioEventData eventData, Vector3 position, float volumeMultiplier)
    {
        AudioPlayHandle handle = PlaySpatialClip(eventData, position, volumeMultiplier);
        if (handle.IsValid && eventData.contactLayers != null)
        {
            foreach (AudioEventData layer in eventData.contactLayers)
            {
                if (layer != null && layer != eventData)
                {
                    PlaySpatialClip(layer, position, volumeMultiplier);
                }
            }
        }
        return handle;
    }

    private AudioPlayHandle PlaySpatialClip(AudioEventData eventData, Vector3 position, float volumeMultiplier)
    {
        if (eventData == null || pool3D == null)
        {
            return default;
        }

        if (isAudioPaused && eventData.category != AudioCategory.UI)
        {
            return default;
        }

        if (!eventData.CanPlay(eventData.voicePriority))
        {
            return default;
        }

        lastSuccessfulClips.TryGetValue(eventData, out AudioClip previousClip);
        AudioClip clip = eventData.SelectClip(previousClip);
        if (clip == null)
        {
            WarnMissing(eventData.name, eventData);
            return default;
        }

        int handleId = AllocateHandle();
        float eventVolume = eventData.GetVolume() * Mathf.Max(0f, volumeMultiplier);
        float pitch = eventData.GetPitch();
        AudioMixerGroup group = GetMixerGroup(eventData);
        var ps = pool3D.Acquire(position, eventData, handleId);
        if (ps == null)
        {
            InvalidateHandle(handleId);
            return default;
        }

        ps.source.outputAudioMixerGroup = group;
        ps.source.clip = clip;
        ps.eventVolume = eventVolume;
        ps.category = eventData.category;
        ps.source.volume = GetSourceVolume(eventData.category, eventVolume);
        ps.source.pitch = pitch;
        ps.source.priority = eventData.priority;
        ps.source.loop = eventData.loop;
        ps.source.spatialBlend = ResolveEventSpatialBlend(eventData, clip, position);
        ps.source.minDistance = eventData.minDistance;
        ps.source.maxDistance = eventData.maxDistance;
        ps.source.rolloffMode = eventData.rolloffMode;
        ps.source.dopplerLevel = 0f;
        ps.source.spread = 0f;
        ps.source.Play();
        eventData.OnPlayStarted();
        if (eventData.avoidImmediateRepeat)
        {
            lastSuccessfulClips[eventData] = clip;
        }
        if (!eventData.loop)
        {
            float duration = clip.length / Mathf.Max(0.01f, Mathf.Abs(pitch));
            StartCoroutine(ReleaseAfterHandle(handleId, duration, pool3D, eventData.category == AudioCategory.UI));
        }

        return new AudioPlayHandle(handleId, ps.source, eventData);
    }

    /// <summary>
    /// 通过事件名称播放二维音效（从事件库查找）
    /// </summary>
    public AudioPlayHandle Play(string eventName)
    {
        if (library == null)
        {
            WarnMissing(eventName, null);
            return default;
        }

        AudioEventData eventData = library.GetEvent(eventName);
        if (eventData == null)
        {
            WarnMissing(eventName, null);
            return default;
        }

        return Play(eventData);
    }

    /// <summary>
    /// 通过事件名称播放三维音效（从事件库查找）
    /// </summary>
    private static float ResolveEventSpatialBlend(AudioEventData eventData, AudioClip clip, Vector3 position)
    {
        if (eventData.stereoNearDistance <= 0f || clip.channels < 2)
        {
            return 1f;
        }

        Camera listenerCamera = Camera.main;
        if (listenerCamera == null)
        {
            return 1f;
        }

        float distance = Vector3.Distance(listenerCamera.transform.position, position);
        float farBlend = Mathf.InverseLerp(eventData.minDistance, eventData.stereoNearDistance, distance);
        return Mathf.Lerp(0.42f, 1f, farBlend);
    }

    public AudioPlayHandle Play3D(string eventName, Vector3 position)
    {
        if (library == null)
        {
            WarnMissing(eventName, null);
            return default;
        }

        AudioEventData eventData = library.GetEvent(eventName);
        if (eventData == null)
        {
            WarnMissing(eventName, null);
            return default;
        }

        return Play3D(eventData, position);
    }

    /// <summary>
    /// 停止一个播放句柄（用于循环音效）
    /// </summary>
    public void Stop(AudioPlayHandle handle)
    {
        if (!handle.IsValid)
        {
            return;
        }

        // 先尝试三维池
        if (!pool3D.Release(handle.handleId))
        {
            // 再尝试二维池
            pool2D.Release(handle.handleId);
        }

        InvalidateHandle(handle.handleId);
    }

    /// <summary>
    /// 停止指定事件的所有播放
    /// </summary>
    public void StopAll(AudioEventData eventData)
    {
        if (eventData == null)
        {
            return;
        }

        StopAllInPool(pool3D, eventData);
        StopAllInPool(pool2D, eventData);
    }

    private void StopAllInPool(AudioSourcePool pool, AudioEventData eventData)
    {
        if (pool == null)
        {
            return;
        }

        List<int> handles = activeEventHandles;
        pool.CopyActiveHandles(handles, eventData);
        foreach (var h in handles)
        {
            if (pool.Release(h))
            {
                InvalidateHandle(h);
            }
        }
    }

#endregion
#region ===== 背景音乐 =====
    public void PlayBGM(AudioEventData eventData)
    {
        if (eventData == null)
        {
            return;
        }

        if (isAudioPaused)
        {
            return;
        }

        AudioClip clip = eventData.SelectClip();
        if (clip == null)
        {
            WarnMissing("BGM", eventData);
            return;
        }

        AudioMixerGroup group = GetMixerGroup(eventData);
        bgmSource.outputAudioMixerGroup = group;
        bool resumeCurrentTrack = currentBgmEvent == eventData && bgmSource.isPlaying;
        if (resumeCurrentTrack && !bgmFadingOut)
        {
            return;
        }

        currentBgmEvent = eventData;
        currentBgmTargetVolume = eventData.baseVolume;
        if (bgmFadeCoroutine != null)
        {
            StopCoroutine(bgmFadeCoroutine);
        }
        bgmFadingOut = false;

        float fadeIn;
        if (settings != null)
        {
            fadeIn = settings.bgmFadeInDuration;
        }
        else
        {
            fadeIn = 1f;
        }

        // 无混音器回退：音量 = 事件音量 * BGM分类音量
        float targetVol = eventData.baseVolume;
        if (!IsMixerParameterAvailable(AudioCategory.BGM))
        {
            targetVol *= GetCategoryVolume(AudioCategory.BGM);
        }

        if (!resumeCurrentTrack)
        {
            bgmSource.clip = clip;
            bgmSource.pitch = eventData.basePitch;
            bgmSource.loop = true;
            bgmSource.volume = 0f;
            bgmSource.Play();
        }
        bgmFadeCoroutine = StartCoroutine(FadeBGM(bgmSource.volume, targetVol, fadeIn));
    }

    public void StopBGM()
    {
        if (!bgmSource.isPlaying || bgmFadingOut)
        {
            return;
        }

        float fadeOut;
        if (settings != null)
        {
            fadeOut = settings.bgmFadeOutDuration;
        }
        else
        {
            fadeOut = 1f;
        }

        if (bgmFadeCoroutine != null)
        {
            StopCoroutine(bgmFadeCoroutine);
        }

        bgmFadingOut = true;
        bgmFadeCoroutine = StartCoroutine(FadeBGM(bgmSource.volume, 0f, fadeOut, true));
    }

    internal void StopBGM(AudioEventData owner)
    {
        if (owner != null && currentBgmEvent == owner)
        {
            StopBGM();
        }
    }

    internal bool TryPlayBGMTail(AudioEventData loop, AudioEventData tail)
    {
        if (loop == null || tail == null || currentBgmEvent != loop || bgmSource == null || !bgmSource.isPlaying)
        {
            return false;
        }

        AudioClip clip = tail.SelectClip();
        if (clip == null)
        {
            WarnMissing("BGM", tail);
            return false;
        }

        StopBGMImmediately(loop);
        currentBgmEvent = tail;
        currentBgmTargetVolume = tail.baseVolume;
        bgmSource.outputAudioMixerGroup = GetMixerGroup(tail);
        bgmSource.volume = GetSourceVolume(AudioCategory.BGM, tail.baseVolume);
        bgmSource.clip = clip;
        bgmSource.pitch = tail.basePitch;
        bgmSource.loop = false;
        bgmSource.Play();
        return true;
    }

    internal bool IsBGMPlaying(AudioEventData owner)
    {
        return owner != null && currentBgmEvent == owner && bgmSource != null && bgmSource.isPlaying;
    }

    internal void StopBGMImmediately(AudioEventData owner)
    {
        if (owner == null || currentBgmEvent != owner)
        {
            return;
        }

        ClearBGM();
    }

    private void ClearBGM()
    {
        if (bgmFadeCoroutine != null)
        {
            StopCoroutine(bgmFadeCoroutine);
            bgmFadeCoroutine = null;
        }

        if (bgmSource != null)
        {
            bgmSource.Stop();
            bgmSource.clip = null;
        }

        currentBgmEvent = null;
        currentBgmTargetVolume = 0f;
        bgmFadingOut = false;
        bgmWasPlayingBeforePause = false;
    }

    public void PauseBGM()
    {
        if (bgmSource.isPlaying)
        {
            bgmSource.Pause();
        }
    }

    public void ResumeBGM()
    {
        if (!bgmSource.isPlaying && bgmSource.clip != null)
        {
            bgmSource.UnPause();
        }
    }

    private IEnumerator FadeBGM(float from, float to, float duration, bool stopAfter = false)
    {
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            bgmSource.volume = Mathf.Lerp(from, to, elapsed / duration);
            yield return null;
        }

        bgmSource.volume = to;
        if (stopAfter)
        {
            bgmSource.Stop();
            currentBgmEvent = null;
            bgmFadingOut = false;
        }

        bgmFadeCoroutine = null;
    }

#endregion
#region ===== 暂停快照 =====
    /// <summary>
    /// 暂停所有非界面音频源（BGM、2D/3D 池中活跃音源、已注册外部音源）。
    /// 暂停期间新非界面播放请求被抑制；不修改 PlayerPrefs 音量设置。
    /// </summary>
    public void TransitionToPaused()
    {
        if (isAudioPaused)
        {
            return;
        }

        isAudioPaused = true;
        System.Func<AudioCategory, bool> shouldPause = /* 中文含义：类别。 */ category => category != AudioCategory.UI;
        global::AudioSourcePool receiverValue37 = pool2D;
        if (!global::System.Object.ReferenceEquals(receiverValue37, null))
        {
            receiverValue37.PauseActive(shouldPause);
        }

        global::AudioSourcePool receiverValue38 = pool3D;
        if (!global::System.Object.ReferenceEquals(receiverValue38, null))
        {
            receiverValue38.PauseActive(shouldPause);
        }

        if (bgmSource != null && bgmSource.isPlaying)
        {
            bgmWasPlayingBeforePause = true;
            bgmSource.Pause();
        }

        for (int i = registeredExternalSources.Count - 1; i >= 0; i--)
        {
            AudioSource src = registeredExternalSources[i];
            if (src == null)
            {
                registeredExternalSources.RemoveAt(i);
                continue;
            }

            if (src.isPlaying)
            {
                src.Pause();
                pausedExternalSources.Add(src);
            }
        }
    }

    /// <summary>
    /// 恢复所有被 TransitionToPaused 暂停的音频源，从原播放进度继续。
    /// </summary>
    public void TransitionToNormal()
    {
        if (!isAudioPaused)
        {
            return;
        }

        isAudioPaused = false;
        global::AudioSourcePool receiverValue39 = pool2D;
        if (!global::System.Object.ReferenceEquals(receiverValue39, null))
        {
            receiverValue39.ResumePaused();
        }

        global::AudioSourcePool receiverValue40 = pool3D;
        if (!global::System.Object.ReferenceEquals(receiverValue40, null))
        {
            receiverValue40.ResumePaused();
        }

        if (bgmWasPlayingBeforePause && bgmSource != null && bgmSource.clip != null)
        {
            bgmSource.UnPause();
        }

        bgmWasPlayingBeforePause = false;
        for (int i = pausedExternalSources.Count - 1; i >= 0; i--)
        {
            AudioSource src = pausedExternalSources[i];
            if (src != null)
            {
                src.UnPause();
            }
        }

        pausedExternalSources.Clear();
    }

#endregion
#region ===== 旧接口兼容 =====
    internal static void PlayInterface(string name)
    {
        AudioManager audio = Instance;
        if (audio != null)
        {
            audio.PlaySfx(name);
        }
    }

    internal static IEnumerator PlayInterfaceBeforeTransition(string name)
    {
        AudioManager audio = Instance;
        if (audio == null)
        {
            yield break;
        }

        AudioPlayHandle handle = audio.Play(name);
        if (handle.IsValid && handle.source.clip != null)
        {
            float duration = handle.source.clip.length / Mathf.Max(0.01f, Mathf.Abs(handle.source.pitch));
            yield return new WaitForSecondsRealtime(duration);
        }
    }

    public void PlaySfx(string name)
    {
        Play(name);
    }

    public void PlaySFX(AudioClip clip)
    {
        if (clip == null)
        {
            return;
        }

        if (isAudioPaused)
        {
            return;
        }

        // 创建临时事件数据播放（旧接口兼容）
        var tempGo = new GameObject("TempAudio");
        var src = tempGo.AddComponent<AudioSource>();
        src.spatialBlend = 0f;
        src.PlayOneShot(clip, sfxVolume);
        Destroy(tempGo, clip.length + 0.1f);
    }

    public void PlaySFX3D(AudioClip clip, Vector3 position)
    {
        if (clip == null)
        {
            return;
        }

        if (isAudioPaused)
        {
            return;
        }

        var tempGo = new GameObject("TempAudio3D");
        tempGo.transform.position = position;
        var src = tempGo.AddComponent<AudioSource>();
        src.spatialBlend = 1f;
        src.minDistance = 1f;
        src.maxDistance = 50f;
        src.rolloffMode = AudioRolloffMode.Logarithmic;
        src.dopplerLevel = 0f;
        src.PlayOneShot(clip, sfxVolume);
        Destroy(tempGo, clip.length + 0.1f);
    }

    public void StopSFX()
    {
        // 停止所有二维非循环音效
        global::AudioSourcePool receiverValue41 = // 停止所有二维非循环音效
 pool2D;
        if (!global::System.Object.ReferenceEquals(receiverValue41, null))
        {
            receiverValue41.ReleaseAll();
        }
    }

    public void PlayBGM(AudioClip clip)
    {
        if (clip == null)
        {
            return;
        }

        if (isAudioPaused)
        {
            return;
        }

        if (bgmSource.clip == clip && bgmSource.isPlaying)
        {
            return;
        }

        bgmSource.clip = clip;
        bgmSource.volume = bgmVolume;
        bgmSource.Play();
    }

#endregion
#region ===== 内部协程 =====
    /// <summary>
    /// 通过句柄回收（旧计时任务不会误回收新播放）
    /// </summary>
    private IEnumerator ReleaseAfterHandle(int handleId, float delay, AudioSourcePool pool, bool unscaledTime)
    {
        if (delay > 0f && unscaledTime)
        {
            yield return new WaitForSecondsRealtime(delay);
        }
        else if (delay > 0f)
        {
            yield return new WaitForSeconds(delay);
        }
        else
        {
            yield return null;
        }

        // 只有句柄仍然有效时才回收
        if (IsValidHandle(handleId))
        {
            pool.Release(handleId);
            InvalidateHandle(handleId);
        }
    }

#endregion
#region ===== 场景切换处理 =====
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Single)
        {
            lastSuccessfulClips.Clear();
            contactEvents.Clear();
            mainAudioScene = scene;
        }
    }

    private void OnSceneUnloaded(Scene scene)
    {
        // 背包、仓库等叠加场景关闭时，本局仍持有音乐和暂停快照。
        if (scene != mainAudioScene)
        {
            return;
        }

        ClearBGM();
        foreach (AudioSource source in registeredExternalSources)
        {
            if (source != null)
            {
                source.Stop();
            }
        }

        isAudioPaused = false;
        pausedExternalSources.Clear();
        registeredExternalSources.Clear();
        global::AudioSourcePool receiverValue42 = pool3D;
        if (!global::System.Object.ReferenceEquals(receiverValue42, null))
        {
            receiverValue42.ReleaseAll();
        }

        global::AudioSourcePool receiverValue43 = pool2D;
        if (!global::System.Object.ReferenceEquals(receiverValue43, null))
        {
            receiverValue43.ReleaseAll();
        }

        validHandles.Clear();
        if (library != null && library.entries != null)
        {
            for (int i = 0; i < library.entries.Count; i++)
            {
                if (library.entries[i] != null && library.entries[i].eventData != null)
                {
                    library.entries[i].eventData.ResetState();
                }
            }
        }

        warnedMissing.Clear();
        volumeSettings.ResetMixerParameterCache();
    }

#endregion
#region ===== 诊断 =====
    private void WarnMissing(string eventName, AudioEventData eventData)
    {
        if (string.IsNullOrEmpty(eventName))
        {
            eventName = "未命名";
        }

        if (warnedMissing.Contains(eventName))
        {
            return;
        }

        warnedMissing.Add(eventName);
        if (eventData != null && eventData.warnIfMissing)
        {
            Debug.LogWarning($"[音频] 事件 '{eventName}' 缺少可播放的音频片段，请检查配置资产。");
        }
        else if (eventData == null)
        {
            Debug.LogWarning($"[音频] 未找到事件 '{eventName}'，请确认事件库已正确配置。");
        }
    }
#endregion
}

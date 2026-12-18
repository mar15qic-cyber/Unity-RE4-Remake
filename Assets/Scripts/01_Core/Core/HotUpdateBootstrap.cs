using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GameArchitecture;
using HybridCLR;
using UnityEngine;
using YooAsset;

/// <summary>
/// 客户端热更新引导器（归属 01_Core，挂载于启动或标题场景）：
/// 读取 StreamingAssets/HotUpdateConfig.json，驱动 YooAsset 3.x 多 DLC 包版本比对、
/// 差异下载（支持断点续传）与 HybridCLR/Mono 热更程序集动态加载，并注册至 DlcContentRegistry。
/// </summary>
[DisallowMultipleComponent]
public sealed class HotUpdateBootstrap : MonoBehaviour
{
    private sealed class DlcAssetCacheEntry
    {
        public AssetHandle Handle;
        public UnityEngine.Object AssetObject;
    }

    private static readonly Dictionary<string, DlcAssetCacheEntry> loadedDlcAssets = new Dictionary<string, DlcAssetCacheEntry>(StringComparer.Ordinal);

    [Serializable]
    public sealed class HotUpdateConfigData
    {
        public bool enabled = true;
        public bool editorSimulateMode = false;
        public string hostServerUrl = "http://127.0.0.1:8088";
        public string fallbackHostServerUrl = "http://127.0.0.1:8088";
        public string platformSegment = "StandaloneWindows64";
        public int maxConcurrentDownloads = 6;
        public int failedRetryCount = 3;
        public string[] aotMetadataAssetAddresses = Array.Empty<string>();
        public DlcPackageConfigEntry[] dlcPackages = Array.Empty<DlcPackageConfigEntry>();
    }

    [Serializable]
    public sealed class DlcPackageConfigEntry
    {
        public string dlcId = string.Empty;
        public string displayName = string.Empty;
        public string packageName = string.Empty;
        public string hotUpdateAssemblyName = string.Empty;
        public string hotUpdateDllAssetAddress = string.Empty;
        public string entryTypeName = string.Empty;
        public bool enabled = true;
    }

    private sealed class DlcRemoteService : IRemoteService
    {
        private readonly string primaryBaseUrl;
        private readonly string fallbackBaseUrl;

        public DlcRemoteService(string primaryUrl, string fallbackUrl)
        {
            primaryBaseUrl = TrimTrailingSlash(primaryUrl);
            fallbackBaseUrl = TrimTrailingSlash(fallbackUrl);
        }

        public IReadOnlyList<string> GetRemoteUrls(string fileName)
        {
            List<string> urls = new List<string>(2);
            if (!string.IsNullOrEmpty(primaryBaseUrl))
            {
                urls.Add(primaryBaseUrl + "/" + fileName);
            }

            if (!string.IsNullOrEmpty(fallbackBaseUrl) && !string.Equals(fallbackBaseUrl, primaryBaseUrl, StringComparison.Ordinal))
            {
                urls.Add(fallbackBaseUrl + "/" + fileName);
            }

            return urls;
        }

        private static string TrimTrailingSlash(string rawUrl)
        {
            if (string.IsNullOrWhiteSpace(rawUrl))
            {
                return string.Empty;
            }

            return rawUrl.Trim().TrimEnd('/');
        }
    }

    private sealed class DlcServiceContextImpl : IDlcServiceContext
    {
        private readonly IDlcContentRegistry registry;
        private readonly string packageName;
        private readonly string packageVersion;

        public DlcServiceContextImpl(IDlcContentRegistry targetRegistry, string targetPackageName, string targetPackageVersion)
        {
            registry = targetRegistry;
            packageName = targetPackageName;
            packageVersion = targetPackageVersion;
        }

        public IDlcContentRegistry Registry
        {
            get
            {
                return registry;
            }
        }

        public string PackageName
        {
            get
            {
                return packageName;
            }
        }

        public string PackageVersion
        {
            get
            {
                return packageVersion;
            }
        }

        public void LogInfo(string message)
        {
            Debug.Log("[DLC:" + packageName + "] " + message);
        }

        public void LogWarning(string message)
        {
            Debug.LogWarning("[DLC:" + packageName + "] " + message);
        }
    }

    [Header("启动控制")]
    [Tooltip("开启后在 Start 时自动拉取并加载所有启用的热更新 DLC。")]
    [SerializeField]
    private bool autoRunOnStart = true;

    [Tooltip("跨场景保留热更新引导器与已加载的 YooAsset 包句柄。")]
    [SerializeField]
    private bool keepAliveAcrossScenes = true;

    private readonly Dictionary<string, ResourcePackage> activePackages = new Dictionary<string, ResourcePackage>(StringComparer.Ordinal);
    private bool isRunning;
    private bool isCompleted;
    private float downloadProgress;
    private string statusMessage = "待初始化";
    private string lastError = string.Empty;
    private bool aotMetadataLoaded;

    public event Action<string, float> OnStatusChanged;
    public event Action<bool, string> OnBootstrapCompleted;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetDlcAssetCache()
    {
        foreach (KeyValuePair<string, DlcAssetCacheEntry> pair in loadedDlcAssets)
        {
            if (pair.Value != null && pair.Value.Handle != null)
            {
                pair.Value.Handle.Release();
            }
        }

        loadedDlcAssets.Clear();
    }

    public static bool TryLoadDlcAssetSync<T>(string packageName, string assetAddress, out T loadedAsset) where T : UnityEngine.Object
    {
        loadedAsset = null;
        if (string.IsNullOrWhiteSpace(packageName) || string.IsNullOrWhiteSpace(assetAddress))
        {
            return false;
        }

        string cacheKey = packageName + "\n" + assetAddress;
        DlcAssetCacheEntry cachedEntry;
        if (loadedDlcAssets.TryGetValue(cacheKey, out cachedEntry))
        {
            loadedAsset = cachedEntry.AssetObject as T;
            if (loadedAsset != null)
            {
                return true;
            }

            if (cachedEntry.Handle != null)
            {
                cachedEntry.Handle.Release();
            }

            loadedDlcAssets.Remove(cacheKey);
        }

        // 编辑器直接播放村庄时可能尚未走标题初始化，保留下方本地资源查找。
        ResourcePackage package = null;
        bool packageAvailable = YooAssets.IsInitialized && YooAssets.TryGetPackage(packageName, out package);
        if (packageAvailable && package != null && package.InitializeStatus == EOperationStatus.Succeeded)
        {
            List<string> candidateAddresses = new List<string>(2);
            candidateAddresses.Add(assetAddress);
            string fileNameAddress = Path.GetFileNameWithoutExtension(assetAddress);
            if (!string.IsNullOrWhiteSpace(fileNameAddress) && !string.Equals(fileNameAddress, assetAddress, StringComparison.Ordinal))
            {
                candidateAddresses.Add(fileNameAddress);
            }

            for (int index = 0; index < candidateAddresses.Count; index++)
            {
                string candidateAddress = candidateAddresses[index];
                if (!package.IsLocationValid(candidateAddress))
                {
                    continue;
                }

                AssetHandle handle = package.LoadAssetSync<T>(candidateAddress);
                if (handle != null && handle.Status == EOperationStatus.Succeeded)
                {
                    T assetObject = handle.AssetObject as T;
                    if (assetObject != null)
                    {
                        DlcAssetCacheEntry newEntry = new DlcAssetCacheEntry();
                        newEntry.Handle = handle;
                        newEntry.AssetObject = assetObject;
                        loadedDlcAssets[cacheKey] = newEntry;
                        loadedAsset = assetObject;
                        return true;
                    }
                }

                if (handle != null)
                {
                    handle.Release();
                }
            }
        }

#if UNITY_EDITOR
        string editorAssetPath = assetAddress;
        if (!editorAssetPath.StartsWith("Assets/", StringComparison.Ordinal))
        {
            editorAssetPath = "Assets/" + editorAssetPath.TrimStart('/');
        }

        loadedAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<T>(editorAssetPath);
        if (loadedAsset != null)
        {
            return true;
        }
#endif

        return false;
    }

    public bool IsRunning
    {
        get
        {
            return isRunning;
        }
    }

    public bool IsCompleted
    {
        get
        {
            return isCompleted;
        }
    }

    public float DownloadProgress
    {
        get
        {
            return downloadProgress;
        }
    }

    public string StatusMessage
    {
        get
        {
            return statusMessage;
        }
    }

    public string LastError
    {
        get
        {
            return lastError;
        }
    }

    public bool TryGetLoadedPackage(string packageName, out ResourcePackage package)
    {
        if (string.IsNullOrWhiteSpace(packageName))
        {
            package = null;
            return false;
        }

        return activePackages.TryGetValue(packageName, out package);
    }

    internal int OriginSceneHandle { get; private set; }

    private void Awake()
    {
        OriginSceneHandle = gameObject.scene.handle;
        if (keepAliveAcrossScenes)
        {
            DontDestroyOnLoad(gameObject);
        }
    }

    private void Start()
    {
        if (autoRunOnStart)
        {
            BeginBootstrap();
        }
    }

    private void OnDestroy()
    {
        activePackages.Clear();
        ResetDlcAssetCache();
    }

    public void BeginBootstrap()
    {
        if (isRunning)
        {
            return;
        }

        StartCoroutine(RunBootstrapRoutine());
    }

    private IEnumerator RunBootstrapRoutine()
    {
        isRunning = true;
        isCompleted = false;
        lastError = string.Empty;
        ReportStatus("正在读取热更新配置...", 0f);
        // 让标题页先绘制校验卡片，再开始读取清单和加载缓存。
        yield return null;

        HotUpdateConfigData config = LoadConfigFromStreamingAssets();
        if (config == null || !config.enabled)
        {
            ReportStatus("热更新配置未启用，跳过 DLC 同步。", 1f);
            FinishBootstrap(true, string.Empty);
            yield break;
        }

        if (config.dlcPackages == null || config.dlcPackages.Length == 0)
        {
            ReportStatus("未配置任何 DLC 包。", 1f);
            FinishBootstrap(true, string.Empty);
            yield break;
        }

        if (!YooAssets.IsInitialized)
        {
            YooAssets.Initialize();
        }

        int totalCount = config.dlcPackages.Length;
        for (int index = 0; index < totalCount; index++)
        {
            DlcPackageConfigEntry entry = config.dlcPackages[index];
            if (entry == null || !entry.enabled)
            {
                continue;
            }

            float baseProgress = (float)index / totalCount;
            ReportStatus("正在同步 DLC：" + entry.displayName, baseProgress);
            yield return LoadSingleDlcRoutine(config, entry);
        }

        if (string.IsNullOrEmpty(lastError))
        {
            ReportStatus("全部启用 DLC 同步完成。", 1f);
            FinishBootstrap(true, string.Empty);
        }
        else
        {
            FinishBootstrap(false, lastError);
        }
    }

    private IEnumerator LoadSingleDlcRoutine(HotUpdateConfigData config, DlcPackageConfigEntry entry)
    {
        bool useDirectLocalAssembly = false;
#if UNITY_EDITOR
        if (config.editorSimulateMode)
        {
            useDirectLocalAssembly = true;
        }
#endif

        if (useDirectLocalAssembly)
        {
            Assembly editorAssembly = FindLoadedAssembly(entry.hotUpdateAssemblyName);
            if (editorAssembly == null)
            {
                RecordError("编辑器直连模式下未找到已编译程序集：" + entry.hotUpdateAssemblyName);
                yield break;
            }

            ActivateDlcModule(entry, editorAssembly, "editor-local");
            yield break;
        }

        ResourcePackage package;
        if (!YooAssets.TryGetPackage(entry.packageName, out package) || package == null)
        {
            package = YooAssets.CreatePackage(entry.packageName);
        }

        string primaryUrl = BuildPackageServerUrl(config.hostServerUrl, config.platformSegment, entry.packageName);
        string fallbackUrl = BuildPackageServerUrl(config.fallbackHostServerUrl, config.platformSegment, entry.packageName);
        DlcRemoteService remoteService = new DlcRemoteService(primaryUrl, fallbackUrl);

        HostPlayModeOptions initOptions = new HostPlayModeOptions();
        initOptions.BuiltinFileSystemParameters = null;
        initOptions.CacheFileSystemParameters = FileSystemParameters.CreateDefaultSandboxFileSystemParameters(remoteService);

        if (package.InitializeStatus != EOperationStatus.Succeeded)
        {
            InitializePackageOperation initOp = package.InitializePackageAsync(initOptions);
            yield return initOp;
            if (initOp.Status != EOperationStatus.Succeeded)
            {
                RecordError("初始化 YooAsset 包失败 (" + entry.packageName + "): " + initOp.Error);
                yield break;
            }
        }

        RequestPackageVersionOperation versionOp = package.RequestPackageVersionAsync();
        yield return versionOp;
        if (versionOp.Status != EOperationStatus.Succeeded)
        {
            RecordError("请求远端版本号失败 (" + entry.packageName + "): " + versionOp.Error);
            yield break;
        }

        string remoteVersion = versionOp.PackageVersion;
        LoadPackageManifestOptions manifestOptions = new LoadPackageManifestOptions(remoteVersion, 60);
        LoadPackageManifestOperation manifestOp = package.LoadPackageManifestAsync(manifestOptions);
        yield return manifestOp;
        if (manifestOp.Status != EOperationStatus.Succeeded)
        {
            RecordError("拉取远端资源清单失败 (" + entry.packageName + "): " + manifestOp.Error);
            yield break;
        }

        int concurrency;
        if (config.maxConcurrentDownloads > 0)
        {
            concurrency = config.maxConcurrentDownloads;
        }
        else
        {
            concurrency = 6;
        }

        int retryCount;
        if (config.failedRetryCount > 0)
        {
            retryCount = config.failedRetryCount;
        }
        else
        {
            retryCount = 3;
        }
        ResourceDownloaderOptions downloaderOptions = new ResourceDownloaderOptions(concurrency, retryCount);
        ResourceDownloaderOperation downloader = package.CreateResourceDownloader(downloaderOptions);
        if (downloader.TotalDownloadCount > 0)
        {
            downloader.StartDownload();
            while (!downloader.IsDone)
            {
                ReportStatus("正在下载 " + entry.displayName + " (" + downloader.CurrentDownloadCount + "/" + downloader.TotalDownloadCount + ")", downloader.Progress);
                yield return null;
            }

            if (downloader.Status != EOperationStatus.Succeeded)
            {
                RecordError("下载 DLC 差异包失败 (" + entry.packageName + "): " + downloader.Error);
                yield break;
            }
        }

        activePackages[entry.packageName] = package;

        if (!aotMetadataLoaded && config.aotMetadataAssetAddresses != null && config.aotMetadataAssetAddresses.Length > 0)
        {
            yield return LoadAotMetadataRoutine(package, config.aotMetadataAssetAddresses);
        }

        if (string.IsNullOrWhiteSpace(entry.hotUpdateDllAssetAddress))
        {
            yield break;
        }

        AssetHandle dllHandle = package.LoadAssetAsync<TextAsset>(entry.hotUpdateDllAssetAddress);
        yield return dllHandle;
        if (dllHandle.Status != EOperationStatus.Succeeded)
        {
            RecordError("加载热更 DLL 资源失败 (" + entry.hotUpdateDllAssetAddress + "): " + dllHandle.Error);
            dllHandle.Release();
            yield break;
        }

        TextAsset dllAsset = dllHandle.AssetObject as TextAsset;
        if (dllAsset == null || dllAsset.bytes == null || dllAsset.bytes.Length == 0)
        {
            RecordError("热更 DLL 资源内容为空：" + entry.hotUpdateDllAssetAddress);
            dllHandle.Release();
            yield break;
        }

        Assembly loadedAssembly = null;
        try
        {
            loadedAssembly = Assembly.Load(dllAsset.bytes);
        }
        catch (Exception ex)
        {
            RecordError("Assembly.Load 执行失败 (" + entry.hotUpdateAssemblyName + "): " + ex.Message);
        }
        finally
        {
            dllHandle.Release();
        }

        if (loadedAssembly != null)
        {
            ActivateDlcModule(entry, loadedAssembly, remoteVersion);
        }
    }

    private IEnumerator LoadAotMetadataRoutine(ResourcePackage package, string[] metadataAddresses)
    {
        for (int index = 0; index < metadataAddresses.Length; index++)
        {
            string address = metadataAddresses[index];
            if (string.IsNullOrWhiteSpace(address))
            {
                continue;
            }

            AssetHandle handle = package.LoadAssetAsync<TextAsset>(address);
            yield return handle;
            if (handle.Status == EOperationStatus.Succeeded)
            {
                TextAsset metadataAsset = handle.AssetObject as TextAsset;
                if (metadataAsset != null && metadataAsset.bytes != null && metadataAsset.bytes.Length > 0)
                {
#if ENABLE_IL2CPP && !UNITY_EDITOR
                    LoadImageErrorCode code = RuntimeApi.LoadMetadataForAOTAssembly(metadataAsset.bytes, HomologousImageMode.SuperSet);
                    Debug.Log("[HotUpdate] AOT 补充元数据加载完成: " + address + " => " + code);
#endif
                }
            }

            handle.Release();
        }

        aotMetadataLoaded = true;
    }

    private void ActivateDlcModule(DlcPackageConfigEntry entry, Assembly targetAssembly, string resolvedVersion)
    {
        if (string.IsNullOrWhiteSpace(entry.entryTypeName))
        {
            return;
        }

        Type moduleType = targetAssembly.GetType(entry.entryTypeName);
        if (moduleType == null)
        {
            RecordError("未在热更程序集中找到入口类型：" + entry.entryTypeName);
            return;
        }

        IDlcModule moduleInstance = Activator.CreateInstance(moduleType) as IDlcModule;
        if (moduleInstance == null)
        {
            RecordError("入口类型未实现 IDlcModule：" + entry.entryTypeName);
            return;
        }

        DlcPackageDescriptor descriptor = new DlcPackageDescriptor(
            entry.dlcId,
            entry.displayName,
            resolvedVersion,
            entry.packageName,
            entry.hotUpdateAssemblyName,
            entry.entryTypeName);

        DlcContentRegistry.Shared.RegisterLoadedModule(descriptor, moduleInstance);
        DlcServiceContextImpl serviceContext = new DlcServiceContextImpl(DlcContentRegistry.Shared, entry.packageName, resolvedVersion);
        moduleInstance.OnLoad(serviceContext);
    }

    private static HotUpdateConfigData LoadConfigFromStreamingAssets()
    {
        string configPath = Path.Combine(Application.streamingAssetsPath, "HotUpdateConfig.json");
        if (!File.Exists(configPath))
        {
            Debug.LogWarning("[HotUpdate] 未找到配置文件：" + configPath);
            return null;
        }

        string json = File.ReadAllText(configPath);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        return JsonUtility.FromJson<HotUpdateConfigData>(json);
    }

    private static string BuildPackageServerUrl(string baseUrl, string platformSegment, string packageName)
    {
        string cleanedBase;
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            cleanedBase = string.Empty;
        }
        else
        {
            cleanedBase = baseUrl.Trim().TrimEnd('/');
        }

        return cleanedBase + "/" + platformSegment + "/" + packageName;
    }

    private static Assembly FindLoadedAssembly(string assemblyName)
    {
        Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
        for (int index = 0; index < assemblies.Length; index++)
        {
            Assembly candidate = assemblies[index];
            if (candidate != null)
            {
                string candidateName = candidate.GetName().Name;
                if (string.Equals(candidateName, assemblyName, StringComparison.Ordinal))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private void ReportStatus(string message, float progress)
    {
        statusMessage = message;
        downloadProgress = Mathf.Clamp01(progress);
        Action<string, float> listener = OnStatusChanged;
        if (listener != null)
        {
            listener.Invoke(statusMessage, downloadProgress);
        }
    }

    private void RecordError(string errorMessage)
    {
        lastError = errorMessage;
        Debug.LogError("[HotUpdate] " + errorMessage);
    }

    private void FinishBootstrap(bool succeeded, string errorMessage)
    {
        isRunning = false;
        isCompleted = true;
        Action<bool, string> listener = OnBootstrapCompleted;
        if (listener != null)
        {
            listener.Invoke(succeeded, errorMessage);
        }
    }
}

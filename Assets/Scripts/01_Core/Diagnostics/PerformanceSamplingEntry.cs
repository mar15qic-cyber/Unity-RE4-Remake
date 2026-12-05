using UnityEngine;
using System.Collections.Generic;
using Unity.Profiling;

/// <summary>只有明确传入采样参数时创建。正式游玩不创建采样对象或计数器。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "性能采样入口")]
internal sealed class PerformanceSamplingEntry : MonoBehaviour
{
    private readonly string[] groups =
    {
        "静止",
        "移动",
        "追击",
        "手枪战斗",
        "霰弹战斗",
        "背包操作",
        "仓库操作",
        "暂停返回"
    };
    private readonly string[] counters =
    {
        "CPU Main Thread Frame Time",
        "CPU Render Thread Frame Time",
        "GPU Frame Time",
        "GC Allocated In Frame",
        "Draw Calls Count",
        "Triangles Count",
        "Canvas.BuildBatch",
        "Animators.Update",
        "Physics.Simulate"
    };
    private readonly double[, ] samples = new double[20000, 32];
    private readonly List<string> metadata = new List<string>();
    private ProfilerRecorder[] recorders;
    private bool[] valid;
    private string folder;
    private int stage, state, sampleCount, actionStep = -1, shotCount, hitCount;
    private double since, initializedAt, measureStart;
    private AsyncOperation loading;
    private LeonController player;
    private LeonInputBridge bridge;
    private VillagerController[] enemies;
    private Camera mainCamera;
    private LeonCombat combat;
    private LeonWeaponHandler weapons;
    private WeaponBase gun;
    private InventoryManager inventory;
    private InventorySceneLoader loader;
    private StorageBoxController box;
    private GridItem stored;
    private int requestedWidth, requestedHeight;
    private bool sampleFormalVillage;
    private int sampleQualityLevel = 5;
    private int rounds = 3;
    private double warmSeconds = 15, sampleSeconds = 60;
    private int[] scenarios =
    {
        0,
        1,
        2,
        3,
        4,
        5,
        6,
        7
    };
    private int CurrentRound
    {
        get
        {
            int index = stage / rounds;
            int result = stage % rounds + 1;
            for (int i = 0; i < index; i++)
            {
                if (scenarios[i] == scenarios[index])
                {
                    result += rounds;
                }
            }

            return result;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Initialize()
    {
        foreach (string argument in System.Environment.GetCommandLineArgs())
        {
            if (!argument.StartsWith("--性能采样="))
            {
                continue;
            }

            var host = new GameObject("独立程序性能采样");
            DontDestroyOnLoad(host);
            host.AddComponent<PerformanceSamplingEntry>().folder = argument.Substring("--性能采样=".Length);
            break;
        }
    }

    private void Start()
    {
        System.IO.Directory.CreateDirectory(folder);
        Application.runInBackground = true;
        foreach (string argument in System.Environment.GetCommandLineArgs())
        {
            if (argument == "--采样正式村庄")
            {
                sampleFormalVillage = true;
            }

            if (argument.StartsWith("--采样尺寸="))
            {
                string[] size = argument.Substring("--采样尺寸=".Length).Split('x');
                requestedWidth = int.Parse(size[0]);
                requestedHeight = int.Parse(size[1]);
            }

            if (argument.StartsWith("--采样画质="))
            {
                sampleQualityLevel = Mathf.Clamp(int.Parse(argument.Substring("--采样画质=".Length)), 0, QualitySettings.count - 1);
            }

            if (argument == "--采样探测")
            {
                rounds = 1;
                warmSeconds = 2;
                sampleSeconds = 3;
            }

            if (argument.StartsWith("--采样重复="))
            {
                rounds = Mathf.Clamp(int.Parse(argument.Substring("--采样重复=".Length)), 1, 3);
            }

            if (argument.StartsWith("--采样场景="))
            {
                scenarios = System.Array.ConvertAll(argument.Substring("--采样场景=".Length).Split(','), int.Parse);
            }
        }

        recorders = new ProfilerRecorder[counters.Length];
        valid = new bool[counters.Length];
        var handles = new List<Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle>();
        Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetAvailable(handles);
        for (int i = 0; i < counters.Length; i++)
        {
            foreach (var handle in handles)
            {
                var description = Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetDescription(handle);
                if (description.Name != counters[i])
                {
                    continue;
                }

                recorders[i] = ProfilerRecorder.StartNew(description.Category, description.Name, 1);
                valid[i] = recorders[i].Valid;
                break;
            }
        }

        metadata.Add("引擎=" + Application.unityVersion + "；显卡=" + SystemInfo.graphicsDeviceName + "；图形接口=" + SystemInfo.graphicsDeviceType + "；处理器=" + SystemInfo.processorType + "；显示=" + Screen.currentResolution + "；开发版本=" + Debug.isDebugBuild);
        for (int i = 0; i < counters.Length; i++)
        {
            metadata.Add(counters[i] + "；可用=" + valid[i]);
        }

        Status("启动");
    }

    private void Update()
    {
        try
        {
            Tick();
        }
        catch (System.Exception /* 中文含义：错误。保存当前 catch 捕获的异常，供记录和错误处理使用。 */ error)
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "异常.txt"), error.ToString());
            Unbind();
            Status("失败");
            enabled = false;
            Application.Quit(1);
        }
    }

    private void Tick()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        int groupIndex = stage / rounds;
        int group;
        if (groupIndex < scenarios.Length)
        {
            group = scenarios[groupIndex];
        }
        else
        {
            group = -1;
        }

        if (state == 0)
        {
            if (group < 0)
            {
                Status("完成");
                Application.Quit();
                enabled = false;
                return;
            }

            Time.timeScale = 1;
            Random.InitState(20261001);
            string sceneName = "GameScene";
            if (sampleFormalVillage)
            {
                sceneName = SceneManagerEx.MAIN_SCENE;
            }

            loading = UnityEngine.SceneManagement.SceneManager.LoadSceneAsync(sceneName);
            since = now;
            initializedAt = 0;
            state = 1;
            Status("加载");
            return;
        }

        if (state == 1)
        {
            if (now - since > 120)
            {
                throw new System.Exception("场景就绪超时");
            }

            if (!loading.isDone)
            {
                return;
            }

            if (initializedAt == 0)
            {
                initializedAt = now;
                return;
            }

            if (now - initializedAt < 2)
            {
                return;
            }

            player = LeonController.Instance;
            if (player == null)
            {
                return;
            }

            enemies = Object.FindObjectsByType<VillagerController>(FindObjectsSortMode.None);
            int expectedEnemies = 8;
            if (sampleFormalVillage)
            {
                SceneStartupEntry startup = Object.FindFirstObjectByType<SceneStartupEntry>();
                if (startup == null || startup.Phase == SceneStartupEntry.StartupPhase.ConfigurationError)
                {
                    throw new System.InvalidOperationException("正式村庄启动失败。");
                }

                if (startup.Phase != SceneStartupEntry.StartupPhase.Runtime)
                {
                    return;
                }

                expectedEnemies = startup.mission.waveConfiguration.VillagePatrolPositions.Length;
                enemies = System.Array.FindAll(enemies, enemy => enemy.isActiveAndEnabled && !enemy.assassinationShowcaseIdle);
            }

            if (enemies.Length != expectedEnemies)
            {
                throw new System.InvalidOperationException("需要 " + expectedEnemies + " 名巡逻敌人，实际=" + enemies.Length);
            }

            bridge = player.GetComponent<LeonInputBridge>();
            bridge.enabled = false;
            combat = player.GetComponent<LeonCombat>();
            weapons = player.GetComponent<LeonWeaponHandler>();
            inventory = InventoryManager.Instance;
            loader = InventorySceneLoader.Instance;
            mainCamera = Camera.main;
            box = Object.FindFirstObjectByType<StorageBoxController>();
            stored = null;
            shotCount = 0;
            hitCount = 0;
            actionStep = -1;
            QualitySettings.SetQualityLevel(sampleQualityLevel, true);
            if (sampleFormalVillage)
            {
                QualitySettings.vSyncCount = 0;
            }
            else
            {
                QualitySettings.vSyncCount = 1;
            }

            Application.targetFrameRate = -1;
            if (requestedWidth > 0)
            {
                FullScreenMode screenMode = FullScreenMode.Windowed;
                if (sampleFormalVillage)
                {
                    screenMode = FullScreenMode.FullScreenWindow;
                }

                Screen.SetResolution(requestedWidth, requestedHeight, screenMode);
            }

            var body = player.GetComponent<Rigidbody>();
            body.position = new Vector3(11, .45f, -6);
            body.linearVelocity = Vector3.zero;
            var health = player.GetComponent<HealthComponent>();
            health.Initialize(1000000);
            typeof(HealthComponent).GetField("currentHealth", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(health, 500000f);
            health.Heal(0);
            if (group >= 2 && group <= 4)
            {
                foreach (var enemy in enemies)
                {
                    enemy.maxHealth = 1000000;
                    enemy.healthModule.SetAliveCharacterValidateHealth(1000000);
                }

                EnemyAIManager.Instance.UnlockCombatAtVillageEntrance(player);
                foreach (var enemy in enemies)
                {
                    enemy.BeginChase();
                }
            }

            if (group == 3 || group == 4)
            {
                if (group == 4)
                {
                    inventory.AddItem(Resources.Load<ItemData>("Items/Shotgun"), 1);
                    weapons.ForceSyncCurrentWeapon(WeaponType.Shotgun, true);
                }

                if (group == 4)
                {
                    gun = weapons.GetWeapon(WeaponType.Shotgun);
                }
                else
                {
                    gun = weapons.GetCurrentWeapon();
                }

                gun.OnFired += OnFired;
                CombatEventDispatcher.OnHitConfirmed += OnHit;
                combat.HandleAim(true);
            }

            if (group == 5)
            {
                loader.Show();
            }

            if (group == 6)
            {
                if (box == null)
                {
                    throw new System.Exception("寄存箱缺失");
                }

                box.Interact();
            }

            if (group == 7)
            {
                GameUIManager.Instance.ShowPause();
            }

            since = now;
            state = 2;
            Status("等待就绪");
            return;
        }

        if (state == 2)
        {
            bool ready = group < 5 || group == 5 && loader.IsVisible || group == 6 && StorageBoxUI.Instance != null && StorageBoxUI.Instance.IsVisible || group == 7 && GameUIManager.Instance.IsPaused;
            if (!ready)
            {
                if (now - since > 30)
                {
                    throw new System.Exception("界面就绪超时");
                }

                return;
            }

            since = now;
            state = 3;
            Status("预热");
            metadata.Add(groups[group] + "；轮次=" + CurrentRound + "；宽=" + Screen.width + "；高=" + Screen.height + "；画质=" + QualitySettings.GetQualityLevel() + "；同步=" + QualitySettings.vSyncCount + "；限帧=" + Application.targetFrameRate + "；敌人=" + enemies.Length);
            if (sampleFormalVillage)
            {
                metadata.Add("场景=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name
                    + "；显卡=" + SystemInfo.graphicsDeviceName + "；图形 API=" + SystemInfo.graphicsDeviceType);
            }

            return;
        }

        if (state == 3)
        {
            Drive(group, now - since);
            if (now - since < warmSeconds)
            {
                return;
            }

            measureStart = now;
            sampleCount = 0;
            actionStep = -1;
            state = 4;
            Status("采样");
            return;
        }

        double elapsed = now - measureStart;
        if (elapsed >= sampleSeconds)
        {
            Flush();
            Unbind();
            stage++;
            state = 0;
            return;
        }

        Drive(group, elapsed);
        if (sampleCount >= samples.GetLength(0))
        {
            throw new System.Exception("采样缓冲耗尽");
        }

        samples[sampleCount, 0] = elapsed;
        samples[sampleCount, 1] = Time.frameCount;
        samples[sampleCount, 2] = Time.unscaledDeltaTime * 1000;
        samples[sampleCount, 3] = System.GC.CollectionCount(0);
        samples[sampleCount, 4] = System.GC.CollectionCount(1);
        for (int i = 0; i < counters.Length; i++)
        {
            double[, ] assignmentReceiver3 = samples;
            int assignmentIndex4 = sampleCount;
            int assignmentIndex5 = 5 + i;
            // 分支选出的记录器集合的上一次值。
            long selectedValue6;
            if (valid[i] && recorders[i].Count > 0)
            {
                selectedValue6 = recorders[i].LastValue;
            }
            else
            {
                selectedValue6 = -1;
            }

            assignmentReceiver3[assignmentIndex4, assignmentIndex5] = selectedValue6;
        }

        samples[sampleCount, 14] = Time.timeScale;
        samples[sampleCount, 15] = shotCount;
        samples[sampleCount, 16] = hitCount;
        double[, ] assignmentReceiver7 = samples;
        int assignmentIndex8 = sampleCount;
        // 赋值前保存的索引17。
        int assignmentIndex9 = 17;
        // 分支选出的1。
        int selectedValue10;
        if (Application.isFocused)
        {
            selectedValue10 = 1;
        }
        else
        {
            selectedValue10 = 0;
        }

        assignmentReceiver7[assignmentIndex8, assignmentIndex9] = selectedValue10;
        samples[sampleCount, 18] = player.transform.position.x;
        samples[sampleCount, 19] = player.transform.position.y;
        samples[sampleCount, 20] = player.transform.position.z;
        samples[sampleCount, 21] = CombatPerformanceCounters.snapshotCount;
        samples[sampleCount, 22] = CombatPerformanceCounters.pathfindingCommit;
        samples[sampleCount, 23] = CombatPerformanceCounters.physicsQueryCount;
        samples[sampleCount, 24] = CombatPerformanceCounters.candidateNodeCount;
        samples[sampleCount, 25] = CombatPerformanceCounters.indexRebuildCount;
        samples[sampleCount, 26] = CombatPerformanceCounters.categoryHit;
        samples[sampleCount, 27] = CombatPerformanceCounters.categoryMissed;
        samples[sampleCount, 28] = CombatPerformanceCounters.pathExpandCapacity;
        samples[sampleCount, 29] = CombatPerformanceCounters.trimCount;
        samples[sampleCount, 30] = CombatPerformanceCounters.maximumQueueUpSeconds;
        samples[sampleCount, 31] = System.GC.GetAllocatedBytesForCurrentThread();
        sampleCount++;
    }

    private void Drive(int group, double elapsed)
    {
        int step = (int)(elapsed / 2);
        if (group == 1 || group == 2)
        {
            float angle = (float)(elapsed * System.Math.PI / 6);
            player.SetMoveInput(new Vector3(Mathf.Sin(angle) * .55f, 0, Mathf.Cos(angle) * .55f));
            player.SetLookInput(new Vector2(.1f * Time.unscaledDeltaTime * 144f, 0));
        }

        if (group == 3 || group == 4)
        {
            VillagerController target = null;
            float best = float.MaxValue;
            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy.IsDead)
                {
                    continue;
                }

                float distance = (enemy.transform.position - player.transform.position).sqrMagnitude;
                if (distance < best)
                {
                    best = distance;
                    target = enemy;
                }
            }

            if (target != null)
            {
                Vector3 direction = target.transform.position - player.transform.position;
                direction.y = 0;
                Vector3 facing = mainCamera.transform.forward;
                facing.y = 0;
                player.SetLookInput(new Vector2(Mathf.Clamp(Vector3.SignedAngle(facing, direction, Vector3.up) * .2f, -6, 6) * Time.unscaledDeltaTime * 144f, 0));
            }

            if (step != actionStep)
            {
                actionStep = step;
                combat.HandleAim(true);
                if (gun.currentAmmo <= 0)
                {
                    gun.Initialize(player);
                }

                combat.HandleShoot();
                combat.HandleShootRelease();
            }
        }

        if (group == 5 && step != actionStep)
        {
            actionStep = step;
            var items = inventory.GetItems();
            if (step % 3 == 0)
            {
                inventory.Sort();
            }
            else if (items.Count > 0 && step % 3 == 1)
            {
                inventory.RotateItem(items[0]);
            }
            else if (items.Count > 1)
            {
                inventory.MoveItem(items[0], items[1].gridX, items[1].gridY);
            }
        }

        if (group == 6 && step != actionStep)
        {
            actionStep = step;
            if (stored != null)
            {
                StorageBoxManager.Instance.TransferToInventory(stored);
                stored = null;
            }
            else
            {
                foreach (var item in inventory.GetItems())
                {
                    if (item.item.itemType == ItemType.Ammo)
                    {
                        if (StorageBoxManager.Instance.TransferToStorage(item))
                        {
                            foreach (var candidate in StorageBoxManager.Instance.GetStorageItems())
                            {
                                if (candidate.item == item.item)
                                {
                                    stored = candidate;
                                    break;
                                }
                            }
                        }

                        break;
                    }
                }
            }
        }

        if (group == 7)
        {
            int pauseStep = (int)(elapsed / 8);
            if (pauseStep != actionStep)
            {
                actionStep = pauseStep;
                if (pauseStep % 2 == 0)
                {
                    GameUIManager.Instance.ShowPause();
                }
                else
                {
                    GameUIManager.Instance.HidePause();
                }
            }
        }
    }

    private void OnFired()
    {
        shotCount++;
    }

    private void OnHit(HitResult result)
    {
        hitCount++;
    }

    private void Unbind()
    {
        if (gun != null)
        {
            gun.OnFired -= OnFired;
        }

        gun = null;
        CombatEventDispatcher.OnHitConfirmed -= OnHit;
        if (bridge != null)
        {
            bridge.enabled = true;
        }
    }

    private void Status(string phase)
    {
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "状态.txt"), phase + "；阶段=" + stage + "；时间=" + System.DateTime.Now.ToString("O"));
    }

    private void Flush()
    {
        var text = new System.Text.StringBuilder("时刻,帧号,间隔毫秒,回收零代,回收一代," + string.Join(",", counters) + ",时间倍率,开火次数,命中次数,窗口焦点,玩家横坐标,玩家高度,玩家纵坐标,快照累计,寻路提交累计,物理查询累计,候选节点累计,索引重建累计,分类命中累计,分类未命中累计,路径扩容累计,裁剪累计,最大排队秒数,主线程分配累计\n");
        for (int i = 0; i < sampleCount; i++)
        {
            for (int j = 0; j < samples.GetLength(1); j++)
            {
                if (j > 0)
                {
                    text.Append(',');
                }

                text.Append(samples[i, j].ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            text.AppendLine();
        }

        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, groups[scenarios[stage / rounds]] + "-" + CurrentRound + ".csv"), text.ToString());
        System.IO.File.WriteAllLines(System.IO.Path.Combine(folder, "条件.txt"), metadata);
    }

    private void OnDestroy()
    {
        Unbind();
        if (recorders != null)
        {
            for (int i = 0; i < recorders.Length; i++)
            {
                if (valid[i])
                {
                    recorders[i].Dispose();
                }
            }
        }
    }
}

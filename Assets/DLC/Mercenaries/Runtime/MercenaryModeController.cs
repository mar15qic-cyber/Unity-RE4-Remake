using System;
using System.Collections;
using System.Collections.Generic;
using GameArchitecture;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace DlcMercenaries
{
    /// <summary>
    /// 佣兵模式局内主控（归属 DLC.Mercenaries）：
    /// 驱动 MercenaryRulesModel 计时/连击/双菱格狂攻/100击杀/5段波次，统一驱动 3D 绿/金水晶球、
    /// 原版复刻 HUD、结算面板与独立 JSON 战绩存档，并在开包/暂停（timeScale==0）时自动冻结倒计时与连击条。
    /// </summary>
    public sealed class MercenaryModeController : MonoBehaviour
    {
        private readonly MercenaryRulesModel rulesModel = new MercenaryRulesModel();
        private readonly List<MercenaryBonusOrb> activeOrbs = new List<MercenaryBonusOrb>();
        private readonly List<DlcEnemyRegistration> pitchforkOrMeleePool = new List<DlcEnemyRegistration>();
        private readonly List<DlcEnemyRegistration> rangedEnemyPool = new List<DlcEnemyRegistration>();
        private readonly List<DlcEnemyRegistration> che2EnemyPool = new List<DlcEnemyRegistration>();
        private readonly List<DlcEnemyRegistration> che3EnemyPool = new List<DlcEnemyRegistration>();

        private MercenaryHudView hudView;
        private bool waitingForDeathPresentation;
        private MercenaryResultPanel resultPanel;
        private Transform playerTransform;
        private IMercenaryBattlefieldBridge battlefieldBridge;
        private float spawnTimerSeconds;
        private int meleeCursor;
        private int rangedCursor;
        private int spawnCadenceCounter;
        private int meleeSelectionCounter;
        private int mutationSpawnCounter;
        private bool pitchforkSpawned;
        private bool resultShown;
        private bool finishTransitionStarted;
        private bool wasMayhemActive;
        private int lastBonusVoiceMilestone;
        private Coroutine finishTransitionRoutine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private float elapsedSeconds;
        private float previousKillTime;
        private float emptyFieldSeconds;
        private int collectedTimeOrbs;
        private float orbSeconds;
        private float killSeconds;
#endif

        public MercenaryRulesModel Rules
        {
            get
            {
                return rulesModel;
            }
        }

        public void InitializeSession(Transform trackedPlayer)
        {
            InitializeSession(trackedPlayer, null);
        }

        public void InitializeSession(Transform trackedPlayer, IMercenaryBattlefieldBridge bridge)
        {
            UnsubscribeBattlefieldBridge();
            playerTransform = trackedPlayer;
            battlefieldBridge = bridge;
            resultShown = false;
            finishTransitionStarted = false;
            wasMayhemActive = false;
            lastBonusVoiceMilestone = 0;
            spawnTimerSeconds = 0f;
            meleeCursor = 0;
            rangedCursor = 0;
            spawnCadenceCounter = 0;
            meleeSelectionCounter = 0;
            mutationSpawnCounter = 0;
            pitchforkSpawned = false;
            RebuildEnemyRegistrationPools();

            if (battlefieldBridge != null)
            {
                battlefieldBridge.EnemyKilledDetailed += HandleBridgeEnemyKilledDetailed;
                battlefieldBridge.EnemyKilled += HandleBridgeEnemyKilled;
                battlefieldBridge.MayhemChargeEarned += HandleBridgeMayhemChargeEarned;
                battlefieldBridge.PlayerHealthDepleted += HandleBridgePlayerHealthDepleted;
                battlefieldBridge.PlayerDied += HandleBridgePlayerDied;
                battlefieldBridge.EliteEnemySpawned += HandleBridgeEliteEnemySpawned;
            }

            rulesModel.Initialize(
                MercenaryRulesModel.DefaultKillGoal,
                MercenaryRulesModel.DefaultInitialSeconds,
                MercenaryRulesModel.DefaultComboWindowSeconds,
                MercenaryRulesModel.DefaultMayhemDurationSeconds);

            if (hudView == null)
            {
                hudView = MercenaryHudView.CreateOverlay();
            }

            SpawnDefaultVillageBonusOrbs();
        }

        public void BeginSession()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            elapsedSeconds = 0f;
            previousKillTime = 0f;
            emptyFieldSeconds = 0f;
            collectedTimeOrbs = 0;
            orbSeconds = 0f;
            killSeconds = 0f;
#endif
            waitingForDeathPresentation = false;
            if (hudView != null)
            {
                hudView.gameObject.SetActive(true);
            }
            rulesModel.StartMatch();
            MercenaryWaveSegment segment = rulesModel.GetCurrentWaveSegment();
            spawnTimerSeconds = segment.RespawnIntervalSeconds;
            if (hudView != null)
            {
                hudView.ShowMatchStartBanner();
            }

            if (battlefieldBridge != null)
            {
                battlefieldBridge.SetMercenaryBgmState("battle");
                battlefieldBridge.PlayMercenaryAudioCue("start");
                battlefieldBridge.PlayMercenaryAudioCue("vo_start");
            }
        }

        public void NotifyEnemyKilled(int enemyIdentity, MercenaryKillMethod killMethod, bool isEliteOrChainsaw)
        {
            NotifyEnemyKilled(enemyIdentity, killMethod, 0, isEliteOrChainsaw);
        }

        public void NotifyEnemyKilled(
            int enemyIdentity,
            MercenaryKillMethod killMethod,
            int weaponCategoryCode,
            bool isEliteOrChainsaw)
        {
            MercenaryKillReward reward;
            if (!rulesModel.TryRecordEnemyKill(enemyIdentity, killMethod, weaponCategoryCode, isEliteOrChainsaw, out reward))
            {
                return;
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            killSeconds += reward.TimeBonusSeconds;
            int stageStart = rulesModel.GetCurrentWaveSegment().MinKillInclusive;
            Debug.Log($"[佣兵击杀] 编号={enemyIdentity} 总数={rulesModel.TotalKills} 当前段起点={stageStart} 用时={elapsedSeconds:F2} 间隔={elapsedSeconds - previousKillTime:F2} 方式={killMethod} 精英={isEliteOrChainsaw} 加时={reward.TimeBonusSeconds:F1} 剩余={rulesModel.RemainingSeconds:F1}");
            previousKillTime = elapsedSeconds;
#endif
            if (hudView != null)
            {
                if (reward.TriggeredFullClear)
                {
                    hudView.ShowAllEnemiesClearedBanner();
                }
                else
                {
                    hudView.ShowKillRewardPopup(
                        reward.TimeBonusSeconds,
                        reward.PointsAwarded,
                        killMethod,
                        rulesModel.IsMayhemActive,
                        isEliteOrChainsaw);
                    if (isEliteOrChainsaw)
                    {
                        hudView.ShowScoreBonusLine("精英敌人击杀奖励", 8000, new Color(1f, 0.86f, 0.32f, 1f));
                    }
                }
            }

            if (reward.NewComboCount < 15)
            {
                lastBonusVoiceMilestone = 0;
            }
            else
            {
                int reachedMilestone = 0;
                if (reward.NewComboCount >= 50)
                {
                    reachedMilestone = 50;
                }
                else if (reward.NewComboCount >= 30)
                {
                    reachedMilestone = 30;
                }
                else if (reward.NewComboCount >= 15)
                {
                    reachedMilestone = 15;
                }

                if (reachedMilestone > lastBonusVoiceMilestone)
                {
                    lastBonusVoiceMilestone = reachedMilestone;
                    if (battlefieldBridge != null)
                    {
                        battlefieldBridge.PlayMercenaryAudioCue("vo_bonus");
                    }
                }
            }
        }

        private void HandleBridgePlayerHealthDepleted()
        {
            if (!rulesModel.IsRunning || waitingForDeathPresentation)
            {
                return;
            }

            // 致死帧结算成绩，等待原有死亡完成回调再显示结果。
            rulesModel.RecordPlayerDeath();
            waitingForDeathPresentation = true;
            if (hudView != null)
            {
                hudView.gameObject.SetActive(false);
            }
        }

        public void NotifyPlayerDied()
        {
            if (waitingForDeathPresentation)
            {
                waitingForDeathPresentation = false;
                if (hudView != null)
                {
                    hudView.gameObject.SetActive(true);
                }
                return;
            }

            rulesModel.RecordPlayerDeath();
        }

        private void Update()
        {
            if (waitingForDeathPresentation)
            {
                return;
            }

            bool isFrozen = Time.timeScale <= 0.001f;
            if (rulesModel.IsRunning)
            {
                float dt = Time.deltaTime;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (!isFrozen)
                {
                    elapsedSeconds += dt;
                    if (battlefieldBridge != null && battlefieldBridge.AliveEnemyCount == 0)
                    {
                        emptyFieldSeconds += dt;
                    }
                }
#endif
                rulesModel.Tick(dt, isFrozen);
                if (!isFrozen)
                {
                    TickMercenaryWaveSpawner(dt);
                }

                bool mayhemPressed = false;
                bool interactPressed = false;
                if (!isFrozen)
                {
                    Keyboard keyboard = Keyboard.current;
                    if (keyboard != null)
                    {
                        if (keyboard.leftCtrlKey.wasPressedThisFrame)
                        {
                            mayhemPressed = true;
                        }

                        if (keyboard.fKey.wasPressedThisFrame)
                        {
                            interactPressed = true;
                        }
                    }

                    if (!mayhemPressed && Input.GetKeyDown(KeyCode.LeftControl))
                    {
                        mayhemPressed = true;
                    }

                    if (!interactPressed && Input.GetKeyDown(KeyCode.F))
                    {
                        interactPressed = true;
                    }
                }

                if (!isFrozen && mayhemPressed)
                {
                    if (rulesModel.TryActivateMayhem())
                    {
                        wasMayhemActive = true;
                        if (hudView != null)
                        {
                            hudView.TriggerMayhemActivationEffect();
                        }

                        if (battlefieldBridge != null)
                        {
                            battlefieldBridge.SetPlayerMayhemVisualState(true, true);
                            battlefieldBridge.PlayMercenaryAudioCue("mayhem_on");
                            battlefieldBridge.PlayMercenaryAudioCue("vo_mayhem");
                            battlefieldBridge.SetMercenaryBgmState("mayhem");
                        }
                    }
                }

                if (wasMayhemActive && !rulesModel.IsMayhemActive)
                {
                    wasMayhemActive = false;
                    if (battlefieldBridge != null)
                    {
                        battlefieldBridge.SetPlayerMayhemVisualState(false, false);
                        battlefieldBridge.SetMercenaryBgmState("battle");
                    }
                }

                Vector3 playerPos = Vector3.zero;
                bool hasPlayerPos = false;
                if (battlefieldBridge != null && battlefieldBridge.TryGetPlayerWorldPosition(out playerPos))
                {
                    hasPlayerPos = true;
                }
                else if (playerTransform != null)
                {
                    playerPos = playerTransform.position;
                    hasPlayerPos = true;
                }

                MercenaryBonusOrb closestOrb = null;
                float closestSqrDist = float.MaxValue;
                if (!isFrozen && hasPlayerPos)
                {
                    float now = Time.time;
                    const float interactRadius = 3.2f;
                    for (int index = 0; index < activeOrbs.Count; index++)
                    {
                        MercenaryBonusOrb orb = activeOrbs[index];
                        if (orb != null && !orb.IsConsumed)
                        {
                            bool inRange;
                            orb.TickVisualAndProximity(now, dt, playerPos, 0f, interactRadius, false, out inRange);
                            if (inRange)
                            {
                                Vector3 diff = orb.transform.position - playerPos;
                                diff.y = 0f;
                                float sqrDist = diff.sqrMagnitude;
                                if (sqrDist < closestSqrDist)
                                {
                                    closestSqrDist = sqrDist;
                                    closestOrb = orb;
                                }
                            }
                        }
                    }

                    if (interactPressed && closestOrb != null)
                    {
                        closestOrb.TriggerCollect();
                        closestOrb = null;
                    }
                }

                if (hudView != null)
                {
                    if (closestOrb != null)
                    {
                        hudView.UpdateOrbInteractPrompt(true, closestOrb.PromptWorldPosition, Camera.main);
                    }
                    else
                    {
                        hudView.UpdateOrbInteractPrompt(false, Vector3.zero, null);
                    }
                }
            }

            if (hudView != null)
            {
                hudView.RenderSnapshot(rulesModel, Time.unscaledDeltaTime);
            }

            if (rulesModel.IsFinished && !resultShown && !finishTransitionStarted)
            {
                finishTransitionStarted = true;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                Debug.Log($"[佣兵结算] 原因={rulesModel.FinishReason} 击杀={rulesModel.TotalKills} 最高连击={rulesModel.MaxComboCount} 用时={elapsedSeconds:F2} 场上无敌人={emptyFieldSeconds:F2} 时间球={collectedTimeOrbs} 球加时={orbSeconds:F1} 击杀加时={killSeconds:F1} 剩余={rulesModel.RemainingSeconds:F1}");
#endif
                finishTransitionRoutine = StartCoroutine(RunFinishTransitionRoutine());
            }
        }

        private void OnDestroy()
        {
            if (finishTransitionRoutine != null)
            {
                StopCoroutine(finishTransitionRoutine);
                finishTransitionRoutine = null;
            }

            UnsubscribeBattlefieldBridge();
            if (battlefieldBridge != null)
            {
                battlefieldBridge.SetMercenaryResultFreeze(false);
                battlefieldBridge.SetMatchFinishSlowMotion(false);
                battlefieldBridge.SetPlayerMayhemVisualState(false, false);
                battlefieldBridge.SetMercenaryBgmState("none");
                battlefieldBridge.DespawnAllMercenaryEnemies();
                battlefieldBridge = null;
            }

            for (int index = 0; index < activeOrbs.Count; index++)
            {
                if (activeOrbs[index] != null)
                {
                    Destroy(activeOrbs[index].gameObject);
                }
            }

            activeOrbs.Clear();

            if (hudView != null)
            {
                Destroy(hudView.gameObject);
                hudView = null;
            }

            if (resultPanel != null)
            {
                Destroy(resultPanel.gameObject);
                resultPanel = null;
            }
        }

        private void SpawnDefaultVillageBonusOrbs()
        {
            IReadOnlyList<MercenaryOrbPlacementSpec> placements = MercenaryStageLayoutCatalog.GetOrbPlacements(
                GameModeLaunchContext.SelectedStageId,
                GameModeLaunchContext.SelectedCharacterId);

            for (int index = 0; index < placements.Count; index++)
            {
                MercenaryOrbPlacementSpec spec = placements[index];
                Vector3 spawnPos;
                Vector3 grounded;
                if (battlefieldBridge != null && battlefieldBridge.TrySnapToWalkableGround(spec.ProbePosition, out grounded))
                {
                    spawnPos = grounded + Vector3.up * MercenaryBonusOrb.HoverHeight;
                }
                else
                {
                    spawnPos = spec.ProbePosition;
                }

                MercenaryBonusOrb orb = MercenaryBonusOrb.Spawn(spawnPos, spec.OrbKind, spec.BonusValue, HandleOrbCollected);
                activeOrbs.Add(orb);
            }
        }

        private void HandleOrbCollected(MercenaryBonusOrb orb)
        {
            if (orb == null)
            {
                return;
            }

            if (orb.OrbKind == MercenaryOrbKind.TimeBonus)
            {
                rulesModel.AddTimeOrbBonus(orb.BonusValue);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                collectedTimeOrbs++;
                orbSeconds += orb.BonusValue;
#endif
                if (hudView != null)
                {
                    hudView.ShowTimeOrbBonus(orb.BonusValue);
                }

                if (battlefieldBridge != null)
                {
                    battlefieldBridge.PlayMercenaryAudioCue("orb_time");
                    battlefieldBridge.PlayMercenaryAudioCue("vo_bonus");
                }
            }
            else
            {
                rulesModel.AddMayhemOrbStock(1);
                if (hudView != null)
                {
                    hudView.ShowMayhemOrbFlash();
                }

                if (battlefieldBridge != null)
                {
                    battlefieldBridge.PlayMercenaryAudioCue("orb_mayhem");
                    battlefieldBridge.PlayMercenaryAudioCue("vo_bonus");
                }
            }
        }

        private IEnumerator RunFinishTransitionRoutine()
        {
            if (battlefieldBridge != null)
            {
                battlefieldBridge.SetMatchFinishSlowMotion(true);
                battlefieldBridge.SetPlayerMayhemVisualState(false, false);
                battlefieldBridge.SetMercenaryBgmState("none");
                battlefieldBridge.PlayMercenaryAudioCue("finish");
                // 中文结束语音为“时间到”，只在倒计时归零时播放。
                if (rulesModel.FinishReason == MercenaryFinishReason.TimeExpired)
                {
                    battlefieldBridge.PlayMercenaryAudioCue("vo_finish");
                }
            }

            if (hudView != null)
            {
                hudView.UpdateOrbInteractPrompt(false, Vector3.zero, null);
                string endTitle;
                if (rulesModel.FinishReason == MercenaryFinishReason.AllEnemiesCleared || rulesModel.TotalKills >= rulesModel.KillGoal)
                {
                    endTitle = "敌人已全灭";
                }
                else if (rulesModel.FinishReason == MercenaryFinishReason.PlayerDied)
                {
                    endTitle = "你已阵亡";
                }
                else
                {
                    endTitle = "时 间 耗 尽";
                }

                hudView.ShowFinishBanner(endTitle);
                if (rulesModel.TimeBonusScore > 0)
                {
                    hudView.ShowScoreBonusLine("剩余时间奖励", rulesModel.TimeBonusScore, new Color(1f, 0.86f, 0.34f, 1f));
                }
            }

            yield return new WaitForSecondsRealtime(1.25f);

            const float fadeDuration = 0.65f;
            float elapsed = 0f;
            while (elapsed < fadeDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                if (hudView != null)
                {
                    hudView.SetTransitionCurtainAlpha(Mathf.Clamp01(elapsed / fadeDuration));
                }

                yield return null;
            }

            if (hudView != null)
            {
                hudView.SetTransitionCurtainAlpha(1f);
            }

            if (battlefieldBridge != null)
            {
                battlefieldBridge.SetMatchFinishSlowMotion(false);
                battlefieldBridge.SetMercenaryResultFreeze(true);
            }

            PresentMatchResult();
            finishTransitionRoutine = null;
        }

        private void PresentMatchResult()
        {
            resultShown = true;
            bool isNewRecord = MercenarySaveStore.SaveBestRecord(
                GameModeLaunchContext.SelectedStageId,
                GameModeLaunchContext.SelectedCharacterId,
                rulesModel.Score,
                rulesModel.MaxComboCount,
                rulesModel.CurrentRank,
                rulesModel.TotalKills);

            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;

            resultPanel = MercenaryResultPanel.ShowResult(
                rulesModel,
                isNewRecord,
                HandleRestartClicked,
                HandleReturnTitleClicked,
                PlayAudioCueFromResultPanel);
        }

        private void PlayAudioCueFromResultPanel(string cueKey)
        {
            if (battlefieldBridge != null)
            {
                battlefieldBridge.PlayMercenaryAudioCue(cueKey);
            }
        }

        private void HandleRestartClicked()
        {
            if (battlefieldBridge != null)
            {
                battlefieldBridge.SetMercenaryResultFreeze(false);
            }

            GameModeLaunchContext.ConfigureForMercenaries(
                GameModeLaunchContext.SelectedCharacterId,
                GameModeLaunchContext.SelectedStageId);
            Scene currentScene = SceneManager.GetActiveScene();
            SceneManager.LoadScene(currentScene.path);
        }

        private void UnsubscribeBattlefieldBridge()
        {
            if (battlefieldBridge != null)
            {
                battlefieldBridge.EnemyKilledDetailed -= HandleBridgeEnemyKilledDetailed;
                battlefieldBridge.EnemyKilled -= HandleBridgeEnemyKilled;
                battlefieldBridge.MayhemChargeEarned -= HandleBridgeMayhemChargeEarned;
                battlefieldBridge.PlayerHealthDepleted -= HandleBridgePlayerHealthDepleted;
                battlefieldBridge.PlayerDied -= HandleBridgePlayerDied;
                battlefieldBridge.EliteEnemySpawned -= HandleBridgeEliteEnemySpawned;
            }
        }

        private void HandleBridgeEliteEnemySpawned(bool isChainsaw)
        {
            if (hudView != null)
            {
                if (isChainsaw)
                {
                    hudView.ShowEliteWarning("电锯村民", "WARNING — 强敌来袭");
                }
                else
                {
                    hudView.ShowEliteWarning("强敌出现", "WARNING — 注意警戒");
                }
            }

            if (battlefieldBridge != null)
            {
                battlefieldBridge.PlayMercenaryAudioCue("elite_warn");
            }
        }

        private void RebuildEnemyRegistrationPools()
        {
            pitchforkOrMeleePool.Clear();
            rangedEnemyPool.Clear();
            che2EnemyPool.Clear();
            che3EnemyPool.Clear();
            if (battlefieldBridge == null || battlefieldBridge.RegisteredDlcEnemies == null)
            {
                return;
            }

            IReadOnlyList<DlcEnemyRegistration> registered = battlefieldBridge.RegisteredDlcEnemies;
            for (int index = 0; index < registered.Count; index++)
            {
                DlcEnemyRegistration item = registered[index];
                if (MatchesEnemyIdKey(item.EnemyId, "plaga_che2"))
                {
                    che2EnemyPool.Add(item);
                }
                else if (MatchesEnemyIdKey(item.EnemyId, "plaga_che3"))
                {
                    che3EnemyPool.Add(item);
                }
                else if (item.IsRanged)
                {
                    rangedEnemyPool.Add(item);
                }
                else
                {
                    pitchforkOrMeleePool.Add(item);
                }
            }
        }

        private static bool MatchesEnemyIdKey(string enemyId, string key)
        {
            if (string.IsNullOrEmpty(enemyId))
            {
                return false;
            }

            return string.Equals(enemyId, "p4_ganado_" + key, StringComparison.OrdinalIgnoreCase)
                || enemyId.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public void TickMercenaryWaveSpawnerForTest(float dt)
        {
            if (rulesModel.IsRunning)
            {
                TickMercenaryWaveSpawner(dt);
            }
        }

        private void TickMercenaryWaveSpawner(float dt)
        {
            if (battlefieldBridge == null || dt <= 0f)
            {
                return;
            }

            int totalAccounted = rulesModel.TotalKills + battlefieldBridge.AliveEnemyCount;
            if (totalAccounted >= rulesModel.KillGoal)
            {
                return;
            }

            int chainsawBurst = rulesModel.QueryPendingChainsawBurstCount(battlefieldBridge.AliveChainsawCount);
            for (int index = 0; index < chainsawBurst; index++)
            {
                if (rulesModel.TotalKills + battlefieldBridge.AliveEnemyCount >= rulesModel.KillGoal)
                {
                    return;
                }

                int chainsawId;
                battlefieldBridge.TrySpawnMercenaryEnemy(string.Empty, false, true, 0f, out chainsawId);
            }

            MercenaryWaveSegment segment = rulesModel.GetCurrentWaveSegment();
            int totalKills = rulesModel.TotalKills;
            spawnTimerSeconds += dt;
            if (spawnTimerSeconds < segment.RespawnIntervalSeconds)
            {
                return;
            }

            spawnTimerSeconds = 0f;
            if (battlefieldBridge.AliveEnemyCount >= segment.TargetActiveCount)
            {
                return;
            }

            bool spawnRanged = rangedEnemyPool.Count > 0
                && battlefieldBridge.AliveRangedCount < segment.MaxConcurrentRanged
                && (spawnCadenceCounter % 3) == 2;

            string chosenAddress = string.Empty;
            bool chosenRanged = false;
            float plagaMutationChance = 0f;
            if (spawnRanged)
            {
                DlcEnemyRegistration entry = rangedEnemyPool[rangedCursor % rangedEnemyPool.Count];
                rangedCursor++;
                chosenAddress = entry.PrefabAddress;
                chosenRanged = true;
            }
            else
            {
                bool selectedMutation = false;
                if (totalKills >= 36 && totalKills <= 60 && che2EnemyPool.Count > 0 && (meleeSelectionCounter % 5) == 4)
                {
                    DlcEnemyRegistration entry = che2EnemyPool[mutationSpawnCounter % che2EnemyPool.Count];
                    mutationSpawnCounter++;
                    chosenAddress = entry.PrefabAddress;
                    selectedMutation = true;
                    plagaMutationChance = segment.PlagaMutationChance;
                }
                else if (totalKills >= 61 && (meleeSelectionCounter % 5) == 4)
                {
                    bool chooseChe2 = che2EnemyPool.Count > 0 && (che3EnemyPool.Count == 0 || (mutationSpawnCounter % 2) == 0);
                    if (chooseChe2)
                    {
                        DlcEnemyRegistration entry = che2EnemyPool[mutationSpawnCounter % che2EnemyPool.Count];
                        mutationSpawnCounter++;
                        chosenAddress = entry.PrefabAddress;
                        selectedMutation = true;
                        plagaMutationChance = segment.PlagaMutationChance;
                    }
                    else if (che3EnemyPool.Count > 0)
                    {
                        DlcEnemyRegistration entry = che3EnemyPool[mutationSpawnCounter % che3EnemyPool.Count];
                        mutationSpawnCounter++;
                        chosenAddress = entry.PrefabAddress;
                        selectedMutation = true;
                        plagaMutationChance = segment.PlagaMutationChance;
                    }
                }

                if (!selectedMutation)
                {
                    bool forcePitchfork = !pitchforkSpawned && pitchforkOrMeleePool.Count > 0;
                    bool chooseDlcMelee = (meleeSelectionCounter % 3) == 1;
                    if (forcePitchfork)
                    {
                        int pitchforkIndex = -1;
                        for (int index = 0; index < pitchforkOrMeleePool.Count; index++)
                        {
                            if (MatchesEnemyIdKey(pitchforkOrMeleePool[index].EnemyId, "pitchfork"))
                            {
                                pitchforkIndex = index;
                                break;
                            }
                        }

                        if (pitchforkIndex >= 0)
                        {
                            chosenAddress = pitchforkOrMeleePool[pitchforkIndex].PrefabAddress;
                            meleeCursor = (pitchforkIndex + 1) % pitchforkOrMeleePool.Count;
                            pitchforkSpawned = true;
                        }
                        else if (pitchforkOrMeleePool.Count > 0)
                        {
                            DlcEnemyRegistration entry = pitchforkOrMeleePool[meleeCursor % pitchforkOrMeleePool.Count];
                            meleeCursor++;
                            chosenAddress = entry.PrefabAddress;
                            pitchforkSpawned = true;
                        }
                    }
                    else if (chooseDlcMelee && pitchforkOrMeleePool.Count > 0)
                    {
                        DlcEnemyRegistration entry = pitchforkOrMeleePool[meleeCursor % pitchforkOrMeleePool.Count];
                        meleeCursor++;
                        chosenAddress = entry.PrefabAddress;
                    }

                    if (totalKills >= 36)
                    {
                        plagaMutationChance = segment.PlagaMutationChance;
                    }
                }

                meleeSelectionCounter++;
            }

            spawnCadenceCounter++;
            int spawnedId;
            battlefieldBridge.TrySpawnMercenaryEnemy(chosenAddress, chosenRanged, false, plagaMutationChance, out spawnedId);
        }

        private void HandleBridgeEnemyKilledDetailed(
            int enemyIdentity,
            int killMethodCode,
            int weaponCategoryCode,
            bool isEliteOrChainsaw)
        {
            MercenaryKillMethod method = MercenaryKillMethod.Standard;
            if (killMethodCode >= 0 && killMethodCode <= 4)
            {
                method = (MercenaryKillMethod)killMethodCode;
            }

            NotifyEnemyKilled(enemyIdentity, method, weaponCategoryCode, isEliteOrChainsaw);
        }

        private void HandleBridgeMayhemChargeEarned(float chargeAmount)
        {
            if (chargeAmount <= 0f)
            {
                return;
            }

            bool wasActive = rulesModel.IsMayhemActive;
            rulesModel.AddExternalMayhemCharge(chargeAmount);
            if (!wasActive && hudView != null)
            {
                hudView.PulseMayhemChargeGain();
            }
        }

        private void HandleBridgeEnemyKilled(int enemyIdentity, int killMethodCode, bool isEliteOrChainsaw)
        {
            MercenaryKillMethod method = MercenaryKillMethod.Standard;
            if (killMethodCode >= 0 && killMethodCode <= 4)
            {
                method = (MercenaryKillMethod)killMethodCode;
            }

            NotifyEnemyKilled(enemyIdentity, method, 0, isEliteOrChainsaw);
        }

        private void HandleBridgePlayerDied()
        {
            NotifyPlayerDied();
        }

        private void HandleReturnTitleClicked()
        {
            if (battlefieldBridge != null)
            {
                battlefieldBridge.SetMercenaryResultFreeze(false);
            }

            GameModeLaunchContext.ConfigureForStory();
            SceneManager.LoadScene("Assets/Scenes/TitleScreen.unity");
        }
    }
}

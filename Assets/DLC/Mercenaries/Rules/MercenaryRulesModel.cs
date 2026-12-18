using System;
using System.Collections.Generic;

namespace DlcMercenaries
{
    /// <summary>佣兵模式结算评级（对齐 RE4R 佣兵：B / A / S / S+ / S++）。</summary>
    public enum MercenaryRank
    {
        None = 0,
        B = 1,
        A = 2,
        S = 3,
        SPlus = 4,
        SPlusPlus = 5
    }

    /// <summary>佣兵击杀方式，用于决定加时秒数与基础得分加成。</summary>
    public enum MercenaryKillMethod
    {
        Standard = 0,
        Headshot = 1,
        MeleeOrExecution = 2,
        KnifeParry = 3,
        ExplosiveOrFlash = 4
    }

    /// <summary>佣兵单局结束原因。</summary>
    public enum MercenaryFinishReason
    {
        None = 0,
        AllEnemiesCleared = 1,
        TimeExpired = 2,
        PlayerDied = 3
    }

    /// <summary>5 段式 100 击杀动态水位波次配置项（支持热更配置覆盖）。</summary>
    public readonly struct MercenaryWaveSegment
    {
        public readonly int MinKillInclusive;
        public readonly int MaxKillInclusive;
        public readonly int TargetActiveCount;
        public readonly int MaxConcurrentRanged;
        public readonly int MaxConcurrentChainsaw;
        public readonly float PlagaMutationChance;
        public readonly float RespawnIntervalSeconds;

        public MercenaryWaveSegment(
            int minKillInclusive,
            int maxKillInclusive,
            int targetActiveCount,
            int maxConcurrentRanged,
            int maxConcurrentChainsaw,
            float plagaMutationChance,
            float respawnIntervalSeconds)
        {
            MinKillInclusive = minKillInclusive;
            MaxKillInclusive = maxKillInclusive;
            TargetActiveCount = targetActiveCount;
            MaxConcurrentRanged = maxConcurrentRanged;
            MaxConcurrentChainsaw = maxConcurrentChainsaw;
            PlagaMutationChance = plagaMutationChance;
            RespawnIntervalSeconds = respawnIntervalSeconds;
        }
    }

    /// <summary>单次击杀结算回执，供 HUD 飘字与音效系统消费。</summary>
    public readonly struct MercenaryKillReward
    {
        public readonly int PointsAwarded;
        public readonly float TimeBonusSeconds;
        public readonly int NewComboCount;
        public readonly float MayhemChargeAdded;
        public readonly bool TriggeredFullClear;

        public MercenaryKillReward(
            int pointsAwarded,
            float timeBonusSeconds,
            int newComboCount,
            float mayhemChargeAdded,
            bool triggeredFullClear)
        {
            PointsAwarded = pointsAwarded;
            TimeBonusSeconds = timeBonusSeconds;
            NewComboCount = newComboCount;
            MayhemChargeAdded = mayhemChargeAdded;
            TriggeredFullClear = triggeredFullClear;
        }
    }

    /// <summary>
    /// 佣兵模式纯 C# 规则模型（与第一章 MissionRulesModel 完全并行解耦，零 Unity 场景依赖）：
    /// 独占倒计时、击杀/时间球加时、连击计数与递增衰减窗、2 格黄钻狂攻储备与消耗、100 击杀全灭、
    /// 5 段式动态水位波次调度及 B~S++ 评级结算。
    /// </summary>
    public sealed class MercenaryRulesModel
    {
        public const int DefaultKillGoal = 100;
        public const float DefaultInitialSeconds = 120f;
        public const float DefaultComboWindowSeconds = 14.5f;
        public const float DefaultMayhemDurationSeconds = 18f;
        public const int MaxMayhemStocks = 2;
        public const int DefaultFullClearBonusPoints = 35000;
        public const int DefaultRemainingSecondPoints = 1000;

        private readonly List<MercenaryWaveSegment> waveSegments = new List<MercenaryWaveSegment>();
        private readonly HashSet<int> recordedKillIdentities = new HashSet<int>();

        private int killGoal;
        private int totalKills;
        private int score;
        private int baseGameScore;
        private int timeBonusScore;
        private int comboCount;
        private int maxComboCount;
        private float comboWindowDuration;
        private float comboTimerRemaining;
        private float remainingSeconds;
        private int mayhemStockCount;
        private float mayhemBarProgress;
        private float mayhemActiveRemaining;
        private float mayhemDuration;
        private bool isRunning;
        private bool isFinished;
        private MercenaryFinishReason finishReason;
        private bool chainsawWaveOneTriggered;
        private bool chainsawWaveTwoTriggered;
        private bool chainsawWaveThreeTriggered;

        public int KillGoal
        {
            get
            {
                return killGoal;
            }
        }

        public int TotalKills
        {
            get
            {
                return totalKills;
            }
        }

        public int RemainingKillsToGoal
        {
            get
            {
                int remaining = killGoal - totalKills;
                if (remaining < 0)
                {
                    return 0;
                }

                return remaining;
            }
        }

        public int Score
        {
            get
            {
                return score;
            }
        }

        public int BaseGameScore
        {
            get
            {
                if (isFinished)
                {
                    return baseGameScore;
                }

                return score;
            }
        }

        public int TimeBonusScore
        {
            get
            {
                return timeBonusScore;
            }
        }

        public int ComboCount
        {
            get
            {
                return comboCount;
            }
        }

        public int MaxComboCount
        {
            get
            {
                return maxComboCount;
            }
        }

        public float ComboTimerRemaining
        {
            get
            {
                return comboTimerRemaining;
            }
        }

        public float ComboTimerNormalized
        {
            get
            {
                if (comboCount <= 0 || comboWindowDuration <= 0.001f)
                {
                    return 0f;
                }

                float ratio = comboTimerRemaining / comboWindowDuration;
                if (ratio < 0f)
                {
                    return 0f;
                }

                if (ratio > 1f)
                {
                    return 1f;
                }

                return ratio;
            }
        }

        public float RemainingSeconds
        {
            get
            {
                return remainingSeconds;
            }
        }

        public int MayhemStockCount
        {
            get
            {
                return mayhemStockCount;
            }
        }

        public float MayhemBarProgress
        {
            get
            {
                return mayhemBarProgress;
            }
        }

        public float MayhemCharge
        {
            get
            {
                if (mayhemStockCount >= MaxMayhemStocks)
                {
                    return 1f;
                }

                return mayhemBarProgress;
            }
        }

        public bool IsMayhemActive
        {
            get
            {
                return mayhemActiveRemaining > 0f;
            }
        }

        public bool CanActivateMayhem
        {
            get
            {
                return isRunning && !isFinished && !IsMayhemActive && mayhemStockCount >= 1;
            }
        }

        public float ActiveBonusMultiplier
        {
            get
            {
                if (IsMayhemActive)
                {
                    return 1.25f;
                }

                if (comboCount >= 10)
                {
                    return 1.10f;
                }

                return 1.0f;
            }
        }

        public float MayhemActiveNormalized
        {
            get
            {
                if (!IsMayhemActive || mayhemDuration <= 0.001f)
                {
                    return 0f;
                }

                float ratio = mayhemActiveRemaining / mayhemDuration;
                if (ratio < 0f)
                {
                    return 0f;
                }

                if (ratio > 1f)
                {
                    return 1f;
                }

                return ratio;
            }
        }

        public bool IsRunning
        {
            get
            {
                return isRunning;
            }
        }

        public bool IsFinished
        {
            get
            {
                return isFinished;
            }
        }

        public MercenaryFinishReason FinishReason
        {
            get
            {
                return finishReason;
            }
        }

        public MercenaryRank CurrentRank
        {
            get
            {
                return EvaluateRank(score);
            }
        }

        public MercenaryRulesModel()
        {
            ResetDefaultWaveSegments();
            Initialize(DefaultKillGoal, DefaultInitialSeconds, DefaultComboWindowSeconds, DefaultMayhemDurationSeconds);
        }

        public void Initialize(int targetKillGoal, float initialSeconds, float comboWindowSeconds, float mayhemDurationSeconds)
        {
            if (targetKillGoal > 0)
            {
                killGoal = targetKillGoal;
            }
            else
            {
                killGoal = DefaultKillGoal;
            }

            if (initialSeconds > 0f)
            {
                remainingSeconds = initialSeconds;
            }
            else
            {
                remainingSeconds = DefaultInitialSeconds;
            }

            if (comboWindowSeconds > 0f)
            {
                comboWindowDuration = comboWindowSeconds;
            }
            else
            {
                comboWindowDuration = DefaultComboWindowSeconds;
            }

            if (mayhemDurationSeconds > 0f)
            {
                mayhemDuration = mayhemDurationSeconds;
            }
            else
            {
                mayhemDuration = DefaultMayhemDurationSeconds;
            }

            recordedKillIdentities.Clear();
            totalKills = 0;
            score = 0;
            baseGameScore = 0;
            timeBonusScore = 0;
            comboCount = 0;
            maxComboCount = 0;
            comboTimerRemaining = 0f;
            mayhemStockCount = 0;
            mayhemBarProgress = 0f;
            mayhemActiveRemaining = 0f;
            isRunning = false;
            isFinished = false;
            finishReason = MercenaryFinishReason.None;
            chainsawWaveOneTriggered = false;
            chainsawWaveTwoTriggered = false;
            chainsawWaveThreeTriggered = false;
        }

        public void SetWaveSegments(IReadOnlyList<MercenaryWaveSegment> customSegments)
        {
            waveSegments.Clear();
            if (customSegments != null && customSegments.Count > 0)
            {
                for (int index = 0; index < customSegments.Count; index++)
                {
                    waveSegments.Add(customSegments[index]);
                }
            }
            else
            {
                ResetDefaultWaveSegments();
            }
        }

        public void StartMatch()
        {
            if (isFinished)
            {
                return;
            }

            isRunning = true;
        }

        public void Tick(float deltaTime, bool isTimerFrozen)
        {
            if (!isRunning || isFinished || isTimerFrozen || deltaTime <= 0f)
            {
                return;
            }

            remainingSeconds -= deltaTime;
            if (remainingSeconds <= 0f)
            {
                remainingSeconds = 0f;
                FlushComboBonusAndReset();
                baseGameScore = score;
                timeBonusScore = 0;
                CompleteMatch(MercenaryFinishReason.TimeExpired);
                return;
            }

            if (comboCount > 0)
            {
                comboTimerRemaining -= deltaTime;
                if (comboTimerRemaining <= 0f)
                {
                    FlushComboBonusAndReset();
                }
            }

            if (mayhemActiveRemaining > 0f)
            {
                mayhemActiveRemaining -= deltaTime;
                if (mayhemActiveRemaining < 0f)
                {
                    mayhemActiveRemaining = 0f;
                }
            }

            if (!IsMayhemActive && mayhemStockCount < MaxMayhemStocks)
            {
                AddMayhemCharge(deltaTime * 0.008f);
            }
        }

        public bool TryRecordEnemyKill(int enemyIdentity, MercenaryKillMethod killMethod, bool isEliteOrChainsaw, out MercenaryKillReward reward)
        {
            return TryRecordEnemyKill(enemyIdentity, killMethod, 0, isEliteOrChainsaw, out reward);
        }

        public bool TryRecordEnemyKill(int enemyIdentity, MercenaryKillMethod killMethod, int weaponCategoryCode, bool isEliteOrChainsaw, out MercenaryKillReward reward)
        {
            reward = default(MercenaryKillReward);
            if (!isRunning || isFinished)
            {
                return false;
            }

            if (!recordedKillIdentities.Add(enemyIdentity))
            {
                return false;
            }

            totalKills++;
            comboCount++;
            if (comboCount > maxComboCount)
            {
                maxComboCount = comboCount;
            }

            comboWindowDuration = ResolveComboWindowForCount(comboCount);
            comboTimerRemaining = comboWindowDuration;

            int basePoints = ResolveBaseKillPoints(killMethod, weaponCategoryCode, isEliteOrChainsaw);
            float timeBonus = ResolveKillTimeBonus(killMethod, weaponCategoryCode, isEliteOrChainsaw, IsMayhemActive);
            if (timeBonus > 0f)
            {
                remainingSeconds += timeBonus;
            }

            float multiplier = ResolveComboMultiplier(comboCount);
            if (IsMayhemActive)
            {
                if (killMethod == MercenaryKillMethod.Headshot)
                {
                    multiplier *= 2.2f;
                }
                else
                {
                    multiplier *= 1.8f;
                }
            }

            int awardedPoints = (int)Math.Round(basePoints * multiplier);
            score += awardedPoints;
            if (isEliteOrChainsaw)
            {
                score += 8000;
            }

            float chargeAdded = 0f;
            if (!IsMayhemActive)
            {
                if (isEliteOrChainsaw)
                {
                    chargeAdded = 0.28f;
                }
                else if (killMethod == MercenaryKillMethod.KnifeParry || killMethod == MercenaryKillMethod.MeleeOrExecution)
                {
                    chargeAdded = 0.14f;
                }
                else if (killMethod == MercenaryKillMethod.Headshot)
                {
                    chargeAdded = 0.11f;
                }
                else
                {
                    chargeAdded = 0.08f;
                }

                AddMayhemCharge(chargeAdded);
            }

            bool fullClear = false;
            if (totalKills >= killGoal)
            {
                fullClear = true;
                FlushComboBonusAndReset();
                score += DefaultFullClearBonusPoints;
                baseGameScore = score;
                timeBonusScore = (int)Math.Round(remainingSeconds * DefaultRemainingSecondPoints);
                score += timeBonusScore;
                CompleteMatch(MercenaryFinishReason.AllEnemiesCleared);
            }

            reward = new MercenaryKillReward(awardedPoints, timeBonus, comboCount, chargeAdded, fullClear);
            return true;
        }

        public void AddTimeOrbBonus(float bonusSeconds)
        {
            if (!isRunning || isFinished || bonusSeconds <= 0f)
            {
                return;
            }

            remainingSeconds += bonusSeconds;
        }

        public void AddMayhemCharge(float amount)
        {
            if (!isRunning || isFinished || amount <= 0f)
            {
                return;
            }

            if (mayhemStockCount >= MaxMayhemStocks)
            {
                mayhemBarProgress = 1f;
                return;
            }

            mayhemBarProgress += amount;
            while (mayhemBarProgress >= 1f && mayhemStockCount < MaxMayhemStocks)
            {
                mayhemStockCount++;
                mayhemBarProgress -= 1f;
            }

            if (mayhemStockCount >= MaxMayhemStocks)
            {
                mayhemBarProgress = 1f;
            }
        }

        public void AddExternalMayhemCharge(float amount)
        {
            if (!isRunning || isFinished || IsMayhemActive || amount <= 0f)
            {
                return;
            }

            AddMayhemCharge(amount);
        }

        public bool AddMayhemOrbStock(int stocks = 1)
        {
            if (!isRunning || isFinished || stocks <= 0)
            {
                return false;
            }

            int previous = mayhemStockCount;
            mayhemStockCount += stocks;
            if (mayhemStockCount > MaxMayhemStocks)
            {
                mayhemStockCount = MaxMayhemStocks;
                mayhemBarProgress = 1f;
            }

            return mayhemStockCount > previous;
        }

        public bool TryActivateMayhem()
        {
            if (!CanActivateMayhem)
            {
                return false;
            }

            mayhemStockCount--;
            if (mayhemStockCount < MaxMayhemStocks && mayhemBarProgress >= 1f)
            {
                mayhemBarProgress = 0f;
            }

            mayhemActiveRemaining = mayhemDuration;
            if (comboCount > 0)
            {
                comboWindowDuration = ResolveComboWindowForCount(comboCount);
                comboTimerRemaining = comboWindowDuration;
            }

            return true;
        }

        public void RecordPlayerDeath()
        {
            if (isFinished)
            {
                return;
            }

            FlushComboBonusAndReset();
            baseGameScore = score;
            timeBonusScore = 0;
            CompleteMatch(MercenaryFinishReason.PlayerDied);
        }

        public MercenaryWaveSegment GetCurrentWaveSegment()
        {
            for (int index = 0; index < waveSegments.Count; index++)
            {
                MercenaryWaveSegment segment = waveSegments[index];
                if (totalKills >= segment.MinKillInclusive && totalKills <= segment.MaxKillInclusive)
                {
                    return segment;
                }
            }

            return waveSegments[waveSegments.Count - 1];
        }

        public int QueryPendingChainsawBurstCount(int currentAliveChainsaws)
        {
            if (!isRunning || isFinished)
            {
                return 0;
            }

            MercenaryWaveSegment segment = GetCurrentWaveSegment();
            int allowedToAdd = segment.MaxConcurrentChainsaw - currentAliveChainsaws;
            if (allowedToAdd <= 0)
            {
                return 0;
            }

            if (!chainsawWaveOneTriggered && totalKills >= 25)
            {
                chainsawWaveOneTriggered = true;
                return Math.Min(1, allowedToAdd);
            }

            if (!chainsawWaveTwoTriggered && totalKills >= 55)
            {
                chainsawWaveTwoTriggered = true;
                return Math.Min(2, allowedToAdd);
            }

            if (!chainsawWaveThreeTriggered && totalKills >= 85)
            {
                chainsawWaveThreeTriggered = true;
                return Math.Min(3, allowedToAdd);
            }

            return 0;
        }

        public static MercenaryRank EvaluateRank(int totalScore)
        {
            if (totalScore >= 340000)
            {
                return MercenaryRank.SPlusPlus;
            }

            if (totalScore >= 210000)
            {
                return MercenaryRank.SPlus;
            }

            if (totalScore >= 135000)
            {
                return MercenaryRank.S;
            }

            if (totalScore >= 65000)
            {
                return MercenaryRank.A;
            }

            return MercenaryRank.B;
        }

        public static string FormatRankLabel(MercenaryRank rank)
        {
            if (rank == MercenaryRank.SPlusPlus)
            {
                return "S++";
            }

            if (rank == MercenaryRank.SPlus)
            {
                return "S+";
            }

            if (rank == MercenaryRank.S)
            {
                return "S";
            }

            if (rank == MercenaryRank.A)
            {
                return "A";
            }

            if (rank == MercenaryRank.B)
            {
                return "B";
            }

            return "-";
        }

        private void FlushComboBonusAndReset()
        {
            if (comboCount >= 5)
            {
                score += comboCount * comboCount * 20;
            }

            comboCount = 0;
            comboTimerRemaining = 0f;
        }

        private void CompleteMatch(MercenaryFinishReason reason)
        {
            isRunning = false;
            isFinished = true;
            finishReason = reason;
        }

        private static int ResolveBaseKillPoints(MercenaryKillMethod killMethod, int weaponCategoryCode, bool isEliteOrChainsaw)
        {
            if (isEliteOrChainsaw)
            {
                return 3000;
            }

            int basePoints;
            if (weaponCategoryCode == 3 || killMethod == MercenaryKillMethod.MeleeOrExecution || killMethod == MercenaryKillMethod.KnifeParry)
            {
                basePoints = 750;
            }
            else if (weaponCategoryCode == 2)
            {
                basePoints = 700;
            }
            else if (weaponCategoryCode == 1)
            {
                basePoints = 650;
            }
            else if (weaponCategoryCode == 4 || killMethod == MercenaryKillMethod.ExplosiveOrFlash)
            {
                basePoints = 600;
            }
            else
            {
                basePoints = 500;
            }

            if (killMethod == MercenaryKillMethod.Headshot)
            {
                basePoints += 250;
            }

            return basePoints;
        }

        private static float ResolveKillTimeBonus(MercenaryKillMethod killMethod, int weaponCategoryCode, bool isEliteOrChainsaw, bool isMayhemActive)
        {
            if (isEliteOrChainsaw)
            {
                return 10f;
            }

            float bonus = 0f;
            if (killMethod == MercenaryKillMethod.MeleeOrExecution)
            {
                bonus = 5f;
            }
            else if (killMethod == MercenaryKillMethod.KnifeParry)
            {
                bonus = 4f;
            }
            else if (killMethod == MercenaryKillMethod.Headshot)
            {
                // 与计分共用开火武器类别，霰弹枪为 1，步枪为 2。
                if (weaponCategoryCode == 1)
                {
                    bonus = 5f;
                }
                else if (weaponCategoryCode == 2)
                {
                    bonus = 8f;
                }
                else
                {
                    bonus = 7f;
                }
            }
            else if (killMethod == MercenaryKillMethod.ExplosiveOrFlash)
            {
                bonus = 1f;
            }

            if (isMayhemActive)
            {
                if (killMethod == MercenaryKillMethod.Headshot || bonus < 2f)
                {
                    bonus += 2f;
                }
            }

            return bonus;
        }

        private float ResolveComboWindowForCount(int currentCombo)
        {
            if (currentCombo >= 75)
            {
                return 6.8f;
            }

            if (currentCombo >= 50)
            {
                return 8.0f;
            }

            if (currentCombo >= 25)
            {
                return 9.5f;
            }

            if (currentCombo >= 10)
            {
                return 12.0f;
            }

            return DefaultComboWindowSeconds;
        }

        private static float ResolveComboMultiplier(int currentCombo)
        {
            if (currentCombo >= 75)
            {
                return 3.0f;
            }

            if (currentCombo >= 35)
            {
                return 2.5f;
            }

            if (currentCombo >= 15)
            {
                return 2.0f;
            }

            if (currentCombo >= 8)
            {
                return 1.5f;
            }

            return 1.0f;
        }

        private void ResetDefaultWaveSegments()
        {
            waveSegments.Clear();
            waveSegments.Add(new MercenaryWaveSegment(0, 15, 10, 1, 0, 0f, 1.8f));
            waveSegments.Add(new MercenaryWaveSegment(16, 35, 12, 2, 1, 0f, 1.6f));
            waveSegments.Add(new MercenaryWaveSegment(36, 60, 13, 2, 2, 0.18f, 1.5f));
            waveSegments.Add(new MercenaryWaveSegment(61, 82, 14, 3, 2, 0.28f, 1.35f));
            waveSegments.Add(new MercenaryWaveSegment(83, 100, 15, 3, 3, 0.33f, 1.2f));
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DlcMercenaries
{
    /// <summary>单张地图单个角色的佣兵战绩记录（独立 JSON 持久化，不污染主线存档）。</summary>
    [Serializable]
    public sealed class MercenaryRecordEntry
    {
        public string stageId = string.Empty;
        public string characterId = string.Empty;
        public int bestScore;
        public int bestCombo;
        public int bestRankValue;
        public int bestKills;
    }

    [Serializable]
    public sealed class MercenarySaveFileData
    {
        public List<MercenaryRecordEntry> records = new List<MercenaryRecordEntry>();
    }

    /// <summary>佣兵模式独立战绩读写服务。</summary>
    public static class MercenarySaveStore
    {
        private const string FileName = "mercenaries_records.json";

        public static string GetSaveFilePath()
        {
            return Path.Combine(Application.persistentDataPath, FileName);
        }

        public static MercenarySaveFileData LoadAll()
        {
            return LoadFromPath(GetSaveFilePath());
        }

        public static MercenarySaveFileData LoadFromPath(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return new MercenarySaveFileData();
            }

            try
            {
                string json = File.ReadAllText(filePath);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new MercenarySaveFileData();
                }

                MercenarySaveFileData data = JsonUtility.FromJson<MercenarySaveFileData>(json);
                if (data == null)
                {
                    return new MercenarySaveFileData();
                }

                if (data.records == null)
                {
                    data.records = new List<MercenaryRecordEntry>();
                }

                return data;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[MercenarySaveStore] 读取佣兵战绩失败，回退空记录: " + ex.Message);
                return new MercenarySaveFileData();
            }
        }

        public static MercenaryRecordEntry GetRecord(string stageId, string characterId, string customPath = null)
        {
            string targetPath;
            if (!string.IsNullOrWhiteSpace(customPath))
            {
                targetPath = customPath;
            }
            else
            {
                targetPath = GetSaveFilePath();
            }

            MercenarySaveFileData data = LoadFromPath(targetPath);
            for (int index = 0; index < data.records.Count; index++)
            {
                MercenaryRecordEntry entry = data.records[index];
                if (string.Equals(entry.stageId, stageId, StringComparison.Ordinal)
                    && string.Equals(entry.characterId, characterId, StringComparison.Ordinal))
                {
                    return entry;
                }
            }

            return null;
        }

        public static bool SaveBestRecord(
            string stageId,
            string characterId,
            int score,
            int maxCombo,
            MercenaryRank rank,
            int kills,
            string customPath = null)
        {
            string targetPath;
            if (!string.IsNullOrWhiteSpace(customPath))
            {
                targetPath = customPath;
            }
            else
            {
                targetPath = GetSaveFilePath();
            }

            MercenarySaveFileData data = LoadFromPath(targetPath);
            MercenaryRecordEntry target = null;
            for (int index = 0; index < data.records.Count; index++)
            {
                MercenaryRecordEntry candidate = data.records[index];
                if (string.Equals(candidate.stageId, stageId, StringComparison.Ordinal)
                    && string.Equals(candidate.characterId, characterId, StringComparison.Ordinal))
                {
                    target = candidate;
                    break;
                }
            }

            bool isNewRecord = false;
            if (target == null)
            {
                target = new MercenaryRecordEntry();
                target.stageId = stageId;
                target.characterId = characterId;
                target.bestScore = score;
                target.bestCombo = maxCombo;
                target.bestRankValue = (int)rank;
                target.bestKills = kills;
                data.records.Add(target);
                isNewRecord = true;
            }
            else
            {
                if (score > target.bestScore)
                {
                    target.bestScore = score;
                    isNewRecord = true;
                }

                if (maxCombo > target.bestCombo)
                {
                    target.bestCombo = maxCombo;
                }

                if ((int)rank > target.bestRankValue)
                {
                    target.bestRankValue = (int)rank;
                }

                if (kills > target.bestKills)
                {
                    target.bestKills = kills;
                }
            }

            string dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string outputJson = JsonUtility.ToJson(data, true);
            File.WriteAllText(targetPath, outputJson);
            return isNewRecord;
        }
    }
}

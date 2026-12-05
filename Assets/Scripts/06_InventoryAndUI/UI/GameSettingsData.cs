using UnityEngine;

/// <summary>设置数据的持久化入口；沿用原键，不保存第二份运行时副本。</summary>
[UnityEngine.Scripting.APIUpdating.MovedFrom(true, "", "Assembly-CSharp", "设置数据")]
public static class GameSettingsData
{
    public static bool Exists(string key) => PlayerPrefs.HasKey(key);
    public static int ReadInteger(string key, int defaultValue = 0) => PlayerPrefs.GetInt(key, defaultValue);
    public static float ReadSmallCount(string key, float defaultValue = 0) => PlayerPrefs.GetFloat(key, defaultValue);
    public static string ReadText(string key, string defaultValue = "") => PlayerPrefs.GetString(key, defaultValue);
    public static void WriteInteger(string key, int value) => PlayerPrefs.SetInt(key, value);
    public static void WriteSmallCount(string key, float value) => PlayerPrefs.SetFloat(key, value);
    public static void WriteText(string key, string value) => PlayerPrefs.SetString(key, value);
    public static void SaveValue() => PlayerPrefs.Save();
}

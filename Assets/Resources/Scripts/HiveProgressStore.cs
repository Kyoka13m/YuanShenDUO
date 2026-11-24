using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

[Serializable]
public sealed class HiveVictory
{
    public string id;
    public long utcSeconds;
    public int durationSeconds;
    public int previousLevel;
    public long previousExperience;
    public long experienceGained;
    public HiveTrialMarks marks;
}

public sealed class HiveProgressStore
{
    private const int CurrentVersion = 2;

    [Serializable]
    private sealed class SaveData
    {
        public int version;
        public int level;
        public long experience;
        public List<HiveVictory> guardianDefeats;
        public HiveTrialMarks records;

        public static SaveData NewGame() => new SaveData
        {
            version = CurrentVersion, level = 1, guardianDefeats = new List<HiveVictory>()
        };

        public void Apply(HiveRoundResult result)
        {
            HiveVictory win = result.Victory;
            if (win != null && guardianDefeats.Exists(record => record.id == win.id)) return;
            result.PreviousBests = records;
            records.Include(result.Marks);
            if (win == null) return;
            win.previousLevel = level;
            win.previousExperience = experience;
            win.experienceGained = HiveGrowth.BossExperience(level);
            experience += win.experienceGained;
            while (experience >= HiveGrowth.RequiredExperience(level))
            {
                experience -= HiveGrowth.RequiredExperience(level);
                level++;
            }
            guardianDefeats.Add(win);
        }
    }

    private static HiveProgressStore current;
    public static HiveProgressStore Current => current ?? (current = new HiveProgressStore(
        Path.Combine(Application.persistentDataPath, "hive-progress.json")));

    private readonly string path;
    private readonly List<HiveRoundResult> pending = new List<HiveRoundResult>();
    private SaveData data;

    public int Level => data.level;
    public long Experience => data.experience;
    public int GuardianKills => data.guardianDefeats.Count;
    public HiveTrialMarks Records => data.records;
    public bool HasPendingChanges => pending.Count != 0;
    public bool HasPendingWins => pending.Exists(result => result.Victory != null);
    public int? FastestClearSeconds
    {
        get
        {
            if (GuardianKills == 0) return null;
            int best = int.MaxValue;
            foreach (HiveVictory win in data.guardianDefeats) best = Math.Min(best, win.durationSeconds);
            return best;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession() => current = null;

    public HiveProgressStore(string filePath)
    {
        path = filePath;
        try { data = ReadLatest(out _); }
        catch (Exception error) when (IsStorageError(error))
        {
            data = SaveData.NewGame();
            Debug.LogWarning("读取蜂巢试炼存档失败：" + error.Message);
        }
    }

    public HiveVictory RecordVictory(int durationSeconds) => RecordRound(true, durationSeconds, default).Victory;

    public HiveRoundResult RecordRound(bool victory, int durationSeconds, HiveTrialMarks marks)
    {
        var win = victory ? new HiveVictory
        {
            id = Guid.NewGuid().ToString("N"),
            utcSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            durationSeconds = Math.Max(0, durationSeconds),
            marks = marks
        } : null;
        var result = new HiveRoundResult(win, marks, data.records);
        if (!victory && !marks.AddsTo(data.records)) return result;
        pending.Add(result);
        if (!Flush()) data.Apply(result);
        return result;
    }

    public bool Flush()
    {
        if (!HasPendingChanges) return true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            // Two open copies of the game may finish a trial in either order.
            using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                SaveData disk = ReadLatest(out bool primaryValid);
                foreach (HiveRoundResult result in pending) disk.Apply(result);
                using (var stream = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(disk, true));
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path))
                {
                    // Preserve the healthy backup when recovering a damaged primary.
                    File.Replace(path + ".tmp", path, primaryValid ? path + ".bak" : path + ".damaged");
                }
                else File.Move(path + ".tmp", path);
                if (!File.Exists(path + ".bak")) File.Copy(path, path + ".bak");
                data = disk;
                pending.Clear();
                return true;
            }
        }
        catch (Exception error) when (IsStorageError(error))
        {
            Debug.LogWarning("本场试炼记录暂存于内存：" + error.Message);
            return false;
        }
    }

    private SaveData ReadLatest(out bool primaryValid)
    {
        SaveData primary = Read(path);
        primaryValid = primary != null;
        return primary ?? Read(path + ".bak") ?? SaveData.NewGame();
    }

    private static SaveData Read(string file)
    {
        string json;
        try { json = File.ReadAllText(file); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        SaveData save;
        try { save = JsonUtility.FromJson<SaveData>(json); }
        catch (ArgumentException) { return null; }
        if (save != null && save.version > CurrentVersion)
            throw new NotSupportedException("存档版本比当前游戏更新。");
        if (save == null || save.version < 1 || save.guardianDefeats == null || !save.records.IsValid ||
            save.level < 1 || save.level - 1 != save.guardianDefeats.Count ||
            save.experience < 0 || save.experience >= HiveGrowth.RequiredExperience(save.level)) return null;

        // A truncated or partially deserialized ledger must fall back to the backup.
        var ids = new HashSet<string>();
        long carried = 0;
        for (int i = 0; i < save.guardianDefeats.Count; i++)
        {
            HiveVictory win = save.guardianDefeats[i];
            if (win == null || string.IsNullOrEmpty(win.id) || !ids.Add(win.id) || win.utcSeconds <= 0 ||
                win.durationSeconds < 0 || win.previousLevel != i + 1 || win.previousExperience != carried ||
                win.experienceGained != HiveGrowth.BossExperience(i + 1) ||
                !win.marks.IsValid || win.marks.AddsTo(save.records)) return null;
            carried += win.experienceGained - HiveGrowth.RequiredExperience(i + 1);
        }
        if (save.experience != carried) return null;
        save.version = CurrentVersion;
        return save;
    }

    private static bool IsStorageError(Exception error) =>
        error is IOException || error is UnauthorizedAccessException || error is NotSupportedException ||
        error is System.Security.SecurityException;
}

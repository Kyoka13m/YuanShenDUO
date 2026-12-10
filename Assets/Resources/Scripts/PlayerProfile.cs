using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

// 玩家画像层（创新实践 · 第 3 周补齐的建模层）。
// 数据源：PlayerBehaviorTracker 的实时统计 + Player 攻击时序 + index.json 历史对局。
// 输出：四类风格（进攻/防守/翻滚依赖/贪刀）与量化指标，供 AdaptiveAI 做动态适配。
// 每局结束把画像写入 BehaviorLogs/profile.json，作为下一局的先验。
// 独立模块：若后续接入专门的画像模块，替换本组件即可，AdaptiveAI 只读 Snapshot。
[DefaultExecutionOrder(-30)]
public sealed class PlayerProfile : MonoBehaviour
{
    public enum PlayStyle { Balanced, Aggressive, Defensive, RollDependent, Greedy }

    [Serializable]
    public class Snapshot
    {
        public string style = "Balanced";
        public float attackFrequency;      // 次/分钟
        public float aggression;           // 贴脸时间占比（敌距 <= 2.2）
        public float rollDependency;       // 预兆后 0.5s 内闪避的比例
        public float greed;                // 近期攻击间隔 < 0.55s 的比例（贪刀/连打）
        public float meanReactionLatency;  // 闪避反应延迟（秒）
        public float meanEnemyDistance;
        public float meanAttackInterval;
        public float historicalDeathRate;  // 历史战败率
        public int historicalSessions;
        public float confidence;           // 0-1，样本充足度
        public float updatedAt;
    }

    private const float RefreshInterval = 0.5f;
    private const float GreedIntervalThreshold = 0.55f;
    private const int RecentAttackWindow = 12;
    private const int HistoryWindow = 8;

    private static PlayerProfile instance;

    private Player player;
    private PlayerBehaviorTracker tracker;
    private HiveGameFlow flow;

    private float refreshTimer;
    private float lastAttackAt = float.NegativeInfinity;
    private readonly List<float> recentIntervals = new List<float>();

    // 历史先验（index.json 最近 N 局的均值）。
    private float histAggression, histRollDependency, histDeathRate, histAttackInterval;
    private int histSessions;

    public static Snapshot Current { get; private set; } = new Snapshot();
    public static event Action<Snapshot> ProfileUpdated;

    public static string ProfilePath => Path.Combine(PlayerBehaviorTracker.LogDirectory, "profile.json");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        Current = new Snapshot();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("PlayerProfile");
        go.AddComponent<PlayerProfile>();
    }

    private void Awake()
    {
        instance = this;
        DontDestroyOnLoad(gameObject);
        SceneManager.sceneLoaded += OnSceneLoaded;
        LoadHistory();
        Rebind();
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        Unbind();
        if (instance == this) instance = null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Rebind();

    private void Unbind()
    {
        if (player != null) player.AttackPerformed -= OnAttack;
        if (flow != null)
        {
            flow.RoundStarted -= OnRoundStarted;
            flow.RoundFinished -= OnRoundFinished;
        }
        player = null;
        flow = null;
    }

    private void Rebind()
    {
        Unbind();
        player = FindFirstObjectByType<Player>();
        tracker = FindFirstObjectByType<PlayerBehaviorTracker>();
        flow = FindFirstObjectByType<HiveGameFlow>();
        if (player != null) player.AttackPerformed += OnAttack;
        if (flow != null)
        {
            flow.RoundStarted += OnRoundStarted;
            flow.RoundFinished += OnRoundFinished;
        }
    }

    private void OnRoundStarted()
    {
        recentIntervals.Clear();
        lastAttackAt = float.NegativeInfinity;
        LoadHistory();
        Refresh(force: true);
    }

    private void OnRoundFinished(bool victory)
    {
        Refresh(force: true);
        SaveProfile();
    }

    private void OnAttack()
    {
        float now = Time.time;
        if (lastAttackAt > float.NegativeInfinity)
        {
            recentIntervals.Add(now - lastAttackAt);
            if (recentIntervals.Count > RecentAttackWindow) recentIntervals.RemoveAt(0);
        }
        lastAttackAt = now;
    }

    private void Update()
    {
        refreshTimer += Time.deltaTime;
        if (refreshTimer < RefreshInterval) return;
        refreshTimer = 0f;
        Refresh(force: false);
    }

    private void Refresh(bool force)
    {
        if (tracker == null) tracker = FindFirstObjectByType<PlayerBehaviorTracker>();
        if (tracker == null || !tracker.IsRecording)
        {
            if (force) Publish(BuildSnapshot(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0));
            return;
        }

        float duration = tracker.LiveDuration;
        float attacks = tracker.LiveAttacks;
        float telegraphs = tracker.LiveTelegraphs;

        // 实时指标。
        float liveAggression = tracker.LiveAggressionRatio;
        float liveRoll = tracker.LiveRollDependency;
        float liveFrequency = duration > 1f ? attacks / (duration / 60f) : 0f;
        int shortIntervals = 0;
        foreach (float interval in recentIntervals)
            if (interval < GreedIntervalThreshold) shortIntervals++;
        float liveGreed = recentIntervals.Count > 0 ? (float)shortIntervals / recentIntervals.Count : 0f;

        // 样本不足时用历史先验补位，样本充足后平滑过渡到实时值。
        float aggressionWeight = Mathf.Clamp01(tracker.LiveSamples / 20f);
        float rollWeight = Mathf.Clamp01(telegraphs / 8f);
        float greedWeight = Mathf.Clamp01(recentIntervals.Count / 8f);
        float aggression = Mathf.Lerp(histSessions > 0 ? histAggression : liveAggression, liveAggression, aggressionWeight);
        float roll = Mathf.Lerp(histSessions > 0 ? histRollDependency : liveRoll, liveRoll, rollWeight);
        float greed = liveGreed; // 贪刀是即时手感，不做历史混合。

        var snapshot = BuildSnapshot(liveFrequency, aggression, roll, greed,
            tracker.LiveMeanReactionLatency, tracker.LiveMeanEnemyDistance,
            tracker.LiveMeanAttackInterval, Mathf.RoundToInt(attacks));
        snapshot.confidence = Mathf.Clamp01(Mathf.Max(aggressionWeight, Mathf.Max(rollWeight, greedWeight)));
        snapshot.style = Classify(snapshot, Mathf.RoundToInt(attacks), Mathf.RoundToInt(telegraphs), duration).ToString();
        Publish(snapshot);
    }

    private Snapshot BuildSnapshot(float frequency, float aggression, float roll, float greed,
        float latency, float meanDistance, float attackInterval, int attacks)
    {
        return new Snapshot
        {
            attackFrequency = frequency,
            aggression = aggression,
            rollDependency = roll,
            greed = greed,
            meanReactionLatency = latency,
            meanEnemyDistance = meanDistance,
            meanAttackInterval = attackInterval,
            historicalDeathRate = histDeathRate,
            historicalSessions = histSessions,
            updatedAt = Time.time
        };
    }

    // 规则化风格分类：可解释、可调参，答辩时能逐条说明依据。
    private static PlayStyle Classify(Snapshot s, int attacks, int telegraphs, float duration)
    {
        if (duration < 6f || (attacks < 4 && telegraphs < 3)) return PlayStyle.Balanced;
        if (s.rollDependency >= 0.5f && telegraphs >= 4) return PlayStyle.RollDependent;
        if (s.greed >= 0.45f && attacks >= 6) return PlayStyle.Greedy;
        if (s.aggression >= 0.45f) return PlayStyle.Aggressive;
        if (s.aggression <= 0.18f && s.attackFrequency <= 8f) return PlayStyle.Defensive;
        return PlayStyle.Balanced;
    }

    private static void Publish(Snapshot snapshot)
    {
        Current = snapshot;
        ProfileUpdated?.Invoke(snapshot);
    }

    private void LoadHistory()
    {
        histSessions = 0;
        histAggression = histRollDependency = histDeathRate = histAttackInterval = 0f;
        try
        {
            string indexPath = Path.Combine(PlayerBehaviorTracker.LogDirectory, "index.json");
            if (!File.Exists(indexPath)) return;
            var index = JsonUtility.FromJson<PlayerBehaviorTracker.SessionIndex>(File.ReadAllText(indexPath));
            if (index?.sessions == null || index.sessions.Count == 0) return;
            int start = Mathf.Max(0, index.sessions.Count - HistoryWindow);
            int count = index.sessions.Count - start;
            int defeats = 0;
            for (int i = start; i < index.sessions.Count; i++)
            {
                var session = index.sessions[i];
                histAggression += session.aggressionRatio;
                histRollDependency += session.telegraphs > 0 ? (float)session.dodgeReactions / session.telegraphs : 0f;
                histAttackInterval += session.meanAttackInterval;
                if (session.outcome == "defeat") defeats++;
            }
            histSessions = count;
            histAggression /= count;
            histRollDependency /= count;
            histAttackInterval /= count;
            histDeathRate = (float)defeats / count;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[PlayerProfile] 历史画像读取失败：" + e.Message);
        }
    }

    private void SaveProfile()
    {
        try
        {
            Directory.CreateDirectory(PlayerBehaviorTracker.LogDirectory);
            File.WriteAllText(ProfilePath, JsonUtility.ToJson(Current, true));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[PlayerProfile] 画像保存失败：" + e.Message);
        }
    }

    public static string StyleLabel(string style) => style switch
    {
        "Aggressive" => "进攻型",
        "Defensive" => "防守型",
        "RollDependent" => "翻滚依赖型",
        "Greedy" => "贪刀型",
        _ => "均衡型"
    };
}
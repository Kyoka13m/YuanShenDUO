using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

// 玩家画像层（创新实践 · 第 3 周补齐的建模层）。
// 数据源：PlayerBehaviorTracker 的实时统计 + Player 攻击时序 + index.json 历史对局。
// 输出：连续指标、对应证据量与描述性主倾向标签。AdaptiveAI 只读取连续指标，
// 不读取主倾向标签；“进攻型/贪刀型”等字符串只用于调试展示和历史报表。
// 每局结束把画像写入 BehaviorLogs/profile.json，作为下一局的先验。
// 独立模块：若后续接入专门的画像模块，替换本组件即可，AdaptiveAI 只读 Snapshot。
[DefaultExecutionOrder(-30)]
public sealed class PlayerProfile : MonoBehaviour
{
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
        public float meanX;                // 站位偏好（世界坐标均值）
        public float movementPredictability;// 移动速度与方向一致性（0-1）
        public float positionStability;     // 站位离散程度反向值（0-1）
        public float rollEvidence;          // 翻滚依赖指标证据量（0-1）
        public float greedEvidence;         // 贪刀指标证据量（0-1）
        public float movementEvidence;      // 轨迹指标证据量（0-1）
        public float positionEvidence;      // 站位指标证据量（0-1）
        public float historicalDeathRate;  // 历史战败率
        public int historicalSessions;
        public float confidence;           // 0-1，样本充足度
        public string styleSource;         // live / prior（第 4 周：先验来源标记）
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
    private float histAggression, histRollDependency, histGreed, histDeathRate, histAttackInterval;
    private float histMeanX, histMovementPredictability, histPositionStability, histReactionLatency;
    private int histSessions;
    private float histStrength;

    public static Snapshot Current { get; private set; } = new Snapshot();
    public static event Action<Snapshot> ProfileUpdated;

    public static float PriorStrength => instance != null ? instance.histStrength : 0f;
    public static int HistoricalSessions => instance != null ? instance.histSessions : 0;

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
        if (!HiveProgressStore.Current.IsDemo) SaveProfile();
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
            if (force)
            {
                var idle = BuildSnapshot(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0);
                idle.styleSource = "prior";
                idle.confidence = histStrength;
                idle.meanReactionLatency = histReactionLatency;
                idle.movementPredictability = histMovementPredictability;
                idle.positionStability = histPositionStability;
                idle.rollEvidence = histEvidence();
                idle.greedEvidence = histEvidence();
                idle.movementEvidence = histEvidence();
                idle.positionEvidence = histEvidence();
                idle.style = AdaptiveAIPolicy.DescribeDominantTrait(idle);
                Publish(idle);
            }
            return;
        }

        float duration = tracker.LiveDuration;
        float attacks = tracker.LiveAttacks;
        float telegraphs = tracker.LiveTelegraphs;

        // 实时指标。
        float liveAggression = tracker.LiveAggressionRatio;
        float liveRoll = tracker.LiveRollDependency;
        float liveMovement = tracker.LiveMovementPredictability;
        float liveStability = tracker.LivePositionStability;
        float liveFrequency = duration > 1f ? attacks / (duration / 60f) : 0f;
        int shortIntervals = 0;
        foreach (float interval in recentIntervals)
            if (interval < GreedIntervalThreshold) shortIntervals++;
        float liveGreed = recentIntervals.Count > 0 ? (float)shortIntervals / recentIntervals.Count : 0f;

        // 样本不足时用历史先验补位，样本充足后平滑过渡到实时值。
        float aggressionWeight = Mathf.Clamp01(tracker.LiveSamples / 20f);
        float rollWeight = Mathf.Clamp01(telegraphs / 8f);
        float greedWeight = Mathf.Clamp01(recentIntervals.Count / 8f);
        float movementWeight = Mathf.Clamp01(tracker.LiveSamples / 20f);
        float positionWeight = movementWeight;
        float aggression = Mathf.Lerp(histSessions > 0 ? histAggression : liveAggression, liveAggression, aggressionWeight);
        float roll = Mathf.Lerp(histSessions > 0 ? histRollDependency : liveRoll, liveRoll, rollWeight);
        float greed = Mathf.Lerp(histSessions > 0 ? histGreed : liveGreed,
            liveGreed, greedWeight);
        float reactionLatency = Mathf.Lerp(
            histSessions > 0 ? histReactionLatency : tracker.LiveMeanReactionLatency,
            tracker.LiveMeanReactionLatency, rollWeight);
        float movement = Mathf.Lerp(histSessions > 0 ? histMovementPredictability : liveMovement,
            liveMovement, movementWeight);
        float stability = Mathf.Lerp(histSessions > 0 ? histPositionStability : liveStability,
            liveStability, positionWeight);

        var snapshot = BuildSnapshot(liveFrequency, aggression, roll, greed,
            reactionLatency, tracker.LiveMeanEnemyDistance,
            tracker.LiveMeanAttackInterval, Mathf.RoundToInt(attacks));
        snapshot.meanX = Mathf.Lerp(histSessions > 0 ? histMeanX : tracker.LiveMeanX,
            tracker.LiveMeanX, aggressionWeight);
        snapshot.movementPredictability = movement;
        snapshot.positionStability = stability;
        snapshot.rollEvidence = EvidenceBlend(rollWeight);
        snapshot.greedEvidence = EvidenceBlend(greedWeight);
        snapshot.movementEvidence = EvidenceBlend(movementWeight);
        snapshot.positionEvidence = EvidenceBlend(positionWeight);
        float liveConfidence = Mathf.Max(Mathf.Max(snapshot.rollEvidence, snapshot.greedEvidence),
            Mathf.Max(snapshot.movementEvidence, snapshot.positionEvidence));
        snapshot.confidence = liveConfidence;
        // 仅用于调试与报表；策略层不会读取这个字符串做分支。
        snapshot.style = AdaptiveAIPolicy.DescribeDominantTrait(snapshot);
        snapshot.styleSource = liveConfidence < 0.5f && histSessions >= 2 ? "prior" : "live";
        Publish(snapshot);
    }

    private float EvidenceBlend(float liveWeight)
    {
        float prior = histSessions >= 2 ? histStrength : 0f;
        // 证据少时保留历史先验，证据增加时平滑过渡到本局样本。
        return Mathf.Lerp(prior, liveWeight, Mathf.Clamp01(liveWeight));
    }

    private float histEvidence()
    {
        return histSessions >= 2 ? histStrength : 0f;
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
            meanX = histSessions > 0 ? histMeanX : 0f,
            historicalDeathRate = histDeathRate,
            historicalSessions = histSessions,
            updatedAt = Time.time
        };
    }

    private static void Publish(Snapshot snapshot)
    {
        Current = snapshot;
        ProfileUpdated?.Invoke(snapshot);
    }

    private void LoadHistory()
    {
        histSessions = 0;
        histAggression = histRollDependency = histGreed = histDeathRate = histAttackInterval = histMeanX = 0f;
        histMovementPredictability = histPositionStability = histReactionLatency = 0f;
        histStrength = 0f;
        if (HiveProgressStore.Current.IsDemo) return;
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
                histGreed += session.greedRatio;
                histAttackInterval += session.meanAttackInterval;
                histMeanX += session.meanX;
                histMovementPredictability += session.movementPredictability;
                histPositionStability += session.positionStability;
                histReactionLatency += session.meanReactionLatency;
                if (session.outcome == "defeat") defeats++;
            }
            histSessions = count;
            histAggression /= count;
            histRollDependency /= count;
            histGreed /= count;
            histAttackInterval /= count;
            histMeanX /= count;
            histMovementPredictability /= count;
            histPositionStability /= count;
            histReactionLatency /= count;
            histDeathRate = (float)defeats / count;

            // 历史证据从第 2 局后生效；它只控制连续指标的保守程度，不做类型切换。
            if (histSessions >= 2)
            {
                histStrength = 0.3f + Mathf.Clamp01((histSessions - 2f) / 4f) * 0.3f;
            }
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

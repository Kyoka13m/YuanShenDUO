using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

// 行为数据采集层（创新实践 · 第 1 周）。
// 自动挂载：播放模式启动时自举，跨场景常驻，场景重载后重新绑定 Player / HiveGameFlow。
// 采集内容：攻击/冲刺/跳跃时序、受击与死亡位置、敌人抬手预兆与玩家闪避反应、
// 位置轨迹与敌人距离采样（进攻指数、蜜池时间、站位偏好的原始数据）。
// 持久化：每局一份 session_*.json（事件 + 采样 + 摘要），并追加到 index.json 供跨局画像使用。
// 调试面板：按 F3 开关。
[DefaultExecutionOrder(-40)]
public sealed class PlayerBehaviorTracker : MonoBehaviour
{
    public const float SampleInterval = 0.25f;
    public const float ReactionWindow = 0.5f;
    public const float AggressionDistance = 2.2f;
    private const int HistoryLimit = 5;

    [Serializable]
    public class BehaviorEvent
    {
        public float t;
        public string type;
        public float x;
        public float y;
        public string detail;
        public float value;
        public int sourceId;
        public bool dashReady;
    }

    [Serializable]
    public class PositionSample
    {
        public float t;
        public float x;
        public float y;
        public float enemyDist;
        public bool grounded;
        public bool inHoney;
    }

    [Serializable]
    public class SessionSummary
    {
        public string sessionId;
        public string startedAt;
        public float duration;
        public string outcome;
        public int attacks;
        public int dashes;
        public int airDashes;
        public int jumps;
        public int airJumps;
        public int hitsTaken;
        public int damageTaken;
        public int deaths;
        public int telegraphs;
        public int dodgeReactions;
        public float meanReactionLatency;
        public float meanAttackInterval;
        public float attackIntervalStd;
        public float greedRatio;
        public float aggressionRatio;
        public float honeyTimeRatio;
        public float meanEnemyDistance;
        public float minX;
        public float maxX;
        public float meanX;
        public float movementPredictability;
        public float positionStability;
        public int samples;
        public string combatStyle;
        public float combatAttacksPerMinute, combatAggression, dashReliance, greedIndex;
    }

    [Serializable]
    public class SessionLog
    {
        public int schemaVersion = 2;
        public SessionSummary summary;
        public List<BehaviorEvent> events;
        public List<PositionSample> samples;
        public PlayerCombatProfile profile;
    }

    [Serializable]
    public class SessionIndex
    {
        public List<SessionSummary> sessions = new List<SessionSummary>();
    }

    private static PlayerBehaviorTracker instance;

    private Player player;
    private Health playerHealth;
    private HiveGameFlow flow;

    private bool recording;
    private float sessionStart;
    private string sessionId;
    private string startedAt;
    private float sampleTimer;
    private float lastAttackTime = float.NegativeInfinity;
    private bool wasInHoney;

    private float pendingTelegraphAt = float.NegativeInfinity;
    private string pendingTelegraphKind;
    private bool pendingTelegraphConsumed;

    private readonly List<BehaviorEvent> events = new List<BehaviorEvent>();
    private readonly List<PositionSample> samples = new List<PositionSample>();
    private readonly List<float> attackIntervals = new List<float>();
    private readonly List<float> reactionLatencies = new List<float>();

    private int attacks, dashes, airDashes, jumps, airJumps;
    private int hitsTaken, damageTaken, telegraphs, dodgeReactions;
    private int aggressionSamples, honeySamples, distanceSamples;
    private float distanceSum, xSum, xSquareSum, minX, maxX;
    private float sampleStartX, lastSampleX, lastSampleAt;
    private float horizontalPath, meanAbsHorizontalSpeed;
    private bool hasPreviousSample;

    private bool showPanel;
    private string lastSavePath = "(尚未保存)";
    private GUIStyle labelStyle;
    private GUIStyle titleStyle;
    private readonly List<PlayerCombatProfile> recent = new List<PlayerCombatProfile>();
    public static PlayerCombatProfile LastRound { get; private set; }
    public static PlayerCombatProfile Memory { get; private set; }
    public static int MemoryRounds => instance != null ? instance.recent.Count : 0;

    public static CombatStyle ReadOpponent(out bool fromHistory)
    {
        CombatStyle current = instance != null && instance.recording
            ? PlayerCombatProfile.Analyze(instance.CurrentLog()).Style : CombatStyle.Observing;
        fromHistory = current == CombatStyle.Observing && Memory != null && Memory.Style != CombatStyle.Observing;
        return fromHistory ? Memory.Style : current;
    }

    public static string LogDirectory => HiveProgressStore.Current.HistoryDirectory;

    public static void ReloadHistory()
    {
        if (instance == null) return;
        LastRound = null;
        instance.recent.Clear();
        instance.LoadHistory();
    }

    // 实时统计只读出口（PlayerProfile 画像层读取，不影响采集逻辑）。
    public bool IsRecording => recording;
    public float LiveDuration => recording ? Time.time - sessionStart : 0f;
    public int LiveAttacks => attacks;
    public int LiveTelegraphs => telegraphs;
    public int LiveSamples => samples.Count;
    public int LiveDamageTaken => damageTaken;
    public float LiveAggressionRatio => distanceSamples > 0 ? (float)aggressionSamples / distanceSamples : 0f;
    public float LiveRollDependency => telegraphs > 0 ? (float)dodgeReactions / telegraphs : 0f;
    public float LiveMeanReactionLatency => Mean(reactionLatencies);
    public float LiveMeanEnemyDistance => distanceSamples > 0 ? distanceSum / distanceSamples : 0f;
    public float LiveMeanAttackInterval => Mean(attackIntervals);
    // 站位偏好（第 4 周策略层读取）：本局采样位置的均值 X。
    public float LiveMeanX => samples.Count > 0 ? xSum / samples.Count : 0f;
    public float LiveMovementPredictability => CalculateMovementPredictability(
        samples.Count, horizontalPath, meanAbsHorizontalSpeed, sampleStartX, lastSampleX);
    public float LivePositionStability => CalculatePositionStability(samples.Count, xSum, xSquareSum);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        LastRound = null;
        Memory = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("PlayerBehaviorTracker");
        go.AddComponent<PlayerBehaviorTracker>();
    }

    // 敌人抬手预兆入口：BeeEnemy / SwarmGuardian 在开始攻击前摇时调用。
    public static void ReportEnemyTelegraph(string kind, Vector2 position, float windup = 0f, int sourceId = 0)
    {
        if (instance == null || !instance.recording) return;
        instance.OnTelegraph(kind, position, windup, sourceId);
    }

    private void Awake()
    {
        instance = this;
        DontDestroyOnLoad(gameObject);
        LoadHistory();
        SceneManager.sceneLoaded += OnSceneLoaded;
        Rebind();
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        Unbind();
        if (recording) SaveSession("abandoned");
        if (instance == this) instance = null;
    }

    private void OnApplicationQuit()
    {
        if (recording) SaveSession("abandoned");
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Single && recording && flow == null) SaveSession("abandoned");
        Rebind();
    }

    private void Unbind()
    {
        if (player != null)
        {
            player.AttackPerformed -= OnAttack;
            player.DashPerformed -= OnDash;
            player.JumpPerformed -= OnJump;
        }
        if (playerHealth != null) playerHealth.Damaged -= OnPlayerDamaged;
        if (flow != null)
        {
            flow.RoundStarted -= OnRoundStarted;
            flow.RoundFinished -= OnRoundFinished;
            flow.RoundAbandoned -= OnRoundAbandoned;
        }
        player = null;
        playerHealth = null;
        flow = null;
    }

    private void Rebind()
    {
        Unbind();
        player = FindFirstObjectByType<Player>();
        flow = FindFirstObjectByType<HiveGameFlow>();
        if (player != null)
        {
            playerHealth = player.GetComponent<Health>();
            player.AttackPerformed += OnAttack;
            player.DashPerformed += OnDash;
            player.JumpPerformed += OnJump;
            if (playerHealth != null) playerHealth.Damaged += OnPlayerDamaged;
        }
        if (flow != null)
        {
            flow.RoundStarted += OnRoundStarted;
            flow.RoundFinished += OnRoundFinished;
            flow.RoundAbandoned += OnRoundAbandoned;
        }
    }

    private void OnRoundStarted()
    {
        recording = true;
        sessionStart = Time.time;
        sessionId = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        startedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        sampleTimer = 0f;
        lastAttackTime = float.NegativeInfinity;
        LastRound = null;
        wasInHoney = false;
        pendingTelegraphAt = float.NegativeInfinity;
        pendingTelegraphKind = null;
        pendingTelegraphConsumed = true;
        sampleStartX = lastSampleX = player != null ? player.transform.position.x : 0f;
        lastSampleAt = sessionStart;
        hasPreviousSample = false;

        events.Clear();
        samples.Clear();
        attackIntervals.Clear();
        reactionLatencies.Clear();
        attacks = dashes = airDashes = jumps = airJumps = 0;
        hitsTaken = damageTaken = telegraphs = dodgeReactions = 0;
        aggressionSamples = honeySamples = distanceSamples = 0;
        distanceSum = xSum = xSquareSum = 0f;
        horizontalPath = meanAbsHorizontalSpeed = 0f;
        minX = float.PositiveInfinity;
        maxX = float.NegativeInfinity;
        AddEvent("round_start", Vector2.zero, null, 0f);
    }

    private void OnRoundFinished(bool victory)
    {
        if (!recording) return;
        if (!victory && player != null)
        {
            AddEvent("player_death", player.transform.position, null, 0f);
        }
        SaveSession(victory ? "victory" : "defeat");
    }

    private void OnRoundAbandoned()
    {
        if (recording) SaveSession("abandoned");
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F3)) showPanel = !showPanel;
        if (!recording || player == null || Time.timeScale <= 0f) return;

        sampleTimer += Time.deltaTime;
        if (sampleTimer < SampleInterval) return;
        sampleTimer %= SampleInterval;

        Vector2 position = player.transform.position;
        float now = Time.time;
        float deltaTime = Mathf.Max(0.01f, now - lastSampleAt);
        if (hasPreviousSample)
        {
            float deltaX = position.x - lastSampleX;
            horizontalPath += Mathf.Abs(deltaX);
            meanAbsHorizontalSpeed += Mathf.Abs(deltaX) / deltaTime;
        }
        lastSampleX = position.x;
        lastSampleAt = now;
        hasPreviousSample = true;
        bool inHoney = player.InHoney;
        float nearest = NearestEnemyDistance(position);
        samples.Add(new PositionSample
        {
            t = Time.time - sessionStart,
            x = position.x,
            y = position.y,
            enemyDist = float.IsInfinity(nearest) ? -1f : nearest,
            grounded = player.IsGrounded,
            inHoney = inHoney
        });

        xSum += position.x;
        xSquareSum += position.x * position.x;
        minX = Mathf.Min(minX, position.x);
        maxX = Mathf.Max(maxX, position.x);
        if (inHoney) honeySamples++;
        if (!wasInHoney && inHoney) AddEvent("honey_enter", position, null, 0f);
        if (wasInHoney && !inHoney) AddEvent("honey_exit", position, null, 0f);
        wasInHoney = inHoney;
        if (nearest < float.PositiveInfinity)
        {
            distanceSamples++;
            distanceSum += nearest;
            if (nearest <= AggressionDistance) aggressionSamples++;
        }
    }

    private float NearestEnemyDistance(Vector2 position)
    {
        float nearest = float.PositiveInfinity;
        foreach (BeeEnemy bee in FindObjectsByType<BeeEnemy>(FindObjectsSortMode.None))
        {
            if (bee.IsAlive) nearest = Mathf.Min(nearest, Vector2.Distance(position, bee.transform.position));
        }
        foreach (SwarmGuardian guardian in FindObjectsByType<SwarmGuardian>(FindObjectsSortMode.None))
        {
            if (guardian.IsAlive) nearest = Mathf.Min(nearest, Vector2.Distance(position, guardian.transform.position));
        }
        return nearest;
    }

    private void OnAttack()
    {
        if (!recording || player == null) return;
        attacks++;
        float now = Time.time;
        if (lastAttackTime > float.NegativeInfinity) attackIntervals.Add(now - lastAttackTime);
        lastAttackTime = now;
        AddEvent("attack", player.transform.position, player.IsGrounded ? "ground" : "air", 0f);
    }

    private void OnDash(bool aerial)
    {
        if (!recording || player == null) return;
        if (aerial) airDashes++; else dashes++;
        AddEvent(aerial ? "air_dash" : "dash", player.transform.position, null, 0f);
        TryRecordReaction(aerial ? "air_dash" : "dash");
    }

    private void OnJump(bool aerial)
    {
        if (!recording || player == null) return;
        if (aerial) airJumps++; else jumps++;
        AddEvent(aerial ? "air_jump" : "jump", player.transform.position, null, 0f);
        TryRecordReaction(aerial ? "air_jump" : "jump");
    }

    private void OnPlayerDamaged()
    {
        if (!recording || player == null || playerHealth == null) return;
        int loss = playerHealth.LastDamageAmount;
        hitsTaken++;
        damageTaken += loss;
        AddEvent("player_hit", player.transform.position, null, loss, playerHealth.LastDamageSource);
    }

    private void OnTelegraph(string kind, Vector2 position, float windup, int sourceId)
    {
        telegraphs++;
        pendingTelegraphAt = Time.time;
        pendingTelegraphKind = kind;
        pendingTelegraphConsumed = false;
        AddEvent("telegraph", position, kind, windup, sourceId, player != null && player.CanDashNow);
    }

    // 预兆后 ReactionWindow 内的第一次冲刺/跳跃视为一次闪避反应。
    private void TryRecordReaction(string action)
    {
        if (pendingTelegraphConsumed) return;
        float latency = Time.time - pendingTelegraphAt;
        if (latency < 0f || latency > ReactionWindow) return;
        pendingTelegraphConsumed = true;
        dodgeReactions++;
        reactionLatencies.Add(latency);
        AddEvent("reaction", player.transform.position, pendingTelegraphKind + ">" + action, latency);
    }

    private void AddEvent(string type, Vector2 position, string detail, float value, int sourceId = 0, bool dashReady = false)
    {
        events.Add(new BehaviorEvent
        {
            t = Mathf.Max(events.Count > 0 ? events[events.Count - 1].t : 0f, Time.time - sessionStart),
            type = type,
            x = position.x,
            y = position.y,
            detail = detail,
            value = value,
            sourceId = sourceId,
            dashReady = dashReady
        });
    }

    private SessionLog CurrentLog() => new SessionLog
    {
        summary = new SessionSummary { duration = Time.time - sessionStart },
        events = events,
        samples = samples
    };

    private void LoadHistory()
    {
        try
        {
            if (!HiveProgressStore.Current.IsDemo && Directory.Exists(LogDirectory))
            {
                // The files are authoritative even if a previous index write failed.
                string[] paths = Directory.GetFiles(LogDirectory, "session_*.json");
                Array.Sort(paths, StringComparer.Ordinal);
                for (int i = paths.Length - 1; i >= 0 && recent.Count < HistoryLimit; i--)
                {
                    try
                    {
                        var log = JsonUtility.FromJson<SessionLog>(File.ReadAllText(paths[i]));
                        if (log?.summary == null || log.events == null || log.samples == null ||
                            log.schemaVersion < 1 || log.schemaVersion > 2 ||
                            (log.summary.outcome != "defeat" && log.summary.outcome != "victory")) continue;
                        recent.Insert(0, PlayerCombatProfile.Analyze(log));
                    }
                    catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException)
                    {
                        Debug.LogWarning("[BehaviorTracker] 跳过无法读取的记录 " + Path.GetFileName(paths[i]));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Debug.LogWarning("[BehaviorTracker] 无法读取历史记录：" + ex.Message);
        }
        RefreshMemory();
    }

    private void RefreshMemory()
    {
        Memory = new PlayerCombatProfile();
        foreach (var round in recent) Memory.Add(round);
    }

    private void SaveSession(string outcome)
    {
        recording = false;
        var summary = new SessionSummary
        {
            sessionId = sessionId,
            startedAt = startedAt,
            duration = Time.time - sessionStart,
            outcome = outcome,
            attacks = attacks,
            dashes = dashes,
            airDashes = airDashes,
            jumps = jumps,
            airJumps = airJumps,
            hitsTaken = hitsTaken,
            damageTaken = damageTaken,
            deaths = outcome == "defeat" ? 1 : 0,
            telegraphs = telegraphs,
            dodgeReactions = dodgeReactions,
            meanReactionLatency = Mean(reactionLatencies),
            meanAttackInterval = Mean(attackIntervals),
            attackIntervalStd = Std(attackIntervals),
            greedRatio = RatioBelow(attackIntervals, 0.55f),
            aggressionRatio = distanceSamples > 0 ? (float)aggressionSamples / distanceSamples : 0f,
            honeyTimeRatio = samples.Count > 0 ? (float)honeySamples / samples.Count : 0f,
            meanEnemyDistance = distanceSamples > 0 ? distanceSum / distanceSamples : 0f,
            minX = samples.Count > 0 ? minX : 0f,
            maxX = samples.Count > 0 ? maxX : 0f,
            meanX = samples.Count > 0 ? xSum / samples.Count : 0f,
            movementPredictability = CalculateMovementPredictability(
                samples.Count, horizontalPath, meanAbsHorizontalSpeed, sampleStartX, lastSampleX),
            positionStability = CalculatePositionStability(samples.Count, xSum, xSquareSum),
            samples = samples.Count
        };

        var log = new SessionLog { summary = summary, events = events, samples = samples };
        log.profile = PlayerCombatProfile.Analyze(log);
        summary.combatStyle = PlayerCombatProfile.Label(log.profile.Style);
        // A missing denominator is distinct from observing zero matching actions.
        summary.combatAttacksPerMinute = log.profile.combatSeconds > 0 ? log.profile.AttacksPerMinute : -1f;
        summary.combatAggression = log.profile.combatSeconds > 0 ? log.profile.Aggression : -1f;
        summary.dashReliance = log.profile.dashWindows > 0 ? log.profile.DashReliance : -1f;
        summary.greedIndex = log.profile.meleeWindows > 0 ? log.profile.Greed : -1f;
        if (outcome != "abandoned")
        {
            LastRound = log.profile;
            recent.Add(LastRound);
            if (recent.Count > HistoryLimit) recent.RemoveAt(0);
            RefreshMemory();
        }

        if (HiveProgressStore.Current.IsDemo) return;
        try
        {
            Directory.CreateDirectory(LogDirectory);
            lastSavePath = Path.Combine(LogDirectory, "session_" + sessionId + ".json");
            File.WriteAllText(lastSavePath + ".tmp", JsonUtility.ToJson(log, true));
            File.Move(lastSavePath + ".tmp", lastSavePath);

            string indexPath = Path.Combine(LogDirectory, "index.json");
            SessionIndex index = null;
            if (File.Exists(indexPath))
            {
                try { index = JsonUtility.FromJson<SessionIndex>(File.ReadAllText(indexPath)); }
                catch { index = null; }
            }
            if (index == null) index = new SessionIndex();
            if (index.sessions == null) index.sessions = new List<SessionSummary>();
            index.sessions.Add(summary);
            File.WriteAllText(indexPath, JsonUtility.ToJson(index, true));
            Debug.Log($"[BehaviorTracker] 已保存 {outcome} 对局：{lastSavePath}（事件 {events.Count}，采样 {samples.Count}）");
        }
        catch (Exception e)
        {
            Debug.LogError("[BehaviorTracker] 保存失败：" + e.Message);
        }
    }

    private static float Mean(List<float> values)
    {
        if (values.Count == 0) return 0f;
        float sum = 0f;
        foreach (float v in values) sum += v;
        return sum / values.Count;
    }

    private static float Std(List<float> values)
    {
        if (values.Count < 2) return 0f;
        float mean = Mean(values);
        float sum = 0f;
        foreach (float v in values) sum += (v - mean) * (v - mean);
        return Mathf.Sqrt(sum / (values.Count - 1));
    }

    private static float RatioBelow(List<float> values, float threshold)
    {
        if (values.Count == 0) return 0f;
        int matches = 0;
        foreach (float value in values)
            if (value < threshold) matches++;
        return (float)matches / values.Count;
    }

    private static float CalculateMovementPredictability(int sampleCount, float path,
        float absSpeedSum, float startX, float endX)
    {
        if (sampleCount < 2 || path < 0.05f) return 0f;
        float meanSpeed = absSpeedSum / Mathf.Max(1, sampleCount - 1);
        float speedScore = Mathf.Clamp01(meanSpeed / 4.5f);
        float directness = Mathf.Clamp01(Mathf.Abs(endX - startX) / path);
        // 始终朝同一方向移动时接近 1；来回折返时只保留较低的预判价值。
        return Mathf.Clamp01(speedScore * Mathf.Lerp(0.28f, 1f, directness));
    }

    private static float CalculatePositionStability(int sampleCount, float sum, float squareSum)
    {
        if (sampleCount < 2) return 0f;
        float mean = sum / sampleCount;
        float variance = Mathf.Max(0f, squareSum / sampleCount - mean * mean);
        return 1f - Mathf.Clamp01(Mathf.Sqrt(variance) / 3.5f);
    }

    private void OnGUI()
    {
        if (!showPanel) return;
        if (labelStyle == null)
        {
            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 14 };
            labelStyle.normal.textColor = Color.white;
            titleStyle = new GUIStyle(labelStyle) { fontStyle = FontStyle.Bold, fontSize = 16 };
        }
        float scale = Screen.height / 720f;
        Matrix4x4 previous = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        float width = 360f;
        float height = 330f;
        var rect = new Rect(12f, Screen.height / scale - height - 12f, width, height);
        GUI.Box(rect, GUIContent.none);
        GUILayout.BeginArea(new Rect(rect.x + 10f, rect.y + 8f, rect.width - 20f, rect.height - 16f));
        GUILayout.Label("行为采集调试面板（F3 开关）", titleStyle);
        GUILayout.Label(recording
            ? $"记录中  局时 {(Time.time - sessionStart):F1}s  会话 {sessionId}"
            : "待机（开局自动记录）");
        GUILayout.Label($"攻击 {attacks}   冲刺 {dashes}+{airDashes}空   跳跃 {jumps}+{airJumps}空");
        GUILayout.Label($"受击 {hitsTaken}（{damageTaken} 伤害）   预兆 {telegraphs}   闪避反应 {dodgeReactions}");
        float aggression = distanceSamples > 0 ? (float)aggressionSamples / distanceSamples : 0f;
        float meanDist = distanceSamples > 0 ? distanceSum / distanceSamples : 0f;
        GUILayout.Label($"进攻指数 {aggression:P0}   平均敌距 {meanDist:F2}   采样 {samples.Count}");
        GUILayout.Label($"平均攻击间隔 {Mean(attackIntervals):F2}s   反应延迟 {Mean(reactionLatencies):F2}s");
        GUILayout.Label("最近事件：");
        for (int i = Mathf.Max(0, events.Count - 7); i < events.Count; i++)
        {
            BehaviorEvent e = events[i];
            string detail = string.IsNullOrEmpty(e.detail) ? "" : "  " + e.detail;
            GUILayout.Label($"  {e.t,6:F2}s  {e.type}{detail}");
        }
        GUILayout.Label("存档：" + lastSavePath);
        GUILayout.EndArea();
        GUI.matrix = previous;
    }
}

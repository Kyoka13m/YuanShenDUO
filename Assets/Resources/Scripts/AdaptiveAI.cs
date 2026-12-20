using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

// AI 动态适配决策层（创新实践 · 第 3 周核心，第 4 周扩展跨局进化）。
// 输入：PlayerProfile 画像快照；输出：敌人可读的行为参数（冷却/前摇/假动作概率/反击窗口/预判）。
// 设计原则：适配改变的是「行为模式」而非单纯数值——难度系数只微调节奏且有上下限，
// 保证「适配」不会变成「劝退」。画像未激活时所有参数回到基线，战斗体验与原版本一致。
// 连续建模：敌人逐项读取行为指标、证据量与记忆深度，分别计算假预兆、收刀反击、
// 蜜池预判和站位召蜂的 0–1 强度；类型字符串只做调试描述，不参与任何分支。
// 第 4 周·学习曲线：每局结束把适配摘要追加到 BehaviorLogs/learning_curve.json，供报告绘图。
// 调试面板：按 F4 开关。
[DefaultExecutionOrder(-20)]
public sealed class AdaptiveAI : MonoBehaviour
{
    private const float MinDifficulty = AdaptiveAIPolicy.MinDifficulty;
    private const float MaxDifficulty = AdaptiveAIPolicy.MaxDifficulty;

    private static AdaptiveAI instance;

    private float difficulty = 1f;
    private PlayerProfile.Snapshot snapshot = new PlayerProfile.Snapshot();
    private bool showPanel;
    private GUIStyle labelStyle;
    private GUIStyle titleStyle;

    // ---- 对局生命周期与本轮统计（学习曲线数据源） ----
    private HiveGameFlow flow;
    private float roundStart;
    private float difficultySum;
    private int difficultySamples;
    private float difficultyMin = float.PositiveInfinity;
    private float difficultyMax = float.NegativeInfinity;
    private int feints, counters, honeyPredictions, targetedSummons;
    private int lastDamageTaken;
    private string lastCurvePath = "(尚未保存)";

    [Serializable]
    public class LearningCurveEntry
    {
        public string sessionId;
        public string finishedAt;
        public string outcome;
        public float duration;
        public string style;
        public string styleSource;
        public float movementPredictability;
        public float positionBias;
        public float feintIntensity;
        public float counterIntensity;
        public float honeyIntensity;
        public float summonIntensity;
        public int evolutionLevel;
        public int historicalSessions;
        public float meanDifficulty;
        public float minDifficulty;
        public float maxDifficulty;
        public int feints;
        public int counters;
        public int honeyPredictions;
        public int targetedSummons;
        public int damageTaken;
    }

    [Serializable]
    public class LearningCurveFile
    {
        public int schemaVersion = 1;
        public List<LearningCurveEntry> entries = new List<LearningCurveEntry>();
    }

    public static string CurvePath => Path.Combine(PlayerBehaviorTracker.LogDirectory, "learning_curve.json");

    // ---- 敌人读取的适配参数（instance 缺失时全部返回基线） ----
    public static float Difficulty => instance != null ? instance.difficulty : 1f;
    // 仅作描述性展示；所有策略参数直接从连续指标计算，不读取该标签。
    public static string Style => instance != null ? instance.snapshot.style : "Balanced";

    // 记忆深度 Lv0-Lv3：历史 0-1 局 Lv0，2-3 局 Lv1，4-5 局 Lv2，6 局以上 Lv3。
    public static int EvolutionLevel
        => AdaptiveAIPolicy.EvolutionLevel(PlayerProfile.HistoricalSessions);

    public static float BeeCooldownScale => instance != null ? instance.BeeCooldown() : 1f;
    public static float FeintIntensity => instance != null
        ? AdaptiveAIPolicy.FeintIntensity(instance.snapshot, EvolutionLevel) : 0f;
    public static float BeeWindupScale => instance != null
        ? AdaptiveAIPolicy.FeintWindupScale(FeintIntensity) : 1f;
    public static float BeeFeintChance => instance != null
        ? AdaptiveAIPolicy.BeeFeintChance(FeintIntensity, EvolutionLevel) : 0f;

    public static float GuardianCooldownScale => instance != null ? instance.GuardianCooldown() : 1f;
    public static float GuardianWindupScale => instance != null
        ? 1f + 0.55f * FeintIntensity : 1f;
    public static float GuardianFeintChance => instance != null
        ? AdaptiveAIPolicy.GuardianFeintChance(FeintIntensity, EvolutionLevel)
        : 0f;
    public static float CounterIntensity => instance != null
        ? AdaptiveAIPolicy.CounterIntensity(instance.snapshot, EvolutionLevel) : 0f;
    public static float GuardianRollCooldownScale => AdaptiveAIPolicy.RollCooldownScale(CounterIntensity);
    public static float GuardianHoneyCooldownScale => AdaptiveAIPolicy.HoneyCooldownScale(HoneyPredictionIntensity);
    public static bool GreedyCounterActive => CounterIntensity > 0.04f;
    public static float GreedyCounterDelay => AdaptiveAIPolicy.CounterDelay(CounterIntensity, EvolutionLevel);

    // ---- 连续策略响应：每个招式独立读取对应指标，不再按风格开关 ----
    public static float HoneyPredictionIntensity => instance != null
        ? AdaptiveAIPolicy.HoneyPredictionIntensity(instance.snapshot, EvolutionLevel) : 0f;
    public static bool HoneyPredictionActive => HoneyPredictionIntensity > 0.04f;
    public static float HoneyLeadTime => instance != null
        ? AdaptiveAIPolicy.HoneyLeadTime(instance.snapshot, EvolutionLevel) : 0.18f;
    public static float SummonTargetingIntensity => instance != null
        ? AdaptiveAIPolicy.SummonTargetingIntensity(instance.snapshot, EvolutionLevel) : 0f;
    public static bool SummonTargetingActive => SummonTargetingIntensity > 0.04f;
    public static float SummonTargetingBlend => AdaptiveAIPolicy.SummonTargetingBlend(SummonTargetingIntensity);
    public static float PlayerMeanX
    {
        get
        {
            return instance != null ? instance.snapshot.meanX : 0f;
        }
    }

    // ---- 敌人触发上报（只计数，不影响战斗逻辑） ----
    public static void ReportFeint() { if (instance != null) instance.feints++; }
    public static void ReportCounter() { if (instance != null) instance.counters++; }
    public static void ReportHoneyPrediction() { if (instance != null) instance.honeyPredictions++; }
    public static void ReportTargetedSummon() { if (instance != null) instance.targetedSummons++; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("AdaptiveAI");
        go.AddComponent<AdaptiveAI>();
    }

    private void Awake()
    {
        instance = this;
        DontDestroyOnLoad(gameObject);
        PlayerProfile.ProfileUpdated += OnProfileUpdated;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Rebind();
    }

    private void OnDestroy()
    {
        PlayerProfile.ProfileUpdated -= OnProfileUpdated;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        Unbind();
        if (instance == this) instance = null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Rebind();

    private void Unbind()
    {
        if (flow != null)
        {
            flow.RoundStarted -= OnRoundStarted;
            flow.RoundFinished -= OnRoundFinished;
        }
        flow = null;
    }

    private void Rebind()
    {
        Unbind();
        flow = FindFirstObjectByType<HiveGameFlow>();
        if (flow != null)
        {
            flow.RoundStarted += OnRoundStarted;
            flow.RoundFinished += OnRoundFinished;
        }
    }

    private void OnProfileUpdated(PlayerProfile.Snapshot next) => snapshot = next;

    private void OnRoundStarted()
    {
        roundStart = Time.time;
        difficultySum = 0f;
        difficultySamples = 0;
        difficultyMin = float.PositiveInfinity;
        difficultyMax = float.NegativeInfinity;
        feints = counters = honeyPredictions = targetedSummons = 0;
        lastDamageTaken = 0;
        // 历史先验由 PlayerProfile 在开局刷新时发布（订阅顺序在前），此处无需重复计算。
    }

    private void OnRoundFinished(bool victory)
    {
        if (!HiveProgressStore.Current.IsDemo) AppendCurveEntry(victory ? "victory" : "defeat");
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F4)) showPanel = !showPanel;

        float target = 1f;
        var tracker = FindFirstObjectByType<PlayerBehaviorTracker>();
        if (tracker != null && tracker.IsRecording && tracker.LiveDuration > 8f)
        {
            float damagePerMinute = tracker.LiveDamageTaken / (tracker.LiveDuration / 60f);
            // 玩家吃得消 → 难度上浮；频繁受击/历史战败多 → 难度回落。
            target = AdaptiveAIPolicy.DifficultyTarget(damagePerMinute, snapshot.historicalDeathRate);
            target = AdaptiveAIPolicy.ClampDifficulty(target);
        }
        difficulty = Mathf.Lerp(difficulty, target, Time.deltaTime * 0.4f);

        if (tracker != null && tracker.IsRecording)
        {
            difficultySum += difficulty;
            difficultySamples++;
            difficultyMin = Mathf.Min(difficultyMin, difficulty);
            difficultyMax = Mathf.Max(difficultyMax, difficulty);
            lastDamageTaken = tracker.LiveDamageTaken;
        }
    }

    private void AppendCurveEntry(string outcome)
    {
        try
        {
            var entry = new LearningCurveEntry
            {
                sessionId = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"),
                finishedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                outcome = outcome,
                duration = Time.time - roundStart,
                style = snapshot.style,
                styleSource = string.IsNullOrEmpty(snapshot.styleSource) ? "live" : snapshot.styleSource,
                movementPredictability = snapshot.movementPredictability,
                positionBias = snapshot.meanX,
                feintIntensity = FeintIntensity,
                counterIntensity = CounterIntensity,
                honeyIntensity = HoneyPredictionIntensity,
                summonIntensity = SummonTargetingIntensity,
                evolutionLevel = EvolutionLevel,
                historicalSessions = PlayerProfile.HistoricalSessions,
                meanDifficulty = difficultySamples > 0 ? difficultySum / difficultySamples : difficulty,
                minDifficulty = difficultySamples > 0 ? difficultyMin : difficulty,
                maxDifficulty = difficultySamples > 0 ? difficultyMax : difficulty,
                feints = feints,
                counters = counters,
                honeyPredictions = honeyPredictions,
                targetedSummons = targetedSummons,
                damageTaken = lastDamageTaken
            };
            Directory.CreateDirectory(PlayerBehaviorTracker.LogDirectory);
            LearningCurveFile file = null;
            if (File.Exists(CurvePath))
            {
                try { file = JsonUtility.FromJson<LearningCurveFile>(File.ReadAllText(CurvePath)); }
                catch { file = null; }
            }
            if (file == null) file = new LearningCurveFile();
            file.entries.Add(entry);
            File.WriteAllText(CurvePath, JsonUtility.ToJson(file, true));
            lastCurvePath = CurvePath;
            Debug.Log($"[AdaptiveAI] 学习曲线已追加：{outcome} 风格 {entry.style} Lv{entry.evolutionLevel} 假动作 {entry.feints} 反击 {entry.counters}");
        }
        catch (Exception e)
        {
            Debug.LogWarning("[AdaptiveAI] 学习曲线保存失败：" + e.Message);
        }
    }

    private float BeeCooldown()
    {
        return AdaptiveAIPolicy.BeeCooldownScale(difficulty);
    }

    private float GuardianCooldown()
    {
        return AdaptiveAIPolicy.GuardianCooldownScale(difficulty);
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
        float width = 380f;
        float height = 500f;
        var rect = new Rect(Screen.width / scale - width - 12f, 12f, width, height);
        GUI.Box(rect, GUIContent.none);
        GUILayout.BeginArea(new Rect(rect.x + 10f, rect.y + 8f, rect.width - 20f, rect.height - 16f));
        GUILayout.Label("AI 连续策略面板（F4 开关）", titleStyle);
        GUILayout.Label($"主倾向描述  {PlayerProfile.StyleLabel(snapshot.style)}   记忆深度 Lv{EvolutionLevel}");
        GUILayout.Label($"证据来源  {(snapshot.styleSource == "prior" ? "历史先验" : "本局实时")}   综合证据 {snapshot.confidence:P0}");
        GUILayout.Label($"难度系数  {difficulty:F2}  （上限 {MaxDifficulty:F2} / 下限 {MinDifficulty:F2}）");
        GUILayout.Label($"攻击频率 {snapshot.attackFrequency:F1}/分   进攻指数 {snapshot.aggression:P0}");
        GUILayout.Label($"翻滚依赖 {snapshot.rollDependency:P0}   贪刀指数 {snapshot.greed:P0}");
        GUILayout.Label($"反应延迟 {snapshot.meanReactionLatency:F2}s   移动可预测 {snapshot.movementPredictability:P0}");
        GUILayout.Label($"站位均值 {snapshot.meanX:F2}   站位稳定 {snapshot.positionStability:P0}");
        GUILayout.Label($"历史对局 {snapshot.historicalSessions}   历史战败率 {snapshot.historicalDeathRate:P0}");
        GUILayout.Label("—— 连续策略强度 ——");
        GUILayout.Label($"假预兆 {FeintIntensity:P0}   贪刀反击 {CounterIntensity:P0}");
        GUILayout.Label($"蜜池预判 {HoneyPredictionIntensity:P0}   站位召蜂 {SummonTargetingIntensity:P0}");
        GUILayout.Label("—— 蜜蜂 ——");
        GUILayout.Label($"冷却 ×{BeeCooldownScale:F2}   前摇 ×{BeeWindupScale:F2}   假动作 {BeeFeintChance:P0}");
        GUILayout.Label("—— 守护者 ——");
        GUILayout.Label($"冷却 ×{GuardianCooldownScale:F2}   前摇 ×{GuardianWindupScale:F2}   假动作 {GuardianFeintChance:P0}");
        GUILayout.Label($"翻滚冷却 ×{GuardianRollCooldownScale:F2}   投蜜冷却 ×{GuardianHoneyCooldownScale:F2}");
        GUILayout.Label($"蜜池提前量 {HoneyLeadTime:F2}s   召蜂混合 {SummonTargetingBlend:P0}");
        GUILayout.Label($"本轮：假动作 {feints}   反击 {counters}   预判 {honeyPredictions}   针对召蜂 {targetedSummons}");
        GUILayout.Label("学习曲线：" + lastCurvePath);
        GUILayout.EndArea();
        GUI.matrix = previous;
    }
}

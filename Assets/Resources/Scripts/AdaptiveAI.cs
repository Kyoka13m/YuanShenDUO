using UnityEngine;
using UnityEngine.SceneManagement;

// AI 动态适配决策层（创新实践 · 第 3 周核心）。
// 输入：PlayerProfile 画像快照；输出：敌人可读的行为参数（冷却/前摇/假动作概率/反击窗口）。
// 设计原则：适配改变的是「行为模式」而非单纯数值——难度系数只微调节奏且有上下限，
// 保证「适配」不会变成「劝退」。画像未激活时所有参数回到基线，战斗体验与原版本一致。
// 调试面板：按 F4 开关。
[DefaultExecutionOrder(-20)]
public sealed class AdaptiveAI : MonoBehaviour
{
    private const float MinDifficulty = 0.8f;
    private const float MaxDifficulty = 1.25f;
    private const float ExpectedDamagePerMinute = 30f;

    private static AdaptiveAI instance;

    private float difficulty = 1f;
    private PlayerProfile.Snapshot snapshot = new PlayerProfile.Snapshot();
    private bool showPanel;
    private GUIStyle labelStyle;
    private GUIStyle titleStyle;

    // ---- 敌人读取的适配参数（instance 缺失时全部返回基线） ----
    public static float Difficulty => instance != null ? instance.difficulty : 1f;
    public static string Style => instance != null ? instance.snapshot.style : "Balanced";

    public static float BeeCooldownScale => instance != null ? instance.BeeCooldown() : 1f;
    public static float BeeWindupScale => instance != null && instance.snapshot.style == "RollDependent" ? 1.5f : 1f;
    public static float BeeFeintChance => instance != null && instance.snapshot.style == "RollDependent" ? 0.35f : 0f;

    public static float GuardianCooldownScale => instance != null ? instance.GuardianCooldown() : 1f;
    public static float GuardianWindupScale => instance != null && instance.snapshot.style == "RollDependent" ? 1.55f : 1f;
    public static float GuardianFeintChance => instance != null
        ? (instance.snapshot.style == "RollDependent" ? 0.4f : instance.snapshot.style == "Greedy" ? 0.15f : 0f)
        : 0f;
    public static float GuardianRollCooldownScale => instance != null && instance.snapshot.style == "Greedy" ? 0.7f : 1f;
    public static float GuardianHoneyCooldownScale => instance != null && instance.snapshot.style == "Defensive" ? 0.8f : 1f;
    // 贪刀型玩家收刀瞬间，守护者立即获得一次短前摇反击机会。
    public static bool GreedyCounterActive => instance != null && instance.snapshot.style == "Greedy";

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
    }

    private void OnDestroy()
    {
        PlayerProfile.ProfileUpdated -= OnProfileUpdated;
        if (instance == this) instance = null;
    }

    private void OnProfileUpdated(PlayerProfile.Snapshot next) => snapshot = next;

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F4)) showPanel = !showPanel;

        float target = 1f;
        var tracker = FindFirstObjectByType<PlayerBehaviorTracker>();
        if (tracker != null && tracker.IsRecording && tracker.LiveDuration > 8f)
        {
            float damagePerMinute = tracker.LiveDamageTaken / (tracker.LiveDuration / 60f);
            // 玩家吃得消 → 难度上浮；频繁受击/历史战败多 → 难度回落。
            target = 1f + (ExpectedDamagePerMinute - damagePerMinute) / 120f - snapshot.historicalDeathRate * 0.25f;
            target = Mathf.Clamp(target, MinDifficulty, MaxDifficulty);
        }
        difficulty = Mathf.Lerp(difficulty, target, Time.deltaTime * 0.4f);
    }

    private float BeeCooldown()
    {
        float scale = Mathf.Clamp(1f / difficulty, 0.75f, 1.25f);
        if (snapshot.style == "Defensive") scale *= 0.9f;   // 防守型 → 加压
        if (snapshot.style == "Aggressive") scale *= 1.05f; // 进攻型 → 留空间
        return Mathf.Clamp(scale, 0.7f, 1.3f);
    }

    private float GuardianCooldown()
    {
        float scale = Mathf.Clamp(1f / difficulty, 0.75f, 1.25f);
        if (snapshot.style == "Defensive") scale *= 0.85f;
        if (snapshot.style == "Aggressive") scale *= 1.1f;
        return Mathf.Clamp(scale, 0.7f, 1.3f);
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
        float height = 300f;
        var rect = new Rect(Screen.width / scale - width - 12f, 12f, width, height);
        GUI.Box(rect, GUIContent.none);
        GUILayout.BeginArea(new Rect(rect.x + 10f, rect.y + 8f, rect.width - 20f, rect.height - 16f));
        GUILayout.Label("AI 动态适配面板（F4 开关）", titleStyle);
        GUILayout.Label($"玩家风格  {PlayerProfile.StyleLabel(snapshot.style)}   置信度 {snapshot.confidence:P0}");
        GUILayout.Label($"难度系数  {difficulty:F2}  （上限 {MaxDifficulty:F2} / 下限 {MinDifficulty:F2}）");
        GUILayout.Label($"攻击频率 {snapshot.attackFrequency:F1}/分   进攻指数 {snapshot.aggression:P0}");
        GUILayout.Label($"翻滚依赖 {snapshot.rollDependency:P0}   贪刀指数 {snapshot.greed:P0}");
        GUILayout.Label($"反应延迟 {snapshot.meanReactionLatency:F2}s   平均敌距 {snapshot.meanEnemyDistance:F2}");
        GUILayout.Label($"历史对局 {snapshot.historicalSessions}   历史战败率 {snapshot.historicalDeathRate:P0}");
        GUILayout.Label("—— 蜜蜂 ——");
        GUILayout.Label($"冷却 ×{BeeCooldownScale:F2}   前摇 ×{BeeWindupScale:F2}   假动作 {BeeFeintChance:P0}");
        GUILayout.Label("—— 守护者 ——");
        GUILayout.Label($"冷却 ×{GuardianCooldownScale:F2}   前摇 ×{GuardianWindupScale:F2}   假动作 {GuardianFeintChance:P0}");
        GUILayout.Label($"翻滚冷却 ×{GuardianRollCooldownScale:F2}   投蜜冷却 ×{GuardianHoneyCooldownScale:F2}   贪刀反击 {(GreedyCounterActive ? "开" : "关")}");
        GUILayout.EndArea();
        GUI.matrix = previous;
    }
}
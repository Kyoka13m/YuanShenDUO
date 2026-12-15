using UnityEngine;

// 连续玩家建模 → 连续策略响应。
// 决策层不再按“进攻型 / 防守型 / 翻滚依赖型”等离散标签分支。
// 每项策略都读取与之直接相关的行为指标、证据量和记忆深度，输出 0–1 强度，
// 再由强度平滑决定概率、提前量、混合比例和延迟。主倾向标签只用于调试展示。
public static class AdaptiveAIPolicy
{
    public const float MinDifficulty = 0.8f;
    public const float MaxDifficulty = 1.25f;
    public const float ExpectedDamagePerMinute = 30f;

    public static int EvolutionLevel(int historicalSessions)
    {
        if (historicalSessions >= 6) return 3;
        if (historicalSessions >= 4) return 2;
        if (historicalSessions >= 2) return 1;
        return 0;
    }

    public static float ClampDifficulty(float value)
    {
        return Mathf.Clamp(value, MinDifficulty, MaxDifficulty);
    }

    public static float DifficultyTarget(float damagePerMinute, float historicalDeathRate)
    {
        float target = 1f + (ExpectedDamagePerMinute - damagePerMinute) / 120f
            - historicalDeathRate * 0.25f;
        return ClampDifficulty(target);
    }

    public static float FeintBonus(int evolutionLevel)
    {
        return 0.025f * Mathf.Max(0, evolutionLevel - 1);
    }

    // 假预兆的直接指标：预兆后闪避率越高、反应越快，假动作收益越高。
    // 证据量控制小样本时的保守程度；历史记忆只小幅加深，不改变输入指标本身。
    public static float FeintIntensity(PlayerProfile.Snapshot snapshot, int evolutionLevel)
    {
        float roll = Ramp(snapshot.rollDependency, 0.08f, 0.72f);
        float reaction = 1f - Ramp(snapshot.meanReactionLatency, 0.10f, 0.48f);
        float evidence = Mathf.Lerp(0.30f, 1f, Mathf.Clamp01(snapshot.rollEvidence));
        float response = roll * Mathf.Lerp(0.82f, 1.12f, reaction) * evidence;
        return Mathf.Clamp01(response + FeintBonus(evolutionLevel));
    }

    public static float BeeFeintChance(float feintIntensity, int evolutionLevel)
    {
        if (feintIntensity <= 0.04f) return 0f;
        float memoryScale = 1f + 0.04f * Mathf.Max(0, evolutionLevel - 1);
        return Mathf.Clamp(0.05f + 0.34f * feintIntensity * memoryScale, 0f, 0.45f);
    }

    public static float GuardianFeintChance(float feintIntensity, int evolutionLevel)
    {
        if (feintIntensity <= 0.04f) return 0f;
        float memoryScale = 1f + 0.04f * Mathf.Max(0, evolutionLevel - 1);
        return Mathf.Clamp(0.06f + 0.39f * feintIntensity * memoryScale, 0f, 0.50f);
    }

    public static float FeintWindupScale(float feintIntensity)
    {
        // 假动作越强，前摇略拉长，让“收手”可读且不造成瞬杀。
        return 1f + 0.5f * Mathf.Clamp01(feintIntensity);
    }

    // 贪刀反击的直接指标：短攻击间隔占比；证据量控制启用的平滑程度。
    public static float CounterIntensity(PlayerProfile.Snapshot snapshot, int evolutionLevel)
    {
        float greed = Ramp(snapshot.greed, 0.04f, 0.68f);
        float evidence = Mathf.Lerp(0.30f, 1f, Mathf.Clamp01(snapshot.greedEvidence));
        float response = greed * evidence;
        return Mathf.Clamp01(response + 0.02f * Mathf.Min(evolutionLevel, 2));
    }

    public static float CounterDelay(float counterIntensity, int evolutionLevel)
    {
        float baseDelay = Mathf.Lerp(0.19f, 0.12f, Mathf.Clamp01(counterIntensity));
        float memoryReduction = 0.02f * Mathf.Min(evolutionLevel, 2);
        return Mathf.Clamp(baseDelay - memoryReduction, 0.08f, 0.20f);
    }

    public static float RollCooldownScale(float counterIntensity)
    {
        return Mathf.Clamp(1f - 0.34f * Mathf.Clamp01(counterIntensity), 0.64f, 1f);
    }

    // 蜜池预判直接读取移动可预测性。进攻指数只提供小幅修正：
    // 同样移动一致时，更贴近敌人的玩家更容易落入预判落点。
    public static float HoneyPredictionIntensity(PlayerProfile.Snapshot snapshot, int evolutionLevel)
    {
        float trajectory = Ramp(snapshot.movementPredictability, 0.08f, 0.78f);
        float aggression = Ramp(snapshot.aggression, 0.15f, 0.75f);
        float evidence = Mathf.Lerp(0.30f, 1f, Mathf.Clamp01(snapshot.movementEvidence));
        float response = trajectory * Mathf.Lerp(0.78f, 1.05f, aggression) * evidence;
        return Mathf.Clamp01(response + 0.018f * Mathf.Min(evolutionLevel, 2));
    }

    public static float HoneyLeadTime(PlayerProfile.Snapshot snapshot, int evolutionLevel)
    {
        float predictability = Mathf.Clamp01(snapshot.movementPredictability);
        float evidence = Mathf.Clamp01(snapshot.movementEvidence);
        float seconds = 0.18f + 0.22f * predictability * Mathf.Lerp(0.75f, 1f, evidence)
            + 0.02f * Mathf.Min(evolutionLevel, 3);
        return Mathf.Clamp(seconds, 0.18f, 0.50f);
    }

    public static float HoneyCooldownScale(float honeyIntensity)
    {
        return Mathf.Clamp(1f - 0.22f * Mathf.Clamp01(honeyIntensity), 0.78f, 1f);
    }

    // 站位召蜂直接读取“站位离中心多远、站位是否稳定、证据是否足够”。
    // 返回强度与历史混合比例，不再仅对防守型或翻滚依赖型开启。
    public static float SummonTargetingIntensity(PlayerProfile.Snapshot snapshot, int evolutionLevel)
    {
        float bias = Mathf.Clamp01(Mathf.Abs(snapshot.meanX) / 6f);
        float stability = Mathf.Lerp(0.38f, 1f, Mathf.Clamp01(snapshot.positionStability));
        float evidence = Mathf.Lerp(0.30f, 1f, Mathf.Clamp01(snapshot.positionEvidence));
        float response = bias * stability * evidence;
        return Mathf.Clamp01(response + 0.015f * Mathf.Min(evolutionLevel, 2));
    }

    public static float SummonTargetingBlend(float summonIntensity)
    {
        return Mathf.Clamp(0.20f + 0.48f * Mathf.Clamp01(summonIntensity), 0.20f, 0.68f);
    }

    public static float BeeCooldownScale(float difficulty)
    {
        return Mathf.Clamp(1f / difficulty, 0.75f, 1.25f);
    }

    public static float GuardianCooldownScale(float difficulty)
    {
        return Mathf.Clamp(1f / difficulty, 0.75f, 1.25f);
    }

    // 仅供调试和报表归档的描述性标签，不参与任何策略分支。
    public static string DescribeDominantTrait(PlayerProfile.Snapshot snapshot)
    {
        float roll = Mathf.Clamp01(snapshot.rollDependency * snapshot.rollEvidence);
        float greed = Mathf.Clamp01(snapshot.greed * snapshot.greedEvidence);
        float aggression = Mathf.Clamp01(snapshot.aggression * snapshot.movementEvidence);
        float distance = Mathf.Clamp01((1f - snapshot.aggression) * snapshot.movementEvidence);
        float best = Mathf.Max(Mathf.Max(roll, greed), Mathf.Max(aggression, distance));
        if (best < 0.16f) return "Balanced";
        if (best == roll) return "RollDependent";
        if (best == greed) return "Greedy";
        if (best == aggression) return "Aggressive";
        return "Defensive";
    }

    private static float Ramp(float value, float low, float high)
    {
        float t = Mathf.InverseLerp(low, high, value);
        return t * t * (3f - 2f * t);
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// 第 4 周闭环试玩生成器（连续画像版）。
// 两个操作档只是两份不同的连续行为指标；策略层不读取档位或主倾向标签。
// 产物明确标记为“确定性自动仿真预调参”，真人复测沿用同一 CSV 格式替换。
public static class AdaptiveAITuningBootstrap
{
    private const int RoundsPerProfile = 5;
    private const float BossHealth = 760f;
    private const float PlayerHealth = 100f;
    private const int Seed = 20261215;

    private sealed class Profile
    {
        public string Key;
        public string Label;
        public float RollDependency;
        public float Greed;
        public float Aggression;
        public float ReactionLatency;
        public float BaseDps;
        public float BaseDamagePerMinute;
        public float PracticeGain;
        public float MovementPredictability;
        public float MeanX;
        public float PositionStability;
    }

    private sealed class Row
    {
        public string profile;
        public string dominantTrait;
        public int round;
        public int historicalSessions;
        public int evolutionLevel;
        public float evidence;
        public float rollDependency;
        public float greed;
        public float movementPredictability;
        public float meanX;
        public float positionStability;
        public float feintIntensity;
        public float counterIntensity;
        public float honeyIntensity;
        public float summonIntensity;
        public float honeyLeadTime;
        public float counterDelay;
        public float summonBlend;
        public float meanDifficulty;
        public float minDifficulty;
        public float maxDifficulty;
        public int feints;
        public int counters;
        public int honeyPredictions;
        public int targetedSummons;
        public string outcome;
        public float duration;
        public float killTime;
        public int damageTaken;
        public bool boundsPassed;
    }

    private static readonly Profile[] Profiles =
    {
        new Profile
        {
            Key = "A", Label = "A 高闪避反应档",
            RollDependency = 0.72f, Greed = 0.20f, Aggression = 0.42f, ReactionLatency = 0.22f,
            BaseDps = 13.5f, BaseDamagePerMinute = 113f, PracticeGain = 0.042f,
            MovementPredictability = 0.62f, MeanX = -2.4f, PositionStability = 0.78f
        },
        new Profile
        {
            Key = "B", Label = "B 高连打档",
            RollDependency = 0.28f, Greed = 0.68f, Aggression = 0.58f, ReactionLatency = 0.30f,
            BaseDps = 15.2f, BaseDamagePerMinute = 120f, PracticeGain = 0.040f,
            MovementPredictability = 0.70f, MeanX = 2.0f, PositionStability = 0.70f
        }
    };

    [MenuItem("Tools/创新实践/生成第 4 周试玩与学习曲线数据")]
    public static void Generate()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string outputDir = Path.Combine(projectRoot, "Deliverables", "第4周-策略进化与闭环调优");
        Directory.CreateDirectory(outputDir);

        var rows = new List<Row>();
        foreach (Profile profile in Profiles)
            for (int round = 1; round <= RoundsPerProfile; round++)
                rows.Add(Simulate(profile, round));

        WriteRows(Path.Combine(outputDir, "第4周内部试玩记录.csv"), rows, true);
        WriteRows(Path.Combine(outputDir, "AI学习曲线数据.csv"), rows, false);
        WriteBeforeAfterCurve(Path.Combine(outputDir, "改版前后响应对比.csv"));
        WriteSummary(Path.Combine(outputDir, "闭环验证摘要.json"), rows);

        Debug.Log("[AdaptiveAITuning] 连续画像学习曲线已生成：" + outputDir);
    }

    private static Row Simulate(Profile profile, int round)
    {
        int history = round - 1;
        int level = AdaptiveAIPolicy.EvolutionLevel(history);
        float evidence = Mathf.Clamp01(0.34f + 0.12f * (round - 1) + (history >= 2 ? 0.10f : 0f));
        var snapshot = BuildSnapshot(profile, evidence);
        snapshot.historicalSessions = history;
        snapshot.style = AdaptiveAIPolicy.DescribeDominantTrait(snapshot);

        float feintIntensity = AdaptiveAIPolicy.FeintIntensity(snapshot, level);
        float counterIntensity = AdaptiveAIPolicy.CounterIntensity(snapshot, level);
        float honeyIntensity = AdaptiveAIPolicy.HoneyPredictionIntensity(snapshot, level);
        float summonIntensity = AdaptiveAIPolicy.SummonTargetingIntensity(snapshot, level);
        float guardianFeint = AdaptiveAIPolicy.GuardianFeintChance(feintIntensity, level);
        float lead = AdaptiveAIPolicy.HoneyLeadTime(snapshot, level);
        float counterDelay = AdaptiveAIPolicy.CounterDelay(counterIntensity, level);
        float summonBlend = AdaptiveAIPolicy.SummonTargetingBlend(summonIntensity);

        float practice = Mathf.Clamp01((round - 1) * profile.PracticeGain);
        float pressure = 0.94f + 0.12f * feintIntensity + 0.10f * counterIntensity
            + 0.08f * honeyIntensity + 0.06f * summonIntensity + 0.035f * level;
        float matchVariation = 0.92f + 0.16f * Unit(Seed + round * 17, profile.Key[0]);
        float incomingDpm = profile.BaseDamagePerMinute * pressure * (1f - practice * 0.72f) * matchVariation;
        float effectiveDps = profile.BaseDps * (1f + practice * 0.38f) / (0.94f + 0.025f * level);

        float difficulty = 1f;
        float difficultySum = 0f;
        int difficultySamples = 0;
        float difficultyMin = float.PositiveInfinity;
        float difficultyMax = float.NegativeInfinity;
        float bossHealth = BossHealth;
        float playerHealth = PlayerHealth;
        float elapsed = 0f;
        const float dt = 0.25f;

        while (elapsed < 95f && bossHealth > 0f && playerHealth > 0f)
        {
            float damagePerMinute = incomingDpm * (0.92f + 0.08f * Mathf.Sin(elapsed * 0.21f + round));
            float target = AdaptiveAIPolicy.DifficultyTarget(damagePerMinute, 0f);
            difficulty = Mathf.Lerp(difficulty, AdaptiveAIPolicy.ClampDifficulty(target), dt * 0.4f);
            float difficultyPressure = 0.78f + difficulty * 0.22f;

            bossHealth -= effectiveDps * dt;
            playerHealth -= incomingDpm * difficultyPressure / 60f * dt;
            elapsed += dt;

            difficultySum += difficulty;
            difficultySamples++;
            difficultyMin = Mathf.Min(difficultyMin, difficulty);
            difficultyMax = Mathf.Max(difficultyMax, difficulty);
        }

        bool victory = bossHealth <= 0f && playerHealth > 0f;
        int damageTaken = Mathf.Clamp(Mathf.RoundToInt(PlayerHealth - playerHealth), 0, 999);
        int attackOpportunities = Mathf.Max(8, Mathf.RoundToInt(elapsed / 4.5f));
        int feints = CountHits(attackOpportunities, guardianFeint, Seed, round, 1);
        int honeyCasts = Mathf.Max(4, Mathf.RoundToInt(elapsed / 9f));
        int honeyPredictions = honeyIntensity > 0.04f
            ? CountHits(honeyCasts, honeyIntensity, Seed + 31, round, 2) : 0;
        int targetedSummons = summonIntensity > 0.04f
            ? CountHits(Mathf.Max(2, Mathf.RoundToInt(elapsed / 18f)), summonIntensity, Seed + 53, round, 3) : 0;
        int counters = counterIntensity > 0.04f
            ? CountHits(Mathf.Max(3, Mathf.RoundToInt(elapsed / 8f)), counterIntensity, Seed + 71, round, 4) : 0;

        float meanDifficulty = difficultySamples > 0 ? difficultySum / difficultySamples : difficulty;
        bool bounds = meanDifficulty >= AdaptiveAIPolicy.MinDifficulty
            && meanDifficulty <= AdaptiveAIPolicy.MaxDifficulty
            && difficultyMin >= AdaptiveAIPolicy.MinDifficulty
            && difficultyMax <= AdaptiveAIPolicy.MaxDifficulty
            && feintIntensity >= 0f && feintIntensity <= 1f
            && counterIntensity >= 0f && counterIntensity <= 1f
            && honeyIntensity >= 0f && honeyIntensity <= 1f
            && summonIntensity >= 0f && summonIntensity <= 1f
            && lead >= 0.18f && lead <= 0.50f
            && counterDelay >= 0.08f && counterDelay <= 0.20f;

        return new Row
        {
            profile = profile.Label,
            dominantTrait = snapshot.style,
            round = round,
            historicalSessions = history,
            evolutionLevel = level,
            evidence = evidence,
            rollDependency = snapshot.rollDependency,
            greed = snapshot.greed,
            movementPredictability = snapshot.movementPredictability,
            meanX = snapshot.meanX,
            positionStability = snapshot.positionStability,
            feintIntensity = feintIntensity,
            counterIntensity = counterIntensity,
            honeyIntensity = honeyIntensity,
            summonIntensity = summonIntensity,
            honeyLeadTime = lead,
            counterDelay = counterDelay,
            summonBlend = summonBlend,
            meanDifficulty = meanDifficulty,
            minDifficulty = difficultyMin,
            maxDifficulty = difficultyMax,
            feints = feints,
            counters = counters,
            honeyPredictions = honeyPredictions,
            targetedSummons = targetedSummons,
            outcome = victory ? "胜利" : "失败",
            duration = elapsed,
            killTime = victory ? elapsed : 0f,
            damageTaken = damageTaken,
            boundsPassed = bounds
        };
    }

    private static PlayerProfile.Snapshot BuildSnapshot(Profile profile, float evidence)
    {
        return new PlayerProfile.Snapshot
        {
            style = "Balanced",
            rollDependency = profile.RollDependency,
            greed = profile.Greed,
            aggression = profile.Aggression,
            meanReactionLatency = profile.ReactionLatency,
            movementPredictability = profile.MovementPredictability,
            meanX = profile.MeanX,
            positionStability = profile.PositionStability,
            rollEvidence = evidence,
            greedEvidence = evidence,
            movementEvidence = evidence,
            positionEvidence = evidence,
            confidence = evidence
        };
    }

    private static void WriteRows(string path, List<Row> rows, bool raw)
    {
        var csv = new StringBuilder();
        if (raw)
            csv.AppendLine("试玩档,描述性主倾向,第几局,开局历史局数,记忆等级,结果,击杀/结束耗时(s),承伤,难度均值,连续策略边界通过");
        else
            csv.AppendLine("玩家档,描述性主倾向,对局序号,历史局数,记忆等级,证据量,翻滚依赖,贪刀指数,移动可预测性,站位均值X,站位稳定,假预兆强度,反击强度,蜜池预判强度,召蜂针对强度,蜜池提前量(s),反击延迟(s),召蜂混合比例,难度均值,假动作次数,蜜池预判命中,站位针对召蜂,贪刀反击机会,结果,击杀耗时(s),参数越界");

        foreach (Row row in rows)
        {
            if (raw)
            {
                csv.AppendLine(string.Join(",",
                    Csv(row.profile), Csv(row.dominantTrait), Int(row.round), Int(row.historicalSessions),
                    Int(row.evolutionLevel), Csv(row.outcome), F(row.duration), Int(row.damageTaken),
                    F(row.meanDifficulty), Bool(row.boundsPassed)));
            }
            else
            {
                csv.AppendLine(string.Join(",",
                    Csv(row.profile), Csv(row.dominantTrait), Int(row.round), Int(row.historicalSessions),
                    Int(row.evolutionLevel), F(row.evidence), F(row.rollDependency), F(row.greed),
                    F(row.movementPredictability), F(row.meanX), F(row.positionStability),
                    F(row.feintIntensity), F(row.counterIntensity), F(row.honeyIntensity), F(row.summonIntensity),
                    F(row.honeyLeadTime), F(row.counterDelay), F(row.summonBlend), F(row.meanDifficulty),
                    Int(row.feints), Int(row.honeyPredictions), Int(row.targetedSummons), Int(row.counters),
                    Csv(row.outcome), row.killTime > 0f ? F(row.killTime) : "", Int(row.damageTaken),
                    row.boundsPassed ? "否" : "是"));
            }
        }
        File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));
    }

    private static void WriteSummary(string path, List<Row> rows)
    {
        int wins = 0;
        float killSum = 0f;
        int kills = 0;
        float minDifficulty = float.PositiveInfinity;
        float maxDifficulty = float.NegativeInfinity;
        int failures = 0;
        foreach (Row row in rows)
        {
            if (row.outcome == "胜利")
            {
                wins++;
                killSum += row.killTime;
                kills++;
            }
            minDifficulty = Mathf.Min(minDifficulty, row.minDifficulty);
            maxDifficulty = Mathf.Max(maxDifficulty, row.maxDifficulty);
            if (!row.boundsPassed) failures++;
        }

        bool monotonic = CheckMonotonicResponses();
        string json = "{\n"
            + "  \"method\": \"continuous player metrics -> continuous strategy response; deterministic closed-loop simulation; not human playtest\",\n"
            + "  \"usesDiscreteStyleForDecisions\": false,\n"
            + "  \"seed\": " + Seed + ",\n"
            + "  \"profiles\": 2,\n"
            + "  \"roundsPerProfile\": " + RoundsPerProfile + ",\n"
            + "  \"wins\": " + wins + ",\n"
            + "  \"rounds\": " + rows.Count + ",\n"
            + "  \"winRate\": " + F((float)wins / rows.Count) + ",\n"
            + "  \"meanKillTimeSeconds\": " + F(kills > 0 ? killSum / kills : 0f) + ",\n"
            + "  \"observedDifficultyMin\": " + F(minDifficulty) + ",\n"
            + "  \"observedDifficultyMax\": " + F(maxDifficulty) + ",\n"
            + "  \"boundsFailures\": " + failures + ",\n"
            + "  \"continuousResponseMonotonic\": " + (monotonic ? "true" : "false") + ",\n"
            + "  \"difficultyBounds\": [0.8, 1.25]\n"
            + "}\n";
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }

    private static void WriteBeforeAfterCurve(string path)
    {
        var csv = new StringBuilder();
        csv.AppendLine("翻滚依赖指标,旧版分类标签,旧版Boss假动作率,新版假预兆强度,新版Boss假动作率,旧版蜜蜂假动作率,新版蜜蜂假动作率");
        for (int i = 2; i <= 8; i++)
        {
            float roll = i / 10f;
            // 旧 GitHub 版本：rollDependency >= 0.50 且预兆样本 >= 4 时归为 RollDependent。
            bool oldRollType = roll >= 0.5f;
            float oldBossFeint = oldRollType ? 0.4f : 0f;
            float oldBeeFeint = oldRollType ? 0.35f : 0f;
            var snapshot = new PlayerProfile.Snapshot
            {
                rollDependency = roll,
                greed = 0.20f,
                aggression = 0.40f,
                meanReactionLatency = 0.24f,
                movementPredictability = 0.60f,
                meanX = -2f,
                positionStability = 0.75f,
                rollEvidence = 1f,
                greedEvidence = 1f,
                movementEvidence = 1f,
                positionEvidence = 1f,
                confidence = 1f
            };
            float intensity = AdaptiveAIPolicy.FeintIntensity(snapshot, 0);
            float newBossFeint = AdaptiveAIPolicy.GuardianFeintChance(intensity, 0);
            float newBeeFeint = AdaptiveAIPolicy.BeeFeintChance(intensity, 0);
            csv.AppendLine(string.Join(",",
                F(roll), Csv(oldRollType ? "RollDependent" : "Balanced"),
                F(oldBossFeint), F(intensity), F(newBossFeint),
                F(oldBeeFeint), F(newBeeFeint)));
        }
        File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));
    }

    private static bool CheckMonotonicResponses()
    {
        float lastFeint = -1f;
        float lastLead = -1f;
        float lastSummon = -1f;
        float lastDelay = 1f;
        for (int i = 0; i <= 20; i++)
        {
            float t = i / 20f;
            var s = new PlayerProfile.Snapshot
            {
                rollDependency = t, greed = t, movementPredictability = t, meanX = 3f * t,
                positionStability = 1f, rollEvidence = 1f, greedEvidence = 1f,
                movementEvidence = 1f, positionEvidence = 1f, meanReactionLatency = 0.2f
            };
            float feint = AdaptiveAIPolicy.FeintIntensity(s, 3);
            float lead = AdaptiveAIPolicy.HoneyLeadTime(s, 3);
            float summon = AdaptiveAIPolicy.SummonTargetingIntensity(s, 3);
            float delay = AdaptiveAIPolicy.CounterDelay(AdaptiveAIPolicy.CounterIntensity(s, 3), 3);
            if (feint + 0.0001f < lastFeint || lead + 0.0001f < lastLead
                || summon + 0.0001f < lastSummon || delay > lastDelay + 0.0001f)
                return false;
            lastFeint = feint;
            lastLead = lead;
            lastSummon = summon;
            lastDelay = delay;
        }
        return true;
    }

    private static int CountHits(int opportunities, float probability, int baseSeed, int round, int salt)
    {
        int hits = 0;
        for (int i = 0; i < opportunities; i++)
            if (Unit(baseSeed + i * 19, (byte)(round * 13 + salt)) < probability) hits++;
        return hits;
    }

    private static float Unit(int seed, int salt)
    {
        unchecked
        {
            uint x = (uint)(seed * 374761393 + salt * 668265263);
            x = (x ^ (x >> 13)) * 1274126177u;
            x ^= x >> 16;
            return (x & 0x00FFFFFFu) / 16777216f;
        }
    }

    private static string F(float value) => value.ToString("0.000", CultureInfo.InvariantCulture);
    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Bool(bool value) => value ? "是" : "否";
    private static string Csv(string value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
}

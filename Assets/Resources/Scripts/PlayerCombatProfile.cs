using System;
using System.Collections.Generic;
using UnityEngine;
using static PlayerBehaviorTracker;

public enum CombatStyle { Observing, Aggressive, Defensive, DashReliant, Greedy }

// Raw counts are additive across rounds. All four displayed metrics use the
// same evidence and denominators as the guardian's decision.
[Serializable]
public sealed class PlayerCombatProfile
{
    public float combatSeconds, closeSeconds, travel;
    public int attacks, mobilityActions, dashWindows, dashResponses, meleeWindows, punishedAttacks;

    public float AttacksPerMinute => combatSeconds > 0 ? 60f * attacks / combatSeconds : 0f;
    public float Aggression => combatSeconds > 0 ? closeSeconds / combatSeconds : 0f;
    public float DashReliance => dashWindows > 0 ? (float)dashResponses / dashWindows : 0f;
    public float Greed => meleeWindows > 0 ? (float)punishedAttacks / meleeWindows : 0f;

    public CombatStyle Style
    {
        get
        {
            if (combatSeconds < 8f) return CombatStyle.Observing;
            bool oftenDashes = dashWindows >= 4 && dashResponses >= 3 && DashReliance >= 0.55f;
            bool oftenPunished = meleeWindows >= 4 && punishedAttacks >= 2 && Greed >= 0.35f;
            if (oftenPunished && (!oftenDashes || Greed / 0.35f >= DashReliance / 0.55f))
                return CombatStyle.Greedy;
            if (oftenDashes) return CombatStyle.DashReliant;
            if (attacks >= 4 && AttacksPerMinute >= 40f && Aggression >= 0.4f) return CombatStyle.Aggressive;
            if (Aggression <= 0.48f && AttacksPerMinute <= 38f && (travel >= 4f || mobilityActions >= 3 || attacks >= 3))
                return CombatStyle.Defensive;
            return CombatStyle.Observing;
        }
    }

    public void Add(PlayerCombatProfile round)
    {
        combatSeconds += round.combatSeconds;
        closeSeconds += round.closeSeconds;
        travel += round.travel;
        attacks += round.attacks;
        mobilityActions += round.mobilityActions;
        dashWindows += round.dashWindows;
        dashResponses += round.dashResponses;
        meleeWindows += round.meleeWindows;
        punishedAttacks += round.punishedAttacks;
    }

    public static PlayerCombatProfile Analyze(SessionLog log)
    {
        var result = new PlayerCombatProfile();
        if (log?.summary == null || log.samples == null || log.events == null) return result;
        float end = log.summary.duration;
        if (!(end > 0f) || float.IsInfinity(end)) return result;
        result.CountCombat(log.samples, log.events, end);
        result.CountThreats(log, end);
        return result;
    }

    // A sample represents the time since the preceding sample, capped at two
    // ticks across a stall. Actions are counted only inside those same intervals.
    private void CountCombat(List<PositionSample> samples, List<BehaviorEvent> events, float end)
    {
        int nextEvent = 0;
        float previousTime = 0f;
        PositionSample previous = null;
        foreach (var sample in samples)
        {
            if (sample == null || !(sample.t > previousTime && sample.t <= end)) continue;
            float start = Mathf.Max(previousTime, sample.t - 2f * SampleInterval);
            bool hasEnemy = HasEnemy(sample);
            if (hasEnemy)
            {
                combatSeconds += sample.t - start;
                if (sample.enemyDist <= AggressionDistance) closeSeconds += sample.t - start;
                if (previousTime >= start && HasEnemy(previous)) travel += Mathf.Abs(sample.x - previous.x);
            }
            while (nextEvent < events.Count)
            {
                var action = events[nextEvent];
                if (action != null && action.t > sample.t) break;
                nextEvent++;
                if (!hasEnemy || action == null || !(action.t >= start)) continue;
                if (action.type == "attack") attacks++;
                else if (IsEvasion(action.type)) mobilityActions++;
            }
            previousTime = sample.t;
            previous = sample;
        }
    }

    private static bool HasEnemy(PositionSample sample) =>
        sample != null && sample.enemyDist >= 0f && !float.IsInfinity(sample.enemyDist);

    private static bool IsDash(string type) => type == "dash" || type == "air_dash";
    private static bool IsEvasion(string type) => IsDash(type) || type == "jump" || type == "air_jump";

    private void CountThreats(SessionLog log, float end)
    {
        // v1 did not record dash availability. A performed dash is positive
        // evidence that the ability was unlocked in that round.
        bool legacy = log.schemaVersion < 2;
        bool legacyDash = legacy && log.events.Exists(e => e != null && IsDash(e.type));
        float lastDashWindowEnd = float.NegativeInfinity;
        float lastLegacyMeleeEnd = float.NegativeInfinity;
        for (int i = 0; i < log.events.Count; i++)
        {
            var cue = log.events[i];
            if (cue == null || cue.type != "telegraph" || !(cue.t >= 0f && cue.t <= end)) continue;
            bool melee = cue.detail == "bee_attack" || cue.detail == "boss_melee";
            if (!melee && cue.detail != "boss_honey") continue;
            if ((legacy ? legacyDash : cue.dashReady) && cue.t > lastDashWindowEnd)
            {
                lastDashWindowEnd = cue.t + ReactionWindow;
                CountDashWindow(log.events, i, end);
            }
            if (!melee || (legacy && cue.t <= lastLegacyMeleeEnd)) continue;
            // Old files lack source IDs. Use a single non-overlapping window
            // and the shipped windup instead of crediting one hit to many bees.
            float windup = legacy ? (cue.detail == "bee_attack" ? 0.18f : 0.30f) : cue.value;
            if (!(windup > 0f)) continue;
            lastLegacyMeleeEnd = cue.t + windup + HitGrace;
            CountMeleeWindow(log.events, i, windup, end, legacy);
        }
    }

    private const float HitGrace = 0.12f; // Allow the first damage update after windup.

    private void CountDashWindow(List<BehaviorEvent> events, int index, float end)
    {
        float until = events[index].t + ReactionWindow;
        for (int j = index + 1; j < events.Count; j++)
        {
            var action = events[j];
            if (action == null) continue;
            if (action.t > until || action.t > end) break;
            if (!IsEvasion(action.type) && action.type != "player_hit") continue;
            dashWindows++;
            if (IsDash(action.type)) dashResponses++;
            return;
        }
        if (end >= until) dashWindows++;
    }

    private void CountMeleeWindow(List<BehaviorEvent> events, int index, float windup, float end, bool legacy)
    {
        var cue = events[index];
        float impact = cue.t + windup;
        bool committed = false;
        for (int j = index + 1; j < events.Count; j++)
        {
            var action = events[j];
            if (action == null) continue;
            if (action.t > impact + HitGrace || action.t > end) break;
            if (action.type == "attack" && action.t <= impact) committed = true;
            if (IsEvasion(action.type)) committed = false;
            if (action.type != "player_hit" || (!legacy && action.sourceId != cue.sourceId)) continue;
            meleeWindows++;
            if (committed && action.value > 0f && action.t >= impact - 0.04f) punishedAttacks++;
            return;
        }
        if (end >= impact + HitGrace) meleeWindows++;
    }

    public static string Label(CombatStyle style) => style switch
    {
        CombatStyle.Aggressive => "进攻型",
        CombatStyle.Defensive => "防守型",
        CombatStyle.DashReliant => "翻滚依赖型",
        CombatStyle.Greedy => "贪刀型",
        _ => "观察中"
    };

    public static string Tactic(CombatStyle style) => style switch
    {
        CombatStyle.Aggressive => "翻滚脱身",
        CombatStyle.Defensive => "加速追击",
        CombatStyle.DashReliant => "宽幅蜜池",
        CombatStyle.Greedy => "近身连压",
        _ => "常规招式"
    };
}

using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using static PlayerBehaviorTracker;

public class PlayerCombatProfileTests
{
    private static SessionLog Round(float distance = 1f, int seconds = 16)
    {
        var log = new SessionLog
        {
            summary = new SessionSummary { duration = seconds, outcome = "defeat" },
            events = new List<BehaviorEvent>(),
            samples = new List<PositionSample>()
        };
        for (int i = 1; i <= seconds * 4; i++)
            log.samples.Add(new PositionSample { t = i * .25f, x = Mathf.PingPong(i * .25f, 6), enemyDist = distance });
        return log;
    }

    private static void Event(SessionLog log, float time, string type, string detail = null, float value = 0, int source = 1)
    {
        log.events.Add(new BehaviorEvent { t = time, type = type, detail = detail, value = value, sourceId = source, dashReady = true });
    }

    private static PlayerCombatProfile Read(SessionLog log) =>
        PlayerCombatProfile.Analyze(JsonUtility.FromJson<SessionLog>(JsonUtility.ToJson(log)));

    [TestCase(CombatStyle.Aggressive)]
    [TestCase(CombatStyle.Defensive)]
    [TestCase(CombatStyle.DashReliant)]
    [TestCase(CombatStyle.Greedy)]
    public void DistinctTimelinesSurviveJsonRoundTrip(CombatStyle style)
    {
        var log = Round(style == CombatStyle.Defensive ? 5f : 1f);
        for (int i = 1; i < 16; i++)
        {
            if (style != CombatStyle.Defensive) Event(log, i, "telegraph", "boss_melee", .3f);
            if (style == CombatStyle.DashReliant) Event(log, i + .1f, "dash");
            else if (style == CombatStyle.Greedy)
            {
                Event(log, i + .1f, "attack");
                Event(log, i + .31f, "player_hit", value: 10);
            }
            else if (style == CombatStyle.Aggressive || i % 5 == 0) Event(log, i + .6f, "attack");
        }
        Assert.AreEqual(style, Read(log).Style);
    }

    [Test]
    public void NoEnemyTimeAndAttacksDoNotChangeFrequency()
    {
        var log = Round();
        foreach (var sample in log.samples) if (sample.t <= 8) sample.enemyDist = -1;
        for (int i = 1; i <= 16; i++) Event(log, i, "attack");
        var p = Read(log);
        Assert.AreEqual(8f, p.combatSeconds);
        Assert.AreEqual(8, p.attacks);
        Assert.AreEqual(60f, p.AttacksPerMinute);
    }

    [TestCase(1)]
    [TestCase(2)]
    public void OverlappingCuesAndJumpThenDashCountAsOneNonDashResponse(int version)
    {
        var log = Round();
        log.schemaVersion = version;
        Event(log, 1, "telegraph", "bee_attack", .18f);
        Event(log, 1.02f, "telegraph", "bee_attack", .18f, 2);
        Event(log, 1.1f, "jump");
        Event(log, 1.2f, "air_dash");
        Event(log, 2, "telegraph", "boss_summon", .7f);
        Event(log, 2.2f, "attack");
        Event(log, 2.3f, "player_hit", value: 10);
        var p = Read(log);
        Assert.AreEqual(1, p.dashWindows);
        Assert.AreEqual(0, p.dashResponses);
        Assert.AreEqual(0, p.punishedAttacks);
    }

    [Test]
    public void LockedDashUnrelatedDamageAndIncompleteWindowsAreExcluded()
    {
        var log = Round();
        Event(log, 3, "telegraph", "boss_melee", .3f);
        log.events[0].dashReady = false;
        Event(log, 3.1f, "attack");
        Event(log, 3.31f, "player_hit", value: 10, source: 2);
        Event(log, 15.95f, "telegraph", "bee_attack", .18f);
        var p = Read(log);
        Assert.AreEqual(0, p.dashWindows);
        Assert.AreEqual(1, p.meleeWindows);
        Assert.AreEqual(0, p.punishedAttacks);
    }

    [Test]
    public void SparseAndInactiveSessionsHaveNoStyle()
    {
        Assert.AreEqual(CombatStyle.Observing, Read(Round(6, 2)).Style);
        var idle = Round(7);
        foreach (var sample in idle.samples) sample.x = 0;
        Assert.AreEqual(CombatStyle.Observing, Read(idle).Style);
    }

    [Test]
    public void FlashWindowIncludesHalfASecondButExcludesLateDashes()
    {
        var log = Round();
        Event(log, 2f, "telegraph", "boss_honey", .55f);
        Event(log, 2.5f, "dash");
        Event(log, 4f, "telegraph", "boss_honey", .55f);
        Event(log, 4.51f, "dash");
        var p = Read(log);
        Assert.AreEqual(2, p.dashWindows);
        Assert.AreEqual(1, p.dashResponses);
    }

    [Test]
    public void MemoryPoolsExposureInsteadOfAveragingPercentages()
    {
        var total = Read(Round(5, 24));
        total.Add(Read(Round(1, 8)));
        Assert.AreEqual(.25f, total.Aggression);
    }
}

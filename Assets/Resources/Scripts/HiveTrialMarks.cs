using System;

[Flags]
public enum HiveBadges { None = 0, Unscathed = 1, SummonBreaker = 2 }

[Serializable]
public struct HiveTrialMarks
{
    // A legacy save has no timed segments. A measured segment can legitimately be zero.
    public bool hasBeeTime;
    public int beeCentiseconds;
    public bool hasGuardianTime;
    public int guardianCentiseconds;
    public HiveBadges badges;

    public int? BeeTime => hasBeeTime ? beeCentiseconds : (int?)null;
    public int? GuardianTime => hasGuardianTime ? guardianCentiseconds : (int?)null;

    private bool BeatsBeeTime(HiveTrialMarks previous) =>
        hasBeeTime && (!previous.hasBeeTime || beeCentiseconds < previous.beeCentiseconds);

    private bool BeatsGuardianTime(HiveTrialMarks previous) =>
        hasGuardianTime && (!previous.hasGuardianTime || guardianCentiseconds < previous.guardianCentiseconds);

    public bool AddsTo(HiveTrialMarks previous) =>
        BeatsBeeTime(previous) || BeatsGuardianTime(previous) || (badges & ~previous.badges) != 0;

    public void Include(HiveTrialMarks run)
    {
        if (run.BeatsBeeTime(this))
        {
            hasBeeTime = true;
            beeCentiseconds = run.beeCentiseconds;
        }
        if (run.BeatsGuardianTime(this))
        {
            hasGuardianTime = true;
            guardianCentiseconds = run.guardianCentiseconds;
        }
        badges |= run.badges;
    }

    public bool IsValid => beeCentiseconds >= 0 && guardianCentiseconds >= 0 &&
        (!hasGuardianTime || hasBeeTime) && (badges & ~(HiveBadges.Unscathed | HiveBadges.SummonBreaker)) == 0;
}

public sealed class HiveRoundResult
{
    public HiveVictory Victory { get; }
    public HiveTrialMarks Marks { get; }
    public HiveTrialMarks PreviousBests { get; internal set; }

    internal HiveRoundResult(HiveVictory victory, HiveTrialMarks marks, HiveTrialMarks previous)
    {
        Victory = victory;
        Marks = marks;
        PreviousBests = previous;
    }
}

using System;

public enum HiveReward { GroundDash, Vitality, DoubleJump, AttackSpeed, FastFall, AirDash }

public static class HiveGrowth
{
    // The last attack-speed reward completes the campaign.
    public const int MaxLevel = 23;
    public const int GroundDashLevel = 2;
    public const int DoubleJumpLevel = 4;
    public const int FastFallLevel = 6;
    public const int AirDashLevel = 8;

    public static long RequiredExperience(int level) => 100L + 40L * (level - 1);
    public static long BossExperience(int level) => RequiredExperience(level) + 20;

    public static HiveReward RewardAt(int level)
    {
        switch (level)
        {
            case GroundDashLevel: return HiveReward.GroundDash;
            case DoubleJumpLevel: return HiveReward.DoubleJump;
            case FastFallLevel: return HiveReward.FastFall;
            case AirDashLevel: return HiveReward.AirDash;
            case 5:
            case 9: return HiveReward.AttackSpeed;
            default:
                return level >= 11 && level <= 23 && level % 2 == 1
                    ? HiveReward.AttackSpeed : HiveReward.Vitality;
        }
    }

    public static int BonusHealth(int level)
    {
        int early = (level >= 3 ? 12 : 0) + (level >= 7 ? 12 : 0);
        int alternating = Math.Max(0, (Math.Min(level, 23) - 8) / 2);
        return early + 4 * (alternating + Math.Max(0, level - 23));
    }

    public static int AttackSpeedPercent(int level)
    {
        int early = (level >= 5 ? 8 : 0) + (level >= 9 ? 8 : 0);
        return 100 + early + 2 * Math.Max(0, (Math.Min(level, 23) - 9) / 2);
    }

    public static string RewardName(int level)
    {
        switch (RewardAt(level))
        {
            case HiveReward.GroundDash: return "地面冲刺";
            case HiveReward.DoubleJump: return "二段跳";
            case HiveReward.FastFall: return "快速下落";
            case HiveReward.AirDash: return "空中冲刺";
            case HiveReward.Vitality: return $"生命上限 +{BonusHealth(level) - BonusHealth(level - 1)}";
            default: return $"攻击速度 +{AttackSpeedPercent(level) - AttackSpeedPercent(level - 1)}%";
        }
    }

    public static string RewardDetail(int level, int baseHealth)
    {
        switch (RewardAt(level))
        {
            case HiveReward.GroundDash: return "在地面按 K 或 Shift，向前短冲。";
            case HiveReward.DoubleJump: return "腾空后再按一次跳跃键，借力跃高。";
            case HiveReward.FastFall: return "空中按 S 或 ↓，越过最高点后快速下落。";
            case HiveReward.AirDash: return "空中按 K 或 Shift，与二段跳共用一次机会。";
            case HiveReward.Vitality: return $"生命上限   {baseHealth + BonusHealth(level - 1)} → {baseHealth + BonusHealth(level)}";
            default: return $"挥刀速度   {AttackSpeedPercent(level - 1)}% → {AttackSpeedPercent(level)}%";
        }
    }
}

using System;
using UnityEngine;
using UnityEngine.UI;

public sealed class HiveTrialView : MonoBehaviour
{
    private static readonly Color32 Gold = new Color32(255, 202, 112, 255);
    private static readonly Color32 Cream = new Color32(252, 230, 191, 255);
    private static readonly Color32 Muted = new Color32(194, 162, 149, 255);
    private static readonly Color32 DimIcon = new Color32(123, 109, 120, 220);

    [Serializable]
    private sealed class Split
    {
        public Text time;
        public Text status;
        public Text best;

        public void Show(int? elapsed, bool completed, int? previous, int? personalBest)
        {
            bool improved = completed && (!previous.HasValue || elapsed.Value < previous.Value);
            time.text = elapsed.HasValue ? FormatTime(elapsed.Value) : "—";
            time.color = improved ? Gold : Cream;
            if (improved) status.text = previous.HasValue ? "新纪录" : "首次纪录";
            else if (!completed) status.text = elapsed.HasValue ? "未完成" : "未登场";
            else status.text = elapsed == previous ? "平纪录" : "";
            status.color = improved ? Gold : Muted;
            if (improved && previous.HasValue) best.text = "原纪录  " + FormatTime(previous.Value);
            else best.text = personalBest.HasValue ? "个人最佳  " + FormatTime(personalBest.Value) : "尚无个人纪录";
        }

        private static string FormatTime(int cs) => $"{cs / 6000:00}:{cs / 100 % 60:00}.{cs % 100:00}";
    }

    [Serializable]
    private sealed class Badge
    {
        public Image titleIcon;
        public Image icon;
        public Image seal;
        public Text name;
        public Text status;

        public void Show(bool achieved, bool wasCollected, bool collected)
        {
            icon.color = achieved ? Color.white : collected ? Cream : DimIcon;
            seal.color = achieved ? Color.white : collected ? Cream : DimIcon;
            name.color = achieved ? Cream : Muted;
            status.color = achieved ? Gold : Muted;
            if (achieved) status.text = wasCollected ? "本场达成" : "首次获得";
            else status.text = collected ? "已收藏" : "未达成";
        }
    }

    [SerializeField] private Split bees = new Split();
    [SerializeField] private Split guardian = new Split();
    [SerializeField] private Badge unscathed = new Badge();
    [SerializeField] private Badge summonBreaker = new Badge();
    [SerializeField] private Text collectionCount;

    public void RefreshCollection(HiveBadges owned)
    {
        bool clean = (owned & HiveBadges.Unscathed) != 0;
        bool interrupted = (owned & HiveBadges.SummonBreaker) != 0;
        unscathed.titleIcon.color = clean ? Color.white : DimIcon;
        summonBreaker.titleIcon.color = interrupted ? Color.white : DimIcon;
        collectionCount.text = $"讨伐徽章  {(clean ? 1 : 0) + (interrupted ? 1 : 0)} / 2";
    }

    public void ShowRound(HiveRoundResult result, HiveTrialMarks records, int roundTime, int? guardianTime)
    {
        HiveTrialMarks marks = result.Marks;
        HiveTrialMarks prior = result.PreviousBests;
        bees.Show(marks.BeeTime ?? roundTime, marks.hasBeeTime, prior.BeeTime, records.BeeTime);
        guardian.Show(guardianTime, marks.hasGuardianTime, prior.GuardianTime, records.GuardianTime);
        ShowBadge(unscathed, HiveBadges.Unscathed, marks.badges, prior.badges, records.badges);
        ShowBadge(summonBreaker, HiveBadges.SummonBreaker, marks.badges, prior.badges, records.badges);
    }

    private static void ShowBadge(Badge view, HiveBadges badge, HiveBadges earned, HiveBadges previous, HiveBadges owned)
    {
        view.Show((earned & badge) != 0, (previous & badge) != 0, (owned & badge) != 0);
    }
}

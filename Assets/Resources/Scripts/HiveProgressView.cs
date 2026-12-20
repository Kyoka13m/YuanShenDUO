using UnityEngine;
using UnityEngine.UI;

public sealed class HiveProgressView : MonoBehaviour
{
    [Header("Title and combat")]
    [SerializeField] private Text titleRank;
    [SerializeField] private Text nextReward;
    [SerializeField] private Image nextIcon;
    [SerializeField] private Text dashKeys;
    [SerializeField] private Text downAction;
    [SerializeField] private Text airHint;
    [SerializeField] private Text hudRank;

    [Header("Results")]
    [SerializeField] private Text rankChange;
    [SerializeField] private Text rewardName;
    [SerializeField] private Text rewardDetail;
    [SerializeField] private Text experienceCount;
    [SerializeField] private Text experienceAward;
    [SerializeField] private Image experienceFill;
    [SerializeField] private Image rewardIcon;
    [SerializeField] private CanvasGroup sparks;
    [SerializeField] private RectTransform[] sparkPixels;
    [SerializeField] private Sprite[] rewardSprites;

    private HiveVictory victory;
    private int resultLevel;
    private long resultExperience;
    private int baseHealth;
    private float animationTime;
    private bool animating;
    private bool revealed;
    private Vector2 iconRest;

    private void Awake() => iconRest = rewardIcon.rectTransform.anchoredPosition;

    public void Refresh(HiveProgressStore progress)
    {
        int level = progress.Level;
        titleRank.text = $"Lv. {level}   ·   讨伐 {progress.GuardianKills} 次";
        nextReward.text = $"下一级   {HiveGrowth.RewardName(level + 1)}";
        nextIcon.sprite = SpriteFor(level + 1);
        dashKeys.text = level >= HiveGrowth.GroundDashLevel ? "K / Shift" : $"Lv. {HiveGrowth.GroundDashLevel} 解锁";
        downAction.text = level >= HiveGrowth.FastFallLevel ? "快落 / 下穿" : "下穿平台";
        airHint.text = level >= HiveGrowth.AirDashLevel ? "二段跳与空中冲刺共用一次机会，落地恢复。" :
            level >= HiveGrowth.DoubleJumpLevel ? "空中再按跳跃键可二段跳，落地恢复。" : "击败守护者，升级解锁新的招式。";
        hudRank.text = $"Lv. {level}     {progress.Experience} / {HiveGrowth.RequiredExperience(level)} 经验";
        if (level >= HiveGrowth.MaxLevel)
        {
            nextReward.text = "森林守护者";
            hudRank.text = $"Lv. {level}    森林守护者";
        }
    }

    public void SetCombatVisible(bool visible) => hudRank.gameObject.SetActive(visible);

    public void ShowResult(HiveProgressStore progress, HiveVictory win, int playerBaseHealth)
    {
        victory = win;
        resultLevel = progress.Level;
        resultExperience = progress.Experience;
        baseHealth = playerBaseHealth;
        revealed = false;
        sparks.gameObject.SetActive(win != null);
        sparks.alpha = 0f;
        rewardIcon.rectTransform.anchoredPosition = iconRest;
        rewardIcon.rectTransform.localScale = Vector3.one;
        rewardIcon.rectTransform.localRotation = Quaternion.identity;
        animationTime = 0f;
        animating = win != null;
        if (resultLevel >= HiveGrowth.MaxLevel && (win == null || win.previousLevel >= HiveGrowth.MaxLevel))
        {
            animating = false;
            rankChange.text = $"森林守护者    Lv. {resultLevel}";
            rewardIcon.sprite = SpriteFor(HiveGrowth.MaxLevel);
            rewardName.text = "试炼圆满";
            rewardDetail.text = "再次挑战，刷新自己的纪录。";
            experienceAward.text = "满级";
            DrawExperience(1, 1);
            return;
        }
        if (win == null)
        {
            ShowReward(resultLevel + 1);
            rankChange.text = $"下一级奖励    Lv. {resultLevel + 1}";
            experienceAward.text = "本次 +0";
            DrawExperience(resultExperience, HiveGrowth.RequiredExperience(resultLevel));
            return;
        }
        rankChange.text = $"经验结算    Lv. {win.previousLevel}";
        rewardIcon.sprite = SpriteFor(resultLevel);
        rewardName.text = "守护者讨伐";
        rewardDetail.text = "正在结算本次讨伐经验";
        experienceAward.text = $"+{win.experienceGained} 经验";
        DrawExperience(win.previousExperience, HiveGrowth.RequiredExperience(win.previousLevel));
    }

    private void Update()
    {
        if (!animating) return;
        animationTime += Time.unscaledDeltaTime;
        const float fillTime = 0.52f;
        const float revealAt = 0.65f;
        if (animationTime < revealAt)
        {
            long threshold = HiveGrowth.RequiredExperience(victory.previousLevel);
            float t = Mathf.SmoothStep(0, 1, animationTime / fillTime);
            DrawExperience(victory.previousExperience + (long)((threshold - victory.previousExperience) * (double)t), threshold);
            return;
        }
        if (!revealed)
        {
            revealed = true;
            rankChange.text = $"等级提升    Lv. {victory.previousLevel} → {resultLevel}";
            ShowReward(resultLevel);
        }
        float phase = Mathf.Clamp01((animationTime - revealAt) / 0.85f);
        DrawExperience((long)(resultExperience * (double)Mathf.SmoothStep(0, 1, phase)), HiveGrowth.RequiredExperience(resultLevel));
        AnimateIcon(phase);
        if (phase >= 1f) animating = false;
    }

    private void ShowReward(int level)
    {
        rewardIcon.sprite = SpriteFor(level);
        rewardName.text = HiveGrowth.RewardName(level);
        rewardDetail.text = HiveGrowth.RewardDetail(level, baseHealth);
    }

    private Sprite SpriteFor(int level) => rewardSprites[(int)HiveGrowth.RewardAt(level)];

    private void DrawExperience(long xp, long threshold)
    {
        RectTransform strip = experienceFill.rectTransform;
        bool full = resultLevel >= HiveGrowth.MaxLevel && (!animating || revealed);
        strip.anchorMax = new Vector2(full ? 1f : (float)((double)xp / threshold), 1f);
        experienceCount.text = full ? "已达满级" : $"{xp} / {threshold} 经验";
    }

    private void AnimateIcon(float t)
    {
        float arc = Mathf.Sin(Mathf.PI * t);
        Vector2 offset = Vector2.zero;
        float scale = 1f + 0.14f * arc;
        float angle = 0f;
        switch (HiveGrowth.RewardAt(resultLevel))
        {
            case HiveReward.GroundDash: offset.x = 11f * Mathf.Sin(2f * Mathf.PI * t) * (1f - t); break;
            case HiveReward.DoubleJump: offset.y = 9f * Mathf.Abs(Mathf.Sin(2f * Mathf.PI * t)); break;
            case HiveReward.FastFall: offset.y = 12f * Mathf.Sin(2f * Mathf.PI * t) * arc; break;
            case HiveReward.AirDash: offset = new Vector2(10f, 6f) * arc; break;
            case HiveReward.Vitality: scale += 0.13f * Mathf.Abs(Mathf.Sin(2f * Mathf.PI * t)); break;
            case HiveReward.AttackSpeed: angle = 23f * Mathf.Sin(2f * Mathf.PI * t) * (1f - t); break;
        }
        rewardIcon.rectTransform.anchoredPosition = iconRest + offset;
        rewardIcon.rectTransform.localScale = Vector3.one * scale;
        rewardIcon.rectTransform.localRotation = Quaternion.Euler(0, 0, angle);
        sparks.alpha = (1f - t) * Mathf.Clamp01(t * 12f);
        for (int i = 0; i < sparkPixels.Length; i++)
        {
            float a = (i + 0.5f) * 2f * Mathf.PI / sparkPixels.Length;
            sparkPixels[i].anchoredPosition = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Mathf.Lerp(21f, 43f, t);
        }
    }
}

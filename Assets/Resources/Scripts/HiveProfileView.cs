using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// Built under the existing scaled Hive UI canvas, using its Chinese font.
public sealed class HiveProfileView
{
    private static readonly Color32 Night = new Color32(31, 24, 37, 255);
    private static readonly Color32 Plum = new Color32(54, 40, 52, 255);
    private static readonly Color32 Line = new Color32(99, 73, 78, 255);
    private static readonly Color32 Cream = new Color32(250, 232, 204, 255);
    private static readonly Color32 Muted = new Color32(211, 184, 176, 255);
    private static readonly Color32 Gold = new Color32(255, 204, 124, 255);
    private static readonly Color32[] Ink = {
        new Color32(255, 192, 110, 255), new Color32(238, 147, 113, 255),
        new Color32(125, 212, 218, 255), new Color32(232, 141, 168, 255)
    };

    public readonly GameObject Page;
    public readonly Button Back;
    public readonly Button TitleEntry;
    public readonly Button ResultEntry;
    private readonly Font font;
    private readonly Text resultCaption, scope, style, explanation, tactic, basis, switchCaption;
    private readonly Image stripe;
    private readonly Button switchButton;
    private readonly Text[] values = new Text[4];
    private readonly Text[] counts = new Text[4];
    private readonly RectTransform[] fills = new RectTransform[4];
    private bool history;
    private string encounter;

    public HiveProfileView(GameObject title, GameObject results, Font menuFont, UnityAction open, UnityAction close)
    {
        font = menuFont;
        TitleEntry = Entry(title.transform, "AI 眼中的你", open, out _);
        ResultEntry = Entry(results.transform, "本局画像", open, out resultCaption);
        var root = Box(results.transform.parent, "Player Profile", 0, 0, 0, 0, new Color32(16, 12, 23, 240));
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = root.offsetMax = Vector2.zero;
        Page = root.gameObject;
        var card = Box(root, "Dossier", 0, 0, 864, 490, Night);
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(.5f, .5f);
        Box(card, "Top Rule", 0, 0, 864, 3, Gold);
        Label(card, "AI 眼中的你", 32, 19, 400, 46, 34, Cream, true);
        scope = Label(card, "", 34, 69, 450, 26, 17, Muted);
        switchButton = MakeButton(card, "切换记录", 634, 30, 198, 44, () => { history = !history; Refresh(); }, out switchCaption);

        var verdict = Box(card, "Verdict", 32, 114, 286, 285, Plum);
        stripe = Box(verdict, "Style Color", 0, 0, 5, 285, Gold).GetComponent<Image>();
        Label(verdict, "守护者的判断", 21, 18, 240, 24, 17, Muted);
        style = Label(verdict, "", 20, 47, 250, 55, 36, Gold, true);
        explanation = Label(verdict, "", 22, 107, 239, 73, 18, Cream);
        explanation.horizontalOverflow = HorizontalWrapMode.Wrap;
        explanation.alignment = TextAnchor.UpperLeft;
        Box(verdict, "Divider", 22, 189, 240, 1, Line);
        Label(verdict, "守护者对策", 22, 205, 239, 24, 16, Muted);
        tactic = Label(verdict, "", 22, 233, 242, 32, 23, Cream, true);

        string[] names = { "攻击频率", "进攻指数", "翻滚依赖度", "贪刀指数" };
        for (int i = 0; i < names.Length; i++)
        {
            int y = 109 + i * 75;
            Label(card, names[i], 348, y, 216, 30, 20, Cream, true);
            values[i] = Label(card, "", 588, y, 240, 30, 21, Ink[i], true);
            values[i].alignment = TextAnchor.MiddleRight;
            var track = Box(card, names[i] + " Track", 348, y + 34, 480, 6, Plum);
            fills[i] = Box(track, "Fill", 0, 0, 0, 6, Ink[i]);
            counts[i] = Label(card, "", 348, y + 43, 480, 26, 16, Muted);
        }
        Box(card, "Footer Rule", 32, 417, 800, 1, Line);
        basis = Label(card, "", 32, 432, 615, 40, 17, Muted);
        Back = MakeButton(card, "返回", 674, 432, 158, 40, close, out _);
        Page.SetActive(false);
    }

    public void SetResult() => resultCaption.text = "本局画像  ·  " +
        PlayerCombatProfile.Label(PlayerBehaviorTracker.LastRound?.Style ?? CombatStyle.Observing);

    public void Open(bool fromResults, string encounterNote)
    {
        history = !fromResults;
        encounter = encounterNote;
        switchButton.gameObject.SetActive(fromResults);
        Refresh();
    }

    private void Refresh()
    {
        var p = (history ? PlayerBehaviorTracker.Memory : PlayerBehaviorTracker.LastRound) ?? new PlayerCombatProfile();
        int rounds = PlayerBehaviorTracker.MemoryRounds;
        scope.text = history ? $"跨局记忆  /  最近 {rounds} 场已结算试炼" : "本局战报  /  从开战到结算";
        switchCaption.text = history ? "查看本局" : "查看跨局记忆";
        style.text = PlayerCombatProfile.Label(p.Style);
        style.color = stripe.color = p.Style switch
        {
            CombatStyle.Aggressive => Ink[1], CombatStyle.Defensive => new Color32(165, 214, 165, 255),
            CombatStyle.DashReliant => Ink[2], CombatStyle.Greedy => Ink[3], _ => Gold
        };
        explanation.text = p.Style switch
        {
            CombatStyle.Aggressive => "你贴身出刀又快又密。\n守护者会更快恢复翻滚。",
            CombatStyle.Defensive => "你常拉开距离，出刀较少。\n守护者会加快追击。",
            CombatStyle.DashReliant => "你常在敌人抬手时冲刺。\n守护者会用宽蜜池封路。",
            CombatStyle.Greedy => "敌人抬手，你仍抢刀受击。\n守护者会更快再出刀。",
            _ => p.combatSeconds < 8 ? "交战样本还少。守护者至少需要观察 8 秒才能判断打法。" :
                "这段交战里还没有稳定倾向。守护者会继续观察。"
        };
        tactic.text = PlayerCombatProfile.Tactic(p.Style);
        Row(0, p.combatSeconds > 0, p.AttacksPerMinute / 120f, $"{p.AttacksPerMinute:F0} 刀/分",
            $"{p.attacks} 刀 / 敌人在场 {p.combatSeconds:F1} 秒　·　满格 120 刀/分");
        Row(1, p.combatSeconds > 0, p.Aggression, $"{p.Aggression:P0}",
            $"近身 {p.closeSeconds:F1} 秒 / 交战 {p.combatSeconds:F1} 秒　·　距离 ≤ 2.2");
        Row(2, p.dashWindows > 0, p.DashReliance, $"{p.DashReliance:P0}",
            $"优先冲刺 {p.dashResponses} 次 / 可冲刺预兆 {p.dashWindows} 次");
        Row(3, p.meleeWindows > 0, p.Greed, $"{p.Greed:P0}",
            $"抢刀受击 {p.punishedAttacks} 次 / 近战预兆 {p.meleeWindows} 次");
        basis.text = history ? "跨局按交战时间和预兆次数合并，中途退出不计入。" : encounter;
    }

    private void Row(int i, bool available, float fraction, string value, string evidence)
    {
        values[i].text = available ? value : "暂无样本";
        fills[i].sizeDelta = new Vector2(480f * Mathf.Clamp01(fraction), 6f);
        counts[i].text = evidence;
    }

    private Button Entry(Transform parent, string caption, UnityAction click, out Text label)
    {
        var button = MakeButton(parent, caption, 0, 0, 240, 46, click, out label);
        var rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
        rect.anchoredPosition = new Vector2(-28, -24);
        return button;
    }

    private Button MakeButton(Transform parent, string caption, int x, int y, int w, int h, UnityAction click, out Text label)
    {
        var rect = Box(parent, caption, x, y, w, h, new Color32(102, 71, 62, 255));
        var image = rect.GetComponent<Image>();
        image.raycastTarget = true;
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.normalColor = new Color(.82f, .82f, .82f);
        colors.highlightedColor = colors.selectedColor = Color.white;
        button.colors = colors;
        button.onClick.AddListener(click);
        label = Label(rect, caption, 0, 0, w, h, 19, Cream, true);
        label.alignment = TextAnchor.MiddleCenter;
        return button;
    }

    private Text Label(Transform parent, string value, int x, int y, int w, int h, int size, Color color, bool bold = false)
    {
        var rect = Place(parent, value.Length > 0 ? value : "Text", x, y, w, h);
        var text = rect.gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        text.color = color;
        text.alignment = TextAnchor.MiddleLeft;
        text.raycastTarget = false;
        text.text = value;
        return text;
    }

    private static RectTransform Box(Transform parent, string name, int x, int y, int w, int h, Color color)
    {
        var rect = Place(parent, name, x, y, w, h);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return rect;
    }

    private static RectTransform Place(Transform parent, string name, int x, int y, int w, int h)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(w, h);
        return rect;
    }
}

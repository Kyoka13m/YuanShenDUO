using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public sealed class HiveStory
{
    private enum Page { Splash, Main, Load, Settings, Intro, Ending, Out, In }
    private readonly struct Slide
    {
        public readonly string Art, Speaker, Text;
        public Slide(string art, string speaker, string text)
        {
            Art = art;
            Speaker = speaker;
            Text = text;
        }
    }

    private static readonly Slide[] Intro = {
        new Slide("Spring", "春日森林", "第一朵雏菊盛开时，蜂群又一次打开了黄金蜂巢的大门。\n今年，谁能通过试炼，成为森林的守护者？"),
        new Slide("Oath", "年轻的剑士", "“小时候，每次迷路，总有一群小蜜蜂带我回家。\n等我变强了，也想为别人带路。”"),
        new Slide("Challenge", "蜂群守护者", "“那就拔剑吧，年轻人！先闯过蜂群，再来挑战我。\n记住，同一招用上两次，我可就看穿了。”")
    };
    private static readonly Slide[] Ending = {
        new Slide("Duel", "最后的试炼", "守护者记住了剑士每一次出招的习惯。\n这一次，剑士也看清了那柄金剑的去向。"),
        new Slide("Seal", "蜂群守护者", "“你通过了。跌倒那么多次，还是站了起来。\n收下这枚徽章吧。记得你第一次来这里时说过的话。”"),
        new Slide("Home", "森林的新守护者", "暮色里，林间传来孩子的呼唤。剑士循声跑去。\n“别怕，跟着我和小蜜蜂，咱们一起回家。”")
    };

    private readonly HiveStoryView view;
    private readonly HiveFeedback feedback;
    private readonly Action<bool> prepareReveal;
    private readonly Action start, results, profile, toggleSound;
    private readonly List<Action> choices = new List<Action>();
    private readonly List<string> labels = new List<string>();
    private readonly List<string> slotDetails = new List<string>();
    private Page page, destination;
    private int selected, index, letters, pageNumber;
    private float time, slideTime, elapsed, nextBeep;
    private float zoom;
    private Vector3 mouse;
    private Slide[] slides;
    private bool clean, toResults;
    private string warning;
    private const float Transition = .48f;
    private const string CleanKey = "Hive.HideStoryHints";

    public HiveStory(Transform canvas, Font font, HiveFeedback feedback, Action<bool> prepareReveal, Action start, Action results, Action profile, Action toggleSound)
    {
        view = new HiveStoryView(canvas, font);
        this.feedback = feedback;
        this.prepareReveal = prepareReveal;
        this.start = start;
        this.results = results;
        this.profile = profile;
        this.toggleSound = toggleSound;
        clean = PlayerPrefs.GetInt(CleanKey, 0) == 1;
        view.Visible(false);
    }

    public void Dispose() => view.Dispose();
    public void Visible(bool visible) => view.Visible(visible);

    public void Title(bool main)
    {
        view.Visible(true);
        view.Frame("Title");
        Menu(main ? Page.Main : Page.Splash);
        view.Fade(main ? 0 : 1);
        view.Animate(main ? 1 : 0, 0);
    }

    private void Choice(string label, Action action)
    {
        labels.Add(label);
        choices.Add(action);
    }

    private void Menu(Page next, int focus = 0)
    {
        page = next;
        elapsed = 0;
        mouse = Input.mousePosition;
        labels.Clear();
        choices.Clear();
        string heading = "", help = "";
        if (page == Page.Main)
        {
            Choice("新游戏", () => Load(() => HiveProgressStore.CreateSlot(Path.Combine(Application.persistentDataPath,
                "HiveSaves", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".json")), Page.Intro));
            Choice("读取存档", () => { pageNumber = 0; Menu(Page.Load); });
            Choice("设置", () => Menu(Page.Settings));
            Choice("退出游戏", Quit);
            help = "↑ ↓  选择      Enter  确认      Esc  返回";
        }
        if (page == Page.Load)
        {
            heading = "读取存档";
            slotDetails.Clear();
            try
            {
                var files = SlotPaths();
                const int perPage = 3;
                int pages = Mathf.Max(1, (files.Count + perPage - 1) / perPage);
                pageNumber %= pages;
                for (int i = pageNumber * perPage; i < Mathf.Min(files.Count, (pageNumber + 1) * perPage); i++)
                {
                    string file = files[i];
                    HiveProgressStore slot;
                    try { slot = HiveProgressStore.OpenSlot(file); }
                    catch (Exception e) when (StorageError(e)) { warning = "部分存档无法读取，已跳过。"; continue; }
                    if (slot == null) continue;
                    string date = File.GetLastWriteTime(file).ToString("MM/dd  HH:mm");
                    string label = file == HiveProgressStore.LegacyPath ? "原存档" : date;
                    Choice($"{label}     Lv. {slot.Level}   ·   {slot.GuardianKills} 胜", () => Load(() => slot, Page.In));
                    int medals = (slot.Records.badges.HasFlag(HiveBadges.Unscathed) ? 1 : 0) +
                        (slot.Records.badges.HasFlag(HiveBadges.SummonBreaker) ? 1 : 0);
                    string reward = slot.Level >= HiveGrowth.MaxLevel ? "森林守护者" : "下一级   " + HiveGrowth.RewardName(slot.Level + 1);
                    slotDetails.Add($"徽章   {medals} / 2      ·      {reward}");
                }
                if (pages > 1) Choice($"下一页    {pageNumber + 1} / {pages}", () => { pageNumber++; Menu(Page.Load); });
            }
            catch (Exception e) when (StorageError(e)) { warning = "无法读取部分存档，请检查存档目录。"; }
            Choice("演示   ·   Lv. 1     春日启程", () => Preview("First", Page.Intro));
            Choice($"演示   ·   Lv. {HiveGrowth.MaxLevel}   守护者授勋", () => Preview("Guardian", Page.Ending));
            Choice("返回", () => Menu(Page.Main, 1));
            help = SlotHint(focus);
        }
        if (page == Page.Settings)
        {
            heading = "设置";
            Choice("游戏声音      " + (feedback.Muted ? "关" : "开"), () => { toggleSound(); Menu(Page.Settings); });
            Choice("打字音效      " + (feedback.LettersEnabled ? "开" : "关"), () => { feedback.ToggleLetters(); Menu(Page.Settings, 1); });
            Choice("剧情操作提示      " + (clean ? "关" : "开"), () => {
                clean = !clean;
                PlayerPrefs.SetInt(CleanKey, clean ? 1 : 0);
                PlayerPrefs.Save();
                Menu(Page.Settings, 2);
            });
            Choice("AI 眼中的你", profile);
            Choice("返回", () => Menu(Page.Main, 2));
            help = "A D  移动    空格  跳跃    J  斩击    S  下穿\n升级解锁  K  冲刺、二段跳、快落和空中冲刺";
        }
        selected = focus;
        view.Menu(heading, labels.ToArray(), warning ?? help, selected);
        warning = null;
    }

    private string SlotHint(int choice) => choice < slotDetails.Count ? slotDetails[choice] :
        "演示档会直接播放剧情，每次读取都会重置。";

    private static List<string> SlotPaths()
    {
        string dir = Path.Combine(Application.persistentDataPath, "HiveSaves");
        var paths = new List<string>();
        if (Directory.Exists(dir))
        {
            paths.AddRange(Directory.GetFiles(dir, "*.json"));
            foreach (string backup in Directory.GetFiles(dir, "*.json.bak"))
            {
                string primary = Path.ChangeExtension(backup, null);
                if (!File.Exists(primary)) paths.Add(primary);
            }
        }
        string legacy = HiveProgressStore.LegacyPath;
        if (File.Exists(legacy) || File.Exists(legacy + ".bak")) paths.Add(legacy);
        paths.Sort((a,b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
        return paths;
    }

    private static bool StorageError(Exception e) => e is IOException || e is UnauthorizedAccessException ||
        e is NotSupportedException || e is ArgumentException;

    private void Preview(string name, Page next) =>
        Load(() => HiveProgressStore.Demo(Resources.Load<TextAsset>("HiveStory/" + name).text), next);

    private void Load(Func<HiveProgressStore> read, Page next)
    {
        try
        {
            if (HiveProgressStore.Current.Flush() && HiveProgressStore.Select(read()))
            {
                toResults = false;
                FadeOut(next);
                return;
            }
        }
        catch (Exception e) when (StorageError(e)) { Debug.LogWarning(e.Message); }
        warning = "存档读写失败。请检查磁盘空间与权限后重试。";
        Menu(page);
    }

    private static void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    public void FinishCampaign()
    {
        toResults = true;
        view.Visible(true);
        view.CurtainOnly();
        view.Fade(0);
        feedback.PlayMusic(false);
        feedback.FadeMusic(0);
        FadeOut(Page.Ending);
    }

    private void FadeOut(Page next)
    {
        destination = next;
        page = Page.Out;
        elapsed = 0;
    }

    private void SetSlide()
    {
        var s = slides[index];
        string title = page == Page.Intro ? "序章   ·   黄金蜂巢" : "终章   ·   归途";
        view.Panel(s.Art, title + $"   {index + 1} / {slides.Length}", s.Speaker, clean);
        letters = 0;
        slideTime = 0;
        zoom = 0;
        nextBeep = 0;
        view.Fade(1);
        if (s.Art == "Seal") HiveFeedback.Play(HiveFeedback.Sound.Supply);
        if (s.Art == "Challenge" || s.Art == "Duel") HiveFeedback.Play(HiveFeedback.Sound.Swing);
    }

    private static bool Confirm => Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) ||
        Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.JoystickButton0);

    public void Tick()
    {
        float dt = Mathf.Min(.1f, Time.unscaledDeltaTime);
        elapsed += dt;
        time += dt;
        switch (page)
        {
            case Page.Out:
                float amount = Mathf.SmoothStep(0, 1, elapsed / Transition);
                view.Fade(amount);
                if (toResults && destination == Page.Ending) feedback.FadeMusic(.72f * amount);
                if (destination == Page.In) feedback.FadeMusic(.72f * (1 - amount));
                if (elapsed >= Transition)
                {
                    page = destination;
                    elapsed = 0;
                    if (page == Page.In)
                    {
                        view.CurtainOnly();
                        prepareReveal(toResults);
                    }
                    else
                    {
                        slides = page == Page.Intro ? Intro : Ending;
                        index = 0;
                        feedback.FadeMusic(.72f);
                        SetSlide();
                    }
                }
                break;
            case Page.In:
                view.Fade(1 - Mathf.SmoothStep(0, 1, elapsed / Transition));
                if (!toResults) feedback.FadeMusic(elapsed / Transition);
                if (elapsed >= Transition)
                {
                    view.Visible(false);
                    if (toResults) { feedback.StopMusic(); results(); }
                    else start();
                    return;
                }
                break;
            case Page.Intro:
            case Page.Ending:
                Play(dt);
                break;
            case Page.Splash:
                view.Fade(1 - Mathf.SmoothStep(0, 1, elapsed / .85f));
                if (Input.anyKeyDown)
                {
                    HiveFeedback.Play(HiveFeedback.Sound.Menu);
                    Menu(Page.Main);
                    view.Fade(0);
                }
                break;
            default:
                Navigate();
                break;
        }
        if (page != Page.Out && page != Page.In)
            zoom = page == Page.Intro || page == Page.Ending ? Mathf.Clamp01(zoom + dt / 9) :
                .5f - .5f * Mathf.Cos(time * .24f);
        view.Animate(time, zoom);
    }

    private void Navigate()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (page == Page.Main) Menu(Page.Splash);
            else Menu(Page.Main, page == Page.Load ? 1 : 2);
            return;
        }
        int next = selected;
        int hovered = view.Hover();
        bool click = Input.GetMouseButtonDown(0) && hovered >= 0;
        if (hovered >= 0 && (click || mouse != Input.mousePosition)) next = hovered;
        mouse = Input.mousePosition;
        if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S)) next++;
        if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W)) next--;
        if (next != selected)
        {
            selected = (next + choices.Count) % choices.Count;
            view.Select(selected);
            if (page == Page.Load) view.Hint(SlotHint(selected));
        }
        if (Confirm || click)
        {
            HiveFeedback.Play(HiveFeedback.Sound.Menu);
            choices[selected]();
        }
    }

    private void Play(float dt)
    {
        slideTime += dt;
        if (Input.GetKeyDown(KeyCode.Escape)) { FadeOut(Page.In); return; }
        var slide = slides[index];
        string line = slide.Text;
        float duration = .52f + line.Length * .084f + 2.7f;
        bool advance = Confirm || Input.GetMouseButtonDown(0);
        if (advance && letters < line.Length) slideTime = duration - 2.68f;
        else if (advance) slideTime = Mathf.Max(slideTime, duration - Transition);
        int visible = Mathf.Clamp(Mathf.FloorToInt((slideTime - .52f) / .084f), 0, line.Length);
        if (visible > letters)
        {
            view.Line(line, visible);
            char c = line[visible - 1];
            if (!advance && slideTime >= nextBeep && !char.IsPunctuation(c) && !char.IsWhiteSpace(c))
            {
                feedback.TypeLetter(visible, slide.Speaker == "蜂群守护者");
                nextBeep = slideTime + .103f;
            }
            letters = visible;
        }
        view.Fade(1 - Mathf.SmoothStep(0, 1, Mathf.Min(slideTime, duration - slideTime) / Transition));
        if (index == slides.Length - 1 && slideTime >= duration - Transition) FadeOut(Page.In);
        else if (slideTime >= duration) { index++; SetSlide(); }
    }
}

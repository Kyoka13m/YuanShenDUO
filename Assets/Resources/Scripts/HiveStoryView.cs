using UnityEngine;
using UnityEngine.UI;

// A 1280x720 safe area inside the existing Hive UI. Only the artwork bleeds
// beyond that rectangle on wider or taller displays.
public sealed class HiveStoryView
{
    public static readonly Color Cream = new Color32(255, 243, 210, 255);
    public static readonly Color Honey = new Color32(255, 201, 99, 255);
    public static readonly Color Mist = new Color32(198, 211, 215, 255);
    private static readonly Color Night = new Color32(10, 10, 29, 255);
    private readonly Font font;
    private readonly RectTransform canvas, area;
    private readonly RawImage artwork;
    private readonly Image veil;
    private readonly Image[] pollen = new Image[42];
    private readonly GameObject menu, story;
    private readonly Text section, hint, prompt, chapter, speaker, subtitle, guide;
    private readonly Image[] rows = new Image[7];
    private readonly Text[] labels = new Text[7];
    private readonly Image cursor;
    private readonly Texture2D gradient;
    private readonly RawImage shade;
    private readonly Text title, english;
    private readonly RectTransform crest;
    private readonly CanvasGroup menuGroup;
    private int selection;
    private Vector2 lastSize;

    public HiveStoryView(Transform parent, Font type)
    {
        font = type;
        canvas = (RectTransform)parent;
        area = Rect(parent, "HiveStory", 0, 0, 1280, 720);
        artwork = Rect(area, "Landscape", 0, 0, 1280, 720).gameObject.AddComponent<RawImage>();
        artwork.raycastTarget = true;
        gradient = new Texture2D(128, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int i = 0; i < 128; i++)
        {
            var c = Night;
            c.a = Mathf.SmoothStep(0, .96f, i / 102f);
            gradient.SetPixel(i, 0, c);
        }
        gradient.Apply();
        shade = Rect(area, "Dusk", 0, 0, 1280, 720).gameObject.AddComponent<RawImage>();
        shade.texture = gradient;
        shade.raycastTarget = false;
        for (int i = 0; i < pollen.Length; i++)
        {
            int size = 2 + i % 4;
            pollen[i] = Box(area, "Pollen", 0, 0, size, size, Honey);
        }
        menu = Rect(area, "Menu", 0, 0, 1280, 720).gameObject;
        menuGroup = menu.AddComponent<CanvasGroup>();
        var m = menu.transform;
        crest = Rect(m, "Crest", -367, 0, 400, 40);
        Box(crest, "Left", -94, 0, 131, 2, Honey);
        Box(crest, "Right", 94, 0, 131, 2, Honey);
        for (int i = -1; i <= 1; i++)
        {
            int size = i == 0 ? 13 : 5;
            Box(crest, "Amber", i * 17, 0, size, size, Honey).rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
        }
        title = Label(m, "蜂巢试炼", -367, 146, 520, 116, 84, Cream);
        title.fontStyle = FontStyle.Bold;
        var shadow = title.gameObject.AddComponent<Shadow>();
        shadow.effectDistance = new Vector2(0, -5);
        shadow.effectColor = new Color32(109, 59, 44, 255);
        english = Label(m, "T R I A L   O F   T H E   H I V E", -367, 63, 460, 34, 19, Honey);
        prompt = Label(m, "Press any button to start", -367, -128, 490, 58, 27, Cream);
        section = Label(m, "", -355, 206, 452, 80, 44, Cream);
        section.fontStyle = FontStyle.Bold;
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i] = Box(m, "Choice" + i, -367, 0, 430, 52, Color.clear);
            labels[i] = Label(rows[i].transform, "", 0, 0, 400, 50, 24, Cream);
        }
        cursor = Box(m, "Focus", 0, 0, 10, 10, Honey);
        cursor.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
        hint = Label(m, "", -358, -290, 540, 78, 17, Mist);
        story = Rect(area, "Story", 0, 0, 1280, 720).gameObject;
        var s = story.transform;
        chapter = Label(s, "", -477, 299, 240, 42, 18, Honey);
        var plate = Box(s, "Chapter", -477, 299, 222, 40, new Color32(9, 10, 27, 207));
        plate.transform.SetAsFirstSibling();
        Box(s, "Rule", -582, 299, 3, 40, Honey);
        speaker = Label(s, "", 0, -176, 600, 38, 20, Honey);
        subtitle = Label(s, "", 0, -239, 1160, 104, 29, Cream);
        subtitle.supportRichText = true;
        subtitle.lineSpacing = 1.15f;
        guide = Label(s, "空格 / 点击  继续      Esc  跳过", 0, -322, 1040, 36, 16, Mist);
        foreach (Text label in new[] { subtitle, speaker, guide, hint })
        {
            var drop = label.gameObject.AddComponent<Shadow>();
            drop.effectDistance = new Vector2(1, -2);
            drop.effectColor = new Color32(7, 5, 20, 236);
        }
        veil = Box(area, "Curtain", 0, 0, 1280, 720, Color.black);
        veil.raycastTarget = true;
    }

    public void Dispose() => Object.Destroy(gradient);
    public void Visible(bool visible) => area.gameObject.SetActive(visible);
    public void CurtainOnly()
    {
        menu.SetActive(false);
        story.SetActive(false);
        artwork.enabled = shade.enabled = false;
        foreach (var pixel in pollen) pixel.enabled = false;
    }

    public void Frame(string art)
    {
        artwork.enabled = shade.enabled = true;
        foreach (var pixel in pollen) pixel.enabled = true;
        artwork.texture = Resources.Load<Texture2D>("HiveStory/" + art);
        artwork.texture.filterMode = FilterMode.Point;
        lastSize = Vector2.zero;
    }

    public void Fade(float opacity)
    {
        veil.color = new Color(0.018f, .014f, .052f, Mathf.Clamp01(opacity));
    }

    public void Menu(string heading, string[] entries, string help, int selected)
    {
        story.SetActive(false);
        menu.SetActive(true);
        bool splash = entries.Length == 0;
        bool main = heading == "";
        title.enabled = english.enabled = main;
        prompt.enabled = splash;
        section.text = heading;
        hint.text = help;
        title.rectTransform.anchoredPosition = new Vector2(-367, splash ? 78 : 192);
        english.rectTransform.anchoredPosition = new Vector2(-367, splash ? 1 : 118);
        crest.anchoredPosition = new Vector2(-367, splash ? -44 : main ? 76 : 154);
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i].gameObject.SetActive(i < entries.Length);
            if (i >= entries.Length) continue;
            rows[i].rectTransform.anchoredPosition = new Vector2(-367, (main ? 6 : 104) - i * (main ? 62 : 56));
            labels[i].fontSize = main ? 26 : 20;
            labels[i].text = entries[i];
        }
        cursor.enabled = !splash;
        if (!splash) Select(selected);
        lastSize = Vector2.zero;
    }

    public void Hint(string value) => hint.text = value;

    public void Select(int index)
    {
        selection = index;
        for (int i = 0; i < rows.Length; i++)
        {
            labels[i].color = i == index ? Honey : Cream;
            rows[i].color = i == index ? new Color32(94, 57, 40, 192) : Color.clear;
        }
    }

    public int Hover()
    {
        for (int i = 0; i < rows.Length; i++)
            if (rows[i].gameObject.activeSelf &&
                RectTransformUtility.RectangleContainsScreenPoint(rows[i].rectTransform, Input.mousePosition)) return i;
        return -1;
    }

    public void Panel(string art, string heading, string who, bool clean)
    {
        menu.SetActive(false);
        story.SetActive(true);
        chapter.text = heading;
        speaker.text = who;
        subtitle.text = "";
        guide.enabled = !clean;
        Frame(art);
    }

    // Keep both lines at their final positions throughout the typewriter reveal.
    public void Line(string value, int count) => subtitle.text = count == value.Length ? value :
        value.Substring(0, count) + "<color=#00000000>" + value.Substring(count) + "</color>";

    public void Animate(float time, float phase)
    {
        var bounds = canvas.rect.size;
        if (lastSize != bounds && bounds.x > 0 && bounds.y > 0)
        {
            lastSize = bounds;
            float fit = Mathf.Min(bounds.x / 1280, bounds.y / 720);
            area.localScale = Vector3.one * fit;
            var screen = bounds / fit;
            float ratio = artwork.texture == null ? 16f / 9 : (float)artwork.texture.width / artwork.texture.height;
            artwork.rectTransform.sizeDelta = new Vector2(ratio, 1) * Mathf.Max(screen.y, screen.x / ratio);
            veil.rectTransform.sizeDelta = screen;
            bool film = story.activeSelf;
            shade.rectTransform.localRotation = Quaternion.Euler(0, 0, film ? -90 : 180);
            shade.rectTransform.sizeDelta = film ? new Vector2(436, screen.x) : new Vector2(830, screen.y);
            shade.rectTransform.anchoredPosition = film ? new Vector2(0, -142) : new Vector2(-225, 0);
            shade.color = new Color(1, 1, 1, film ? 1f : .82f);
        }
        artwork.rectTransform.localScale = Vector3.one * (1.012f + phase * .038f);
        if (menu.activeSelf)
        {
            menuGroup.alpha = Mathf.SmoothStep(0, 1, time * 3);
            prompt.color = Color.Lerp(Honey, Cream, .5f + .5f * Mathf.Sin(time * 3));
            cursor.rectTransform.anchoredPosition = rows[selection].rectTransform.anchoredPosition +
                new Vector2(-181 + Mathf.Sin(time * 4) * 4, 0);
        }
        for (int i = 0; i < pollen.Length; i++)
        {
            float t = Mathf.Repeat(time * (.025f + i % 7 * .006f) + i * .618f, 1);
            float x = Mathf.Repeat(i * 389, 1280) - 640 + 29 * Mathf.Sin(time * .74f + i);
            pollen[i].rectTransform.anchoredPosition = new Vector2(x, t * 702 - 351);
            var tint = Honey;
            tint.a = Mathf.Sin(t * Mathf.PI) * (.51f + .31f * Mathf.Sin(time * 2 + i));
            if (story.activeSelf) tint.a *= Mathf.Clamp01(4 * t - 1);
            pollen[i].color = tint;
        }
    }

    private static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(w, h);
        return rect;
    }

    private static Image Box(Transform parent, string name, float x, float y, float w, float h, Color color)
    {
        var box = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
        box.color = color;
        box.raycastTarget = false;
        return box;
    }

    private Text Label(Transform parent, string value, int x, int y, int w, int h, int size, Color color)
    {
        var text = Rect(parent, value == "" ? "Caption" : value, x, y, w, h).gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.color = color;
        text.text = value;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        return text;
    }
}

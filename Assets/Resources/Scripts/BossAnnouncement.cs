using System.Collections;
using UnityEngine;
using UnityEngine.UI;

// Full-screen boss warning text. Built at runtime so no scene or prefab
// wiring is needed. Legacy UI.Text is used because its dynamic font falls
// back to OS fonts for Chinese glyphs.
[DisallowMultipleComponent]
public class BossAnnouncement : MonoBehaviour
{
    private CanvasGroup group;

    public static void Show(string message, float duration = 3.3f)
    {
        var go = new GameObject("BossAnnouncement");
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 150;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        var canvasGroup = go.AddComponent<CanvasGroup>();

        var textGo = new GameObject("Text");
        textGo.transform.SetParent(go.transform, false);
        var text = textGo.AddComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.text = message;
        text.fontSize = 46;
        text.fontStyle = FontStyle.Bold;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = new Color(1f, 0.82f, 0.25f);
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;

        var outline = textGo.AddComponent<Outline>();
        outline.effectColor = new Color(0.1f, 0.05f, 0f, 0.9f);
        outline.effectDistance = new Vector2(2f, -2f);

        var rect = textGo.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.72f);
        rect.anchorMax = new Vector2(0.5f, 0.72f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(1120f, 112f);

        var announcement = go.AddComponent<BossAnnouncement>();
        announcement.group = canvasGroup;
        announcement.StartCoroutine(announcement.Play(duration));
    }

    private IEnumerator Play(float duration)
    {
        const float fadeIn = 0.3f;
        const float fadeOut = 0.5f;
        float start = Time.time;
        float end = start + duration;
        while (Time.time < end)
        {
            group.alpha = Mathf.Clamp01(Mathf.Min((Time.time - start) / fadeIn, (end - Time.time) / fadeOut));
            yield return null;
        }
        group.alpha = 0f;
        Destroy(gameObject);
    }
}

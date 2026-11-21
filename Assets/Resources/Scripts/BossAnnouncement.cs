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
    private float holdSeconds;

    public static void Show(string message, float holdSeconds = 2.5f)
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
        announcement.holdSeconds = holdSeconds;
        announcement.StartCoroutine(announcement.Play());
    }

    private IEnumerator Play()
    {
        group.alpha = 0f;
        const float fadeIn = 0.3f;
        for (float elapsed = 0f; elapsed < fadeIn; elapsed += Time.deltaTime)
        {
            group.alpha = elapsed / fadeIn;
            yield return null;
        }
        group.alpha = 1f;
        yield return new WaitForSeconds(holdSeconds);
        const float fadeOut = 0.5f;
        for (float elapsed = 0f; elapsed < fadeOut; elapsed += Time.deltaTime)
        {
            group.alpha = 1f - elapsed / fadeOut;
            yield return null;
        }
        Destroy(gameObject);
    }
}

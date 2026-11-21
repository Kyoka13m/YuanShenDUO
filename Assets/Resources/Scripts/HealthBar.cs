using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class HealthBar : MonoBehaviour
{
    public Health source;
    public Image fill;
    public bool hideWhenDead;
    [SerializeField] private Image damageTrail;

    private const float TrailHold = 0.15f;
    private const float TrailDuration = 0.32f;
    private float trailStartsAt;
    private float trailStartAmount;
    private float trailEnd;

    public void Bind(Health health)
    {
        if (source == health)
        {
            return;
        }

        if (isActiveAndEnabled && source != null)
        {
            source.Changed -= Refresh;
        }
        source = health;
        if (isActiveAndEnabled)
        {
            ObserveSource();
        }
    }

    private void OnEnable()
    {
        ObserveSource();
    }

    private void ObserveSource()
    {
        if (source == null)
        {
            return;
        }
        source.Changed += Refresh;
        SetHealth(source.CurrentHealth, source.MaxHealth, false);
    }

    private void OnDisable()
    {
        if (source != null)
        {
            source.Changed -= Refresh;
        }
    }

    private void Refresh(int current, int maximum)
    {
        SetHealth(current, maximum, true);
    }

    private void SetHealth(int current, int maximum, bool animate)
    {
        if (fill != null)
        {
            float amount = Mathf.Clamp01((float)current / Mathf.Max(1, maximum));
            float previous = fill.fillAmount;
            fill.fillAmount = amount;
            if (damageTrail != null)
            {
                if (animate && amount < previous)
                {
                    trailStartAmount = Mathf.Max(previous, trailEnd);
                    trailStartsAt = Time.time + TrailHold;
                    SetTrailEnd(trailStartAmount);
                }
                else if (!animate || amount > previous)
                {
                    SetTrailEnd(amount);
                }
            }
        }
        if (hideWhenDead && current <= 0)
        {
            gameObject.SetActive(false);
        }
    }

    private void Update()
    {
        if (fill == null || damageTrail == null || !damageTrail.enabled || Time.time < trailStartsAt) return;
        float t = Mathf.Clamp01((Time.time - trailStartsAt) / TrailDuration);
        float remaining = 1f - t;
        SetTrailEnd(Mathf.Lerp(fill.fillAmount, trailStartAmount, remaining * remaining));
    }

    private void SetTrailEnd(float end)
    {
        trailEnd = end;
        // Each HUD strip has a transparent texel at either end.
        float inset = fill.sprite != null ? 1f / Mathf.Max(2f, fill.sprite.rect.width) : 0f;
        RectTransform strip = damageTrail.rectTransform;
        strip.anchorMin = new Vector2(Mathf.Clamp(fill.fillAmount, inset, 1f - inset), strip.anchorMin.y);
        strip.anchorMax = new Vector2(Mathf.Clamp(end, inset, 1f - inset), strip.anchorMax.y);
        damageTrail.enabled = end > fill.fillAmount;
    }
}

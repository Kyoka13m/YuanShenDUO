using UnityEngine;

[DisallowMultipleComponent]
public class HealthBar : MonoBehaviour
{
    public Health source;
    public UnityEngine.UI.Image fill;
    public bool hideWhenDead;

    private void OnEnable()
    {
        if (source == null)
        {
            return;
        }
        source.Changed += Refresh;
        Refresh(source.CurrentHealth, source.MaxHealth);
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
        if (fill != null)
        {
            fill.fillAmount = Mathf.Clamp01((float)current / Mathf.Max(1, maximum));
        }
        if (hideWhenDead && current <= 0)
        {
            gameObject.SetActive(false);
        }
    }
}

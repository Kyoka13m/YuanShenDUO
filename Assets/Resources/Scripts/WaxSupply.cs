using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(CircleCollider2D))]
public sealed class WaxSupply : MonoBehaviour
{
    [SerializeField] private Collider2D westPlatform;
    [SerializeField] private Collider2D eastPlatform;
    [SerializeField] private Transform visual;
    [SerializeField] private GameObject hintPlate;
    [SerializeField] private Text hint;
    [SerializeField, Min(1)] private int healAmount = 12;
    [SerializeField, Min(1f)] private float lifetime = 8f;

    private Health recipient;
    private float surfaceHeight;
    private float expiresAt;
    private int lastSecond = -1;
    private string platformLabel;
    private bool offered;
    private bool collected;

    public void Offer(Health player)
    {
        if (offered || player.IsDead) return;
        offered = true;
        recipient = player;
        float x = player.transform.position.x;
        bool west = Mathf.Abs(x - westPlatform.bounds.center.x) >= Mathf.Abs(x - eastPlatform.bounds.center.x);
        Bounds surface = (west ? westPlatform : eastPlatform).bounds;
        surfaceHeight = surface.max.y;
        platformLabel = west ? "左台" : "右台";
        transform.position = new Vector3(surface.center.x, surfaceHeight + 0.53f, 0f);
        expiresAt = Time.time + lifetime;
        gameObject.SetActive(true);
        hintPlate.SetActive(true);
        ShowRemaining(Mathf.CeilToInt(lifetime));
    }

    private void Update()
    {
        float remaining = expiresAt - Time.time;
        if (remaining <= 0f)
        {
            gameObject.SetActive(false);
            return;
        }
        if (collected) return;
        float age = lifetime - remaining;
        visual.localPosition = Vector3.up * (0.065f * Mathf.Sin(age * 5.5f));
        visual.localScale = Vector3.one * (remaining < 2f ? 1f + 0.09f * Mathf.Sin(age * 13f) : 1f);
        ShowRemaining(Mathf.CeilToInt(remaining));
    }

    private void ShowRemaining(int seconds)
    {
        if (seconds == lastSecond) return;
        lastSecond = seconds;
        hint.text = $"{platformLabel}补给   +{healAmount}    {seconds}秒";
    }

    private void OnTriggerEnter2D(Collider2D other) => TryCollect(other);
    private void OnTriggerStay2D(Collider2D other) => TryCollect(other);

    private void TryCollect(Collider2D other)
    {
        if (collected || Time.time >= expiresAt || recipient == null || recipient.IsDead ||
            recipient.CurrentHealth >= recipient.MaxHealth || other.bounds.min.y < surfaceHeight - 0.1f ||
            other.attachedRigidbody == null || other.attachedRigidbody.gameObject != recipient.gameObject) return;
        collected = true;
        int before = recipient.CurrentHealth;
        recipient.Heal(healAmount);
        hint.text = $"生命 +{recipient.CurrentHealth - before}";
        HiveFeedback.CollectSupply(transform.position);
        GetComponent<CircleCollider2D>().enabled = false;
        visual.gameObject.SetActive(false);
        expiresAt = Time.time + 1.1f;
    }

    private void OnDisable()
    {
        if (hintPlate != null) hintPlate.SetActive(false);
    }
}

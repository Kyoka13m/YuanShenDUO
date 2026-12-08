using System;
using UnityEngine;

[DisallowMultipleComponent]
public class Health : MonoBehaviour
{
    [Min(1)] public int maxHealth = 100;
    [Min(0f)] public float invulnerabilityDuration = 0.75f;
    [SerializeField] private int currentHealth;

    private float nextDamageTime;

    public int CurrentHealth => currentHealth;
    public int MaxHealth => Mathf.Max(1, maxHealth);
    public bool IsDead => currentHealth <= 0;
    public int LastDamageAmount { get; private set; }
    public int LastDamageSource { get; private set; }
    public event Action<int, int> Changed;
    public event Action Damaged;
    public event Action Died;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    internal Func<bool> IsDamageLockedForTesting { private get; set; }
#endif

    private void Awake()
    {
        currentHealth = MaxHealth;
        nextDamageTime = float.NegativeInfinity;
    }

    private void OnValidate()
    {
        maxHealth = Mathf.Max(1, maxHealth);
        invulnerabilityDuration = Mathf.Max(0f, invulnerabilityDuration);
        if (!Application.isPlaying)
        {
            currentHealth = MaxHealth;
        }
    }

    public bool TakeDamage(int amount) => TakeDamage(amount, 0);

    public bool TakeDamage(int amount, int sourceId)
    {
        if (amount <= 0 || IsDead || Time.time < nextDamageTime)
        {
            return false;
        }

        nextDamageTime = Time.time + invulnerabilityDuration;
        LastDamageSource = sourceId;
        LastDamageAmount = Mathf.Min(currentHealth, amount);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (IsDamageLockedForTesting?.Invoke() == true)
        {
            // Keep hit feedback and no-hit tracking active during testing.
            LastDamageAmount = 0;
            Damaged?.Invoke();
            return true;
        }
#endif

        currentHealth = Mathf.Max(0, currentHealth - amount);
        Changed?.Invoke(currentHealth, MaxHealth);
        Damaged?.Invoke();
        if (IsDead)
        {
            Died?.Invoke();
        }
        return true;
    }

    public void Heal(int amount)
    {
        if (amount <= 0 || IsDead)
        {
            return;
        }
        currentHealth = Mathf.Min(MaxHealth, currentHealth + amount);
        Changed?.Invoke(currentHealth, MaxHealth);
    }

    public void SetMaximum(int maximum)
    {
        int previous = MaxHealth;
        maxHealth = Mathf.Max(1, maximum);
        if (previous == maxHealth) return;
        if (!IsDead) currentHealth = Mathf.Clamp(currentHealth + maxHealth - previous, 1, maxHealth);
        Changed?.Invoke(currentHealth, maxHealth);
    }

    public void Kill()
    {
        if (IsDead)
        {
            return;
        }
        currentHealth = 0;
        Changed?.Invoke(currentHealth, MaxHealth);
        Died?.Invoke();
    }
}

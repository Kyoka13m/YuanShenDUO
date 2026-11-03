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
    public event Action<int, int> Changed;
    public event Action Damaged;
    public event Action Died;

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

    public bool TakeDamage(int amount)
    {
        if (amount <= 0 || IsDead || Time.time < nextDamageTime)
        {
            return false;
        }

        currentHealth = Mathf.Max(0, currentHealth - amount);
        nextDamageTime = Time.time + invulnerabilityDuration;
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

using System.Collections;
using UnityEngine;

[RequireComponent(typeof(Rigidbody2D), typeof(Health), typeof(CircleCollider2D))]
[DisallowMultipleComponent]
public class BeeEnemy : MonoBehaviour
{
    [Header("Small Bee animations")]
    public SpriteRenderer visual;
    public Sprite[] flyFrames;
    public Sprite[] attackFrames;
    public Sprite[] hitFrames;
    [Min(1f)] public float framesPerSecond = 12f;

    [Header("Flight and combat (world units)")]
    [Min(0f)] public float moveSpeed = 1.8f;
    [Min(0f)] public float detectionRange = 12f;
    [Min(0.1f)] public float attackRange = 0.65f;
    [Min(1)] public int attackDamage = 10;
    [Min(0.1f)] public float attackCooldown = 1.25f;
    [Min(0f)] public float attackWindup = 0.18f;
    [Min(0.1f)] public float attackDuration = 0.4f;
    [Min(1f)] public float despawnDistance = 28f;

    [Header("Hit reaction (seconds)")]
    [SerializeField, Min(0f)] private float staggerDuration = 0.16f;
    [SerializeField, Min(0f)] private float staggerCooldown = 0.45f;

    private Rigidbody2D body;
    private Health health;
    private CircleCollider2D hitbox;
    private Player target;
    private Health targetHealth;
    private Collider2D targetCollider;
    private float nextAttackTime;
    private float attackStartedAt = float.NegativeInfinity;
    // AI 动态适配（第 3 周）：本次攻击的实际前摇与是否为假动作。
    private float activeWindup;
    private bool attackFeint;
    private float hitUntil;
    private float staggerUntil;
    private float nextStaggerTime;
    private float phase;
    private bool attacking;
    private bool attackHasHit;

    public Health Health => health;
    public bool IsAlive => health != null && !health.IsDead;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        health = GetComponent<Health>();
        hitbox = GetComponent<CircleCollider2D>();
        if (visual == null)
        {
            visual = GetComponentInChildren<SpriteRenderer>();
        }
        phase = Random.Range(0f, Mathf.PI * 2f);
    }

    private void OnEnable()
    {
        health.Damaged += OnDamaged;
        health.Died += OnDied;
    }

    private void OnDisable()
    {
        health.Damaged -= OnDamaged;
        health.Died -= OnDied;
    }

    private void Start()
    {
        if (target == null)
        {
            SetTarget(FindFirstObjectByType<Player>());
        }
    }

    public void SetTarget(Player player)
    {
        target = player;
        targetHealth = player != null ? player.GetComponent<Health>() : null;
        targetCollider = player != null ? player.GetComponent<Collider2D>() : null;
    }

    private void Update()
    {
        if (!IsAlive)
        {
            return;
        }

        if (attacking)
        {
            float elapsed = Time.time - attackStartedAt;
            if (attackFeint && !attackHasHit && elapsed >= activeWindup * 0.6f)
            {
                // 假动作：抬手到 60% 即收招，骗出翻滚后快速接真攻击。
                attacking = false;
                attackFeint = false;
                nextAttackTime = Time.time + 0.4f;
            }
            else if (!attackHasHit && elapsed >= activeWindup)
            {
                attackHasHit = true;
                if (targetHealth != null && !targetHealth.IsDead && DistanceToTarget() <= attackRange + 0.2f)
                {
                    targetHealth.TakeDamage(attackDamage, GetInstanceID());
                }
            }
            if (attacking && elapsed >= attackDuration)
            {
                attacking = false;
            }
        }

        bool staggered = Time.time < staggerUntil;
        Sprite[] frames = staggered ? hitFrames : (attacking ? attackFrames : flyFrames);
        float animationTime = staggered ? Time.time - (staggerUntil - staggerDuration)
            : (attacking ? Time.time - attackStartedAt : Time.time + phase);
        ShowFrame(frames, animationTime, !staggered && !attacking);
        if (visual != null)
        {
            visual.color = Time.time < hitUntil ? new Color(1f, 0.55f, 0.55f) : Color.white;
        }
    }

    private void FixedUpdate()
    {
        if (!IsAlive || target == null || targetHealth == null || targetHealth.IsDead)
        {
            return;
        }

        Vector2 destination = targetCollider != null ? (Vector2)targetCollider.bounds.center : (Vector2)target.transform.position;
        Vector2 delta = destination - body.position;
        float distance = delta.magnitude;
        if (distance > despawnDistance)
        {
            Destroy(gameObject);
            return;
        }
        if (distance > detectionRange || Time.time < staggerUntil)
        {
            return;
        }

        // The source art faces left.
        if (visual != null && Mathf.Abs(delta.x) > 0.03f)
        {
            visual.flipX = delta.x > 0f;
        }
        if (attacking)
        {
            return;
        }

        if (DistanceToTarget() <= attackRange && Time.time >= nextAttackTime)
        {
            attacking = true;
            attackHasHit = false;
            attackStartedAt = Time.time;
            activeWindup = attackWindup * AdaptiveAI.BeeWindupScale;
            attackFeint = Random.value < AdaptiveAI.BeeFeintChance;
            if (attackFeint) AdaptiveAI.ReportFeint();
            nextAttackTime = Time.time + attackCooldown * AdaptiveAI.BeeCooldownScale;
            PlayerBehaviorTracker.ReportEnemyTelegraph(attackFeint ? "bee_feint" : "bee_attack", body.position, activeWindup, GetInstanceID());
            return;
        }

        if (DistanceToTarget() > attackRange * 0.8f)
        {
            Vector2 motion = delta.normalized * moveSpeed;
            motion.y += Mathf.Cos(Time.time * 4f + phase) * 0.3f;
            body.MovePosition(body.position + motion * Time.fixedDeltaTime);
        }
    }

    private float DistanceToTarget()
    {
        return targetCollider != null
            ? Vector2.Distance(body.position, targetCollider.ClosestPoint(body.position))
            : target != null ? Vector2.Distance(body.position, target.transform.position) : float.PositiveInfinity;
    }

    private void ShowFrame(Sprite[] frames, float time, bool loop)
    {
        if (visual == null || frames == null || frames.Length == 0)
        {
            return;
        }
        int frame = Mathf.Max(0, Mathf.FloorToInt(time * framesPerSecond));
        visual.sprite = frames[loop ? frame % frames.Length : Mathf.Min(frame, frames.Length - 1)];
    }

    private void OnDamaged()
    {
        if (!health.IsDead)
        {
            HiveFeedback.Hit(hitbox.bounds.center, false);
        }
        hitUntil = Time.time + 0.16f;
        if (health.IsDead || staggerDuration <= 0f || Time.time < nextStaggerTime || Time.time < staggerUntil)
        {
            return;
        }
        staggerUntil = Time.time + staggerDuration;
        nextStaggerTime = Time.time + staggerCooldown;
        attacking = false;
        body.linearVelocity = Vector2.zero;
    }

    private void OnDied()
    {
        HiveFeedback.Hit(hitbox.bounds.center, false, true);
        hitbox.enabled = false;
        body.simulated = false;
        StopAllCoroutines();
        StartCoroutine(DeathEffect());
    }

    private IEnumerator DeathEffect()
    {
        const float duration = 0.35f;
        for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
        {
            ShowFrame(hitFrames, elapsed, false);
            if (visual != null)
            {
                visual.color = new Color(1f, 1f, 1f, 1f - elapsed / duration);
            }
            yield return null;
        }
        Destroy(gameObject);
    }
}

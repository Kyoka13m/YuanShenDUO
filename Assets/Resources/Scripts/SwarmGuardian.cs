using System.Collections;
using UnityEngine;

// Humanoid boss awakened after the player kills enough bees.
// Skills: melee slash, roll dodge (invulnerable while rolling),
// honey shot (leaves a slowing, jump-blocking pool) and bee summon.
[RequireComponent(typeof(Rigidbody2D), typeof(Health), typeof(CapsuleCollider2D))]
[DisallowMultipleComponent]
public class SwarmGuardian : MonoBehaviour
{
    private enum State { Chase, Melee, Roll, Honey, Summon, Dead }

    [Header("Visuals")]
    public SpriteRenderer visual;
    [Min(1f)] public float framesPerSecond = 10f;

    [Header("Movement (world units)")]
    [Min(0f)] public float moveSpeed = 3f;
    [Min(0f)] public float jumpForce = 11f;
    [Min(0f)] public float jumpCooldown = 1.5f;
    public LayerMask groundLayer = 1 << 8;
    [Min(1f)] public float arenaHalfWidth = 8.4f;

    [Header("Melee")]
    [Min(1)] public int meleeDamage = 15;
    [Min(0.1f)] public float meleeRange = 1.3f;
    [Min(0.1f)] public float meleeCooldown = 1.6f;
    [Min(0f)] public float meleeWindup = 0.3f;
    [Min(0.1f)] public float meleeDuration = 0.5f;

    [Header("Roll dodge")]
    [Min(0f)] public float rollSpeed = 9f;
    [Min(0.1f)] public float rollDuration = 0.45f;
    [Min(0.1f)] public float rollCooldown = 2.2f;
    [Min(0.1f)] public float rollTriggerRange = 2.4f;

    [Header("Honey shot")]
    [Min(0.1f)] public float honeyCooldown = 6f;
    [Min(0f)] public float honeyWindup = 0.55f;
    [Min(0f)] public float honeyMinRange = 2f;
    [Min(0.1f)] public float honeyMaxRange = 9f;
    public Vector2 honeyLaunchVelocity = new Vector2(7f, 3.5f);
    [Min(0.5f)] public float honeyPoolWidth = 3f;
    [Min(0.5f)] public float honeyPoolLifetime = 6f;

    [Header("Summon bees")]
    public BeeEnemy beePrefab;
    [Min(1)] public int summonCount = 3;
    [Min(0.1f)] public float summonCooldown = 12f;
    [Min(0f)] public float summonWindup = 0.7f;

    private Rigidbody2D body;
    private Health health;
    private CapsuleCollider2D hitbox;
    private Player target;
    private Health targetHealth;
    private Collider2D targetCollider;

    private Sprite[] idleFrames;
    private Sprite[] runFrames;
    private Sprite[] attackFrames;
    private Sprite[] rollFrames;
    private Sprite[] hurtFrames;
    private Sprite[] dieFrames;
    private Sprite[] castFrames;

    private State state = State.Chase;
    private float stateStartedAt;
    private bool stateActionDone;
    private int facing = 1;
    private int rollDirection = 1;
    private float nextMeleeTime;
    private float nextRollTime;
    private float nextHoneyTime;
    private float nextSummonTime;
    private float nextJumpTime;
    private float hitUntil;
    private bool moving;
    private float phase;

    public Health Health => health;
    public bool IsAlive => health != null && !health.IsDead;
    public bool IsRolling => state == State.Roll;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        health = GetComponent<Health>();
        hitbox = GetComponent<CapsuleCollider2D>();
        if (visual == null)
        {
            visual = GetComponentInChildren<SpriteRenderer>();
        }
        idleFrames = LoadFrames("Sprites/Mob/SwarmGuardian/Idle-Sheet");
        runFrames = LoadFrames("Sprites/Mob/SwarmGuardian/Run-Sheet");
        attackFrames = LoadFrames("Sprites/Mob/SwarmGuardian/Attack-Sheet");
        rollFrames = LoadFrames("Sprites/Mob/SwarmGuardian/Roll-Sheet");
        hurtFrames = LoadFrames("Sprites/Mob/SwarmGuardian/Hurt-Sheet");
        dieFrames = LoadFrames("Sprites/Mob/SwarmGuardian/Die-Sheet");
        castFrames = LoadFrames("Sprites/Mob/SwarmGuardian/Cast-Sheet");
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
        nextHoneyTime = Time.time + 3f;
        nextSummonTime = Time.time + 6f;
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

        float elapsed = Time.time - stateStartedAt;
        switch (state)
        {
            case State.Melee:
                if (!stateActionDone && elapsed >= meleeWindup)
                {
                    stateActionDone = true;
                    if (targetHealth != null && !targetHealth.IsDead && DistanceToTarget() <= meleeRange + 0.35f)
                    {
                        targetHealth.TakeDamage(meleeDamage);
                    }
                }
                if (elapsed >= meleeDuration)
                {
                    EnterChase();
                }
                break;
            case State.Roll:
                if (elapsed >= rollDuration)
                {
                    EnterChase();
                }
                break;
            case State.Honey:
                if (!stateActionDone && elapsed >= honeyWindup)
                {
                    stateActionDone = true;
                    ShootHoney();
                }
                if (elapsed >= honeyWindup + 0.25f)
                {
                    EnterChase();
                }
                break;
            case State.Summon:
                if (!stateActionDone && elapsed >= summonWindup)
                {
                    stateActionDone = true;
                    SummonBees();
                }
                if (elapsed >= summonWindup + 0.3f)
                {
                    EnterChase();
                }
                break;
            case State.Chase:
                TryDodge();
                break;
        }

        if (state != State.Roll && target != null)
        {
            float dx = target.transform.position.x - body.position.x;
            if (Mathf.Abs(dx) > 0.05f)
            {
                facing = dx > 0f ? 1 : -1;
            }
        }
        if (visual != null)
        {
            // The source art faces right.
            visual.flipX = facing < 0;
        }

        UpdateVisual(elapsed);
    }

    private void FixedUpdate()
    {
        if (!IsAlive)
        {
            return;
        }
        if (target == null || targetHealth == null || targetHealth.IsDead)
        {
            body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            return;
        }

        if (state == State.Roll)
        {
            body.linearVelocity = new Vector2(rollDirection * rollSpeed, body.linearVelocity.y);
            ClampToArena();
            return;
        }
        if (state == State.Melee || state == State.Honey || state == State.Summon)
        {
            body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            return;
        }

        Vector2 destination = targetCollider != null ? (Vector2)targetCollider.bounds.center : (Vector2)target.transform.position;
        Vector2 delta = destination - body.position;
        float distance = DistanceToTarget();

        if (distance <= meleeRange && Time.time >= nextMeleeTime)
        {
            state = State.Melee;
            stateStartedAt = Time.time;
            stateActionDone = false;
            nextMeleeTime = Time.time + meleeCooldown;
            body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            return;
        }
        if (Time.time >= nextSummonTime && beePrefab != null)
        {
            state = State.Summon;
            stateStartedAt = Time.time;
            stateActionDone = false;
            nextSummonTime = Time.time + summonCooldown;
            body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            return;
        }
        if (Time.time >= nextHoneyTime && distance >= honeyMinRange && distance <= honeyMaxRange
            && Mathf.Abs(delta.y) < 2.5f)
        {
            state = State.Honey;
            stateStartedAt = Time.time;
            stateActionDone = false;
            nextHoneyTime = Time.time + honeyCooldown;
            body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            return;
        }

        moving = Mathf.Abs(delta.x) > 0.4f;
        float vx = moving ? Mathf.Sign(delta.x) * moveSpeed : 0f;
        body.linearVelocity = new Vector2(vx, body.linearVelocity.y);

        if (delta.y > 1.3f && IsGrounded() && Time.time >= nextJumpTime)
        {
            body.linearVelocity = new Vector2(body.linearVelocity.x, jumpForce);
            nextJumpTime = Time.time + jumpCooldown;
        }
        ClampToArena();
    }

    private void TryDodge()
    {
        if (target == null || !target.IsAttacking || Time.time < nextRollTime)
        {
            return;
        }
        if (DistanceToTarget() > rollTriggerRange)
        {
            return;
        }
        // Roll away from the player; near an arena edge roll through them instead.
        rollDirection = body.position.x >= target.transform.position.x ? 1 : -1;
        if (Mathf.Abs(body.position.x) > arenaHalfWidth - 1.5f)
        {
            rollDirection = body.position.x > 0f ? -1 : 1;
        }
        state = State.Roll;
        stateStartedAt = Time.time;
        stateActionDone = false;
        nextRollTime = Time.time + rollCooldown;
    }

    private void EnterChase()
    {
        state = State.Chase;
        stateStartedAt = Time.time;
        stateActionDone = false;
    }

    private void ShootHoney()
    {
        Vector2 origin = body.position + new Vector2(facing * 0.55f, 0.95f);
        Vector2 velocity = new Vector2(facing * honeyLaunchVelocity.x, honeyLaunchVelocity.y);
        HoneyProjectile.Create(origin, velocity, groundLayer, honeyPoolWidth, honeyPoolLifetime);
    }

    private void SummonBees()
    {
        if (beePrefab == null || target == null)
        {
            return;
        }
        for (int i = 0; i < summonCount; i++)
        {
            float offsetX = (i - (summonCount - 1) * 0.5f) * 0.9f;
            float offsetY = 1.4f + (i % 2 == 1 ? 0.4f : 0f);
            Vector3 position = (Vector2)body.position + new Vector2(offsetX, offsetY);
            BeeEnemy bee = Instantiate(beePrefab, position, Quaternion.identity);
            bee.name = "Small Bee";
            bee.SetTarget(target);
        }
    }

    private bool IsGrounded()
    {
        Bounds bounds = hitbox.bounds;
        return Physics2D.Raycast(bounds.center, Vector2.down, bounds.extents.y + 0.12f, groundLayer);
    }

    private void ClampToArena()
    {
        float x = Mathf.Clamp(body.position.x, -arenaHalfWidth, arenaHalfWidth);
        if (!Mathf.Approximately(x, body.position.x))
        {
            body.position = new Vector2(x, body.position.y);
            body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
        }
    }

    private float DistanceToTarget()
    {
        return targetCollider != null
            ? Vector2.Distance(body.position, targetCollider.ClosestPoint(body.position))
            : target != null ? Vector2.Distance(body.position, target.transform.position) : float.PositiveInfinity;
    }

    private void UpdateVisual(float elapsed)
    {
        bool hit = Time.time < hitUntil && state != State.Roll;
        Sprite[] frames;
        float animationTime;
        bool loop;
        if (hit)
        {
            frames = hurtFrames;
            animationTime = Time.time - (hitUntil - 0.2f);
            loop = false;
        }
        else
        {
            switch (state)
            {
                case State.Melee:
                    frames = attackFrames;
                    animationTime = elapsed;
                    loop = false;
                    break;
                case State.Roll:
                    frames = rollFrames;
                    animationTime = elapsed;
                    loop = true;
                    break;
                case State.Honey:
                case State.Summon:
                    frames = castFrames;
                    animationTime = elapsed;
                    loop = false;
                    break;
                default:
                    frames = moving ? runFrames : idleFrames;
                    animationTime = Time.time + phase;
                    loop = true;
                    break;
            }
        }
        ShowFrame(frames, animationTime, loop);
        if (visual != null)
        {
            visual.color = hit ? new Color(1f, 0.55f, 0.55f) : Color.white;
        }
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

    private static Sprite[] LoadFrames(string resourcePath)
    {
        Sprite[] sprites = Resources.LoadAll<Sprite>(resourcePath);
        System.Array.Sort(sprites, (a, b) => FrameIndex(a.name).CompareTo(FrameIndex(b.name)));
        return sprites;
    }

    private static int FrameIndex(string spriteName)
    {
        int underscore = spriteName.LastIndexOf('_');
        return underscore >= 0 && int.TryParse(spriteName.Substring(underscore + 1), out int index) ? index : 0;
    }

    private void OnDamaged()
    {
        hitUntil = Time.time + 0.2f;
    }

    private void OnDied()
    {
        state = State.Dead;
        hitbox.enabled = false;
        body.simulated = false;
        StopAllCoroutines();
        BossAnnouncement.Show("蜂群守护者已被击败！", 3f);
        StartCoroutine(DeathEffect());
    }

    private IEnumerator DeathEffect()
    {
        float dieDuration = dieFrames != null && dieFrames.Length > 0 ? dieFrames.Length / framesPerSecond : 0f;
        for (float elapsed = 0f; elapsed < dieDuration; elapsed += Time.deltaTime)
        {
            ShowFrame(dieFrames, elapsed, false);
            yield return null;
        }
        const float fadeDuration = 0.5f;
        for (float elapsed = 0f; elapsed < fadeDuration; elapsed += Time.deltaTime)
        {
            if (visual != null)
            {
                visual.color = new Color(1f, 1f, 1f, 1f - elapsed / fadeDuration);
            }
            yield return null;
        }
        Destroy(gameObject);
    }
}
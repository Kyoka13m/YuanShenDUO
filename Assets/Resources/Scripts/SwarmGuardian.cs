using System.Collections;
using UnityEngine;

public enum GuardianOpening { Standard, Honey, Summon }

// Humanoid boss awakened after the player kills enough bees.
// Skills: melee slash, roll dodge (invulnerable while rolling),
// honey shot (leaves a slowing, jump-blocking pool) and bee summon.
[RequireComponent(typeof(Rigidbody2D), typeof(Health), typeof(CapsuleCollider2D))]
[DisallowMultipleComponent]
public class SwarmGuardian : MonoBehaviour
{
    private enum State { Chase, Melee, Roll, Honey, Summon, Hurt, Dead }

    private const float InterruptedCastRetryDelay = 0.6f;

    [Header("Visuals")]
    public SpriteRenderer visual;
    [Min(1f)] public float framesPerSecond = 10f;
    [SerializeField] private SpriteRenderer castCue;
    [SerializeField] private SpriteRenderer secondSummonBee;
    [SerializeField] private Sprite honeyCueSprite;
    [SerializeField] private Sprite[] summonCueFrames;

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

    [Header("Hit reaction (seconds)")]
    [SerializeField, Min(0f)] private float staggerDuration = 0.12f;
    [SerializeField, Min(0f)] private float staggerCooldown = 1.35f;

    private Rigidbody2D body;
    private Health health;
    private CapsuleCollider2D hitbox;
    private Player target;
    private Health targetHealth;
    private Collider2D targetCollider;
    private Rigidbody2D targetBody;
    private ContactFilter2D groundContacts;
    private Rect beeSpawnArea;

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
    // AI 动态适配（第 3 周）：本次近战的实际前摇、是否假动作、玩家收刀检测。
    private float activeMeleeWindup;
    private bool meleeFeint;
    private bool wasPlayerAttacking;
    private float hitUntil;
    private float nextStaggerTime;
    private bool moving;
    private float phase;

    public Health Health => health;
    public bool IsAlive => health != null && !health.IsDead;
    public bool IsRolling => state == State.Roll;
    public CombatStyle OpponentStyle { get; private set; }
    public void AdaptTo(CombatStyle style) => OpponentStyle = style;
    public event System.Action SummonInterrupted;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        health = GetComponent<Health>();
        hitbox = GetComponent<CapsuleCollider2D>();
        groundContacts.SetLayerMask(groundLayer);
        groundContacts.SetNormalAngle(45f, 135f);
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
        HideCastCue();
    }

    private void Start()
    {
        if (target == null)
        {
            SetTarget(FindFirstObjectByType<Player>());
        }
        if (nextHoneyTime == 0f) nextHoneyTime = Time.time + 3f;
        if (nextSummonTime == 0f) nextSummonTime = Time.time + 6f;
    }

    public void StartOpening(GuardianOpening opening)
    {
        if (opening == GuardianOpening.Standard || target == null) return;
        facing = target.transform.position.x >= body.position.x ? 1 : -1;
        if (opening == GuardianOpening.Honey) BeginCast(State.Honey);
        else if (beePrefab != null) BeginCast(State.Summon);
    }

    public void SetTarget(Player player)
    {
        target = player;
        targetHealth = player != null ? player.GetComponent<Health>() : null;
        targetCollider = player != null ? player.GetComponent<Collider2D>() : null;
        targetBody = player != null ? player.GetComponent<Rigidbody2D>() : null;
    }

    public void SetBeeSpawnArea(Rect area)
    {
        beeSpawnArea = area;
    }

    private void Update()
    {
        if (!IsAlive)
        {
            return;
        }

        // 贪刀反击：玩家收刀瞬间授予反击窗口（翻滚后撤中也生效，回到 Chase 立即出招）。
        // 第 4 周：反击延迟随记忆深度缩短（0.12s → 0.08s 封顶）。
        bool playerAttacking = target != null && target.IsAttacking;
        if (wasPlayerAttacking && !playerAttacking && AdaptiveAI.GreedyCounterActive)
        {
            nextMeleeTime = Mathf.Min(nextMeleeTime, Time.time + AdaptiveAI.GreedyCounterDelay);
            AdaptiveAI.ReportCounter();
        }
        wasPlayerAttacking = playerAttacking;

        float elapsed = Time.time - stateStartedAt;
        switch (state)
        {
            case State.Melee:
                if (meleeFeint && !stateActionDone && elapsed >= activeMeleeWindup * 0.55f)
                {
                    // 假动作：前摇过半即收刀，骗出翻滚后短延迟接真斩击。
                    meleeFeint = false;
                    nextMeleeTime = Time.time + 0.5f;
                    EnterChase();
                    break;
                }
                if (!stateActionDone && elapsed >= activeMeleeWindup)
                {
                    stateActionDone = true;
                    if (targetHealth != null && !targetHealth.IsDead && DistanceToTarget() <= meleeRange + 0.35f)
                    {
                        targetHealth.TakeDamage(meleeDamage, GetInstanceID());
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
            case State.Hurt:
                if (elapsed >= staggerDuration)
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

        float animationTime = Time.time - stateStartedAt;
        UpdateVisual(animationTime);
        UpdateCastCue(animationTime);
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
        if (state != State.Chase)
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
            activeMeleeWindup = meleeWindup * AdaptiveAI.GuardianWindupScale;
            meleeFeint = Random.value < AdaptiveAI.GuardianFeintChance;
            if (meleeFeint) AdaptiveAI.ReportFeint();
            nextMeleeTime = Time.time + meleeCooldown * AdaptiveAI.GuardianCooldownScale * (OpponentStyle == CombatStyle.Greedy ? 0.72f : 1f);
            body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            PlayerBehaviorTracker.ReportEnemyTelegraph(meleeFeint ? "boss_feint" : "boss_melee", body.position, activeMeleeWindup, GetInstanceID());
            return;
        }
        if (Time.time >= nextSummonTime && beePrefab != null)
        {
            BeginCast(State.Summon);
            return;
        }
        if (Time.time >= nextHoneyTime && distance >= honeyMinRange && distance <= honeyMaxRange
            && Mathf.Abs(delta.y) < 2.5f)
        {
            BeginCast(State.Honey);
            nextHoneyTime = Time.time + honeyCooldown * AdaptiveAI.GuardianHoneyCooldownScale;
            body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            PlayerBehaviorTracker.ReportEnemyTelegraph("boss_honey", body.position);
            return;
        }

        moving = Mathf.Abs(delta.x) > 0.4f;
        float chaseSpeed = moveSpeed * (OpponentStyle == CombatStyle.Defensive ? 1.3f : 1f);
        float vx = moving ? Mathf.Sign(delta.x) * chaseSpeed : 0f;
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
        nextRollTime = Time.time + rollCooldown * AdaptiveAI.GuardianRollCooldownScale * (OpponentStyle == CombatStyle.Aggressive ? 0.65f : 1f);
    }

    private void EnterChase()
    {
        state = State.Chase;
        stateStartedAt = Time.time;
        stateActionDone = false;
    }

    private void BeginCast(State cast)
    {
        state = cast;
        stateStartedAt = Time.time;
        stateActionDone = false;
        if (cast == State.Honey) nextHoneyTime = Time.time + honeyCooldown * AdaptiveAI.GuardianHoneyCooldownScale;
        else nextSummonTime = Time.time + summonCooldown;
        PlayerBehaviorTracker.ReportEnemyTelegraph(cast == State.Honey ? "boss_honey" : "boss_summon",
            body.position, cast == State.Honey ? honeyWindup : summonWindup, GetInstanceID());
        body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
    }

    private void ShootHoney()
    {
        Vector2 velocity = new Vector2(facing * honeyLaunchVelocity.x, honeyLaunchVelocity.y);
        // 连续策略：移动可预测性越高，预判弹道占固定弹道的比例越大。
        if (AdaptiveAI.HoneyPredictionActive && target != null)
        {
            Vector2 playerVelocity = targetBody != null ? targetBody.linearVelocity : Vector2.zero;
            float predictedX = target.transform.position.x + playerVelocity.x * AdaptiveAI.HoneyLeadTime;
            predictedX = Mathf.Clamp(predictedX, -arenaHalfWidth, arenaHalfWidth);
            const float flightTime = 0.72f; // 与出手仰速 3.5、重力倍率 1.2 匹配的落点飞行时间
            float vx = Mathf.Clamp((predictedX - HoneyOrigin.x) / flightTime, -10f, 10f);
            if (Mathf.Abs(vx) >= 2f)
            {
                velocity.x = Mathf.Lerp(velocity.x, vx, AdaptiveAI.HoneyPredictionIntensity);
                AdaptiveAI.ReportHoneyPrediction();
            }
        }
        float width = honeyPoolWidth * (OpponentStyle == CombatStyle.DashReliant ? 1.5f : 1f);
        HoneyProjectile.Create(HoneyOrigin, velocity, groundLayer, width, honeyPoolLifetime);
    }

    private Vector2 HoneyOrigin => body.position + new Vector2(facing * 0.55f, 0.95f);

    private void UpdateCastCue(float elapsed)
    {
        if (castCue == null) return;
        if (!stateActionDone && state == State.Honey && honeyCueSprite != null)
        {
            float charge = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, honeyWindup));
            castCue.sprite = honeyCueSprite;
            castCue.transform.position = HoneyOrigin + Vector2.up * (0.18f * (1f - charge));
            castCue.transform.localScale = Vector3.one * Mathf.Lerp(0.48f, 0.8f, charge);
            castCue.flipX = facing < 0;
        }
        else if (!stateActionDone && state == State.Summon && summonCueFrames != null && summonCueFrames.Length > 0)
        {
            float charge = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, summonWindup));
            float spread = Mathf.Lerp(0.16f, 0.065f, charge);
            float height = 0.44f + 0.035f * Mathf.Sin(charge * Mathf.PI);
            int frame = Mathf.FloorToInt(elapsed * 14f);
            castCue.sprite = summonCueFrames[frame % summonCueFrames.Length];
            castCue.transform.localPosition = new Vector3(-spread, height, 0f);
            castCue.transform.localScale = Vector3.one * 0.36f;
            castCue.flipX = true;
            if (secondSummonBee != null)
            {
                secondSummonBee.sprite = summonCueFrames[(frame + summonCueFrames.Length / 2) % summonCueFrames.Length];
                secondSummonBee.transform.localPosition = new Vector3(spread, height + 0.025f, 0f);
                secondSummonBee.enabled = true;
            }
        }
        else
        {
            if (castCue.enabled) HideCastCue();
            return;
        }
        castCue.enabled = true;
    }

    private void HideCastCue()
    {
        if (castCue != null) castCue.enabled = false;
        if (secondSummonBee != null) secondSummonBee.enabled = false;
    }

    private void SummonBees()
    {
        if (beePrefab == null || target == null)
        {
            return;
        }
        float centerX = body.position.x;
        // 连续策略：站位偏离中心越远、越稳定、证据越足，蜂群中心越偏向惯常站位。
        if (AdaptiveAI.SummonTargetingActive)
        {
            centerX = Mathf.Lerp(body.position.x, AdaptiveAI.PlayerMeanX, AdaptiveAI.SummonTargetingBlend);
            AdaptiveAI.ReportTargetedSummon();
        }
        bool useSpawnArea = beeSpawnArea.width > 0f && beeSpawnArea.height > 0f;
        if (useSpawnArea)
        {
            float halfSpan = Mathf.Min((summonCount - 1) * 0.45f, beeSpawnArea.width * 0.5f);
            centerX = Mathf.Clamp(centerX, beeSpawnArea.xMin + halfSpan, beeSpawnArea.xMax - halfSpan);
        }
        for (int i = 0; i < summonCount; i++)
        {
            float offsetX = (i - (summonCount - 1) * 0.5f) * 0.9f;
            float offsetY = 1.4f + (i % 2 == 1 ? 0.4f : 0f);
            Vector2 position = new Vector2(centerX + offsetX, body.position.y + offsetY);
            if (useSpawnArea)
            {
                position.x = Mathf.Clamp(position.x, beeSpawnArea.xMin, beeSpawnArea.xMax);
                position.y = Mathf.Clamp(position.y, beeSpawnArea.yMin, beeSpawnArea.yMax);
            }
            BeeEnemy bee = Instantiate(beePrefab, position, Quaternion.identity);
            bee.name = "Small Bee";
            bee.SetTarget(target);
        }
    }

    private bool IsGrounded()
    {
        return body.linearVelocity.y <= 0.05f && hitbox.IsTouching(groundContacts);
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
        Sprite[] frames;
        float animationTime;
        bool loop;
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
            case State.Hurt:
                frames = hurtFrames;
                animationTime = elapsed;
                loop = false;
                break;
            default:
                frames = moving ? runFrames : idleFrames;
                animationTime = Time.time + phase;
                loop = true;
                break;
        }
        ShowFrame(frames, animationTime, loop);
        if (visual != null)
        {
            bool hit = Time.time < hitUntil && state != State.Roll;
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
        if (health.IsDead || state == State.Roll)
        {
            return;
        }
        HiveFeedback.Hit(hitbox.bounds.center, false);
        hitUntil = Time.time + 0.16f;
        if (state == State.Hurt || stateActionDone || Time.time < nextStaggerTime || staggerDuration <= 0f)
        {
            return;
        }

        // An interrupted windup can retry without spending the full skill cooldown.
        float retryTime = Time.time + InterruptedCastRetryDelay;
        bool interruptedSummon = state == State.Summon;
        if (state == State.Honey)
        {
            nextHoneyTime = Mathf.Min(nextHoneyTime, retryTime);
        }
        else if (interruptedSummon)
        {
            nextSummonTime = Mathf.Min(nextSummonTime, retryTime);
        }
        state = State.Hurt;
        HideCastCue();
        stateStartedAt = Time.time;
        nextStaggerTime = Time.time + staggerCooldown;
        moving = false;
        body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
        if (interruptedSummon) SummonInterrupted?.Invoke();
    }

    private void OnDied()
    {
        state = State.Dead;
        HideCastCue();
        HiveFeedback.Hit(hitbox.bounds.center, false, true);
        hitbox.enabled = false;
        body.simulated = false;
        StopAllCoroutines();
        BossAnnouncement.Show("蜂群守护者已被击败！", 3.8f);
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

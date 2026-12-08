using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Rigidbody2D), typeof(Animator))]
[RequireComponent(typeof(Health))]
public class Player : MonoBehaviour
{
    private static readonly int OnGroundParameter = Animator.StringToHash("OnGround");
    private static readonly int SpeedParameter = Animator.StringToHash("Speed");
    private static readonly int JumpStartParameter = Animator.StringToHash("JumpStart");
    private static readonly int JumpAllParameter = Animator.StringToHash("JumpAll");
    private static readonly int AttackParameter = Animator.StringToHash("Attack");
    private static readonly int AttackStepParameter = Animator.StringToHash("AttackStep");
    private static readonly int AttackSpeedParameter = Animator.StringToHash("AttackSpeed");
    private static readonly int DieParameter = Animator.StringToHash("Die");

    private Rigidbody2D rb;
    private SpriteRenderer sr;
    private Animator anim;
    private Health health;
    private Collider2D bodyCollider;
    private ContactFilter2D groundContacts;
    private Color spriteColor;

    public float moveSpeed = 5f;
    public float jumpForce = 8f;

    [Header("Mobility")]
    [SerializeField, Min(1f)] private float dashSpeedMultiplier = 2.15f;
    [SerializeField, Min(0.02f)] private float dashDuration = 0.14f;
    [SerializeField, Min(0f)] private float groundDashCooldown = 0.50f;
    [SerializeField, Range(0.1f, 1f)] private float airJumpStrength = 0.78f;
    [SerializeField, Min(1f)] private float fastFallSpeed = 16f;

    public Transform groundCheck;
    public LayerMask groundLayer;
    public float groundCheckRadius = 0.12f;

    [Header("Combat (world units)")]
    [Min(1)] public int attackDamage = 10;
    [Min(0f)] public float attackDelay = 0.12f;
    public Vector2 attackSize = new Vector2(1.5f, 1.6f);
    [Min(0f)] public float attackReach = 0.8f;
    public LayerMask attackLayers = ~0;

    [Header("Honey debuff")]
    [Range(0.1f, 1f)] public float honeySlowFactor = 0.45f;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [Header("战斗测试")]
    [SerializeField, Tooltip("保留当前生命值，运行时可按 F8 切换。")]
    private bool lockHealthForTesting;
#endif

    private int honeyZones;
    public bool InHoney => honeyZones > 0;

    // Called by HoneyPool triggers; counted so overlapping pools stack safely.
    public void EnterHoney()
    {
        honeyZones++;
        dashStepsRemaining = 0;
        dashRequest = 0;
        fastFallQueued = false;
    }

    public void ExitHoney()
    {
        honeyZones = Mathf.Max(0, honeyZones - 1);
    }

    private bool isAttacking;
    private bool nextAttackIsDownSlash;
    private Coroutine attackRoutine;
    private Coroutine hitFlash;
    public bool IsDead => isDead;
    public bool IsAttacking => isAttacking;
    public int Level { get; private set; } = 1;
    public int BaseMaxHealth { get; private set; }
    private float attackRate = 1f;
    public bool AirActionAvailable { get; private set; } = true;
    public event System.Action<bool> AirActionChanged;

    // 行为采集挂钩（PlayerBehaviorTracker 订阅，不影响战斗逻辑）。
    public event System.Action AttackPerformed;
    public event System.Action<bool> DashPerformed;
    public event System.Action<bool> JumpPerformed;
    public bool IsGrounded => isGrounded;

    private float horizontalInput;
    private int lastPressedHorizontalDirection;
    private bool isGrounded;
    private bool jumpConsumed;
    private bool isDead;
    private bool controlsEnabled = true;
    private int controlsEnabledFrame = -1;
    private float jumpPreinput = -1f;
    private float groundLeaveTimer = -1f;
    private bool dropRequested;
    private bool fastFallQueued;
    private int dashRequest;
    private int dashDirection;
    private int dashStepsRemaining;
    private float nextGroundDash;
    private float nextDashEcho;
    private bool airDash;
    private readonly RaycastHit2D[] landingHits = new RaycastHit2D[4];
    private Collider2D ignoredPlatform;
    private readonly List<Collider2D> supports = new List<Collider2D>(2);

    private bool CanReadInput => controlsEnabled && Time.frameCount != controlsEnabledFrame;

    public void SetControlsEnabled(bool enabled)
    {
        controlsEnabled = enabled;
        controlsEnabledFrame = Time.frameCount;
        if (!enabled)
        {
            horizontalInput = 0f;
            jumpPreinput = -1f;
            dropRequested = false;
            dashRequest = 0;
            fastFallQueued = false;
        }
    }

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        sr = GetComponentInChildren<SpriteRenderer>();
        anim = GetComponent<Animator>();
        health = GetComponent<Health>();
        BaseMaxHealth = health.MaxHealth;
        ApplyLevel(HiveProgressStore.Current.Level);
        bodyCollider = GetComponent<Collider2D>();
        spriteColor = sr != null ? sr.color : Color.white;
        groundContacts.SetLayerMask(groundLayer);
        groundContacts.SetNormalAngle(45f, 135f);
    }

    public void ApplyLevel(int level)
    {
        Level = level;
        attackRate = HiveGrowth.AttackSpeedPercent(level) / 100f;
        anim.SetFloat(AttackSpeedParameter, attackRate);
        health.SetMaximum(BaseMaxHealth + HiveGrowth.BonusHealth(level));
    }

    private void OnEnable()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        health.IsDamageLockedForTesting = () => lockHealthForTesting;
#endif
        health.Died += HandleDeath;
        health.Damaged += OnDamaged;
    }

    private void OnDisable()
    {
        RestorePlatformCollision();
        dropRequested = false;
        dashRequest = 0;
        dashStepsRemaining = 0;
        fastFallQueued = false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        health.IsDamageLockedForTesting = null;
#endif
        health.Died -= HandleDeath;
        health.Damaged -= OnDamaged;
        FinishAttack();
        StopAllCoroutines();
        hitFlash = null;
        if (sr != null)
        {
            sr.color = spriteColor;
        }
    }

    private void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (Input.GetKeyDown(KeyCode.F8))
        {
            lockHealthForTesting = !lockHealthForTesting;
            Debug.Log(lockHealthForTesting ? "玩家测试锁血已开启。" : "玩家测试锁血已关闭。", this);
        }
#endif
        if (isDead || !CanReadInput)
        {
            return;
        }

        // Read keyboard keys directly through Unity's legacy Input API so the
        // player remains controllable even if the Horizontal axis is customized.
        bool moveLeft = Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow);
        bool moveRight = Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow);
        bool leftPressed = Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow);
        bool rightPressed = Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow);

        // Remember the most recently pressed direction so holding A and D
        // together keeps the direction of the key pressed last.
        if (leftPressed)
        {
            lastPressedHorizontalDirection = -1;
        }

        if (rightPressed)
        {
            lastPressedHorizontalDirection = 1;
        }

        if (moveLeft || moveRight)
        {
            if (moveLeft && moveRight)
            {
                horizontalInput = lastPressedHorizontalDirection;
            }
            else
            {
                horizontalInput = moveLeft ? -1f : 1f;
            }
        }
        else
        {
            horizontalInput = Input.GetAxisRaw("Horizontal");
        }

        if (sr != null && dashStepsRemaining == 0 && Mathf.Abs(horizontalInput) > 0.01f)
        {
            sr.flipX = horizontalInput < 0f;
        }

        QueueMovement(
            jumpPressed: Input.GetButtonDown("Jump") || Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow),
            dashPressed: Input.GetKeyDown(KeyCode.K) || Input.GetKeyDown(KeyCode.LeftShift) || Input.GetKeyDown(KeyCode.RightShift),
            downPressed: Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow));

        if (Input.GetKeyDown(KeyCode.J) || Input.GetMouseButtonDown(0))
        {
            Attack();
        }

        if (transform.position.y < -20f)
        {
            Die();
            return;
        }

        anim.SetBool(OnGroundParameter, isGrounded);
        anim.SetFloat(SpeedParameter, dashStepsRemaining > 0 ? 1f : Mathf.Abs(horizontalInput));
    }

    private void QueueMovement(bool jumpPressed, bool dashPressed, bool downPressed)
    {
        if (jumpPressed) jumpPreinput = 0.15f;
        if (dashPressed && Level >= HiveGrowth.GroundDashLevel)
        {
            dashRequest = horizontalInput != 0f ? (int)Mathf.Sign(horizontalInput) : (sr != null && sr.flipX ? -1 : 1);
        }
        if (downPressed && !InHoney)
        {
            // Remember which action the press meant, even if the next step lands.
            if (HasSupport()) dropRequested = true;
            else if (Level >= HiveGrowth.FastFallLevel) fastFallQueued = true;
        }
    }

    private void FixedUpdate()
    {
        if (ignoredPlatform != null)
        {
            Bounds playerBounds = bodyCollider.bounds;
            Bounds ledge = ignoredPlatform.bounds;
            if (playerBounds.center.y < ledge.min.y - Physics2D.defaultContactOffset ||
                playerBounds.max.x < ledge.min.x || playerBounds.min.x > ledge.max.x)
            {
                RestorePlatformCollision();
            }
        }
        if (isDead || !controlsEnabled)
        {
            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
            return;
        }

        isGrounded = HasSupport();
        if (isGrounded)
        {
            jumpConsumed = false;
            groundLeaveTimer = 0.1f;
            fastFallQueued = false;
            if (airDash) dashStepsRemaining = 0;
            SetAirAction(true);
        }
        else groundLeaveTimer -= Time.fixedDeltaTime;

        if (dropRequested)
        {
            dropRequested = false;
            TryDropThroughPlatform();
        }

        if (dashRequest != 0)
        {
            TryDash(dashRequest);
            dashRequest = 0;
        }
        if (jumpPreinput > 0f && !InHoney)
        {
            if (!jumpConsumed && groundLeaveTimer > 0f) Jump(false);
            else if (!isGrounded && Level >= HiveGrowth.DoubleJumpLevel && AirActionAvailable && !AboutToLand()) Jump(true);
        }
        jumpPreinput -= Time.fixedDeltaTime;

        Vector2 velocity = rb.linearVelocity;
        velocity.x = horizontalInput * moveSpeed * (InHoney ? honeySlowFactor : 1f);
        if (fastFallQueued && velocity.y <= 0.05f && !InHoney)
        {
            dashStepsRemaining = 0;
            fastFallQueued = false;
            velocity.y = Mathf.Min(velocity.y, -fastFallSpeed);
            HiveFeedback.Echo(sr);
        }
        if (dashStepsRemaining > 0)
        {
            velocity.x = dashDirection * moveSpeed * dashSpeedMultiplier;
            if (airDash) velocity.y = 0f;
            if (Time.fixedTime >= nextDashEcho)
            {
                HiveFeedback.Echo(sr);
                nextDashEcho = Time.fixedTime + 0.045f;
            }
            dashStepsRemaining--;
        }
        rb.linearVelocity = velocity;
    }

    private bool HasSupport()
    {
        return rb.linearVelocity.y <= 0.05f && (bodyCollider != null
            ? bodyCollider.IsTouching(groundContacts)
            : groundCheck != null && Physics2D.OverlapCircle(groundCheck.position, groundCheckRadius, groundLayer) != null);
    }

    private bool AboutToLand()
    {
        if (rb.linearVelocity.y >= 0f || bodyCollider == null) return false;
        // A late jump press just above a ledge buffers a full ground jump.
        float distance = 0.03f - rb.linearVelocity.y * 0.075f;
        int count = bodyCollider.Cast(Vector2.down, groundContacts, landingHits, distance);
        for (int i = 0; i < count; i++)
        {
            if (landingHits[i].collider != ignoredPlatform && landingHits[i].point.y <= bodyCollider.bounds.min.y + 0.04f) return true;
        }
        return false;
    }

    private void Jump(bool aerial)
    {
        bool fromGround = isGrounded;
        isGrounded = false;
        jumpConsumed = true;
        jumpPreinput = -1f;
        groundLeaveTimer = -1f;
        fastFallQueued = false;
        if (aerial)
        {
            SetAirAction(false);
            HiveFeedback.Echo(sr);
        }
        float takeoffSpeed = aerial ? Mathf.Max(rb.linearVelocity.y, jumpForce * airJumpStrength) : jumpForce;
        rb.linearVelocity = new Vector2(rb.linearVelocity.x, takeoffSpeed);
        anim.SetBool(OnGroundParameter, false);
        if (!aerial || !isAttacking) anim.SetTrigger(fromGround ? JumpStartParameter : JumpAllParameter);
        HiveFeedback.Play(HiveFeedback.Sound.Jump);
        JumpPerformed?.Invoke(aerial);
    }

    private void TryDash(int direction)
    {
        if (!CanDashNow) return;
        if (isGrounded)
        {
            nextGroundDash = Time.fixedTime + groundDashCooldown;
        }
        else
        {
            SetAirAction(false);
            groundLeaveTimer = -1f;
        }
        airDash = !isGrounded;
        dashDirection = direction;
        dashStepsRemaining = Mathf.Max(1, Mathf.RoundToInt(dashDuration / Time.fixedDeltaTime));
        nextDashEcho = Time.fixedTime;
        fastFallQueued = false;
        if (sr != null) sr.flipX = direction < 0;
        HiveFeedback.Play(HiveFeedback.Sound.Dash);
        DashPerformed?.Invoke(airDash);
    }

    public bool CanDashNow => !InHoney && dashStepsRemaining == 0 && (isGrounded
        ? Level >= HiveGrowth.GroundDashLevel && Time.fixedTime >= nextGroundDash
        : Level >= HiveGrowth.AirDashLevel && AirActionAvailable);

    private void SetAirAction(bool available)
    {
        if (AirActionAvailable == available) return;
        AirActionAvailable = available;
        AirActionChanged?.Invoke(available);
    }

    private void TryDropThroughPlatform()
    {
        if (InHoney || bodyCollider == null || ignoredPlatform != null || rb.linearVelocity.y > 0.05f)
        {
            return;
        }

        bodyCollider.GetContacts(groundContacts, supports);
        foreach (Collider2D surface in supports)
        {
            if (!surface.usedByEffector || !surface.TryGetComponent(out PlatformEffector2D platform) ||
                !platform.isActiveAndEnabled || !platform.useOneWay)
            {
                continue;
            }

            ignoredPlatform = surface;
            Physics2D.IgnoreCollision(bodyCollider, surface, true);
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, -3f);
            jumpPreinput = -1f;
            groundLeaveTimer = -1f;
            jumpConsumed = true;
            isGrounded = false;
            anim.SetBool(OnGroundParameter, false);
            break;
        }
    }

    private void RestorePlatformCollision()
    {
        if (ignoredPlatform != null && bodyCollider != null && ignoredPlatform.isActiveAndEnabled && bodyCollider.isActiveAndEnabled)
        {
            Physics2D.IgnoreCollision(bodyCollider, ignoredPlatform, false);
        }
        ignoredPlatform = null;
    }

    public void Attack()
    {
        if (isDead || isAttacking || !CanReadInput)
        {
            return;
        }

        // Lock immediately, before the Animator processes its trigger. Rejected
        // clicks never queue a trigger or advance the alternating attack step.
        isAttacking = true;
        anim.SetInteger(AttackStepParameter, nextAttackIsDownSlash ? 1 : 0);
        nextAttackIsDownSlash = !nextAttackIsDownSlash;
        anim.ResetTrigger(AttackParameter);
        anim.SetTrigger(AttackParameter);
        float direction = sr != null && sr.flipX ? -1f : 1f;
        HiveFeedback.Play(HiveFeedback.Sound.Swing);
        attackRoutine = StartCoroutine(DealAttackDamage(direction));
        AttackPerformed?.Invoke();
    }

    // Called by PlayerAttackState when an attack finishes or is interrupted.
    public void FinishAttack()
    {
        isAttacking = false;
        if (attackRoutine != null)
        {
            StopCoroutine(attackRoutine);
            attackRoutine = null;
        }
        anim.ResetTrigger(AttackParameter);
    }

    private IEnumerator DealAttackDamage(float direction)
    {
        yield return new WaitForSeconds(attackDelay / attackRate);
        if (isDead || !isAttacking)
        {
            attackRoutine = null;
            yield break;
        }
        Vector2 center = bodyCollider != null ? (Vector2)bodyCollider.bounds.center : (Vector2)transform.position;
        center += Vector2.right * (direction * attackReach);
        var damaged = new HashSet<Health>();
        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(attackLayers);
        var hits = new List<Collider2D>();
        Physics2D.OverlapBox(center, attackSize, 0f, filter, hits);
        foreach (Collider2D hit in hits)
        {
            BeeEnemy bee = hit.GetComponentInParent<BeeEnemy>();
            if (bee != null && bee.IsAlive && damaged.Add(bee.Health))
            {
                bee.Health.TakeDamage(attackDamage);
                continue;
            }
            SwarmGuardian guardian = hit.GetComponentInParent<SwarmGuardian>();
            if (guardian != null && guardian.IsAlive && !guardian.IsRolling && damaged.Add(guardian.Health))
            {
                guardian.Health.TakeDamage(attackDamage);
            }
        }
        attackRoutine = null;
    }

    public void Die()
    {
        health.Kill();
        HandleDeath();
    }

    private void OnDamaged()
    {
        if (sr == null || health.IsDead)
        {
            return;
        }
        HiveFeedback.Hit(bodyCollider != null ? bodyCollider.bounds.center : transform.position, true);
        if (hitFlash != null)
        {
            StopCoroutine(hitFlash);
        }
        hitFlash = StartCoroutine(FlashDamage());
    }

    private IEnumerator FlashDamage()
    {
        const float duration = 0.18f;
        Color flash = spriteColor * new Color(1f, 0.30f, 0.36f);
        for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
        {
            sr.color = Color.Lerp(flash, spriteColor, elapsed / duration);
            yield return null;
        }
        sr.color = spriteColor;
        hitFlash = null;
    }

    private void HandleDeath()
    {
        if (isDead)
        {
            return;
        }

        isDead = true;
        FinishAttack();
        StopAllCoroutines();
        hitFlash = null;
        if (sr != null)
        {
            sr.color = spriteColor;
        }
        horizontalInput = 0f;
        jumpPreinput = -1f;
        dashRequest = 0;
        dashStepsRemaining = 0;
        fastFallQueued = false;
        anim.ResetTrigger(AttackParameter);
        anim.ResetTrigger(JumpStartParameter);
        anim.ResetTrigger(JumpAllParameter);
        anim.SetFloat(SpeedParameter, 0f);
        anim.SetTrigger(DieParameter);
    }

    private void OnDrawGizmosSelected()
    {
        if (groundCheck == null)
        {
            return;
        }

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(groundCheck.position, groundCheckRadius);
    }
}

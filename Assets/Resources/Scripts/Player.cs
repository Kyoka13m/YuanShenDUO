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
    private static readonly int DieParameter = Animator.StringToHash("Die");

    private Rigidbody2D rb;
    private SpriteRenderer sr;
    private Animator anim;
    private Health health;
    private Collider2D bodyCollider;

    public float moveSpeed = 5f;
    public float jumpForce = 8f;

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

    private int honeyZones;
    public bool InHoney => honeyZones > 0;

    // Called by HoneyPool triggers; counted so overlapping pools stack safely.
    public void EnterHoney()
    {
        honeyZones++;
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

    private float horizontalInput;
    private int lastPressedHorizontalDirection;
    private bool isGrounded;
    private bool wasGrounded;
    private bool jumpConsumed;
    private bool isDead;
    private float jumpPreinput = -1f;
    private float groundLeaveTimer = -1f;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        sr = GetComponentInChildren<SpriteRenderer>();
        anim = GetComponent<Animator>();
        health = GetComponent<Health>();
        bodyCollider = GetComponent<Collider2D>();
    }

    private void OnEnable()
    {
        health.Died += HandleDeath;
        health.Damaged += OnDamaged;
    }

    private void OnDisable()
    {
        health.Died -= HandleDeath;
        health.Damaged -= OnDamaged;
        FinishAttack();
        StopAllCoroutines();
        hitFlash = null;
        if (sr != null)
        {
            sr.color = Color.white;
        }
    }

    private void Update()
    {
        if (isDead)
        {
            return;
        }

        // Keep the existing jump buffer and coyote time behavior. Checking the
        // vertical velocity prevents the ground probe from reporting a landing
        // during the first physics step of a jump.
        isGrounded = groundCheck != null
            && Physics2D.OverlapCircle(groundCheck.position, groundCheckRadius, groundLayer) != null
            && rb.linearVelocity.y <= 0.05f;

        if (isGrounded && !wasGrounded)
        {
            jumpConsumed = false;
        }
        wasGrounded = isGrounded;

        jumpPreinput -= Time.deltaTime;
        groundLeaveTimer -= Time.deltaTime;

        if (isGrounded && !jumpConsumed)
        {
            groundLeaveTimer = 0.1f;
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

        // W and Up are jump aliases for the usual WASD / arrow-key layout;
        // Space and any configured legacy Jump binding continue to work too.
        if (Input.GetButtonDown("Jump")
            || Input.GetKeyDown(KeyCode.W)
            || Input.GetKeyDown(KeyCode.UpArrow))
        {
            jumpPreinput = 0.15f;
        }

        if (sr != null && Mathf.Abs(horizontalInput) > 0.01f)
        {
            sr.flipX = horizontalInput < 0f;
        }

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
        anim.SetFloat(SpeedParameter, Mathf.Abs(horizontalInput));
    }

    private void FixedUpdate()
    {
        if (isDead)
        {
            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
            return;
        }

        float speed = moveSpeed * (InHoney ? honeySlowFactor : 1f);
        rb.linearVelocity = new Vector2(horizontalInput * speed, rb.linearVelocity.y);

        if (jumpPreinput > 0f && groundLeaveTimer > 0f && !jumpConsumed && !InHoney)
        {
            bool coyoteJump = !isGrounded;
            jumpPreinput = -1f;
            groundLeaveTimer = -1f;
            jumpConsumed = true;
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, jumpForce);
            anim.SetBool(OnGroundParameter, false);
            anim.SetTrigger(coyoteJump ? JumpAllParameter : JumpStartParameter);
        }
    }

    public void Attack()
    {
        if (isDead || isAttacking)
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
        attackRoutine = StartCoroutine(DealAttackDamage(direction));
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
        yield return new WaitForSeconds(attackDelay);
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
        if (hitFlash != null)
        {
            StopCoroutine(hitFlash);
        }
        hitFlash = StartCoroutine(FlashDamage());
    }

    private IEnumerator FlashDamage()
    {
        if (sr != null)
        {
            sr.color = new Color(1f, 0.45f, 0.45f);
        }
        yield return new WaitForSeconds(0.15f);
        if (sr != null)
        {
            sr.color = Color.white;
        }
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
            sr.color = Color.white;
        }
        horizontalInput = 0f;
        jumpPreinput = -1f;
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

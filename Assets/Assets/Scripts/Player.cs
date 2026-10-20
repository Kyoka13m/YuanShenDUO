using UnityEngine;

[RequireComponent(typeof(Rigidbody2D), typeof(Animator))]
public class Player : MonoBehaviour
{
    private static readonly int OnGroundParameter = Animator.StringToHash("OnGround");
    private static readonly int SpeedParameter = Animator.StringToHash("Speed");
    private static readonly int JumpStartParameter = Animator.StringToHash("JumpStart");
    private static readonly int JumpAllParameter = Animator.StringToHash("JumpAll");
    private static readonly int AttackParameter = Animator.StringToHash("Attack");
    private static readonly int DieParameter = Animator.StringToHash("Die");

    private Rigidbody2D rb;
    private SpriteRenderer sr;
    private Animator anim;

    public float moveSpeed = 5f;
    public float jumpForce = 8f;

    public Transform groundCheck;
    public LayerMask groundLayer;
    public float groundCheckRadius = 0.12f;

    private float horizontalInput;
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

        // Read the configured legacy Input Manager axis every frame. This avoids
        // stale direction state if the window loses focus while a key is held.
        horizontalInput = Input.GetAxisRaw("Horizontal");

        if (Input.GetButtonDown("Jump"))
        {
            jumpPreinput = 0.15f;
        }

        if (Input.GetKeyDown(KeyCode.J) || Input.GetMouseButtonDown(0))
        {
            Attack();
        }

        if (sr != null && Mathf.Abs(horizontalInput) > 0.01f)
        {
            sr.flipX = horizontalInput < 0f;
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

        rb.linearVelocity = new Vector2(horizontalInput * moveSpeed, rb.linearVelocity.y);

        if (jumpPreinput > 0f && groundLeaveTimer > 0f && !jumpConsumed)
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

    // Animation only; combat damage and hit detection are intentionally absent.
    public void Attack()
    {
        if (!isDead)
        {
            anim.SetTrigger(AttackParameter);
        }
    }

    public void Die()
    {
        if (isDead)
        {
            return;
        }

        isDead = true;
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

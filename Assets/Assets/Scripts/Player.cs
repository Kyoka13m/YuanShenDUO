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

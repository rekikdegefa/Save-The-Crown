using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Movement + Hero Knight animator. Input comes from the <see cref="PlayerInput"/> component
/// (Player map): Move, Jump, Sprint (roll). Uses Send Messages or Invoke Unity Events on the same GameObject.
/// </summary>
[RequireComponent(typeof(PlayerInput))]
public class PlayerMovement : MonoBehaviour
{
    [Header("Movement Parameters")]
    [SerializeField] private float speed = 5f;
    [SerializeField] private float jumpPower = 7.5f;
    [SerializeField] private float rollForce = 6f;
    [Tooltip("How long movement stays in roll. 0 = use HeroKnight_Roll clip length.")]
    [SerializeField] private float rollDuration;
    [Tooltip("Rigidbody2D gravity scale when not wall sliding.")]
    [SerializeField] private float normalGravityScale = 7f;

    [Tooltip("Minimum horizontal input before switching to run (AnimState 1). Reduces stick drift.")]
    [SerializeField] private float runInputThreshold = 0.12f;
    [Tooltip("Scales run clip speed from analog input (Hero Knight Run state only).")]
    [SerializeField] private bool scaleRunAnimationSpeed = true;
    [SerializeField] private float runAnimSpeedMin = 0.65f;
    [SerializeField] private float runAnimSpeedMax = 1.25f;

    [Header("Coyote Time")]
    [SerializeField] private float coyoteTime; // How much time the player can hang in the air before jumping
    private float coyoteCounter; // How much time passed since the player ran off the edge

    [Header("Multiple Jumps")]
    [SerializeField] private int extraJumps;
    private int jumpCounter;

    [Header("Jump / ledge assist")]
    [Tooltip("Extra horizontal speed added in the direction you hold when jumping (helps clear barrel sides and ledges).")]
    [SerializeField] private float jumpHorizontalFromInput = 1.75f;
    [Tooltip("Extra push away from a vertical surface in front of you (ground layer). Helps when flush against props like barrels.")]
    [SerializeField] private float jumpObstacleSideBoost = 3.25f;
    [SerializeField] private float obstacleSideCheckDistance = 0.38f;
    [Tooltip("Caps total |horizontal velocity| right after a jump.")]
    [SerializeField] private float jumpMaxHorizontalSpeed = 14f;

    [Header("Wall Jumping")]
    [Tooltip("When off, wall checks and wall slide/jump do nothing (same as having no wall gameplay).")]
    [SerializeField] private bool enableWallGameplay;
    [SerializeField] private float wallJumpX; // Horizontal wall jump force
    [SerializeField] private float wallJumpY; // Vertical wall jump force
    [SerializeField] private float wallJumpCooldownDuration = 0.2f;
    private float wallJumpCooldown;
    [Tooltip("While moving up faster than this, side hits are not treated as walls (e.g. jumping onto props).")]
    [SerializeField] private float wallStickMaxRisingSpeed = 0.2f;

    [Header("Layers")]
    [SerializeField] private LayerMask groundLayer;
    [SerializeField] private LayerMask wallLayer;

    [Header("Sounds")]
    [SerializeField] private AudioClip jumpSound;

    private Rigidbody2D body;
    private Animator animator;
    private SpriteRenderer spriteRenderer;
    private Sensor_HeroKnight groundSensor;
    private BoxCollider2D boxCollider;
    private PlayerInput playerInput;
    private AudioSource audioSource;

    private Vector2 moveInput;
    private float horizontalInput;
    private bool grounded;
    private bool rolling;
    private int facingDirection = 1;
    private float rollCurrentTime;
    /// <summary>Resolved from <see cref="rollDuration"/> or <see cref="HeroKnightRollClipName"/> clip length.</summary>
    private float _rollDurationSeconds;
    private float delayToIdle;

    private const string HeroKnightRollClipName = "HeroKnight_Roll";

    private static readonly int AnimState = Animator.StringToHash("AnimState");
    private static readonly int GroundedId = Animator.StringToHash("Grounded");
    private static readonly int AirSpeedY = Animator.StringToHash("AirSpeedY");
    private static readonly int JumpId = Animator.StringToHash("Jump");
    private static readonly int RollId = Animator.StringToHash("Roll");
    private static readonly int WallSlide = Animator.StringToHash("WallSlide");

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        animator = GetComponent<Animator>();
        spriteRenderer = GetComponent<SpriteRenderer>();
        boxCollider = GetComponent<BoxCollider2D>();
        playerInput = GetComponent<PlayerInput>();
        audioSource = GetComponent<AudioSource>();

        Transform groundTf = transform.Find("GroundSensor");
        if (groundTf != null)
            groundSensor = groundTf.GetComponent<Sensor_HeroKnight>();

        body.gravityScale = normalGravityScale;
        CacheRollDuration();
    }

    private void CacheRollDuration()
    {
        if (rollDuration > 0f)
            _rollDurationSeconds = rollDuration;
        else
            _rollDurationSeconds = GetRollClipLengthOrDefault();
    }

    private float GetRollClipLengthOrDefault()
    {
        if (animator == null || animator.runtimeAnimatorController == null)
            return 0.643f;

        AnimationClip[] clips = animator.runtimeAnimatorController.animationClips;
        for (int i = 0; i < clips.Length; i++)
        {
            AnimationClip c = clips[i];
            if (c != null && c.name == HeroKnightRollClipName)
                return c.length;
        }

        return 0.643f;
    }

    private void Start()
    {
        if (animator != null && groundSensor != null)
        {
            grounded = groundSensor.State();
            animator.SetBool(GroundedId, grounded);
        }
    }

    /// <summary>Called by Player Input (Send Messages / Unity Events) when Move changes.</summary>
    public void OnMove(InputValue value)
    {
        moveInput = value.Get<Vector2>();
    }

    /// <summary>Called when Jump is performed (Space / gamepad South).</summary>
    public void OnJump(InputValue value)
    {
        if (!value.isPressed)
            return;
        Jump();
    }

    /// <summary>Called when Sprint is performed — used as roll (R / Left Shift / stick press / LB).</summary>
    public void OnSprint(InputValue value)
    {
        if (!value.isPressed)
            return;
        TryRoll();
    }

    private void TryRoll()
    {
        if (animator == null || groundSensor == null || rolling || !groundSensor.State())
            return;

        float dir = Mathf.Abs(moveInput.x) > runInputThreshold ? Mathf.Sign(moveInput.x) : facingDirection;
        if (dir > 0.01f)
        {
            if (spriteRenderer != null)
                spriteRenderer.flipX = false;
            facingDirection = 1;
        }
        else if (dir < -0.01f)
        {
            if (spriteRenderer != null)
                spriteRenderer.flipX = true;
            facingDirection = -1;
        }

        rolling = true;
        rollCurrentTime = 0f;

        animator.SetTrigger(RollId);
        body.linearVelocity = new Vector2(dir * rollForce, body.linearVelocity.y);
    }

    private void Jump()
    {
        if (rolling || animator == null || groundSensor == null || boxCollider == null)
            return;

        if (coyoteCounter <= 0f && !onWall() && jumpCounter <= 0)
            return;

        PlayJumpSound();

        if (enableWallGameplay && onWall())
        {
            WallJump();
            return;
        }

        animator.SetTrigger(JumpId);
        grounded = false;
        animator.SetBool(GroundedId, false);

        if (IsGrounded())
        {
            ApplyJumpVelocity(jumpPower);
            groundSensor.Disable(0.08f);
        }
        else
        {
            if (coyoteCounter > 0f)
            {
                ApplyJumpVelocity(jumpPower);
                groundSensor.Disable(0.08f);
            }
            else if (jumpCounter > 0)
            {
                ApplyJumpVelocity(jumpPower);
                jumpCounter--;
                groundSensor.Disable(0.08f);
            }
        }

        coyoteCounter = 0f;
    }

    /// <summary>Adds horizontal assist so jumps clear nearby obstacles (e.g. barrel sides) instead of snagging.</summary>
    private void ApplyJumpVelocity(float verticalSpeed)
    {
        float vx = body.linearVelocity.x;
        vx += moveInput.x * jumpHorizontalFromInput;
        vx += GetSideObstacleBoost();
        vx = Mathf.Clamp(vx, -jumpMaxHorizontalSpeed, jumpMaxHorizontalSpeed);
        body.linearVelocity = new Vector2(vx, verticalSpeed);
    }

    /// <summary>Detects a vertical face on the ground layer in front of the body (typical barrel / crate side).</summary>
    private float GetSideObstacleBoost()
    {
        if (boxCollider == null || jumpObstacleSideBoost <= 0f)
            return 0f;

        float dir = facingDirection;
        Vector2 start = boxCollider.bounds.center;
        start.x += dir * (boxCollider.bounds.extents.x - 0.04f);
        start.y += 0.08f;

        RaycastHit2D hit = Physics2D.Raycast(start, new Vector2(dir, 0f), obstacleSideCheckDistance, groundLayer);
        if (!hit)
            return 0f;
        // Skip mostly flat surfaces (tops/bottoms); we want vertical sides.
        if (Mathf.Abs(hit.normal.y) > 0.5f)
            return 0f;

        return dir * jumpObstacleSideBoost;
    }

    private void WallJump()
    {
        body.gravityScale = normalGravityScale;
        body.linearVelocity = Vector2.zero;
        body.AddForce(new Vector2(-facingDirection * wallJumpX, wallJumpY), ForceMode2D.Impulse);
        facingDirection = -facingDirection;
        if (spriteRenderer != null)
            spriteRenderer.flipX = facingDirection < 0;

        animator.SetTrigger(JumpId);
        grounded = false;
        animator.SetBool(GroundedId, false);
        groundSensor.Disable(0.08f);
        wallJumpCooldown = wallJumpCooldownDuration;
    }

    private void PlayJumpSound()
    {
        if (jumpSound == null)
            return;
        if (audioSource != null)
            audioSource.PlayOneShot(jumpSound);
    }

    private void Update()
    {
        if (rolling)
        {
            rollCurrentTime += Time.deltaTime;
            if (rollCurrentTime >= _rollDurationSeconds)
                rolling = false;
        }

        horizontalInput = moveInput.x;

        if (groundSensor != null)
        {
            bool onGround = groundSensor.State();
            if (grounded != onGround)
            {
                grounded = onGround;
                if (animator != null)
                    animator.SetBool(GroundedId, grounded);
            }
        }

        if (enableWallGameplay && wallJumpCooldown > 0f)
            wallJumpCooldown -= Time.deltaTime;

        float horizontal = horizontalInput;
        bool wantsRun = Mathf.Abs(horizontal) > runInputThreshold;

        if (!rolling)
        {
            if (horizontal > 0.01f)
            {
                if (spriteRenderer != null)
                    spriteRenderer.flipX = false;
                facingDirection = 1;
            }
            else if (horizontal < -0.01f)
            {
                if (spriteRenderer != null)
                    spriteRenderer.flipX = true;
                facingDirection = -1;
            }
        }

        if (playerInput != null && playerInput.actions != null)
        {
            InputAction jumpAction = playerInput.actions.FindAction("Jump");
            if (jumpAction != null && jumpAction.WasReleasedThisFrame() && body.linearVelocity.y > 0f)
                body.linearVelocity = new Vector2(body.linearVelocity.x, body.linearVelocity.y * 0.5f);
        }

        bool onWallNow = enableWallGameplay && onWall() && boxCollider != null;

        if (enableWallGameplay && !rolling && onWallNow)
        {
            body.gravityScale = 0f;
            body.linearVelocity = Vector2.zero;
        }
        else
        {
            body.gravityScale = normalGravityScale;

            if (!rolling && (!enableWallGameplay || wallJumpCooldown <= 0f))
                body.linearVelocity = new Vector2(horizontal * speed, body.linearVelocity.y);

            if (IsGrounded())
            {
                coyoteCounter = coyoteTime;
                jumpCounter = extraJumps;
            }
            else
                coyoteCounter -= Time.deltaTime;
        }

        if (animator == null)
            return;

        if (animator.enabled)
        {
            animator.SetFloat(AirSpeedY, body.linearVelocity.y);
            animator.SetBool(WallSlide, enableWallGameplay && onWallNow && !IsGrounded() && !rolling);

            // Only drive Idle/Run while grounded; otherwise Jump/Fall can flicker against Run/Idle.
            if (!rolling && IsGrounded())
            {
                if (wantsRun)
                {
                    delayToIdle = 0.05f;
                    animator.SetInteger(AnimState, 1);
                }
                else
                {
                    delayToIdle -= Time.deltaTime;
                    if (delayToIdle < 0f)
                        animator.SetInteger(AnimState, 0);
                }
            }
        }

        if (scaleRunAnimationSpeed && animator.enabled)
        {
            AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(0);
            if (st.IsName("Run"))
            {
                float t = Mathf.Clamp01(Mathf.Abs(horizontal));
                animator.speed = Mathf.Lerp(runAnimSpeedMin, runAnimSpeedMax, t);
            }
            else
                animator.speed = 1f;
        }
    }

    private bool IsGrounded()
    {
        if (groundSensor != null)
            return groundSensor.State();
        return isGrounded();
    }

    private bool isGrounded()
    {
        if (boxCollider == null)
            return false;
        RaycastHit2D raycastHit = Physics2D.BoxCast(boxCollider.bounds.center, boxCollider.bounds.size, 0f, Vector2.down, 0.1f, groundLayer);
        return raycastHit.collider != null;
    }

    private bool onWall()
    {
        if (!enableWallGameplay || boxCollider == null)
            return false;
        if (body.linearVelocity.y > wallStickMaxRisingSpeed)
            return false;
        RaycastHit2D raycastHit = Physics2D.BoxCast(boxCollider.bounds.center, boxCollider.bounds.size, 0f, new Vector2(facingDirection, 0f), 0.1f, wallLayer);
        return raycastHit.collider != null;
    }

    public bool canAttack()
    {
        return Mathf.Abs(horizontalInput) < 0.01f && IsGrounded() && !onWall();
    }

    /// <summary>True while the roll animation / movement window is active.</summary>
    public bool IsRolling => rolling;
}

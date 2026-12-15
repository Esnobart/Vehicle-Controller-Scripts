using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
public class PlayerController : MonoBehaviour
{
    [SerializeField] private Animator animator;

    [Header("Movement")]
    [SerializeField] private InputActionAsset moveAction;
    [SerializeField] private float moveSpeed = 5f;
    [SerializeField] private float sprintSpeed = 9f;
    [SerializeField] private float gravity = -20f;
    [SerializeField] private float jumpHeight = 1.5f;
    [SerializeField, Range(0.1f, 1f)] private float landRunSpeedMultiplier = 0.45f;
    [SerializeField, Min(0.01f)] private float landRunRecoveryTime = 0.45f;
    [SerializeField, Min(0.01f)] private float acceleration = 18f;
    [SerializeField, Min(0.01f)] private float deceleration = 14f;

    [Header("Camera")]
    [SerializeField] private Transform cameraTransform;
    [SerializeField] private float turnSpeed = 540f;

    [Header("Parkour")]
    [SerializeField] private LayerMask parkourLayers;
    [SerializeField] private float parkourCheckDistance = 0.8f;
    [SerializeField] private float minParkourHeight = 0.25f;
    [SerializeField] private float climbUpMaxHeight = 1.3f;

    [Header("Ground contact")]
    [SerializeField, Range(1f, 80f)] private float slopeLimit = 45f;
    [SerializeField, Range(0f, .3f)] private float stepHeight = .2f;
    [SerializeField, Range(0f, .25f)] private float coyoteTime = .1f;
    [SerializeField, Range(0f, .25f)] private float jumpBuffer = .12f;

    [SerializeField, Range(0f, 1f)] private float airControl = .35f;
    [SerializeField, Range(1f, 4f)] private float shortJumpGravity = 2.4f;
    private Pose spawn;
    private CapsuleCollider capsule;
    private Rigidbody body;
    private PhysicsMaterial contactMaterial;
    private readonly RaycastHit[] groundHits = new RaycastHit[16];
    private InputAction moveInputAction, sprintInputAction, jumpInputAction;
    private Vector2 input;
    private bool sprint, wasInLandRun, jumping;
    private float movementSpeedMultiplier = 1f;
    private float jumpUntil, lastGroundTime, lastGroundY;
    private ParkourMotor parkour;
    public bool IsParkouring => parkour != null && parkour.IsActive;
    public float SlopeLimit => slopeLimit;
    public bool IsGrounded => capsule && capsule.enabled && !IsParkouring &&
        (!jumping || body.linearVelocity.y <= 0f) && ProbeGround(out _);

    private void Awake()
    {
        spawn = new Pose(transform.position, transform.rotation);
        capsule = GetComponent<CapsuleCollider>();
        body = GetComponent<Rigidbody>();
        body.constraints = RigidbodyConstraints.FreezeRotation;
        body.useGravity = false;

        if (Application.isPlaying)
        {
            // Tangential acceleration belongs to the motor. Wall friction must
            // not hold the player in the air while pushing towards a ledge.
            contactMaterial = new PhysicsMaterial("Player contact")
            {
                dynamicFriction = 0f, staticFriction = 0f, bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum
            };
            capsule.sharedMaterial = contactMaterial;
        }

        moveInputAction = moveAction.FindAction("Player/Move", true);
        sprintInputAction = moveAction.FindAction("Player/Sprint", true);
        jumpInputAction = moveAction.FindAction("Player/Jump", true);
        parkour = new ParkourMotor(transform, capsule, animator);
        lastGroundY = capsule.bounds.min.y;
    }

    private void OnEnable()
    {
        if (parkour == null) Awake();

        jumpUntil = lastGroundTime = float.NegativeInfinity;
        jumping = false;
        moveInputAction.Enable();
        sprintInputAction.Enable();
        jumpInputAction.Enable();
    }

    private void OnDisable()
    {
        moveInputAction.Disable();
        sprintInputAction.Disable();
        jumpInputAction.Disable();
        input = Vector2.zero;
        parkour?.Cancel();
    }

    private void OnDestroy()
    {
        if (contactMaterial) Destroy(contactMaterial);
    }

    public void SetSeated(bool seated)
    {
        if (seated)
        {
            enabled = false;
            body.linearVelocity = Vector3.zero;
            body.interpolation = RigidbodyInterpolation.None;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.isKinematic = true;
            capsule.enabled = false;
        }
        else
        {
            body.position = transform.position;
            body.rotation = transform.rotation;
            capsule.enabled = true;
            body.isKinematic = false;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            enabled = true;
        }
    }

    private void OnGUI()
    {
        if (!PauseMenu.BlockGameplay && Event.current.type == EventType.Repaint) GameHud.OnFoot();
    }

    private void Update()
    {
        if (PauseMenu.BlockGameplay) return;

        if (body.position.y < spawn.position.y - 18f || Keyboard.current?.backspaceKey.wasPressedThisFrame == true)
        {
            Respawn();
            return;
        }

        GameHud.ReadHintToggle();
        parkour.Tick(Time.deltaTime);

        if (IsParkouring) return;

        input = Vector2.ClampMagnitude(moveInputAction.ReadValue<Vector2>(), 1f);
        sprint = sprintInputAction.IsPressed();

        if (jumpInputAction.WasPressedThisFrame()) jumpUntil = Time.time + jumpBuffer;

        bool land = animator.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.LandRun")
            || (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).IsName("Base Layer.LandRun"));

        if (land && !wasInLandRun) movementSpeedMultiplier = landRunSpeedMultiplier;

        wasInLandRun = land;
        movementSpeedMultiplier = Mathf.MoveTowards(movementSpeedMultiplier, 1f,
            (1f - landRunSpeedMultiplier) * Time.deltaTime / Mathf.Max(.01f, landRunRecoveryTime));
    }

    private void Respawn()
    {
        if (IsParkouring) parkour.Cancel();

        float radius = capsule.radius;
        float half = capsule.height * .5f - radius;
        // Use a nearby open position if a vehicle is parked at the start.
        for (int i = 0; i < 9; i++)
        {
            var offset = i == 0 ? Vector3.zero : Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * 2f;
            var root = spawn.position + offset;
            var centre = root + spawn.rotation * capsule.center;
            if (Physics.CheckCapsule(centre + Vector3.up * half, centre - Vector3.up * half,
                radius - .005f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
            body.linearVelocity = body.angularVelocity = Vector3.zero;
            body.position = root;
            body.rotation = spawn.rotation;
            jumping = false;
            jumpUntil = lastGroundTime = float.NegativeInfinity;
            movementSpeedMultiplier = 1f;
            animator.ResetTrigger("Jump");
            animator.SetBool("Grounded", true);
            animator.SetFloat("VerticalSpeed", 0f);

            return;
        }
    }

    private bool ProbeGround(out RaycastHit floor)
    {
        Bounds b = capsule.bounds;
        float radius = Mathf.Min(b.extents.x, b.extents.z);
        Vector3 start = b.center - Vector3.up * (b.extents.y - radius - .06f);
        int count = Physics.SphereCastNonAlloc(start, radius - .02f, Vector3.down, groundHits,
            .14f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float minY = Mathf.Cos(slopeLimit * Mathf.Deg2Rad);
        floor = default;
        for (int i = 0; i < count; i++)
        {
            var hit = groundHits[i];
            if (hit.rigidbody == body || hit.normal.y < minY || hit.distance <= 0f ||
                Physics.GetIgnoreLayerCollision(gameObject.layer, hit.collider.gameObject.layer)) continue;
            if (!floor.collider || hit.distance < floor.distance) floor = hit;
        }

        return floor.collider != null;
    }

    private void FixedUpdate()
    {
        if (IsParkouring || body.isKinematic) return;

        float dt = Time.fixedDeltaTime;
        Vector3 velocity = body.linearVelocity;
        Vector3 wish = Quaternion.Euler(0f, cameraTransform.eulerAngles.y, 0f) *
            new Vector3(input.x, 0f, input.y);
        bool moving = wish.sqrMagnitude > .01f;
        bool grounded = ProbeGround(out var floor) && (!jumping || velocity.y <= 0f);

        if (grounded)
        {
            jumping = false;
            lastGroundTime = Time.fixedTime;
            lastGroundY = parkour.GroundHeight();
        }

        if (Time.fixedTime <= jumpUntil && Time.fixedTime - lastGroundTime <= coyoteTime)
        {
            jumpUntil = lastGroundTime = float.NegativeInfinity;
            if (grounded && TryStartParkour(false)) return;
            grounded = false;
            jumping = true;
            float launch = Mathf.Sqrt(2f * Mathf.Abs(gravity) * jumpHeight);
            body.AddForce(Vector3.up * (launch - velocity.y - .5f * gravity * dt), ForceMode.VelocityChange);
            animator.SetTrigger("Jump");
        }
        else if (!grounded && jumping && velocity.y > 0f && TryStartParkour(true)) return;

        if (moving)
            body.MoveRotation(Quaternion.RotateTowards(body.rotation, Quaternion.LookRotation(wish), turnSpeed * dt));

        Vector3 normal = grounded ? floor.normal : Vector3.up;
        Vector3 desired = Vector3.ProjectOnPlane(wish, normal).normalized * wish.magnitude
            * (sprint ? sprintSpeed : moveSpeed) * movementSpeedMultiplier;
        Vector3 support = grounded && floor.rigidbody ? floor.rigidbody.GetPointVelocity(floor.point) : Vector3.zero;
        Vector3 tangent = Vector3.ProjectOnPlane(velocity - support, normal);
        float control = grounded ? 1f : moving ? airControl : airControl * .25f;
        Vector3 change = Vector3.ClampMagnitude(desired - tangent, (moving ? acceleration : deceleration) * control * dt);
        body.AddForce(change, ForceMode.VelocityChange);
        bool released = jumping && velocity.y > 0 && !jumpInputAction.IsPressed();
        body.AddForce(normal * (gravity * (released ? shortJumpGravity : 1f)), ForceMode.Acceleration);

        if (grounded && moving) AssistStep(wish.normalized, desired.magnitude * dt);

        animator.SetFloat("HorizontalSpeed", tangent.magnitude);
        animator.SetBool("Grounded", grounded);
        animator.SetFloat("VerticalSpeed", grounded ? 0f : velocity.y);
        animator.SetBool("Moving", moving);
        animator.SetBool("Sprinting", moving && sprint);
    }

    private void AssistStep(Vector3 direction, float advance)
    {
        if (stepHeight <= .01f || advance < .001f) return;
        var b = capsule.bounds;
        Vector3 foot = b.center - Vector3.up * b.extents.y;
        float reach = b.extents.x + advance;
        if (!Physics.Raycast(foot + Vector3.up * .025f, direction, out var face, reach,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || face.rigidbody != null ||
            face.normal.y > .1f) return;
        Vector3 above = foot + direction * (reach + .025f) + Vector3.up * (stepHeight + .025f);
        if (!Physics.Raycast(above, Vector3.down, out var top, stepHeight + .025f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
            top.normal.y < .95f || top.rigidbody == body) return;
        float rise = top.point.y - foot.y;
        if (rise <= 0 || rise > stepHeight || body.SweepTest(Vector3.up, out _, rise + .01f,
            QueryTriggerInteraction.Ignore)) return;
        // Lift over several fixed ticks without teleporting through the step.
        float liftSpeed = Mathf.Min(2.5f, Mathf.Sqrt(2f * Mathf.Abs(gravity) * rise));
        float delta = Mathf.Max(0f, liftSpeed - body.linearVelocity.y);
        body.AddForce(Vector3.up * delta, ForceMode.VelocityChange);
    }

    private bool TryStartParkour(bool airborne)
    {
        if (!parkour.TryStart(parkourLayers, parkourCheckDistance, minParkourHeight,
                climbUpMaxHeight, lastGroundY, airborne)) return false;
        jumpUntil = lastGroundTime = float.NegativeInfinity;
        jumping = false;
        movementSpeedMultiplier = 1f;
        wasInLandRun = false;
        return true;
    }

    public void ApplyParkourRootMotion(Vector3 animatorDelta) => parkour?.OnAnimatorMove(animatorDelta);
    public void ApplyParkourIK() => parkour?.OnAnimatorIK();
}

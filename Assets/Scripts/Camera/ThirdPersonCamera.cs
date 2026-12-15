using UnityEngine;
using UnityEngine.InputSystem;

[DefaultExecutionOrder(100)]
public class ThirdPersonCamera : MonoBehaviour
{
	[SerializeField] private Transform target;
	[SerializeField] private InputActionAsset inputActions;

	[SerializeField] private float distance = 6f;
	[SerializeField] private float lookHeight = 0.5f;
	[SerializeField] private float sensitivity = 0.15f;
	[SerializeField] private float recentDelay = 1f;
	[SerializeField] private float recentSpeed = 90f;

	[Header("Vehicle")]
	[SerializeField] private float vehicleDistance = 7f;
	[SerializeField] private float vehicleLookHeight = 0.7f;
	[SerializeField] private float vehiclePitch = 15f;
	[SerializeField] private float vehicleTurnSmoothTime = 0.3f;
	[SerializeField, Range(0f, 1f)]
	private float vehicleVelocityInfluence = 0.5f;

	[Header("Obstacles")]
	[SerializeField] private LayerMask obstacleLayers;
	[SerializeField] private float collisionRadius = 0.25f;
	[SerializeField] private float wallPadding = 0.05f;
	[UnityEngine.Serialization.FormerlySerializedAs("retutnSmoothTime")]
	[SerializeField] private float returnSmoothTime = 0.2f;

	private Camera lens;
	private VehicleController driver;
	private Vector3 fromPosition;
	private Quaternion fromRotation;
	private float blendStart = -1f;
	private float originalFov, speedBlend;
	private bool reverseView;
	private InputAction lookInputAction;
	private Rigidbody targetController;
	private Rigidbody vehicleBody;

	private float yaw;
	private float pitch = 20f;
	private float playerPitch = 20f;
	private float lastLookTime;
	private float currentDistance;
	private float distanceVelocity;
	private float vehicleYawVelocity;

	private void Awake()
	{
		lens = GetComponent<Camera>();
		originalFov = lens.fieldOfView;
		Sensitivity = PlayerPrefs.GetFloat("Controls.LookSensitivity", sensitivity);

		if (!GetComponent<PauseMenu>()) gameObject.AddComponent<PauseMenu>();

		lookInputAction = inputActions.FindAction("Player/Look", true);

		if (target != null)
		{
			targetController = target.GetComponent<Rigidbody>();
			yaw = target.eulerAngles.y;
		}

		currentDistance = distance;
		lastLookTime = Time.time;
	}

	private void OnEnable() => lookInputAction?.Enable();

	private void OnDisable()
	{
		lookInputAction?.Disable();
		ReleaseCursor();
	}

	public void FollowVehicle(Rigidbody body)
	{
		if (body == null) return;

		if (vehicleBody == null)
			playerPitch = pitch;

		vehicleBody = body;
		driver = body.GetComponent<VehicleController>();
		reverseView = false;
		yaw = GetVehicleYaw();
		pitch = vehiclePitch;
		BeginTransition();
	}

	public void FollowPlayer()
	{
		vehicleBody = null;
		driver = null;
		reverseView = false;
		pitch = playerPitch;

		if (target != null)
			yaw = target.eulerAngles.y;

		BeginTransition();
	}

	private void BeginTransition()
	{
		fromPosition = transform.position;
		fromRotation = transform.rotation;
		blendStart = Time.time;
		vehicleYawVelocity = distanceVelocity = 0;
		lastLookTime = Time.time;
	}

	public float Sensitivity
	{
		get => sensitivity;
		set => sensitivity = Mathf.Clamp(value, .02f, .6f);
	}

	private void Update()
	{
		if (!Application.isFocused || VehicleSetupMenu.BlockGameplay || PauseMenu.BlockGameplay) return;

		if (Cursor.lockState != CursorLockMode.Locked)
		{
			if (Mouse.current != null
				&& Mouse.current.leftButton.wasPressedThisFrame)
			{
				Cursor.lockState = CursorLockMode.Locked;
				Cursor.visible = false;
				lastLookTime = Time.time;
			}

			return;
		}

		Vector2 look = lookInputAction.ReadValue<Vector2>();

		if (look.sqrMagnitude > 0.01f)
		{
			lastLookTime = Time.time;
			vehicleYawVelocity = 0f;
		}

		yaw += look.x * sensitivity;
		pitch -= look.y * sensitivity;

		pitch = vehicleBody != null
			? Mathf.Clamp(pitch, 5f, 50f)
			: Mathf.Clamp(pitch, -10f, 70f);
	}

	private void LateUpdate()
	{
		if (VehicleSetupMenu.BlockGameplay || PauseMenu.BlockGameplay) return;
		bool inVehicle = vehicleBody != null;
		Transform followTarget = inVehicle ? vehicleBody.transform : target;

		if (followTarget == null) return;

		bool reverse = driver && (driver.CurrentGear < 0 || (driver.IsShifting && reverseView));
		if (reverseView != reverse)
		{
			reverseView = reverse;
			lastLookTime = Time.time - recentDelay - .01f;
			vehicleYawVelocity = 0;
		}
		bool isMoving = inVehicle
			? Vector3.ProjectOnPlane(
				vehicleBody.linearVelocity, Vector3.up
			  ).sqrMagnitude > 1f
			: targetController != null
				&& !targetController.isKinematic
				&& new Vector2(
					targetController.linearVelocity.x,
					targetController.linearVelocity.z
				).sqrMagnitude > 0.01f;

		bool canRecenter = Application.isFocused
			&& (inVehicle || Cursor.lockState == CursorLockMode.Locked)
			&& Time.time - lastLookTime > recentDelay;

		if ((isMoving || reverseView || (driver && Mathf.Abs(Mathf.DeltaAngle(yaw, GetVehicleYaw())) > .1f)) && canRecenter && Time.deltaTime > 0f)
		{
			if (inVehicle)
			{
				yaw = Mathf.SmoothDampAngle(
					yaw,
					GetVehicleYaw(),
					ref vehicleYawVelocity,
					Mathf.Max(0.01f, vehicleTurnSmoothTime)
				);
			}
			else
			{
				yaw = Mathf.MoveTowardsAngle(
					yaw, target.eulerAngles.y, recentSpeed * Time.deltaTime
				);
			}
		}

		float height = inVehicle ? vehicleLookHeight : lookHeight;
		float targetBlend = inVehicle ? Mathf.InverseLerp(3f, 38f, vehicleBody.linearVelocity.magnitude) : 0f;
		speedBlend = Mathf.Lerp(speedBlend, targetBlend, 1f - Mathf.Exp(-4f * Time.deltaTime));
		lens.fieldOfView = originalFov + 7f * speedBlend;
		float followDistance = inVehicle ? vehicleDistance + .9f * speedBlend : distance;

		Vector3 pivot = followTarget.position + Vector3.up * height;
		Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
		Vector3 direction = rotation * Vector3.back;

		float wantedDistance = GetClearDistance(
			pivot, direction, followDistance, followTarget
		);

		if (wantedDistance < currentDistance)
		{
			currentDistance = wantedDistance;
			distanceVelocity = 0f;
		}
		else if (Time.deltaTime > 0f)
		{
			currentDistance = Mathf.SmoothDamp(
				currentDistance,
				wantedDistance,
				ref distanceVelocity,
				returnSmoothTime
			);
		}

		Vector3 nextPosition = pivot + direction * currentDistance;
		float blend = Mathf.SmoothStep(0, 1, (Time.time - blendStart) / .38f);
		if (blend < 1f)
		{
			Vector3 offset = Vector3.Lerp(fromPosition, nextPosition, blend) - pivot;
			if (offset.sqrMagnitude > .0001f)
				nextPosition = pivot + offset.normalized * GetClearDistance(pivot, offset.normalized, offset.magnitude, followTarget);
			rotation = Quaternion.Slerp(fromRotation, rotation, blend);
		}
		transform.SetPositionAndRotation(nextPosition, rotation);
	}

	private float GetVehicleYaw()
	{
		Vector3 forward = Vector3.ProjectOnPlane(
			vehicleBody.transform.forward, Vector3.up
		);

		if (forward.sqrMagnitude < 0.001f) return yaw;
		if (reverseView) return Mathf.Atan2(-forward.x, -forward.z) * Mathf.Rad2Deg;

		Vector3 velocity = Vector3.ProjectOnPlane(
			vehicleBody.linearVelocity, Vector3.up
		);

		if (velocity.sqrMagnitude > 4f
			&& Vector3.Dot(velocity, forward) > 0f)
		{
			forward = Vector3.Slerp(
				forward.normalized,
				velocity.normalized,
				vehicleVelocityInfluence
			);
		}

		return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
	}

	private float GetClearDistance(
		Vector3 pivot, Vector3 direction,
		float maximumDistance, Transform followTarget)
	{
		float result = maximumDistance;

		RaycastHit[] hits = Physics.SphereCastAll(
			pivot, collisionRadius, direction, maximumDistance,
			obstacleLayers, QueryTriggerInteraction.Ignore
		);

		foreach (RaycastHit hit in hits)
		{
			Transform obstacle = hit.collider.transform;

			if (obstacle.IsChildOf(followTarget)) continue;
			if (target != null && obstacle.IsChildOf(target)) continue;

			result = Mathf.Min(
				result, Mathf.Max(0f, hit.distance - wallPadding)
			);
		}

		return result;
	}

	private void OnApplicationFocus(bool focused)
	{
		if (!focused) ReleaseCursor();
	}

	private void ReleaseCursor()
	{
		Cursor.lockState = CursorLockMode.None;
		Cursor.visible = true;
	}
}

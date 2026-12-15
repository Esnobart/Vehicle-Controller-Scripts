using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

public class VehicleSeat : MonoBehaviour
{
	[SerializeField] private PlayerController player;
	[SerializeField] private ThirdPersonCamera followCamera;
	[SerializeField] private VehicleDoor vehicleDoor;
	[SerializeField] private InputActionAsset inputActions;
	[SerializeField] private Transform enterPoint;
	[SerializeField] private Transform driverSeat;
	[SerializeField] private Transform exitPoint;
	[SerializeField] private float interactionDistance = 1.5f;
	[SerializeField] private float doorDelay = 0.75f;
	[SerializeField] private bool poseDriver = false;

	[SerializeField, Min(0f)] private float maxExitSpeed = 1f;
	private Rigidbody vehicleBody;
	private VehicleController vehicle;
	private CapsuleCollider controller;
	private Animator animator;
	private Transform hips;
	private InputAction interact;
	private Transform previousParent;
	private Vector3 previousLocalScale;
	private float rootHeight;
	private bool seated;
	private bool busy;
	private static int lastInteractionFrame = -1;
	public bool CanDrive => seated && !busy;

	private void Awake()
	{
		if (player == null) player = FindAnyObjectByType<PlayerController>();
		if (followCamera == null) followCamera = FindAnyObjectByType<ThirdPersonCamera>();
		if (player == null || followCamera == null || inputActions == null
			|| enterPoint == null || driverSeat == null || exitPoint == null)
		{
			Debug.LogError("VehicleSeat needs a player, camera, input actions and entry/seat/exit points.", this);
			enabled = false;
			return;
		}

		vehicleBody = GetComponentInParent<Rigidbody>();
		vehicle = GetComponentInParent<VehicleController>();
		controller = player.GetComponent<CapsuleCollider>();
		animator = player.GetComponentInChildren<Animator>();
		hips = animator != null && animator.isHuman
			? animator.GetBoneTransform(HumanBodyBones.Hips) : null;

		if (hips == null)
		{
			Debug.LogError("VehicleSeat needs a humanoid player animator with a hips bone.", this);
			enabled = false;
			return;
		}

		// Each vehicle owns its action, so disabling one seat cannot disable another.
		interact = inputActions.FindAction("Player/Interact", true).Clone();
		rootHeight = (controller.height * 0.5f - controller.center.y) * Mathf.Abs(player.transform.lossyScale.y);
	}

	private void OnEnable() => interact?.Enable();
	private void OnDisable() => interact?.Disable();
	private void OnDestroy() => interact?.Dispose();

	private void Update()
	{
		if (PauseMenu.BlockGameplay || VehicleSetupMenu.BlockGameplay || busy || interact == null || !interact.WasPressedThisFrame()
			|| lastInteractionFrame == Time.frameCount) return;

		if (seated)
		{
			if (vehicleBody && vehicleBody.linearVelocity.sqrMagnitude > maxExitSpeed * maxExitSpeed)
			{
				vehicle?.ShowDirectionMessage("Slow down before getting out.");
				return;
			}
			lastInteractionFrame = Time.frameCount;
			StartCoroutine(Exit());
			return;
		}

		if (!player.enabled || player.IsParkouring || !player.IsGrounded) return;

		Vector3 feet = player.transform.position - Vector3.up * rootHeight;

		if (Vector3.Distance(feet, enterPoint.position) <= interactionDistance)
		{
			lastInteractionFrame = Time.frameCount;
			StartCoroutine(Enter());
		}
	}

	private IEnumerator Enter()
	{
		busy = true;

		previousParent = player.transform.parent;
		previousLocalScale = player.transform.localScale;
		player.SetSeated(true);

		animator.SetFloat("HorizontalSpeed", 0f);
		animator.SetFloat("VerticalSpeed", 0f);
		animator.SetBool("Moving", false);
		animator.SetBool("Sprinting", false);
		animator.SetBool("Grounded", true);

		player.transform.SetPositionAndRotation(enterPoint.position + Vector3.up * rootHeight, enterPoint.rotation);
		vehicleDoor?.setOpen(true);

		if (vehicleDoor != null) yield return new WaitForSeconds(doorDelay);

		player.transform.SetParent(transform, true);
		seated = true;
		AlignWithSeat();
		followCamera.FollowVehicle(GetComponentInParent<Rigidbody>());
		vehicleDoor?.setOpen(false);
		busy = false;
	}

	private void LateUpdate()
	{
		if (!seated) return;

		AlignWithSeat();

		if (poseDriver) ApplyDrivingPose();
	}

	private void ApplyDrivingPose()
	{
		Vector3 forward = driverSeat.forward;
		Vector3 up = driverSeat.up;
		Vector3 right = driverSeat.right;
		// A shallow leg bend suits low, open seats. The animator restores the
		// normal locomotion pose after exit; no separate kart controller is used.
		AimBone(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, forward - up * 0.15f);
		AimBone(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, forward - up * 0.15f);
		AimBone(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, forward - up * 0.35f);
		AimBone(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, forward - up * 0.35f);
		AimBone(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, forward * 0.75f - up * 0.55f + right * 0.12f);
		AimBone(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, forward * 0.75f - up * 0.55f - right * 0.12f);
		AimBone(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, forward + up * 0.1f);
		AimBone(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, forward + up * 0.1f);
	}

	private void AimBone(HumanBodyBones bone, HumanBodyBones child, Vector3 direction)
	{
		Transform joint = animator.GetBoneTransform(bone);
		Transform end = animator.GetBoneTransform(child);

		if (joint == null || end == null) return;

		Vector3 current = end.position - joint.position;

		if (current.sqrMagnitude > 0.000001f)
			joint.rotation = Quaternion.FromToRotation(current, direction) * joint.rotation;
	}

	private void AlignWithSeat()
	{
		player.transform.rotation = driverSeat.rotation;
		player.transform.position += driverSeat.position - hips.position;
	}

	private IEnumerator Exit()
	{
		busy = true;
		vehicleDoor?.setOpen(true);

		if (vehicleDoor != null) yield return new WaitForSeconds(doorDelay);

		if ((vehicleBody && vehicleBody.linearVelocity.magnitude > maxExitSpeed) || !TryGetExitPosition(out Vector3 position))
		{
			vehicleDoor?.setOpen(false);
			vehicle?.ShowDirectionMessage("Cannot exit here. Stop in a clear area.");
			busy = false;

			yield break;
		}

		seated = false;
		player.transform.SetParent(previousParent, true);
		player.transform.localScale = previousLocalScale;
		player.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, exitPoint.eulerAngles.y, 0f));

		player.SetSeated(false);
		followCamera.FollowPlayer();
		vehicleDoor?.setOpen(false);
		busy = false;
	}

	private bool TryGetExitPosition(out Vector3 position)
	{
		position = Vector3.zero;

		if (!Physics.Raycast(exitPoint.position + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
			return false;

		if (hit.transform.IsChildOf(transform) || Vector3.Angle(hit.normal, Vector3.up) > player.SlopeLimit)
			return false;

		position = hit.point + Vector3.up * (rootHeight + 0.05f);
		Vector3 scale = player.transform.lossyScale;
		float radius = controller.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
		float height = controller.height * Mathf.Abs(scale.y);
		float halfSegment = Mathf.Max(height * 0.5f - radius, 0f);
		Quaternion rotation = Quaternion.Euler(0f, exitPoint.eulerAngles.y, 0f);
		Vector3 center = position + rotation * Vector3.Scale(controller.center, scale);

		return !Physics.CheckCapsule(
			center + Vector3.up * halfSegment,
			center - Vector3.up * halfSegment,
			radius,
			Physics.DefaultRaycastLayers,
			QueryTriggerInteraction.Ignore);
	}
}

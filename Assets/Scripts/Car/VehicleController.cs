using UnityEngine;
using AssistMode = VehicleDriverAids.Mode;

[RequireComponent(typeof(Rigidbody))]
public partial class VehicleController : MonoBehaviour
{
	[SerializeField] private VehicleSeat seat;

	[SerializeField] private VehicleWheel frontLeft;
	[SerializeField] private VehicleWheel frontRight;
	[SerializeField] private VehicleWheel rearLeft;
	[SerializeField] private VehicleWheel rearRight;

	[SerializeField] private VehicleProfile profile;
	[SerializeField] private VehicleTuning tuning = new VehicleTuning();
	public VehicleTuning Tuning => tuning;
	private bool showForces;
	private ForceOverlay forceOverlay;
	private Pose spawn;

	private void LoadProfile()
	{
		if (!profile) return;
		tuning = profile.tuning.Copy();
		GetComponent<Rigidbody>().mass = profile.bodyMass;
		profile.frontTyres.Apply(frontLeft);
		profile.frontTyres.Apply(frontRight);
		profile.rearTyres.Apply(rearLeft);
		profile.rearTyres.Apply(rearRight);
	}

	private readonly VehicleDriverAids assists = new VehicleDriverAids();
	private bool HasAssists => tuning.tractionControl || tuning.stabilityControl;

	public VehicleTyre GetTyre(int index) => contacts[index];

	private float differentialTransferTorque;
	private float throttleTarget;
	private const float DirectionChangeSpeed = 0.5f;

	private Rigidbody body;
	private VehicleWheel[] wheels;
	private VehicleTyre[] contacts;

	private float throttle;
	private float engineThrottle;
	private float brake;
	private float handbrake;
	private float steeringInput;
	private float steeringAngle;

	private float wheelbase;
	private float frontTrack;

	private int gear;
	private int requestedGear;
	private bool shifting;
	private bool clutchPedal;
	private float clutchEngagement;
	private float frontAntiRollForce;
	private float rearAntiRollForce;
	private VehiclePowertrain powertrain;
	private float shiftCooldown;
	private float shiftRemaining;
	private string directionMessage;
	private float directionMessageUntil;
	private string telemetryText;
	private GameHud.Instruments instruments;
	private string partialGasHint;
	private bool showWheelDetails;
	private float nextTelemetryTime;

	public int CurrentGear => gear;
	public float EngineRpm => powertrain != null ? powertrain.EngineRpm : 0f;
	public float ClutchEngagement => clutchEngagement;
	public bool IsShifting => shifting;

	private void Awake()
	{
		spawn = new Pose(transform.position, transform.rotation);
		LoadProfile();
		InitializeRuntimeState(false);
	}

	private void OnEnable()
	{
		if (Application.isPlaying && powertrain == null) InitializeRuntimeState(true);
	}

	private bool InitializeRuntimeState(bool restoreGear)
	{
		forceOverlay = null;
		assists.Reset();
		body = GetComponent<Rigidbody>();

		wheels = new VehicleWheel[]
		{
			frontLeft, frontRight, rearLeft, rearRight
		};

		if (seat == null || frontLeft == null || frontRight == null
			|| rearLeft == null || rearRight == null)
		{
			Debug.LogError("Assign a seat and four wheel mounts.", this);
			enabled = false;
			return false;
		}

		if (contacts == null || contacts.Length != wheels.Length)
			contacts = new VehicleTyre[wheels.Length];
		for (int i = 0; i < wheels.Length; i++) contacts[i].Reset();

		Vector3 frontAxle =
			(frontLeft.transform.position + frontRight.transform.position) * 0.5f;

		Vector3 rearAxle =
			(rearLeft.transform.position + rearRight.transform.position) * 0.5f;

		wheelbase = Vector3.Distance(frontAxle, rearAxle);
		frontTrack = Vector3.Distance(
			frontLeft.transform.position, frontRight.transform.position
		);

		ApplyMassProperties();

		if (tuning.gears == null || tuning.gears.Length == 0) tuning.gears = new[] { 1f };

		gear = restoreGear ? Mathf.Clamp(gear, -1, tuning.gears.Length) : Mathf.Clamp(tuning.startingGear, 1, tuning.gears.Length);
		requestedGear = gear;
		shifting = false;
		shiftRemaining = 0f;
		clutchEngagement = 0f;
		throttle = 0f;
		throttleTarget = 0f;
		powertrain = new VehiclePowertrain();
		partialGasHint = $"{Mathf.RoundToInt(tuning.partialThrottle * 100f)}% throttle";
		float inputRpm = (rearLeft.rpm + rearRight.rpm) * .5f * GearRatio(gear);
		powertrain.Reset(restoreGear ? Mathf.Clamp(inputRpm, tuning.engineAndClutch.idleRpm, tuning.engineAndClutch.redlineRpm)
			: tuning.engineAndClutch.idleRpm);

		foreach (VehicleWheel wheel in wheels) wheel.motorTorque = 0f;

		setup ??= CreateSetup();

		return true;
	}

	[ContextMenu("Apply Mass Properties")]
	public void ApplyMassProperties()
	{
		if (frontLeft == null || frontRight == null
			|| rearLeft == null || rearRight == null)
		{
			Debug.LogError("Assign a seat and four wheel mounts.", this);
			return;
		}

		if (body == null) body = GetComponent<Rigidbody>();

		Quaternion inverseRotation = Quaternion.Inverse(transform.rotation);
		Vector3 frontAxle = inverseRotation * (
			(frontLeft.transform.position + frontRight.transform.position) * 0.5f
			- transform.position
		);
		Vector3 rearAxle = inverseRotation * (
			(rearLeft.transform.position + rearRight.transform.position) * 0.5f
			- transform.position
		);

		Vector3 center = VehicleMassProperties.CalculateCenterOfMass(
			frontAxle, rearAxle, tuning.frontAxleWeightShare, tuning.centerOfMassLocalHeight
		);
		Vector3 inertia = tuning.useBoxInertiaEstimate
			? VehicleMassProperties.CalculateBoxInertia(body.mass, tuning.massDistributionSize)
			: Vector3.zero;

		#if UNITY_EDITOR
		if (!Application.isPlaying)
			UnityEditor.Undo.RecordObjects(
				new Object[] { body, frontLeft, frontRight, rearLeft, rearRight },
				"Apply vehicle mass properties"
			);
		#endif

		body.centerOfMass = center;

		if (tuning.useBoxInertiaEstimate)
		{
			body.automaticInertiaTensor = false;
			body.inertiaTensorRotation = Quaternion.identity;
			body.inertiaTensor = inertia;
		}
		else
		{
			body.automaticInertiaTensor = true;
			body.ResetInertiaTensor();
		}


		ApplySuspensionSettings();
	}

	[ContextMenu("Apply Suspension Settings")]
	public void ApplySuspensionSettings()
	{
		if (frontLeft == null || frontRight == null || rearLeft == null || rearRight == null) return;
		#if UNITY_EDITOR
		if (!Application.isPlaying)
			UnityEditor.Undo.RecordObjects(new Object[] { frontLeft, frontRight, rearLeft, rearRight },
				"Apply vehicle suspension settings");
		#endif
		if (body == null) body = GetComponent<Rigidbody>();

		frontLeft.sprungMass = frontRight.sprungMass = body.mass * tuning.frontAxleWeightShare * .5f;
		rearLeft.sprungMass = rearRight.sprungMass = body.mass * (1f - tuning.frontAxleWeightShare) * .5f;
		frontLeft.suspensionSpring = VehicleSuspension.Spring(frontLeft.sprungMass,
			tuning.frontFrequencyHz, tuning.frontDampingRatio, tuning.suspensionTargetPosition);
		frontRight.suspensionSpring = VehicleSuspension.Spring(frontRight.sprungMass,
			tuning.frontFrequencyHz, tuning.frontDampingRatio, tuning.suspensionTargetPosition);
		rearLeft.suspensionSpring = VehicleSuspension.Spring(rearLeft.sprungMass,
			tuning.rearFrequencyHz, tuning.rearDampingRatio, tuning.suspensionTargetPosition);
		rearRight.suspensionSpring = VehicleSuspension.Spring(rearRight.sprungMass,
			tuning.rearFrequencyHz, tuning.rearDampingRatio, tuning.suspensionTargetPosition);
	}

	private void Update()
	{
		if (PauseMenu.BlockGameplay || HandleSetup()) return;

		var command = VehicleInput.Read(seat.CanDrive, gear, tuning);
		throttleTarget = command.gas;
		brake = command.brake;
		handbrake = command.handbrake;
		steeringInput = command.steering;
		clutchPedal = command.clutch;

		if (!seat.CanDrive || !Application.isFocused) return;
		GameHud.ReadHintToggle();

		if (command.recover) { Recover(); return; }
		if (command.forces)
		{
			showForces = !showForces;
			if (showForces) showWheelDetails = false;
		}
		if (command.details)
		{
			showWheelDetails = !showWheelDetails;
			if (showWheelDetails) showForces = false;
			telemetryText = null;
		}
		if (HasAssists && command.assists)
		{
			tuning.assistMode = tuning.assistMode switch
			{
				AssistMode.Normal => AssistMode.Sport,
				AssistMode.Sport => AssistMode.Off,
				_ => AssistMode.Normal
			};
			assists.Reset();
			telemetryText = null;
		}
		if (command.gearRequest.HasValue) RequestGear(command.gearRequest.Value);
	}

	public bool RequestGear(int nextGear)
	{
		if (powertrain == null || nextGear < -1 || nextGear > tuning.gears.Length || nextGear == gear)
			return false;

		if (shifting)
		{
			ShowDirectionMessage("Wait for the gear change to finish.");
			return false;
		}

		bool directionChange = nextGear != 0 && (nextGear < 0 || gear < 0
			|| Vector3.Dot(body.linearVelocity, transform.forward) * Mathf.Sign(nextGear) < -DirectionChangeSpeed);
		if (directionChange)
		{
			if (body.linearVelocity.sqrMagnitude >= DirectionChangeSpeed * DirectionChangeSpeed)
			{
				ShowDirectionMessage("Stop before changing direction.");
				return false;
			}

			if (throttleTarget > 0f || throttle >= 0.01f)
			{
				ShowDirectionMessage("Release W before changing direction.");
				return false;
			}

			float leftSpeed = Mathf.Abs(rearLeft.rpm) * VehiclePowertrain.RpmToRadians * rearLeft.radius;
			float rightSpeed = Mathf.Abs(rearRight.rpm) * VehiclePowertrain.RpmToRadians * rearRight.radius;

			if (Mathf.Max(leftSpeed, rightSpeed) >= DirectionChangeSpeed)
			{
				ShowDirectionMessage("Brake until the rear wheels stop.");

				return false;
			}
		}

		float nextRatio = GearRatio(nextGear);
		float inputRpm = (rearLeft.rpm + rearRight.rpm) * 0.5f * nextRatio;

		if (nextGear != 0 && (inputRpm > tuning.engineAndClutch.redlineRpm - 200f || inputRpm < -200f))
		{
			ShowDirectionMessage("Gear blocked. Slow down before shifting.");
			return false;
		}

		requestedGear = nextGear;
		gear = 0;
		shifting = true;
		shiftRemaining = Mathf.Max(0.05f, tuning.gearChangeTime);
		clutchEngagement = 0f;
		powertrain.Disconnect();
		directionMessage = null;
		return true;
	}

	private float GearRatio(int selectedGear) => selectedGear < 0
		? -Mathf.Max(0.01f, tuning.reverseGearRatio) * tuning.finalDriveRatio
		: selectedGear == 0 ? 0f : tuning.gears[selectedGear - 1] * tuning.finalDriveRatio;

	private static string GearLabel(int selectedGear) => selectedGear < 0 ? "R"
		: selectedGear == 0 ? "N" : selectedGear.ToString();

	internal void ShowDirectionMessage(string message)
	{
		directionMessage = message;
		directionMessageUntil = Time.time + 3f;
	}

	private void FixedUpdate()
	{
		if (body.position.y < spawn.position.y - 25f) { Recover(); return; }
		StepPhysics(seat != null && seat.CanDrive && Application.isFocused);
		RememberSafePosition();
	}

	private void StepPhysics(bool canDrive)
	{
		if (powertrain == null && !InitializeRuntimeState(true)) return;

		float targetThrottle = canDrive ? throttleTarget : 0f;

		float pedalTime = targetThrottle > throttle
			? tuning.throttleRiseTime
			: tuning.throttleReleaseTime;

		throttle = canDrive
			? Mathf.MoveTowards(
				throttle,
				targetThrottle,
				Time.fixedDeltaTime / Mathf.Max(0.01f, pedalTime)
			)
			: 0f;

		float footBrake = canDrive ? brake : 1f;
		float parkingBrake = canDrive ? handbrake : 1f;

		if (canDrive && throttle > 0.01f && body.IsSleeping())
			body.WakeUp();

		float targetSteering =
			canDrive ? steeringInput * tuning.maxSteerAngle : 0f;
		if (tuning.steeringFalloffSpeed > 0f)
		{
			float speedRatio = body.linearVelocity.magnitude / tuning.steeringFalloffSpeed;
			targetSteering /= 1f + speedRatio * speedRatio;
		}

		steeringAngle = Mathf.MoveTowards(
			steeringAngle,
			targetSteering,
			tuning.steeringSpeed * Time.fixedDeltaTime
		);

		VehicleAxle.Steer(frontLeft, frontRight, steeringAngle, wheelbase, frontTrack);

		shiftCooldown = Mathf.Max(0f, shiftCooldown - Time.fixedDeltaTime);
		if (shifting) shiftRemaining -= Time.fixedDeltaTime;
		if (shifting && shiftRemaining <= 0f)
		{
			gear = requestedGear;
			shifting = false;
			shiftCooldown = 0.6f;
			powertrain.Disconnect();
		}

		if (tuning.automaticTransmission && canDrive && gear > 0 && !shifting
			&& !clutchPedal && shiftCooldown <= 0f && clutchEngagement > 0.8f)
		{
			if (EngineRpm > tuning.automaticUpshiftRpm && gear < tuning.gears.Length) RequestGear(gear + 1);
			else if (EngineRpm < tuning.automaticDownshiftRpm && gear > 1) RequestGear(gear - 1);
		}

		float ratio = GearRatio(gear);
		float inputSpeed = (rearLeft.rpm + rearRight.rpm) * 0.5f
			* VehiclePowertrain.RpmToRadians * ratio;
		float clutchTarget = canDrive && gear != 0 && !shifting && !clutchPedal ? 1f : 0f;
		if (tuning.automaticClutch)
		{
			float rpmForClutch = Mathf.Max(EngineRpm, inputSpeed / VehiclePowertrain.RpmToRadians);
			clutchTarget *= Mathf.InverseLerp(tuning.engineAndClutch.idleRpm + 100f,
				Mathf.Max(tuning.engineAndClutch.idleRpm + 200f, tuning.launchClutchRpm), rpmForClutch);
			if ((footBrake > 0f || parkingBrake > 0f) && body.linearVelocity.sqrMagnitude < 1f)
				clutchTarget = 0f;
		}
		clutchEngagement = Mathf.MoveTowards(clutchEngagement, clutchTarget,
			Mathf.Max(1f, tuning.clutchEngagementRate) * (clutchTarget < clutchEngagement ? 2f : 1f)
			* Time.fixedDeltaTime);

		// Use the same contact sample for grip, TCS, ESP and ABS.
		for (int i = 0; i < wheels.Length; i++) SampleContact(i);
		engineThrottle = AssistedThrottle(canDrive, parkingBrake);

		float frontBrake = footBrake * tuning.serviceBrakeTorque * tuning.frontBrakeShare * .5f;
		float rearBrake = footBrake * tuning.serviceBrakeTorque * (1f - tuning.frontBrakeShare) * .5f;

		for (int i = 0; i < wheels.Length; i++)
			ApplyBrake(i, i < 2 ? frontBrake : rearBrake, i < 2 ? 0f : parkingBrake * tuning.handbrakeTorque);

		frontAntiRollForce = VehicleSuspension.AxleTransfer(frontLeft, frontRight, tuning.frontAntiRollStiffness);
		rearAntiRollForce = VehicleSuspension.AxleTransfer(rearLeft, rearRight, tuning.rearAntiRollStiffness);
		int steps = body.linearVelocity.sqrMagnitude < tuning.wheelSubstepSpeedThreshold * tuning.wheelSubstepSpeedThreshold
			? tuning.wheelSubstepsBelowThreshold : tuning.wheelSubstepsAboveThreshold;
		steps = Mathf.Clamp(steps, 1, 128);
		float dt = Time.fixedDeltaTime / steps;
		// With a rear-only brake, the rear tyres must resist the whole downhill component of gravity. Unbraked and airborne wheels cannot share it.
		float brakedMass = 0f;

		foreach (var wheel in wheels)
			if (wheel.isGrounded && wheel.brakeTorque > 0f) brakedMass += wheel.sprungMass;

		var motion = new ChassisPrediction(body, brakedMass);
		float wheelInertia = rearLeft.Inertia + rearRight.Inertia;
		float inputInertia = ratio != 0f ? wheelInertia / (ratio * ratio) : wheelInertia;
		frontLeft.motorTorque = frontRight.motorTorque = 0f;

		if (showForces && canDrive) forceOverlay ??= new ForceOverlay(wheels.Length);
		else forceOverlay = null;

		int nextSample = forceOverlay?.BeginTick(body, wheels, steps) ?? int.MaxValue;

		for (int step = 0; step < steps; step++)
		{
			inputSpeed = (rearLeft.rpm + rearRight.rpm) * .5f * VehiclePowertrain.RpmToRadians * ratio;
			float transmitted = powertrain.Step(tuning.engineAndClutch, tuning.engineTorque, engineThrottle,
				inputSpeed, inputInertia, clutchEngagement, dt);
			float axleTorque = VehiclePowertrain.WheelTorque(transmitted, ratio, inputSpeed, tuning.transmissionEfficiency);
			powertrain.RecordInputTorque(ratio != 0f ? axleTorque / ratio : 0f);
			differentialTransferTorque = VehicleAxle.Drive(rearLeft, rearRight, tuning, axleTorque, dt);
			frontLeft.Integrate(ref motion, ref contacts[0], frontAntiRollForce, dt);
			frontRight.Integrate(ref motion, ref contacts[1], -frontAntiRollForce, dt);
			rearLeft.Integrate(ref motion, ref contacts[2], rearAntiRollForce, dt);
			rearRight.Integrate(ref motion, ref contacts[3], -rearAntiRollForce, dt);
			if (step + 1 == nextSample)
				nextSample = forceOverlay.Capture(wheels, nextSample, dt);
			motion.Advance(dt);
		}
		foreach (var wheel in wheels) wheel.Commit(body, Time.fixedDeltaTime);

		Vector3 velocity = body.linearVelocity;

		body.AddForce(
			-0.5f * 1.225f * tuning.aerodynamicDragArea * velocity.magnitude * velocity
		);
	}

	private float AssistedThrottle(bool canDrive, float parkingBrake)
	{
		if (!canDrive || !HasAssists || tuning.assistMode == AssistMode.Off || parkingBrake > 0f)
		{
			assists.Reset();
			return throttle;
		}

		bool connected = gear != 0 && !shifting && !clutchPedal && clutchEngagement > .05f;
		float limit = tuning.assistMode == AssistMode.Sport ? tuning.sportSlipTarget : tuning.normalSlipTarget;
		assists.UpdateTraction(contacts, gear, tuning.tractionControl && connected && throttle > 0f,
			limit, Time.fixedDeltaTime);
		assists.UpdateStability(body, contacts, steeringAngle, wheelbase,
			tuning.stabilityControl ? tuning.assistMode : AssistMode.Off, Time.fixedDeltaTime);

		return connected ? throttle * (1f - assists.ThrottleCut) : throttle;
	}

	private void SampleContact(int index)
	{
		var wheel = wheels[index];
		ref VehicleTyre tyre = ref contacts[index];
		wheel.Probe(body);

		if (!wheel.GetGroundHit(out WheelContact hit))
		{
			tyre.Reset();
			return;
		}

		var surface = RoadSurface.At(hit.collider);
		Vector3 relative = body.GetPointVelocity(hit.point);

		if (hit.collider.attachedRigidbody != null)
			relative -= hit.collider.attachedRigidbody.GetPointVelocity(hit.point);

		float speed = Vector3.Dot(relative, hit.forwardDir);
		tyre.UpdateContact(wheel, surface, speed, tuning.combinedSlip, tuning.loadSensitivity);
	}

	private void ApplyBrake(int index, float serviceTorque, float parkingTorque)
	{
		var wheel = wheels[index];
		ref VehicleTyre tyre = ref contacts[index];

		if (index == assists.BrakeWheel)
		{
			float share = index < 2 ? tuning.frontBrakeShare : 1f - tuning.frontBrakeShare;
			// An optional stability actuator can brake a wheel even on a rear-brake kart.
			share = Mathf.Max(share, .35f);
			// Both requests share the same caliper. Keep the driver's demand and let ABS modulate the result. The handbrake stays independent.
			serviceTorque = Mathf.Max(serviceTorque, assists.BrakeFraction * tuning.serviceBrakeTorque * share * .5f);
		}
		wheel.brakeTorque = parkingTorque + (tyre.Grounded
			? tyre.ServiceBrake(serviceTorque, tyre.RollingSpeed, tuning.absTargetSlip, Time.fixedDeltaTime)
			: serviceTorque);
	}

	private void OnDisable()
	{
		setup?.Close();
		assists.Reset();
		clutchEngagement = 0f;
		powertrain?.Disconnect();

		if (wheels == null) return;

		for (int i = 0; i < wheels.Length; i++)
		{
			var wheel = wheels[i];
			if (wheel == null) continue;

			if (contacts != null) contacts[i].Reset();
			wheel.motorTorque = 0f;
			wheel.brakeTorque = tuning.handbrakeTorque;
		}
	}

	private void OnDrawGizmosSelected()
	{
		if (frontLeft == null || frontRight == null
			|| rearLeft == null || rearRight == null) return;

		Quaternion inverseRotation = Quaternion.Inverse(transform.rotation);
		Vector3 front = inverseRotation * (
			(frontLeft.transform.position + frontRight.transform.position) * 0.5f - transform.position
		);
		Vector3 rear = inverseRotation * (
			(rearLeft.transform.position + rearRight.transform.position) * 0.5f - transform.position
		);
		Vector3 center = VehicleMassProperties.CalculateCenterOfMass(
			front, rear, tuning.frontAxleWeightShare, tuning.centerOfMassLocalHeight
		);
		Gizmos.color = Color.yellow;
		Gizmos.DrawWireSphere(transform.position + transform.rotation * center, 0.1f);
	}
}

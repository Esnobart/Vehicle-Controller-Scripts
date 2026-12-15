using UnityEngine;
using AssistMode = VehicleDriverAids.Mode;

// Telemetry and HUD display.
public partial class VehicleController
{
	private void OnGUI()
	{
		if (PauseMenu.BlockGameplay || Event.current.type != EventType.Repaint || body == null || wheels == null
			|| seat == null || powertrain == null || !seat.CanDrive) return;

		if (setup != null && setup.IsOpen)
		{
			setup.Draw();
			return;
		}

		if (instruments.Speed == null || Time.unscaledTime >= nextTelemetryTime
			|| (showWheelDetails && telemetryText == null))
		{
			UpdateInstruments();
			if (showWheelDetails) telemetryText = BuildTelemetryText();
			nextTelemetryTime = Time.unscaledTime + .075f;
		}
		if (showForces) forceOverlay?.Draw(body);
		else if (showWheelDetails) GameHud.Diagnostics(telemetryText);
		else GameHud.Driving(tuning.automaticTransmission, HasAssists, partialGasHint);

		GameHud.Dashboard(instruments, EngineRpm / Mathf.Max(1f, tuning.engineAndClutch.redlineRpm),
			Time.time < directionMessageUntil ? directionMessage : null);
	}

	private void UpdateInstruments()
	{
		bool absActive = false;
		for (int i = 0; i < contacts.Length; i++)
			absActive |= contacts[i].AbsActive;
		instruments = new GameHud.Instruments
		{
			Speed = (body.linearVelocity.magnitude * 3.6f).ToString("F0"),
			Gear = GearLabel(gear),
			GearCaption = shifting ? "TO " + GearLabel(requestedGear) : tuning.automaticTransmission ? "AUTO" : "GEAR",
			Rpm = EngineRpm.ToString("F0"),
			Power = powertrain.EnginePowerKw.ToString("0.#"),
			Torque = powertrain.EngineTorqueNm.ToString("0.#"),
			Throttle = Mathf.RoundToInt(engineThrottle * 100f) + "%",
			Mode = HasAssists ? tuning.assistMode.ToString() : tuning.gears.Length == 1 ? "Single speed" :
				tuning.automaticTransmission ? "Automatic" : "Manual",
			Abs = tuning.absTargetSlip > 0f, AbsActive = absActive,
			Tcs = tuning.tractionControl, TcsActive = assists.TractionCut > .01f,
			Esp = tuning.stabilityControl, EspActive = assists.BrakeWheel >= 0 || assists.StabilityCut > .01f,
			AssistsOff = tuning.assistMode == AssistMode.Off || handbrake > 0f,
			Handbrake = handbrake > 0f, FuelCut = powertrain.FuelCut
		};
	}

	private string AssistStatus()
	{
		if (tuning.assistMode == AssistMode.Off) return "TCS off    ESP off";
		if (handbrake > 0f) return "Assists paused";

		string tcs = !tuning.tractionControl ? "off" : assists.TractionCut > .01f ? "active" : "on";
		string esp = !tuning.stabilityControl ? "off" :
			assists.BrakeWheel >= 0 || assists.StabilityCut > .01f ? "active" : "on";

		return $"TCS {tcs}    ESP {esp}";
	}

	private string BuildTelemetryText()
	{
		string info =
			$"Speed: {body.linearVelocity.magnitude * 3.6f:F1} km/h" 
			+ $" Drive: {seat.CanDrive}"
			+ $" Gas: {throttle:F2} Target: {throttleTarget:F2}\n"
			+ $"Gear: {(shifting ? "N -> " + GearLabel(requestedGear) : GearLabel(gear))}"
			+ $" Engine: {EngineRpm:F0} RPM | Clutch: {clutchEngagement:P0}"
			+ $" Auto: {tuning.automaticTransmission}"
			+ $" LSD: {tuning.limitedSlipEnabled}"
			+ $" Transfer: {differentialTransferTorque:F0} Nm\n";

		float frontLoad = 0f, rearLoad = 0f;

		for (int i = 0; i < wheels.Length; i++)
		{
			VehicleWheel wheel = wheels[i];
			var tyre = contacts[i];
			// Use the mean force over the physics tick, just like the force overlay.
			float load = wheel.GetGroundHit(out var hit) ? hit.force : 0f;
			if (wheel == frontLeft || wheel == frontRight) frontLoad += load;
			else rearLoad += load;
			info += $"{wheel.name}:{(tyre.Grounded ? "" : " Air")}"
				+ $" Load={load:F0}N RPM={wheel.rpm:F0} Motor={wheel.motorTorque:F0}"
				+ $" Brake={wheel.brakeTorque:F0} Slip={tyre.Slip:P0}{(tyre.AbsActive ? " ABS" : "")}\n";
		}

		if (HasAssists)
		{
			string wheel = assists.BrakeWheel >= 0 ? wheels[assists.BrakeWheel].name : "-";
			float yaw = VehicleDriverAids.YawRate(body) * Mathf.Rad2Deg;
			float slip = VehicleDriverAids.SlipAngle(Quaternion.Inverse(body.rotation) * body.linearVelocity);
			float cut = throttle > .001f ? 1f - engineThrottle / throttle : 0f;
			info += $"V  {tuning.assistMode}    {AssistStatus()}    Rear spin: {VehicleDriverAids.RearSpin(contacts, gear):P0}"
				+ $"    Throttle cut: {cut:P0}\n";
			info += $"Yaw: {yaw:F1} deg/s    Sideslip: {slip * Mathf.Rad2Deg:F1} deg    ESP request: {wheel}\n";
		}

		float frontMass = frontLeft.sprungMass + frontRight.sprungMass;
		float rearMass = rearLeft.sprungMass + rearRight.sprungMass;
		info += $"Static mass F/R: {frontMass / body.mass:P0}/{rearMass / body.mass:P0}"
			+ $" ({frontMass:F0}/{rearMass:F0} kg)";
		float total = frontLoad + rearLoad;
		info += total > 1f ? $"    Live load F/R: {frontLoad / total:P0}/{rearLoad / total:P0}" : "    Unloaded";
		info += $"\nClutch torque: {powertrain.ClutchTorque:F0} Nm | Slip: {powertrain.ClutchSlipRpm:F0} RPM"
			+ $" | Anti-roll F/R: {frontAntiRollForce:F0}/{rearAntiRollForce:F0} N";

		return info;
	}

}

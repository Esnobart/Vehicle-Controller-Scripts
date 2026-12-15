using UnityEngine;
using UnityEngine.InputSystem;
using AssistMode = VehicleDriverAids.Mode;

// The settings exposed here can be edited.
public partial class VehicleController
{
    private VehicleSetupMenu setup;

    private bool HandleSetup()
    {
        if (setup == null) return false;
        var kb = Keyboard.current;
        bool toggle = Application.isFocused && kb != null && kb.tKey.wasPressedThisFrame;
        if (setup.IsOpen)
        {
            if (!seat || !seat.isActiveAndEnabled || !seat.CanDrive || toggle ||
                (Application.isFocused && kb != null && kb.escapeKey.wasPressedThisFrame))
                setup.Close();
            else
                setup.Tick();
            return true;
        }
        if (!toggle || !seat.isActiveAndEnabled || !seat.CanDrive || VehicleSetupMenu.BlockGameplay)
            return false;
        setup.Open();
        return true;
    }

    private void FinishSetup()
    {
        steeringAngle = Mathf.Clamp(steeringAngle, -tuning.maxSteerAngle, tuning.maxSteerAngle);
        partialGasHint = $"{Mathf.RoundToInt(tuning.partialThrottle * 100f)}% throttle";
        directionMessage = telemetryText = null;
        nextTelemetryTime = 0f;
        body.WakeUp();
    }

    private VehicleSetupMenu CreateSetup()
    {
        string title = profile ? profile.displayName : name;
        string id = profile ? profile.PresetId : name;
        var m = new VehicleSetupMenu(title, id, FinishSetup);
        var e = tuning.engineAndClutch;
        bool lightweight = profile ? profile.lightweightRanges : body.mass < 500f;

        m.Group("Engine", "Engine response, idle speed and rev limiter. Torque at each RPM is on the next tab.");
        var idle = m.Add("Idle speed", 400, 2500, 50, () => e.idleRpm, v => e.idleRpm = v, " rpm");
        var limit = m.Add("Rev limiter", 1500, 12000, 50, () => e.redlineRpm, v => e.redlineRpm = v, " rpm");
        m.Require(() => limit.Draft >= idle.Draft + 500, "Engine: set the limiter at least 500 rpm above idle.");
        m.Add("Rotational inertia", .01f, lightweight ? .3f : 1.5f, .005f, () => e.engineInertia, v => e.engineInertia = v, " kg m²");
        m.Add("Friction torque", 0, lightweight ? 15 : 150, .1f, () => e.frictionTorque, v => e.frictionTorque = v, " Nm");
        m.Add("Viscous drag", 0, lightweight ? .08f : .6f, .001f, () => e.viscousDrag, v => e.viscousDrag = v);
        m.Add("Throttle rise time", .01f, 2, .01f, () => tuning.throttleRiseTime, v => tuning.throttleRiseTime = v, " s");
        m.Add("Throttle release time", .01f, 2, .01f, () => tuning.throttleReleaseTime, v => tuning.throttleReleaseTime = v, " s");
        m.Add("Shift + W throttle", 0, 100, 1, () => tuning.partialThrottle * 100, v => tuning.partialThrottle = v / 100, "%");
        m.Add("Idle governor gain", 0, 10, .05f, () => e.idleGovernorGain, v => e.idleGovernorGain = v);
        m.Add("Idle governor limit", 0, lightweight ? 100 : 500, 1, () => e.idleGovernorTorque, v => e.idleGovernorTorque = v, " Nm");

        m.Group("Torque curve", "Full-throttle engine torque at each speed, before internal losses.");

        for (int i = 0; i < tuning.engineTorque.length; i++)
        {
            int k = i;
            m.Add($"At {tuning.engineTorque[k].time:0} rpm", 0, lightweight ? 100 : 1500, lightweight ? .1f : 1,
                () => tuning.engineTorque[k].value, v =>
                {
                    Keyframe point = tuning.engineTorque[k];
                    point.value = v;
                    tuning.engineTorque.MoveKey(k, point);
                }, " Nm");
        }

        m.Group("Transmission", tuning.gears.Length == 1 ? "Single forward gear. Adjust its ratio under Gear ratios."
            : "Automatic shift points apply in automatic mode. Ctrl overrides the clutch.", powertrain.Disconnect);

        if (tuning.gears.Length > 1)
        {
            var automatic = m.Toggle("Automatic shifting", () => tuning.automaticTransmission, v => tuning.automaticTransmission = v);
            var up = m.Add("Auto upshift", 500, 12000, 50, () => tuning.automaticUpshiftRpm, v => tuning.automaticUpshiftRpm = v, " rpm");
            var down = m.Add("Auto downshift", 100, 11000, 50, () => tuning.automaticDownshiftRpm, v => tuning.automaticDownshiftRpm = v, " rpm");
            m.Require(() => down.Draft < up.Draft, "Transmission: downshift speed must be below upshift speed.");
            m.Require(() => automatic.Draft == 0 || up.Draft < limit.Draft,
                "Transmission: set automatic upshift below the engine rev limiter.");
        }

        m.Toggle("Automatic clutch", () => tuning.automaticClutch, v => tuning.automaticClutch = v);
        m.Add("Launch clutch speed", 1000, 8500, 50, () => tuning.launchClutchRpm, v => tuning.launchClutchRpm = v, " rpm");
        m.Add("Clutch engagement rate", 1, 20, .1f, () => tuning.clutchEngagementRate, v => tuning.clutchEngagementRate = v, " /s");
        m.Add("Clutch capacity", 1, lightweight ? 200 : 2000, 1, () => e.clutchCapacity, v => e.clutchCapacity = v, " Nm");
        m.Add("Clutch stiffness", .1f, 80, .1f, () => e.clutchStiffness, v => e.clutchStiffness = v);
        m.Add("Gear change time", .05f, 1.5f, .01f, () => tuning.gearChangeTime, v => tuning.gearChangeTime = v, " s");
        m.Add("Efficiency", 1, 100, 1, () => tuning.transmissionEfficiency * 100, v => tuning.transmissionEfficiency = v / 100, "%");

        m.Group("Gear ratios", "Higher ratios give more wheel torque and less road speed at the same engine RPM.", powertrain.Disconnect);
        m.Add("Final drive", .5f, 12, .01f, () => tuning.finalDriveRatio, v => tuning.finalDriveRatio = v);
        m.Add("Reverse", .2f, 8, .01f, () => tuning.reverseGearRatio, v => tuning.reverseGearRatio = v);

        for (int i = 0; i < tuning.gears.Length; i++)
        {
            int k = i;
            m.Add("Gear " + (i + 1), .2f, 8, .01f, () => tuning.gears[k], v => tuning.gears[k] = v);
        }

        m.Group("Steering & brakes", "Steering falloff halves the steering angle at the selected speed. Zero disables it.");
        m.Add("Maximum angle", 5, 60, 1, () => tuning.maxSteerAngle, v => tuning.maxSteerAngle = v, "°");
        m.Add("Steering rate", 10, 540, 5, () => tuning.steeringSpeed, v => tuning.steeringSpeed = v, "°/s");
        m.Add("Steering falloff", 0, 60, .1f, () => tuning.steeringFalloffSpeed, v => tuning.steeringFalloffSpeed = v, " m/s");
        m.Add("Service brake torque", 0, lightweight ? 750 : 16000, lightweight ? 1 : 10, () => tuning.serviceBrakeTorque, v => tuning.serviceBrakeTorque = v, " Nm");
        m.Add("Handbrake torque", 0, lightweight ? 500 : 10000, lightweight ? 1 : 10, () => tuning.handbrakeTorque, v => tuning.handbrakeTorque = v, " Nm");
        m.Add("Front brake bias", 0, 100, 1, () => tuning.frontBrakeShare * 100, v => tuning.frontBrakeShare = v / 100, "%");

        m.Group("Driver aids", "V changes the assist mode. ABS is independent. Set ABS slip to zero to turn it off.", assists.Reset);
        m.Add("Assist mode", 0, 2, 1, () => (int)tuning.assistMode, v => tuning.assistMode = (AssistMode)(int)v)
            .Choices = new[] { "Off", "Normal", "Sport" };
        m.Toggle("Traction control", () => tuning.tractionControl, v => tuning.tractionControl = v);
        m.Toggle("Stability control", () => tuning.stabilityControl, v => tuning.stabilityControl = v);
        m.Add("Normal TCS slip", 4, 40, 1, () => tuning.normalSlipTarget * 100, v => tuning.normalSlipTarget = v / 100, "%");
        m.Add("Sport TCS slip", 4, 60, 1, () => tuning.sportSlipTarget * 100, v => tuning.sportSlipTarget = v / 100, "%");
        m.Add("ABS target slip", 0, 40, 1, () => tuning.absTargetSlip * 100, v => tuning.absTargetSlip = v / 100, "%");

        m.Group("Differential", "The limited-slip differential transfers torque between the rear wheels.");
        m.Toggle("Limited slip", () => tuning.limitedSlipEnabled, v => tuning.limitedSlipEnabled = v);
        m.Add("Differential viscosity", 0, 30, .1f, () => tuning.differentialViscosity, v => tuning.differentialViscosity = v);
        m.Add("Coupling limit", 0, lightweight ? 250 : 1500, 1, () => tuning.maximumCouplingTorque, v => tuning.maximumCouplingTorque = v, " Nm");

        m.Group("Chassis", "Mass dimensions affect the inertia estimate only. The body mesh stays unchanged.", ApplyMassProperties);
        m.Add("Body mass", lightweight ? 80 : 500, lightweight ? 500 : 3500, 1, () => body.mass, v => body.mass = v, " kg");
        m.Add("Front weight share", 10, 90, 1, () => tuning.frontAxleWeightShare * 100, v => tuning.frontAxleWeightShare = v / 100, "%");
        m.Add("Centre of mass height", -.5f, 1, .01f, () => tuning.centerOfMassLocalHeight, v => tuning.centerOfMassLocalHeight = v, " m");
        m.Add("Drag area", 0, 3, .01f, () => tuning.aerodynamicDragArea, v => tuning.aerodynamicDragArea = v, " m²");
        m.Add("Linear damping", 0, 1, .01f, () => body.linearDamping, v => body.linearDamping = v);
        m.Add("Angular damping", 0, 3, .01f, () => body.angularDamping, v => body.angularDamping = v);
        m.Toggle("Box inertia estimate", () => tuning.useBoxInertiaEstimate, v => tuning.useBoxInertiaEstimate = v);
        m.Add("Mass width", .3f, 4, .01f, () => tuning.massDistributionSize.x, v => tuning.massDistributionSize.x = v, " m");
        m.Add("Mass height", .2f, 3, .01f, () => tuning.massDistributionSize.y, v => tuning.massDistributionSize.y = v, " m");
        m.Add("Mass length", .5f, 8, .01f, () => tuning.massDistributionSize.z, v => tuning.massDistributionSize.z = v, " m");

        m.Group("Suspension", "Spring and damper rates are recalculated from the weight supported by each wheel.", ApplySuspensionSettings);
        m.Add("Front frequency", .5f, 9, .05f, () => tuning.frontFrequencyHz, v => tuning.frontFrequencyHz = v, " Hz");
        m.Add("Rear frequency", .5f, 9, .05f, () => tuning.rearFrequencyHz, v => tuning.rearFrequencyHz = v, " Hz");
        m.Add("Front damping ratio", .1f, 2, .01f, () => tuning.frontDampingRatio, v => tuning.frontDampingRatio = v);
        m.Add("Rear damping ratio", .1f, 2, .01f, () => tuning.rearDampingRatio, v => tuning.rearDampingRatio = v);
        m.Add("Spring target", 0, 100, 1, () => tuning.suspensionTargetPosition * 100, v => tuning.suspensionTargetPosition = v / 100, "%");
        m.Add("Front anti-roll rate", 0, lightweight ? 3000 : 40000, lightweight ? 5 : 100, () => tuning.frontAntiRollStiffness, v => tuning.frontAntiRollStiffness = v, " N/m");
        m.Add("Rear anti-roll rate", 0, lightweight ? 3000 : 40000, lightweight ? 5 : 100, () => tuning.rearAntiRollStiffness, v => tuning.rearAntiRollStiffness = v, " N/m");
        for (int i = 0; i <= 2; i += 2)
        {
            int a = i;
            m.Add(i == 0 ? "Front travel" : "Rear travel", 10, 500, 1, () => wheels[a].suspensionDistance * 1000,
                v => wheels[a].suspensionDistance = wheels[a + 1].suspensionDistance = v / 1000, " mm");
        }

        for (int i = 0; i <= 2; i += 2)
        {
            m.Group(i == 0 ? "Front tyres" : "Rear tyres", "Slide slip must exceed peak slip.");
            BindFriction(m, i, false);
            BindFriction(m, i, true);
        }

        m.Group("Wheel simulation", "Load sensitivity requires combined slip. More physics substeps increase CPU cost.");
        m.Toggle("Combined slip", () => tuning.combinedSlip, v => tuning.combinedSlip = v);
        m.Add("Load sensitivity", 0, .3f, .01f, () => tuning.loadSensitivity, v => tuning.loadSensitivity = v);

        for (int i = 0; i <= 2; i += 2)
        {
            int a = i;
            string axle = i == 0 ? "Front" : "Rear";
            m.Add(axle + " wheel mass", 1, lightweight ? 15 : 60, .1f, () => wheels[a].mass,
                v => wheels[a].mass = wheels[a + 1].mass = v, " kg");
            m.Add(axle + " wheel damping", 0, 3, .01f, () => wheels[a].wheelDampingRate,
                v => wheels[a].wheelDampingRate = wheels[a + 1].wheelDampingRate = v);
        }
        m.Add("Substep threshold", 0, 40, .1f, () => tuning.wheelSubstepSpeedThreshold, v => tuning.wheelSubstepSpeedThreshold = v, " m/s");
        m.Add("Low-speed substeps", 1, 128, 1, () => tuning.wheelSubstepsBelowThreshold, v => tuning.wheelSubstepsBelowThreshold = (int)v);
        m.Add("High-speed substeps", 1, 128, 1, () => tuning.wheelSubstepsAboveThreshold, v => tuning.wheelSubstepsAboveThreshold = (int)v);

        return m;
    }

    private void BindFriction(VehicleSetupMenu m, int axle, bool lateral)
    {
        string axis = lateral ? "Lateral " : "Forward ";
        TyreCurve Read(int i) => lateral ? wheels[i].sidewaysFriction : wheels[i].forwardFriction;
        void Write(TyreCurve curve)
        {
            for (int i = axle; i < axle + 2; i++)
            {
                var wheel = wheels[i];
                contacts[i].Reset();
                if (lateral) wheel.sidewaysFriction = curve;
                else wheel.forwardFriction = curve;
            }
        }
        m.Add(axis + "grip", .1f, 5, .01f, () => Read(axle).stiffness,
            v => { var c = Read(axle); c.stiffness = v; Write(c); });
        var peak = m.Add(axis + "peak slip", .01f, 1, .01f, () => Read(axle).extremumSlip,
            v => { var c = Read(axle); c.extremumSlip = v; Write(c); });
        m.Add(axis + "peak force", .05f, 3, .01f, () => Read(axle).extremumValue,
            v => { var c = Read(axle); c.extremumValue = v; Write(c); });
        var slide = m.Add(axis + "slide slip", .02f, 2, .01f, () => Read(axle).asymptoteSlip,
            v => { var c = Read(axle); c.asymptoteSlip = v; Write(c); });
        m.Add(axis + "slide force", .01f, 3, .01f, () => Read(axle).asymptoteValue,
            v => { var c = Read(axle); c.asymptoteValue = v; Write(c); });
        m.Require(() => peak.Draft < slide.Draft,
            (axle == 0 ? "Front tyres: " : "Rear tyres: ") + axis + "slide slip must be greater than peak slip.");
    }
}

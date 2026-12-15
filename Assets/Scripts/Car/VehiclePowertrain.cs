using System;
using UnityEngine;

// Engine with a viscous clutch.
// Angular speeds use rad/s, torques use Nm and inertias use kg m^2.
public sealed class VehiclePowertrain
{
    [Serializable]
    public sealed class Settings
    {
        public Settings Copy() => (Settings)MemberwiseClone();
        [Min(0.01f)] public float engineInertia = 0.35f;
        [Min(0f)] public float frictionTorque = 35f;
        [Min(0f)] public float viscousDrag = 0.15f;
        [Min(100f)] public float idleRpm = 900f;
        [Min(1000f)] public float redlineRpm = 7000f;
        [Min(0f)] public float idleGovernorGain = 2f;
        [Min(0f)] public float idleGovernorTorque = 150f;
        [Min(0f)] public float clutchCapacity = 650f;
        [Tooltip("Clutch torque per unit of angular slip (Nm per rad/s).")]
        [Min(0f)] public float clutchStiffness = 20f;
    }

    public const float RpmToRadians = 2f * Mathf.PI / 60f;
    public float EngineRpm => angularSpeed / RpmToRadians;
    // Signed crankshaft output, before the clutch and gearbox.
    public float EngineTorqueNm { get; private set; }
    public float EnginePowerKw { get; private set; }
    public float ClutchTorque { get; private set; }
    public float ClutchSlipRpm { get; private set; }
    public float ClutchDissipatedPower { get; private set; }
    public bool FuelCut { get; private set; }

    private float angularSpeed;
    private float previousInputSpeed;
    private float previousStep;
    private float previousInputTorque;
    private bool hasInputSample;

    public void Reset(float rpm)
    {
        angularSpeed = Mathf.Max(0f, rpm) * RpmToRadians;
        EngineTorqueNm = EnginePowerKw = 0f;
        FuelCut = false;
        Disconnect();
    }

    public void Disconnect()
    {
        hasInputSample = false;
        previousInputTorque = 0f;
        ClutchTorque = 0f;
        ClutchSlipRpm = 0f;
        ClutchDissipatedPower = 0f;
    }

    public float Step(Settings settings, AnimationCurve torqueCurve, float throttle,
        float inputSpeed, float inputInertia, float engagement, float dt)
    {
        if (dt <= 0f) return 0f;

        float inertia = Mathf.Max(0.01f, settings.engineInertia);
        float drivenInertia = Mathf.Max(0.0001f, inputInertia);
        float rpm = EngineRpm;
        float redline = Mathf.Max(settings.idleRpm + 500f, settings.redlineRpm);

        if (rpm >= redline) FuelCut = true;
        else if (rpm <= redline - 200f) FuelCut = false;

        float drag = (settings.frictionTorque + settings.viscousDrag * angularSpeed)
            * Mathf.Clamp01(angularSpeed / 10f);
        float idleError = settings.idleRpm * RpmToRadians - angularSpeed;
        // The idle governor is subject to the same torque limit as the engine.
        float idleTorque = Mathf.Clamp(drag + idleError * settings.idleGovernorGain,
            0f, Mathf.Max(0f, settings.idleGovernorTorque));
        float combustion = FuelCut ? 0f : Mathf.Clamp01(throttle)
            * Mathf.Max(0f, torqueCurve.Evaluate(rpm));
        EngineTorqueNm = combustion + idleTorque - drag;
        EnginePowerKw = EngineTorqueNm * angularSpeed * .001f;
        float freeSpeed = Mathf.Max(0f,
            angularSpeed + EngineTorqueNm * dt / inertia);

        engagement = Mathf.Clamp01(engagement);
        float strength = Mathf.Max(0f, settings.clutchStiffness) * engagement;
        float capacity = Mathf.Max(0f, settings.clutchCapacity) * engagement;

        // Estimate the previous road load using its own time interval. The solver changes its substep count at the configured speed threshold.
        float externalTorque = hasInputSample
            ? drivenInertia * (inputSpeed - previousInputSpeed) / previousStep - previousInputTorque
            : 0f;
        float freeInputSpeed = inputSpeed + externalTorque * dt / drivenInertia;
        float inverseInertia = 1f / inertia + 1f / drivenInertia;
        // Solve the coupled inertias implicitly. The clutch transfers equal and opposite torques up to its capacity.
        ClutchTorque = Mathf.Clamp(strength * (freeSpeed - freeInputSpeed)
            / (1f + strength * dt * inverseInertia), -capacity, capacity);
        angularSpeed = Mathf.Max(0f, freeSpeed - ClutchTorque * dt / inertia);
        float predictedInputSpeed = freeInputSpeed + ClutchTorque * dt / drivenInertia;
        ClutchSlipRpm = (angularSpeed - inputSpeed) / RpmToRadians;
        ClutchDissipatedPower = ClutchTorque * (angularSpeed - predictedInputSpeed);
        previousInputSpeed = inputSpeed;
        previousStep = dt;
        hasInputSample = true;

        return ClutchTorque;
    }

    // Refer the transmitted torque back to the input shaft after driveline losses.
    public void RecordInputTorque(float torque) => previousInputTorque = torque;

    public static float WheelTorque(float clutchTorque, float ratio,
        float inputSpeed, float efficiency)
    {
        efficiency = Mathf.Clamp(efficiency, 0.01f, 1f);
        float lossFactor = clutchTorque * inputSpeed >= 0f ? efficiency : 1f / efficiency;

        return clutchTorque * ratio * lossFactor;
    }
}

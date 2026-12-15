using UnityEngine;
using AssistMode = VehicleDriverAids.Mode;

[CreateAssetMenu(menuName = "Vehicles/Driving profile")]
public sealed class VehicleProfile : ScriptableObject
{
    public string displayName = "Vehicle";
    [Tooltip("Stable save key. Leave empty to use the asset name.")]
    [SerializeField] private string presetId;
    public string PresetId => string.IsNullOrWhiteSpace(presetId) ? name : presetId;
    public bool lightweightRanges;
    [Min(1)] public float bodyMass = 1500;
    public AxleTyres frontTyres = new AxleTyres();
    public AxleTyres rearTyres = new AxleTyres();
    public VehicleTuning tuning = new VehicleTuning();

    [System.Serializable]
    public sealed class AxleTyres
    {
        public TyreCurve forwardFriction = TyreCurve.Standard;
        public TyreCurve sidewaysFriction = TyreCurve.Standard;

        public void Apply(VehicleWheel wheel)
        {
            if (!wheel) return;

            wheel.forwardFriction = forwardFriction;
            wheel.sidewaysFriction = sidewaysFriction;
        }
    }
}

[System.Serializable]
public sealed class VehicleTuning
{
    public float maxSteerAngle = 30f;
    public float steeringSpeed = 90f;
    [Tooltip("Speed in m/s at which steering is halved. Zero keeps full steering at all speeds.")]
    [Min(0f)] public float steeringFalloffSpeed = 0f;

    public float serviceBrakeTorque = 6000f;

    public float handbrakeTorque = 2500f;

    public AnimationCurve engineTorque =
        new AnimationCurve(
            new Keyframe(900f, 250f),
            new Keyframe(3000f, 450f),
            new Keyframe(5000f, 500f),
            new Keyframe(6500f, 420f),
            new Keyframe(7000f, 0f)
        );

    [Min(0.01f)] public float throttleRiseTime = 0.6f;
    [Min(0.01f)] public float throttleReleaseTime = 0.15f;
    [Range(0f, 1f)] public float partialThrottle = 0.4f;

    [Header("Transmission")]
    public bool automaticTransmission = false;
    public float[] gears = { 3.2f, 2.1f, 1.52f, 1.2f, 1f, 0.82f };
    [Min(0.01f)] public float finalDriveRatio = 3.9f;
    [Range(0.01f, 1f)] public float transmissionEfficiency = 0.9f;
    [Min(1000f)] public float automaticUpshiftRpm = 6200f;
    [Min(100f)] public float automaticDownshiftRpm = 2200f;
    [Range(1, 6)] public int startingGear = 1;
    [Tooltip("Positive reverse ratio before the final drive.")]
    [Min(0.01f)] public float reverseGearRatio = 3f;
    [Min(0.05f)] public float gearChangeTime = 0.35f;
    public bool automaticClutch = true;
    [Min(1f)] public float clutchEngagementRate = 3f;
    [Min(1000f)] public float launchClutchRpm = 2000f;
    public VehiclePowertrain.Settings engineAndClutch = new VehiclePowertrain.Settings();

    [Header("Mass distribution")]
    [Tooltip("Static fraction of body weight carried by the front axle.")]
    [Range(0.1f, 0.9f)] public float frontAxleWeightShare = 0.45f;
    [Tooltip("Vertical centre of mass in vehicle coordinates (m).")]
    public float centerOfMassLocalHeight = 0f;
    public bool useBoxInertiaEstimate = true;
    [Tooltip("Equivalent inertia box dimensions: width, height and length in metres.")]
    public Vector3 massDistributionSize = new Vector3(1.99f, 1.02f, 4.77f);

    [Header("Suspension")]
    [Min(0.1f)] public float frontFrequencyHz = 1.65f;
    [Min(0.1f)] public float rearFrequencyHz = 1.75f;
    [Range(0.1f, 2f)] public float frontDampingRatio = 0.7f;
    [Range(0.1f, 2f)] public float rearDampingRatio = 0.75f;
    [Range(0f, 1f)] public float suspensionTargetPosition = 0.3f;
    [Tooltip("Additional load transfer per metre of suspension travel difference (N/m).")]
    [Min(0f)] public float frontAntiRollStiffness = 8000f;
    [Min(0f)] public float rearAntiRollStiffness = 5000f;

    [Header("Differential")]
    public bool limitedSlipEnabled = true;
    [Range(0f, 30f)] public float differentialViscosity = 12f;
    [Min(0f)] public float maximumCouplingTorque = 300f;

    [Header("Brakes and drag")]
    [Range(0f, 1f)] public float frontBrakeShare = 0.65f;
    [Min(0f)] public float aerodynamicDragArea = 0.65f;

    [Header("Tyres and ABS")]
    public bool combinedSlip;
    [Tooltip("Exponent for the decrease in friction coefficient with wheel load.")]
    [Range(0f, .3f)] public float loadSensitivity = .1f;
    [Tooltip("Target longitudinal braking slip. Zero disables ABS.")]
    [Range(0f, .4f)] public float absTargetSlip;

    [Header("Driver assists")]
    [Tooltip("V cycles Normal, Sport and Off while driving. ABS is independent.")]
    public AssistMode assistMode;
    public bool tractionControl;
    public bool stabilityControl;
    [Tooltip("Driven wheel overspeed as a fraction of road speed, e.g. 0.12 means 12%.")]
    [Range(.04f, .4f)] public float normalSlipTarget = .12f;
    [Range(.04f, .6f)] public float sportSlipTarget = .23f;

    [Header("Wheel simulation")]
    [Min(0f)] public float wheelSubstepSpeedThreshold = 5f;
    [Min(1)] public int wheelSubstepsBelowThreshold = 8;
    [Min(1)] public int wheelSubstepsAboveThreshold = 4;

    // Preserve the original profile when changing a gear, curve key or clutch in play.
    public VehicleTuning Copy()
    {
        var copy = (VehicleTuning)MemberwiseClone();
        copy.gears = gears == null ? new[] { 1f } : (float[])gears.Clone();
        copy.engineTorque = new AnimationCurve(engineTorque.keys)
        {
            preWrapMode = engineTorque.preWrapMode,
            postWrapMode = engineTorque.postWrapMode
        };
        copy.engineAndClutch = engineAndClutch.Copy();

        return copy;
    }
}

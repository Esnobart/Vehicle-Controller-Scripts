using UnityEngine;

// One instance per car. All corrections go through the engine and service brakes.
public sealed class VehicleDriverAids
{
    public enum Mode { Off, Normal, Sport }

    public float TractionCut { get; private set; }
    public float StabilityCut { get; private set; }
    public float ThrottleCut => Mathf.Max(TractionCut, StabilityCut);
    public float TargetYaw { get; private set; }
    public int BrakeWheel { get; private set; } = -1;
    public float BrakeFraction { get; private set; }

    public void Reset()
    {
        TractionCut = 0f;
        ResetStability();
    }

    private void ResetStability()
    {
        TargetYaw = StabilityCut = BrakeFraction = 0f;
        BrakeWheel = -1;
    }

    public static float RearSpin(VehicleTyre[] tyres, int gear) =>
        Mathf.Max(tyres[2].DriveSlip(gear), tyres[3].DriveSlip(gear));

    public static float YawRate(Rigidbody body) => Vector3.Dot(body.angularVelocity, body.transform.up);

    public static float SlipAngle(Vector3 localVelocity) =>
        Mathf.Atan2(-localVelocity.x, Mathf.Max(.5f, Mathf.Abs(localVelocity.z)));

    public void UpdateTraction(VehicleTyre[] tyres, int gear, bool powered, float threshold, float dt)
    {
        if (!powered || (!tyres[2].Grounded && !tyres[3].Grounded))
        {
            TractionCut = 0f;
            return;
        }

        // Cut quickly under spin, hold near the target and feed power back gradually.
        float error = RearSpin(tyres, gear) - threshold;

        if (error > 0f)
            TractionCut += dt * Mathf.Min(12f, 36f * error);
        else if (error < -.025f)
            TractionCut -= dt * Mathf.Min(2.5f, -20f * error);

        TractionCut = Mathf.Clamp01(TractionCut);
    }

    public void UpdateStability(Rigidbody body, VehicleTyre[] tyres, float steerDegrees,
        float wheelbase, Mode mode, float dt)
    {
        var local = Quaternion.Inverse(body.rotation) * body.linearVelocity;

        if (mode == Mode.Off || local.z < 4f || wheelbase < .1f ||
            !tyres[0].Grounded || !tyres[1].Grounded || !tyres[2].Grounded || !tyres[3].Grounded)
        {
            ResetStability();
            return;
        }

        // Bicycle model in radians/s. Limit the demand to a plausible lateral acceleration on the current surface, including mixed-surface entries.
        float grip = (tyres[0].SurfaceGrip + tyres[1].SurfaceGrip
                    + tyres[2].SurfaceGrip + tyres[3].SurfaceGrip) * .25f;
        float maxYaw = 1.1f * grip * Physics.gravity.magnitude / local.z;
        float desired = local.z * Mathf.Tan(steerDegrees * Mathf.Deg2Rad) / wheelbase;
        TargetYaw = Mathf.Lerp(TargetYaw, Mathf.Clamp(desired, -maxYaw, maxYaw),
            1f - Mathf.Exp(-dt / .12f));
        float actualYaw = YawRate(body);
        float sideslip = SlipAngle(local);

        bool sport = mode == Mode.Sport;
        float slipLimit = (sport ? 9f : 3f) * Mathf.Deg2Rad;
        float yawTolerance = (sport ? 15f : 6f) * Mathf.Deg2Rad;
        float excess = Mathf.Max(0f, Mathf.Abs(sideslip) - slipLimit);
        float correction = TargetYaw - actualYaw - Mathf.Sign(sideslip) * excess * 2f;
        float demand = Mathf.InverseLerp(yawTolerance, yawTolerance + .55f, Mathf.Abs(correction));
        demand *= Mathf.InverseLerp(4f, 8f, local.z);

        // Positive yaw is right. With forward travel a right-wheel brake generates positive yaw. Arrest oversteer with the outside front, or assist sustained understeer with the inside rear.
        bool understeer = correction * TargetYaw > 0f && correction * actualYaw >= 0f;
        if (understeer)
        {
            // Avoid braking a driven wheel on initial turn-in or during a slide.
            demand *= Mathf.InverseLerp(.08f, .25f, Mathf.Abs(actualYaw));
            if (excess > 0f || desired * correction <= 0f) demand = 0f;
        }
        float intervention = demand * (sport ? .55f : 1f);
        StabilityCut = Mathf.MoveTowards(StabilityCut, intervention * .85f,
            dt * (intervention * .85f > StabilityCut ? 9f : 3f));
        int wheel = (understeer ? 2 : 0) + (correction > 0f ? 1 : 0);

        if (wheel != BrakeWheel) BrakeFraction = 0f;

        BrakeFraction = Mathf.MoveTowards(BrakeFraction, intervention * (understeer ? .35f : .65f), dt * 6f);
        BrakeWheel = BrakeFraction > 0f ? wheel : -1;
    }
}

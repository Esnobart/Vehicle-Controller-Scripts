using UnityEngine;

internal static class VehicleAxle
{
    // The inner wheel follows a tighter radius. Limit the steering angle before the turning centre moves inside the track width on short wheelbases.
    public static void Steer(VehicleWheel left, VehicleWheel right, float angle, float wheelbase, float track)
    {
        if (Mathf.Abs(angle) < .01f)
        {
            left.steerAngle = right.steerAngle = 0f;

            return;
        }

        float radius = wheelbase / Mathf.Tan(Mathf.Abs(angle) * Mathf.Deg2Rad);
        float inner = Mathf.Atan2(wheelbase, Mathf.Max(.05f, radius - track * .5f)) * Mathf.Rad2Deg;
        float outer = Mathf.Atan2(wheelbase, radius + track * .5f) * Mathf.Rad2Deg;
        left.steerAngle = angle > 0f ? outer : -inner;
        right.steerAngle = angle > 0f ? inner : -outer;
    }

    public static float Drive(VehicleWheel left, VehicleWheel right, VehicleTuning tune, float torque, float dt)
    {
        float transfer = 0f;

        if (tune.limitedSlipEnabled)
        {
            float difference = (left.rpm - right.rpm) * VehiclePowertrain.RpmToRadians;
            float lockTorque = Mathf.Abs(difference) / (dt * (1f / left.Inertia + 1f / right.Inertia));
            float capacity = Mathf.Min(lockTorque, Mathf.Max(0f, tune.maximumCouplingTorque));
            transfer = Mathf.Clamp(difference * tune.differentialViscosity, -capacity, capacity);
        }

        left.motorTorque = torque * .5f - transfer;
        right.motorTorque = torque * .5f + transfer;

        return transfer;
    }
}

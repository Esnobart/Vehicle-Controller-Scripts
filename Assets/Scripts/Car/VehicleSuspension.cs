using UnityEngine;

[System.Serializable]
public struct SpringSettings
{
    public float spring, damper, targetPosition;
}

public static class VehicleSuspension
{
    public static SpringSettings Spring(float sprungMass, float frequencyHz,
        float dampingRatio, float targetPosition)
    {
        float mass = Mathf.Max(.01f, sprungMass);
        float omega = 2f * Mathf.PI * Mathf.Max(.1f, frequencyHz);

        return new SpringSettings
        {
            spring = mass * omega * omega,
            damper = 2f * mass * omega * Mathf.Max(0f, dampingRatio),
            targetPosition = Mathf.Clamp01(targetPosition)
        };
    }

    public static float Support(SpringSettings s, float travel, float compression,
        float speed, float mass, float dt, float roll)
    {
        // Positive speed compresses the spring. The bump stop adds a progressive
        // response past full travel. A tyre can only push against the road.
        float deflection = compression - travel * s.targetPosition;
        float overrun = Mathf.Max(0f, compression - travel);
        float stiffness = s.spring + (overrun > 0 ? 2f * s.spring : 0f);
        float elastic = s.spring * (deflection + 2f * overrun);
        float gain = (s.damper + dt * stiffness) * dt / Mathf.Max(.01f, mass);
        // Solve damping against end-of-step speed; the gravity term preserves static sag.
        float force = (elastic + s.damper * speed + roll + gain * mass * Physics.gravity.magnitude) / (1f + gain);

        return Mathf.Clamp(force, 0f, mass * 180f);
    }

    public static float AntiRollForce(float leftCompression, float rightCompression, float stiffness)
        => (leftCompression - rightCompression) * Mathf.Max(0f, stiffness);

    public static float AxleTransfer(VehicleWheel left, VehicleWheel right, float stiffness) =>
        left.isGrounded && right.isGrounded ? AntiRollForce(left.Compression, right.Compression, stiffness) : 0f;
}

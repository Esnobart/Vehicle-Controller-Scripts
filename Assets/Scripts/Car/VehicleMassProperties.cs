using System;
using UnityEngine;

public static class VehicleMassProperties
{
    // Positions and height are in the Rigidbody frame, in metres.
    public static Vector3 CalculateCenterOfMass(
        Vector3 frontAxle, Vector3 rearAxle,
        float frontWeightShare, float localHeight)
    {
        if (!IsFinite(frontWeightShare)
            || frontWeightShare <= 0f || frontWeightShare >= 1f)
            throw new ArgumentOutOfRangeException(nameof(frontWeightShare));

        if (!IsFinite(localHeight))
            throw new ArgumentOutOfRangeException(nameof(localHeight));

        Vector3 center = Vector3.Lerp(rearAxle, frontAxle, frontWeightShare);
        center.y = localHeight;

        return center;
    }

    // Principal moments about the centre of a uniform equivalent box.
    // Size: width (X), height (Y), length (Z). Result: kg*m^2.
    public static Vector3 CalculateBoxInertia(float mass, Vector3 size)
    {
        if (!IsFinite(mass) || mass <= 0f)
            throw new ArgumentOutOfRangeException(nameof(mass));

        if (!IsFinite(size.x) || !IsFinite(size.y) || !IsFinite(size.z)
            || size.x <= 0f || size.y <= 0f || size.z <= 0f)
            throw new ArgumentOutOfRangeException(nameof(size));

        Vector3 squared = Vector3.Scale(size, size);

        return mass / 12f * new Vector3(
            squared.y + squared.z,
            squared.x + squared.z,
            squared.x + squared.y
        );
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }
}

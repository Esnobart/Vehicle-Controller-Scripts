using UnityEngine;

// Contact state shared by the tyre force model, ABS, TCS and instrumentation.
public struct VehicleTyre
{
    private float pressure, lateralDemand;
    private bool hadContact, modulating;
    public float Load { get; private set; }
    public bool AbsActive { get; private set; }
    public float Slip { get; private set; }
    public bool Grounded => hadContact;
    public float RollingSpeed { get; private set; }
    public float SurfaceGrip { get; private set; }
    private float treadExcess;

    // Positive in the selected drive direction. The speed floor allows a small absolute wheel-speed difference when pulling away from rest.
    public float DriveSlip(int gear) => hadContact
        ? Mathf.Max(0f, treadExcess * System.Math.Sign(gear)) / Mathf.Max(4f, Mathf.Abs(RollingSpeed))
        : 0f;
    public float CapacityScale { get; private set; }
    public Vector2 CombinedScale { get; private set; }

    // Approximate pure-axis demand up to peak by f(s) = 2s - s^2.
    // At combined slip r, demand is f(r) * (x,y)/r. Divide by each axis's pure response to scale the individual curves, retaining their post-peak falloff.
    private static float ResponsePerSlip(float slip) => slip < 1f ? 2f - slip : 1f / slip;

    public static Vector2 FrictionEllipse(float x, float y)
    {
        x = Mathf.Abs(x);
        y = Mathf.Abs(y);
        float length = Mathf.Sqrt(x * x + y * y);
        float response = ResponsePerSlip(length);

        return new Vector2(response / ResponsePerSlip(x), response / ResponsePerSlip(y));
    }

    // Peak force varies as Fz^(1-sensitivity). The force calculation multiplies by normal load, hence only the change in coefficient belongs in stiffness.
    public static float LoadScale(float load, float reference, float sensitivity)
    {
        if (sensitivity <= 0f) return 1f;

        return Mathf.Pow(Mathf.Clamp(load / Mathf.Max(1f, reference), .2f, 3f), -sensitivity);
    }

    private float gripX, gripY, rolling, referenceLoad, sensitivity;
    private bool combined;

    public void Reset()
    {
        AbsActive = hadContact = modulating = false;
        Load = Slip = pressure = lateralDemand = 0f;
        RollingSpeed = SurfaceGrip = treadExcess = 0f;
        CapacityScale = 1f;
        CombinedScale = Vector2.one;
    }

    public void UpdateContact(VehicleWheel wheel, RoadSurface.Kind surface,
        float speed, bool combinedSlip, float loadSensitivity)
    {
        var grip = RoadSurface.Profile(surface);
        gripX = grip.forward;
        SurfaceGrip = gripY = grip.lateral;
        rolling = grip.rolling;
        sensitivity = loadSensitivity;
        combined = combinedSlip;
        referenceLoad = wheel.sprungMass * Physics.gravity.magnitude;
        RollingSpeed = speed;
        treadExcess = wheel.rpm * VehiclePowertrain.RpmToRadians * wheel.radius - speed;
        Slip = -treadExcess * Mathf.Sign(speed) / Mathf.Max(1f, Mathf.Abs(speed));
        hadContact = true;
    }

    public Vector2 Forces(VehicleWheel wheel, float load, float forward, float lateral,
        float tread, float dt, out float resistance)
    {
        Load = load;
        CapacityScale = combined ? LoadScale(load, referenceLoad, sensitivity) : 1f;
        var longitudinal = wheel.forwardFriction;
        var sideways = wheel.sidewaysFriction;
        float slipX = (tread - forward) / Mathf.Max(2f, Mathf.Abs(forward));
        float slipY = -lateral / Mathf.Max(3f, Mathf.Abs(forward));
        lateralDemand = slipY / Mathf.Max(.001f, sideways.extremumSlip);
        float x = longitudinal.Response(slipX);
        float y = sideways.Response(slipY);
        CombinedScale = combined ? FrictionEllipse(slipX / Mathf.Max(.001f, longitudinal.extremumSlip),
            lateralDemand) : Vector2.one;
        float fx = x * CombinedScale.x * gripX * load * CapacityScale;
        float fy = y * CombinedScale.y * gripY * load * CapacityScale;

        // Bound each impulse by the speed that it can remove. Without this limit a light kart wheel can alternate between spin and lock at rest.
        float mass = Mathf.Max(.01f, wheel.sprungMass);
        float inverseMass = 1f / mass + wheel.radius * wheel.radius / wheel.Inertia;
        float limitX = Mathf.Abs(tread - forward) / (dt * inverseMass);
        float limitY = .5f * mass * Mathf.Abs(lateral) / dt;
        resistance = rolling * load * Mathf.Clamp(forward / .5f, -1f, 1f);

        return new Vector2(Mathf.Clamp(fx, -limitX, limitX), Mathf.Clamp(fy, -limitY, limitY));
    }

    // When a brake holds the wheel still, balance the downhill force even at zero slip. Brake torque and the friction budget both bound the impulse.
    public Vector2 Hold(Vector2 kinetic, VehicleWheel wheel, float load, Vector2 velocity,
        Vector2 downhillForce, float brakeReserve, float dt)
    {
        if (brakeReserve <= 0f || load <= 0f || velocity.sqrMagnitude >= .09f) 
            return kinetic;

        Vector2 hold = -downhillForce - velocity * (.35f * wheel.sprungMass / dt);
        float maxX = Mathf.Max(.001f, gripX * load * CapacityScale * wheel.forwardFriction.stiffness *
            wheel.forwardFriction.extremumValue);
        float maxY = Mathf.Max(.001f, gripY * load * CapacityScale * wheel.sidewaysFriction.stiffness *
            wheel.sidewaysFriction.extremumValue);
        hold.x = Mathf.Clamp(hold.x, -brakeReserve / wheel.radius, brakeReserve / wheel.radius);
        float demand = new Vector2(hold.x / maxX, hold.y / maxY).magnitude;

        if (demand > 1f) hold /= demand;

        return Vector2.Lerp(hold, kinetic, Mathf.SmoothStep(0f, 1f, velocity.magnitude / .3f));
    }

    // Pressure control on service brakes only. Never release the handbrake.
    public float ServiceBrake(float requested, float speed, float targetSlip, float dt)
    {
        if (requested <= 0f || targetSlip <= 0f || Mathf.Abs(speed) < 2.5f)
        {
            pressure = requested > 0f ? 1f : 0f;
            AbsActive = modulating = false;

            return requested;
        }

        // Project the straight-line ABS reference onto the slip ellipse as lateral demand grows, using measured contact slip on either axle.
        float reference = targetSlip / Mathf.Sqrt(1f + lateralDemand * lateralDemand);
        float error = reference - Slip;

        if (error < -.02f)
        {
            modulating = true;
            pressure -= dt * Mathf.Min(16f, -error * 48f);
        }
        else if (error > .02f)
        {
            // A keyboard pedal is a step input. Build pressure over ~0.1 s, reapplying it more slowly after the first release.
            pressure += dt * (modulating ? Mathf.Min(4f, error * 24f) : 10f);
        }

        pressure = Mathf.Clamp01(pressure);
        AbsActive = modulating && pressure < .999f;

        return pressure * requested;
    }
}

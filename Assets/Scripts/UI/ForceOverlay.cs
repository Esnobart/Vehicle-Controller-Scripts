using UnityEngine;

// A system for visualizing the forces acting on the wheels, as well as the center of mass
internal sealed class ForceOverlay
{
    private const int Intervals = 4;
    private sealed class Trace
    {
        public WheelContact hit;
        public Vector3 previousOrigin, origin, lastImpulse;
        public Quaternion previousAxes, axes;
        public readonly Vector3[] forces = new Vector3[Intervals + 1];
        public bool continuous;
    }

    private readonly Trace[] traces;
    private readonly float[] times = new float[Intervals + 1];
    private int steps, count, lastStep;

	internal ForceOverlay(int wheels)
    {
        traces = new Trace[wheels];

        for (int i = 0; i < wheels; i++) traces[i] = new Trace();
    }

	// Preparing data for upcoming updates. Previous data is retained for interpolation.
	internal int BeginTick(Rigidbody body, VehicleWheel[] wheels, int substeps)
    {
        steps = substeps;
        Quaternion inverseRotation = Quaternion.Inverse(body.rotation);
        Vector3 position = body.position;

        for (int i = 0; i < traces.Length; i++)
        {
            var trace = traces[i];
            trace.continuous = trace.hit.collider != null && count > 0;

            if (!wheels[i].GetGroundHit(out trace.hit)) continue;

            trace.lastImpulse = Vector3.zero;
            trace.forces[0] = trace.forces[count];
            trace.previousOrigin = trace.origin;
            trace.origin = inverseRotation * (trace.hit.point + trace.hit.normal * .04f - position);
            trace.previousAxes = trace.axes;
            trace.axes = inverseRotation * Quaternion.LookRotation(trace.hit.forwardDir, trace.hit.normal);
			// Reset interpolation if the wheel has landed, to avoid outdated information
			if (!trace.continuous)
            {
                trace.previousOrigin = trace.origin;
                trace.previousAxes = trace.axes;
            }
        }
        count = lastStep = 0;

        return NextStep();
    }

	// Distribute force samples across the available physics
	private int NextStep() => (count + 1) * steps / Mathf.Min(Intervals, steps);

	// Calculates the force acting on the wheel, taking into account the current interval
	internal int Capture(VehicleWheel[] wheels, int step, float dt)
    {
        float duration = (step - lastStep) * dt;
        times[++count] = (float)step / steps;

        for (int i = 0; i < traces.Length; i++)
        {
            var trace = traces[i];
            if (!trace.hit.collider) continue;
            Vector3 sum = wheels[i].AccumulatedImpulse;
			// Formula for calculating average force
			Vector3 force = (sum - trace.lastImpulse) / duration;
            trace.lastImpulse = sum;
            var hit = trace.hit;
            trace.forces[count] = new Vector3(Vector3.Dot(force, hit.normal),
                Vector3.Dot(force, hit.forwardDir), Vector3.Dot(force, hit.sidewaysDir));
            if (count == 1 && !trace.continuous) trace.forces[0] = trace.forces[1];
        }
        lastStep = step;

        return NextStep();
    }

    private static readonly Color Lift = new Color32(94, 240, 148, 255);
    private static readonly Color Drive = new Color32(68, 178, 255, 255);
    private static readonly Color Side = new Color32(255, 96, 105, 255);
    private static readonly Color Mass = new Color32(255, 213, 70, 255);

	// Visualization of forces
	public void Draw(Rigidbody body)
    {
        var camera = Camera.main;

        if (!camera || count == 0) return;

		// Interpolate between the last two physics steps to get a smooth transition
		float t = Mathf.Clamp01((float)((Time.timeAsDouble - Time.fixedTimeAsDouble) / Time.fixedDeltaTime));
        int end = 1;

        while (end < count && times[end] < t) end++;

        float blend = Mathf.InverseLerp(times[end - 1], times[end], t);
        Transform chassis = body.transform;
        Quaternion rotation = chassis.rotation;
        float scale = Mathf.Clamp(Screen.height / 960f, .7f, 2.5f);
		// Normalize the size of the arrows based on the mass of the vehicle and gravity
		float length = 4f / Mathf.Max(1f, body.mass * Physics.gravity.magnitude);

        foreach (var trace in traces)
        {
            if (!trace.hit.collider) continue;
            Vector3 origin = chassis.position + rotation * Vector3.Lerp(trace.previousOrigin, trace.origin, t);
            Quaternion axes = rotation * Quaternion.Slerp(trace.previousAxes, trace.axes, t);
            Vector3 forces = Vector3.Lerp(trace.forces[end - 1], trace.forces[end], blend) * length;
            Arrow(camera, origin, axes * Vector3.up * forces.x, Lift, scale);
            Arrow(camera, origin, axes * Vector3.forward * forces.y, Drive, scale);
            Arrow(camera, origin, axes * Vector3.right * forces.z, Side, scale);
        }

        var point = camera.WorldToScreenPoint(chassis.TransformPoint(body.centerOfMass));

        if (point.z > 0)
        {
            var marker = new GameHud.Panel(point.x, Screen.height - point.y, 0, 0, scale, false);
            marker.Box(-9, -9, 18, 18, Color.black, 9);
            marker.Box(-7, -7, 14, 14, Mass, 7);
            marker.Box(-3, -3, 6, 6, Color.black, 3);
        }

        var legend = new GameHud.Panel((Screen.width - 432 * scale) * .5f, 18 * scale, 432, 40, scale);
        legend.Text(16, 0, 104, 40, "Suspension", 14, Lift, true);
        legend.Text(124, 0, 106, 40, "Drive / brake", 14, Drive, true);
        legend.Text(242, 0, 69, 40, "Lateral", 14, Side, true);
        legend.Text(318, 0, 108, 40, "Mass centre", 14, Mass, true);
    }

	// Draws an arrow on the screen representing a force vector
	private static void Arrow(Camera camera, Vector3 origin, Vector3 vector, Color color, float scale)
    {
		// Project the world position of the arrow's origin and tip onto the screen
		Vector3 a = camera.WorldToScreenPoint(origin);
        Vector3 b = camera.WorldToScreenPoint(origin + Vector3.ClampMagnitude(vector, 2.8f));

        if (a.z <= .05f || b.z <= .05f) return;

        Vector2 start = new Vector2(a.x, Screen.height - a.y);
        Vector2 change = new Vector2(b.x - a.x, a.y - b.y);
        float size = change.magnitude;

        if (size < 3f * scale) return;

        float fade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3f, 10f, size / scale));
        color.a *= fade;
        float head = Mathf.Min(9f * scale, size * .6f);
        Matrix4x4 old = GUI.matrix;

		// Rotate the GUI matrix around the arrow's starting point to align with the force vector
		GUIUtility.RotateAroundPivot(Mathf.Atan2(change.y, change.x) * Mathf.Rad2Deg, start);

        var line = new GameHud.Panel(start.x, start.y, 0, 0, 1f, false);
        line.Box(0, -2.5f * scale, size, 5f * scale, new Color(0,0,0,.65f * fade), 2);
        line.Box(0, -1.5f * scale, size, 3f * scale, color, 1);
        Vector2 tip = start + Vector2.right * size;

        GUIUtility.RotateAroundPivot(35f, tip);
        line.Box(size - head, -1.5f * scale, head, 3 * scale, color);
        GUIUtility.RotateAroundPivot(-70f, tip);
        line.Box(size - head, -1.5f * scale, head, 3 * scale, color);
        GUI.matrix = old;
    }
}

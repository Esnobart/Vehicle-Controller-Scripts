using System;
using UnityEngine;
using UnityEngine.SceneManagement;

[Serializable]
public struct TyreCurve
{
    public float extremumSlip, extremumValue, asymptoteSlip, asymptoteValue, stiffness;

    public static TyreCurve Standard => new TyreCurve
    {
        extremumSlip = .16f, extremumValue = 1f, asymptoteSlip = .7f, asymptoteValue = .8f, stiffness = 1f
    };

    public float Response(float slip)
    {
        float peak = Mathf.Max(.001f, extremumSlip);
        float t = Mathf.Abs(slip) / peak;
        float magnitude = t < 1f ? extremumValue * t * (2f - t)
            : Mathf.Lerp(extremumValue, asymptoteValue,
                Mathf.InverseLerp(peak, Mathf.Max(peak + .001f, asymptoteSlip), Mathf.Abs(slip)));

        return Mathf.Sign(slip) * magnitude * stiffness;
    }
}

public struct WheelContact
{
    public Collider collider;
    public Vector3 point, normal, forwardDir, sidewaysDir;
    public float force, forwardSlip, sidewaysSlip, longitudinalForce, lateralForce;
}

// A mount defines the upper end of the suspension stroke. No collider or separate rigid body is required on a wheel. All distances are in metres.
[DisallowMultipleComponent]
public sealed class VehicleWheel : MonoBehaviour
{
    public Vector3 center;
    [Min(.01f)] public float radius = .34f;
    [Min(.1f)] public float mass = 25f;
    [Min(0)] public float wheelDampingRate = .25f;
    [Min(.001f)] public float suspensionDistance = .25f;
    public float forceAppPointDistance;
    public SpringSettings suspensionSpring;
    public TyreCurve forwardFriction = TyreCurve.Standard;
    public TyreCurve sidewaysFriction = TyreCurve.Standard;

    [NonSerialized] public float sprungMass, steerAngle, motorTorque, brakeTorque;
    public float rpm => omega / VehiclePowertrain.RpmToRadians;
    public bool isGrounded => contact.collider != null;
    public float Compression { get; private set; }
    public float Inertia => Mathf.Max(.0001f, .5f * mass * radius * radius);

    private readonly RaycastHit[] hits = new RaycastHit[32];
    private WheelContact contact;
    private Rigidbody support;
    private Vector3 supportVelocity, impulse, point;
    // The overlay reads partial impulses without changing the solver's final sum.
    internal Vector3 AccumulatedImpulse => impulse;
    private float omega, rotation, travel, stroke, axisDot, normalImpulse;
    private bool sampled;

    public bool GetGroundHit(out WheelContact hit)
    {
        hit = contact;

        return isGrounded;
    }

    public void GetWorldPose(out Vector3 position, out Quaternion orientation)
    {
        float extension = sampled ? travel : suspensionDistance * (1f - suspensionSpring.targetPosition);
        position = transform.TransformPoint(center) - transform.up * extension;
        orientation = transform.rotation * Quaternion.AngleAxis(steerAngle, Vector3.up)
            * Quaternion.AngleAxis(rotation, Vector3.right);
    }

    public void ResetMotion()
    {
        omega = rotation = motorTorque = brakeTorque = steerAngle = 0;
        contact = default;
        sampled = false;
        Compression = 0f;
    }

    // Probe the scene once per fixed tick, then reuse the patch during substeps.
    public void Probe(Rigidbody chassis)
    {
        sampled = true;
        contact = default;
        support = null;
        impulse = Vector3.zero;
        normalImpulse = 0f;
        travel = suspensionDistance;
        Compression = 0f;
        Vector3 up = transform.up;
        Vector3 origin = transform.TransformPoint(center);
        float lift = radius * .5f;
        float reach = lift + radius + suspensionDistance;
        // Three samples approximate a circular tread. The side rays have a shorter reach equal to the arc height, so a flat road still uses the centre ray.
        Vector3 heading = Quaternion.AngleAxis(steerAngle, up) * transform.forward;
        var world = gameObject.scene.GetPhysicsScene();
        float nearest = float.PositiveInfinity;
        RaycastHit hit = default;

        for (int sample = 0; sample < 3; sample++)
        {
            float offset = sample == 0 ? 0f : sample == 1 ? .55f : -.55f;
            float arc = radius * (1f - Mathf.Sqrt(1f - offset * offset));
            Vector3 start = origin + up * lift + heading * (offset * radius);
            int count = world.Raycast(start, -up, hits, reach - arc,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

            for (int i = 0; i < count; i++)
            {
                var h = hits[i];
                if (h.distance + arc >= nearest || h.rigidbody == chassis || h.transform.IsChildOf(chassis.transform)
                    || Physics.GetIgnoreLayerCollision(gameObject.layer, h.collider.gameObject.layer)
                    || Vector3.Dot(h.normal, up) < .35f) continue;
                nearest = h.distance + arc;
                hit = h;
            }
        }

        if (!hit.collider) return;

        axisDot = Vector3.Dot(hit.normal, up);
        stroke = suspensionDistance + radius - (nearest - lift);
        Compression = Mathf.Clamp(stroke, 0f, suspensionDistance);
        travel = suspensionDistance - Compression;
        contact.collider = hit.collider;
        contact.point = hit.point;
        contact.normal = hit.normal;
        contact.forwardDir = Vector3.ProjectOnPlane(heading, hit.normal).normalized;
        contact.sidewaysDir = Vector3.Cross(hit.normal, contact.forwardDir);
        support = hit.rigidbody;
        supportVelocity = support ? support.GetPointVelocity(hit.point) : Vector3.zero;
        point = hit.point + up * forceAppPointDistance;
    }

    internal void Integrate(ref ChassisPrediction motion, ref VehicleTyre tyre, float rollForce, float dt)
    {
        float inertia = Inertia;
        float freeOmega = (omega + motorTorque * dt / inertia) / (1f + wheelDampingRate * dt / inertia);
        float braking = Mathf.Max(0f, brakeTorque) * dt / inertia;
        float predicted = Mathf.MoveTowards(freeOmega, 0f, braking);
        float fx = 0f;

        if (isGrounded)
        {
            Vector3 relative = motion.VelocityAt(contact.point) - supportVelocity;
            float compressionRate = -Vector3.Dot(relative, contact.normal) / axisDot;
            float load = VehicleSuspension.Support(suspensionSpring, suspensionDistance,
                stroke, compressionRate, sprungMass, dt, rollForce) / axisDot;
            stroke += compressionRate * dt;
            float forward = Vector3.Dot(relative, contact.forwardDir);
            float lateral = Vector3.Dot(relative, contact.sidewaysDir);
            float tread = predicted * radius;
            Vector2 force = tyre.Forces(this, load, forward, lateral, tread, dt, out float resistance);

            if (predicted == 0f && brakeTorque > 0f && load > 0f)
            {
                float remaining = Mathf.Max(0, brakeTorque - Mathf.Abs(freeOmega) * inertia / dt);
                Vector3 weight = motion.BrakedWeight(sprungMass);
                var downhill = new Vector2(Vector3.Dot(weight, contact.forwardDir),
                    Vector3.Dot(weight, contact.sidewaysDir));
                force = tyre.Hold(force, this, load, new Vector2(forward, lateral), downhill, remaining, dt);
            }

            fx = force.x;
            Vector3 delta = (contact.normal * load + contact.forwardDir * (fx - resistance)
                + contact.sidewaysDir * force.y) * dt;
            motion.Accumulate(point, delta);
            impulse += delta;
            normalImpulse += load * dt;
            contact.forwardSlip = (tread - forward) / Mathf.Max(1f, Mathf.Abs(forward));
            contact.sidewaysSlip = lateral / Mathf.Max(3f, Mathf.Abs(forward));
        }
        // Equal and opposite torque on the tyre. A locked brake can resist the road torque up to its capacity, but cannot spin the wheel backwards.
        omega = Mathf.MoveTowards(freeOmega - fx * radius * dt / inertia, 0f, braking);
        rotation = (rotation + omega * Mathf.Rad2Deg * dt) % 360f;
    }

    internal void Commit(Rigidbody chassis, float dt)
    {
        if (!isGrounded) return;

        contact.force = normalImpulse / dt;
        contact.longitudinalForce = Vector3.Dot(impulse, contact.forwardDir) / dt;
        contact.lateralForce = Vector3.Dot(impulse, contact.sidewaysDir) / dt;
        chassis.AddForceAtPosition(impulse, point, ForceMode.Impulse);

        if (support && !support.isKinematic)
            support.AddForceAtPosition(-impulse, contact.point, ForceMode.Impulse);
    }

    private void OnDrawGizmosSelected()
    {
        GetWorldPose(out var p, out _);
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(transform.TransformPoint(center), p - transform.up * radius);
        Gizmos.DrawWireSphere(p, radius);
    }
}

// Predict the four contact velocities together during substeps. Unity receives
// only their accumulated impulses and advances the real body exactly once.
internal struct ChassisPrediction
{
    private Vector3 velocity, spin, com, inverseInertia, gravity;
    private Quaternion axes, inverseAxes;
    private float inverseMass;
    private Vector3 impulse, angularImpulse;

    private float brakedMassScale;
    public Vector3 BrakedWeight(float sprungMass) => gravity * (brakedMassScale * sprungMass);

    public ChassisPrediction(Rigidbody body, float brakedMass) : this()
    {
        velocity = body.linearVelocity;
        spin = body.angularVelocity;
        com = body.worldCenterOfMass;
        inverseMass = 1f / body.mass;
        axes = body.rotation * body.inertiaTensorRotation;
        inverseAxes = Quaternion.Inverse(axes);
        var tensor = body.inertiaTensor;

        for (int i = 0; i < 3; i++) inverseInertia[i] = tensor[i] > 0 ? 1f / tensor[i] : 0f;

        gravity = body.useGravity ? Physics.gravity : Vector3.zero;
        brakedMassScale = brakedMass > 0f ? body.mass / brakedMass : 0f;
    }

    public Vector3 VelocityAt(Vector3 point) => velocity + Vector3.Cross(spin, point - com);

    public void Accumulate(Vector3 point, Vector3 change)
    {
        impulse += change;
        angularImpulse += Vector3.Cross(point - com, change);
    }

    public void Advance(float dt)
    {
        velocity += impulse * inverseMass + gravity * dt;
        spin += axes * Vector3.Scale(inverseInertia, inverseAxes * angularImpulse);
        impulse = angularImpulse = Vector3.zero;
    }
}

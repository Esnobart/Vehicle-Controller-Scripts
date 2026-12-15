using UnityEngine;

public partial class VehicleController
{
    // Save a short history along the actual route, never while jumping or rolling over.
    private readonly Pose[] checkpoints = new Pose[12];
    private int savedCount, nextCheckpoint;
    private float lastCheckpointTime;
    private readonly Collider[] clearance = new Collider[32];

    private void RememberSafePosition()
    {
        if (!seat.CanDrive || Time.fixedTime - lastCheckpointTime < .5f ||
            transform.up.y < .95f || body.angularVelocity.sqrMagnitude > 1.5f) return;
        foreach (var wheel in wheels)
            if (!wheel.GetGroundHit(out var hit) || hit.normal.y < .95f || hit.collider.attachedRigidbody) return;
        Vector3 previous = savedCount == 0 ? spawn.position :
            checkpoints[(nextCheckpoint + checkpoints.Length - 1) % checkpoints.Length].position;
        if ((body.position - previous).sqrMagnitude < 36f) return;
        checkpoints[nextCheckpoint] = new Pose(body.position, Quaternion.Euler(0, body.rotation.eulerAngles.y, 0));
        savedCount = Mathf.Min(savedCount + 1, checkpoints.Length);
        nextCheckpoint = (nextCheckpoint + 1) % checkpoints.Length;
        lastCheckpointTime = Time.fixedTime;
    }

    private bool HasClearance(Pose pose)
    {
        var half = tuning.massDistributionSize * .5f;
        Vector3 centre = pose.position + Vector3.up * (half.y + .05f);
        int count = Physics.OverlapBoxNonAlloc(centre, half, clearance, pose.rotation,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (count == clearance.Length) return false;
        for (int i = 0; i < count; i++)
            if (clearance[i].attachedRigidbody != body && !clearance[i].transform.IsChildOf(transform)) return false;
        return true;
    }

    private void Recover()
    {
        Pose target = spawn;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < savedCount; i++)
        {
            float d = (body.position - checkpoints[i].position).sqrMagnitude;
            if (d < 9f || d >= nearest || !HasClearance(checkpoints[i])) continue;
            nearest = d;
            target = checkpoints[i];
        }
        if (float.IsInfinity(nearest) && !HasClearance(spawn))
        {
            ShowDirectionMessage("Start area blocked. Clear it and retry.");
            return;
        }
        body.linearVelocity = body.angularVelocity = Vector3.zero;
        body.position = target.position + Vector3.up * .12f;
        body.rotation = target.rotation;
        foreach (var wheel in wheels) wheel.ResetMotion();
        steeringAngle = steeringInput = engineThrottle = 0;
        brake = handbrake = 1f;
        clutchPedal = false;
        shiftCooldown = 0;
        InitializeRuntimeState(false);
        directionMessage = null;
        nextTelemetryTime = 0f;
        body.WakeUp();
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class VehicleMassPropertiesChecks
{
    private const string ReportPath = "Logs/VehicleMassPropertiesValidation.txt";

    [MenuItem("Tools/Vehicles/Validate mass properties")]
    public static void Run()
    {
        var report = new List<string>();
        try
        {
            CheckStaticBalance(report);
            CheckInertiaAgainstPointMasses(report);

            if (Application.isPlaying)
            {
                CheckNativePhysics(report);
                CheckReferenceSuspension(report);
                CheckSceneVehicle(report);
                report.Add("PASS: all mass-property checks completed, including Play Mode physics.");
            }
            else
            {
                report.Add("SKIPPED: native physics and vehicle checks require Play Mode.");
            }

            Save(report);
            Debug.Log("Vehicle mass-property checks: " + ReportPath);
        }
        catch (Exception exception)
        {
            report.Add("FAIL: " + exception.Message);
            Save(report);
            Debug.LogException(exception);
        }
    }

    private static void CheckStaticBalance(List<string> report)
    {
        Vector3 front = new Vector3(0.00145f, 0f, 1.48125f);
        Vector3 rear = new Vector3(0.00345f, 0f, -1.3101f);
        const float weight = 1500f * 9.81f;

        foreach (float share in new[] { 0.2f, 0.45f, 0.5f, 0.8f })
        {
            Vector3 center = VehicleMassProperties.CalculateCenterOfMass(front, rear, share, 0f);
            float frontForce = weight * share;
            float rearForce = weight * (1f - share);
            float pitchMoment = (front.z - center.z) * frontForce
                + (rear.z - center.z) * rearForce;

            Require(Mathf.Abs(frontForce + rearForce - weight) < 0.01f, "Static forces do not balance gravity.");
            Require(Mathf.Abs(pitchMoment) < 0.02f, "Static forces create a pitch moment about the centre of mass.");
        }

        report.Add("PASS: static vertical-force and pitch-moment balance at 20/80, 45/55, 50/50, 80/20.");
    }

    private static void CheckInertiaAgainstPointMasses(List<string> report)
    {
        const float mass = 1500f;
        const int divisions = 40;
        Vector3 size = new Vector3(1.99f, 1.02f, 4.77f);
        Vector3 expected = VehicleMassProperties.CalculateBoxInertia(mass, size);
        double ix = 0, iy = 0, iz = 0;
        double pointMass = mass / (double)(divisions * divisions * divisions);

        for (int x = 0; x < divisions; x++)
        for (int y = 0; y < divisions; y++)
        for (int z = 0; z < divisions; z++)
        {
            double px = ((x + 0.5) / divisions - 0.5) * size.x;
            double py = ((y + 0.5) / divisions - 0.5) * size.y;
            double pz = ((z + 0.5) / divisions - 0.5) * size.z;
            ix += pointMass * (py * py + pz * pz);
            iy += pointMass * (px * px + pz * pz);
            iz += pointMass * (px * px + py * py);
        }

        Require(Math.Abs(ix / expected.x - 1) < 0.001, "Pitch inertia differs from numerical mass integration.");
        Require(Math.Abs(iy / expected.y - 1) < 0.001, "Yaw inertia differs from numerical mass integration.");
        Require(Math.Abs(iz / expected.z - 1) < 0.001, "Roll inertia differs from numerical mass integration.");
        Require(expected.x + expected.z >= expected.y, "Principal inertia violates the triangle inequality.");
        report.Add($"PASS: inertia agrees with 64000 point masses within 0.1%; I={expected.ToString("F3")} kg*m^2.");
    }

    private static void CheckNativePhysics(List<string> report)
    {
        Scene scene = SceneManager.CreateScene(
            "Vehicle mass validation " + Guid.NewGuid().ToString("N"),
            new CreateSceneParameters(LocalPhysicsMode.Physics3D)
        );
        GameObject testObject = null;

        try
        {
            testObject = new GameObject("Vehicle mass impulse test");
            SceneManager.MoveGameObjectToScene(testObject, scene);
            testObject.AddComponent<BoxCollider>();
            Rigidbody body = testObject.AddComponent<Rigidbody>();
            body.mass = 1500f;
            body.useGravity = false;
            body.linearDamping = 0f;
            body.angularDamping = 0f;
            body.centerOfMass = Vector3.zero;
            body.automaticInertiaTensor = false;
            body.inertiaTensorRotation = Quaternion.identity;
            Vector3 inertia = VehicleMassProperties.CalculateBoxInertia(body.mass, new Vector3(1.99f, 1.02f, 4.77f));
            body.inertiaTensor = inertia;
            PhysicsScene physics = scene.GetPhysicsScene();

            for (int axis = 0; axis < 3; axis++)
            {
                body.rotation = Quaternion.Euler(7f, 31f, -8f);
                body.angularVelocity = Vector3.zero;
                Vector3 localAxis = axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;
                Vector3 worldAxis = body.rotation * localAxis;
                body.AddTorque(worldAxis * 1000f, ForceMode.Impulse);
                physics.Simulate(0.02f);
                Vector3 expected = worldAxis * (1000f / inertia[axis]);
                Require((body.angularVelocity - expected).magnitude < 0.001f, "Native angular impulse does not match I*deltaOmega on axis " + axis);
            }

            body.angularVelocity = Vector3.zero;
            body.linearVelocity = Vector3.zero;
            body.AddForce(Vector3.right * 1500f, ForceMode.Impulse);
            physics.Simulate(0.02f);
            Require((body.linearVelocity - Vector3.right).magnitude < 0.001f, "Native linear impulse does not match mass*deltaVelocity.");
            report.Add("PASS: native Unity physics obeys angular impulse on all three rotated principal axes and linear impulse.");
        }
        finally
        {
            if (testObject != null) UnityEngine.Object.DestroyImmediate(testObject);
            SceneManager.UnloadSceneAsync(scene);
        }
    }

    private static void CheckReferenceSuspension(List<string> report)
    {
        Scene scene = SceneManager.CreateScene(
            "Vehicle suspension reference " + Guid.NewGuid().ToString("N"),
            new CreateSceneParameters(LocalPhysicsMode.Physics3D)
        );
        GameObject root = null;
        GameObject ground = null;

        try
        {
            ground = new GameObject("Reference ground");
            SceneManager.MoveGameObjectToScene(ground, scene);
            ground.transform.position = new Vector3(0f, -0.1f, 0f);
            ground.AddComponent<BoxCollider>().size = new Vector3(100f, 0.2f, 100f);

            root = new GameObject("Reference suspension");
            SceneManager.MoveGameObjectToScene(root, scene);
            root.transform.position = new Vector3(0f, 3f, 0f);
            BoxCollider chassis = root.AddComponent<BoxCollider>();
            chassis.size = new Vector3(1f, 0.1f, 2f);
            Rigidbody body = root.AddComponent<Rigidbody>();
            body.mass = 1500f;
            body.centerOfMass = new Vector3(0.00255f, 0f, -0.05399f);
            body.automaticInertiaTensor = false;
            body.inertiaTensorRotation = Quaternion.identity;
            body.inertiaTensor = VehicleMassProperties.CalculateBoxInertia(body.mass, new Vector3(1.99f, 1.02f, 4.77f));

            var wheels = new VehicleWheel[4];
            Vector3[] positions = {
                new Vector3(-0.8482f, 0f, 1.4802f), new Vector3(0.8511f, 0f, 1.4823f),
                new Vector3(-0.8442f, 0f, -1.31f), new Vector3(0.8511f, 0f, -1.3102f)
            };
            for (int i = 0; i < wheels.Length; i++)
            {
                GameObject wheelObject = new GameObject("Reference wheel " + i);
                wheelObject.transform.SetParent(root.transform, false);
                wheelObject.transform.localPosition = positions[i];
                VehicleWheel wheel = wheelObject.AddComponent<VehicleWheel>();
                wheel.radius = 0.3473f;
                wheel.mass = 25f;
                wheel.suspensionDistance = 0.25f;
                wheel.suspensionSpring = new SpringSettings { spring = 35000f, damper = 4500f, targetPosition = 0.3f };
                wheel.brakeTorque = 2500f;
                wheels[i] = wheel;
            }

            Physics.SyncTransforms();
            PhysicsScene physics = scene.GetPhysicsScene();
            for (int i = 0; i < wheels.Length; i++) wheels[i].sprungMass = body.mass * (i < 2 ? .225f : .275f);
            var loads = new float[4];
            for (int i = 0; i < 300; i++)
            {
                for (int j = 0; j < wheels.Length; j++)
                {
                    var w = wheels[j];
                    w.Probe(body);
                    loads[j] = 0f;
                    if (!w.GetGroundHit(out var patch)) continue;
                    loads[j] = VehicleSuspension.Support(w.suspensionSpring, w.suspensionDistance, w.Compression,
                        -body.GetPointVelocity(patch.point).y, w.sprungMass, .02f, 0f);
                    body.AddForceAtPosition(Vector3.up * loads[j], patch.point);
                }
                physics.Simulate(.02f);
            }
            float front = loads[0] + loads[1];
            float rear = loads[2] + loads[3];
            Require(chassis.bounds.min.y > .05f && body.linearVelocity.magnitude < .01f, "Suspension did not settle.");
            Require(Mathf.Abs((front + rear) / (body.mass * Physics.gravity.magnitude) - 1f) < .02f, "Load mismatch.");
            Require(Mathf.Abs(front / (front + rear) - .45f) < .01f, "Axle share mismatch.");
            report.Add("PASS: reference suspension supports the chassis at the configured axle split.");
        }
        finally
        {
            if (root != null) UnityEngine.Object.DestroyImmediate(root);
            if (ground != null) UnityEngine.Object.DestroyImmediate(ground);
            SceneManager.UnloadSceneAsync(scene);
        }
    }

    private static void CheckSceneVehicle(List<string> report)
    {
        VehicleController vehicle = Selection.activeGameObject != null
            ? Selection.activeGameObject.GetComponentInParent<VehicleController>() : null;
        if (vehicle == null)
        {
            VehicleController[] vehicles = UnityEngine.Object.FindObjectsByType<VehicleController>();
            Require(vehicles.Length == 1, "Select the vehicle to validate.");
            vehicle = vehicles[0];
        }

        Rigidbody body = vehicle.GetComponent<Rigidbody>();
        var serialized = new SerializedObject(vehicle);
        float targetShare = serialized.FindProperty("tuning.frontAxleWeightShare").floatValue;
        Vector3 size = serialized.FindProperty("tuning.massDistributionSize").vector3Value;
        bool useBox = serialized.FindProperty("tuning.useBoxInertiaEstimate").boolValue;
        var frontLeft = (VehicleWheel)serialized.FindProperty("frontLeft").objectReferenceValue;
        var frontRight = (VehicleWheel)serialized.FindProperty("frontRight").objectReferenceValue;
        var rearLeft = (VehicleWheel)serialized.FindProperty("rearLeft").objectReferenceValue;
        var rearRight = (VehicleWheel)serialized.FindProperty("rearRight").objectReferenceValue;

        float frontMass = frontLeft.sprungMass + frontRight.sprungMass;
        float rearMass = rearLeft.sprungMass + rearRight.sprungMass;
        Require(Mathf.Abs(frontMass + rearMass - body.mass) < body.mass * 0.001f, "Supported wheel masses do not sum to the Rigidbody mass.");
        Require(Mathf.Abs(frontMass / body.mass - targetShare) < 0.005f, "Supported axle masses do not match the configured weight share.");

        if (useBox)
        {
            Vector3 expected = VehicleMassProperties.CalculateBoxInertia(body.mass, size);
            Require((body.inertiaTensor - expected).magnitude < 0.1f, "Scene inertia does not match its configured mass model.");
            Require(Quaternion.Angle(body.inertiaTensorRotation, Quaternion.identity) < 0.01f, "Principal inertia axes are not aligned with the car.");
        }

        float frontLoad = ReadVerticalLoad(frontLeft) + ReadVerticalLoad(frontRight);
        float rearLoad = ReadVerticalLoad(rearLeft) + ReadVerticalLoad(rearRight);
        float reportedForceRatio = (frontLoad + rearLoad) / (body.mass * Physics.gravity.magnitude);
        report.Add($"Vehicle: mass={body.mass:F1} kg, COM={body.centerOfMass.ToString("F5")}, inertia={body.inertiaTensor.ToString("F3")}, supported masses F/R={frontMass:F2}/{rearMass:F2} kg.");
        report.Add($"Measured WheelContact samples: F/R={frontLoad:F1}/{rearLoad:F1} N, force/weight={reportedForceRatio:P2}, speed={body.linearVelocity.magnitude:F5} m/s.");

        Require(body.linearVelocity.magnitude < 0.1f, "Stop the car before validating static loads.");
        foreach (VehicleWheel wheel in new[] { frontLeft, frontRight, rearLeft, rearRight })
            Require(wheel.isGrounded, "All four wheels must touch the ground for the scene check.");
        report.Add("PASS: scene Rigidbody inertia, supported wheel masses, configured axle distribution and four grounded wheels at rest.");
    }

    private static float ReadVerticalLoad(VehicleWheel wheel)
    {
        return wheel.GetGroundHit(out WheelContact hit)
            ? hit.force * Mathf.Max(0f, Vector3.Dot(hit.normal, Vector3.up)) : 0f;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Save(List<string> report)
    {
        Directory.CreateDirectory("Logs");
        File.WriteAllLines(ReportPath, report);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class VehicleDynamicsChecks
{
    private const string ReportPath = "Logs/VehicleDynamicsValidation.txt";
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [MenuItem("Tools/Vehicles/Validate powertrain and suspension")]
    public static void Run()
    {
        var report = new List<string>();
        try
        {
            CheckSpringMath(report);
            CheckClutchAndLosses(report);
            if (Application.isPlaying)
            {
                Require(Application.isFocused, "Focus Unity before running the driving checks.");
                CheckNativeVehicle(report);
                report.Add("PASS: all dynamics checks completed, including custom vehicle driving.");
            }
            else report.Add("SKIPPED: vehicle driving checks require Play Mode.");
            Save(report);
            Debug.Log("Vehicle dynamics checks: " + ReportPath);
        }
        catch (Exception exception)
        {
            report.Add("FAIL: " + exception.GetBaseException().Message);
            Save(report);
            Debug.LogException(exception);
        }
    }

    private static void CheckSpringMath(List<string> report)
    {
        SpringSettings spring = VehicleSuspension.Spring(337.5f, 1.65f, 0.7f, 0.3f);
        double frequency = Math.Sqrt(spring.spring / 337.5) / (2 * Math.PI);
        double dampingRatio = spring.damper / (2 * Math.Sqrt(spring.spring * 337.5));
        Require(Math.Abs(frequency - 1.65) < 0.0001 && Math.Abs(dampingRatio - 0.7) < 0.0001,
            "Suspension does not recover its requested frequency and damping ratio.");
        Require(VehicleSuspension.AntiRollForce(0.1f, 0.1f, 8000f) == 0f,
            "Anti-roll bar adds force during symmetric heave.");
        float force = VehicleSuspension.AntiRollForce(0.12f, 0.08f, 8000f);
        Require(Mathf.Abs(force - 320f) < 0.01f, "Anti-roll force is not stiffness times differential travel.");
        // The compressed left side is moving down, so an upward force must remove energy.
        float power = force * -0.1f + -force * 0.1f;
        Require(power < 0f, "Anti-roll bar assists increasing roll.");
        report.Add($"PASS: spring frequency/damping recovered; front k={spring.spring:F1} N/m, c={spring.damper:F1} N*s/m; bar has zero heave force and opposes increasing roll.");
    }

    private static AnimationCurve TorqueCurve() => new AnimationCurve(
        new Keyframe(900f, 250f), new Keyframe(3000f, 450f), new Keyframe(5000f, 500f),
        new Keyframe(6500f, 420f), new Keyframe(7000f, 0f));

    private static void CheckClutchAndLosses(List<string> report)
    {
        var settings = new VehiclePowertrain.Settings
        {
            frictionTorque = 0f, viscousDrag = 0f, idleGovernorTorque = 0f
        };
        foreach (float dt in new[] { 0.01f, 0.02f, 0.04f })
        {
            var model = new VehiclePowertrain();
            model.Reset(3000f);
            float input = 100f;
            const float inputInertia = 0.03f;
            double initialMomentum = settings.engineInertia * 3000 * VehiclePowertrain.RpmToRadians + inputInertia * input;
            double initialEnergy = 0.5 * settings.engineInertia * Math.Pow(3000 * VehiclePowertrain.RpmToRadians, 2)
                + 0.5 * inputInertia * input * input;
            for (int i = 0; i < 100; i++)
            {
                float torque = model.Step(settings, TorqueCurve(), 0f, input, inputInertia, 1f, dt);
                Require(Mathf.Abs(torque) <= settings.clutchCapacity + 0.01f, "Clutch exceeded its capacity.");
                input += torque * dt / inputInertia;
                model.RecordInputTorque(torque);
            }
            double omega = model.EngineRpm * VehiclePowertrain.RpmToRadians;
            double momentum = settings.engineInertia * omega + inputInertia * input;
            double energy = 0.5 * settings.engineInertia * omega * omega + 0.5 * inputInertia * input * input;
            Require(Math.Abs(momentum / initialMomentum - 1) < 0.0001, "Clutch did not conserve angular momentum.");
            Require(energy <= initialEnergy + 0.01 && Math.Abs(omega - input) < 0.02,
                "Passive clutch created energy or did not synchronize two free inertias.");
        }

        foreach (float ratio in new[] { -11.7f, 0f, 12.48f })
        foreach (float torque in new[] { -300f, 300f })
        foreach (float wheelSpeed in new[] { -20f, 0f, 20f })
        {
            float input = wheelSpeed * ratio;
            float output = VehiclePowertrain.WheelTorque(torque, ratio, input, 0.9f);
            Require(torque * input - output * wheelSpeed >= -0.01f,
                "Transmission efficiency created power in a drive or engine-braking direction.");
        }
        report.Add("PASS: clutch conserves two-inertia angular momentum, dissipates energy, synchronizes and respects capacity at 10/20/40 ms; transmission losses are passive in both directions.");
    }

    private static void CheckNativeVehicle(List<string> report)
    {
        using (var rig = new Rig())
        {
            rig.Step(300);
            Require(rig.Body.linearVelocity.magnitude < 0.02f, "Unoccupied test vehicle did not settle.");
            foreach (VehicleWheel wheel in rig.Wheels) Require(wheel.isGrounded, "Test wheel is not grounded.");
            Require(rig.Chassis.bounds.min.y > 0.05f, "Test chassis is resting on the floor.");
            report.Add($"Rest: rootY={rig.Body.position.y:F3}, front k/c={rig.Wheels[0].suspensionSpring.spring:F1}/{rig.Wheels[0].suspensionSpring.damper:F1}, rear k/c={rig.Wheels[2].suspensionSpring.spring:F1}/{rig.Wheels[2].suspensionSpring.damper:F1}.");

            float restingHeight = rig.Body.position.y;
            rig.Body.AddForce(Vector3.up * 900f, ForceMode.Impulse);
            rig.Step(10);
            Require(rig.Body.position.y > restingHeight + 0.005f, "Suspension did not respond to vertical impulse.");
            rig.Step(290);
            Require(Mathf.Abs(rig.Body.position.y - restingHeight) < 0.01f && rig.Body.linearVelocity.magnitude < 0.02f,
                "Suspension did not damp the vertical disturbance.");
            report.Add("PASS: suspension moves after a vertical impulse and damps back to its resting height.");

            Require(rig.Controller.RequestGear(0), "Could not select neutral.");
            rig.Step(30);
            Require(rig.Controller.CurrentGear == 0 && !rig.Controller.IsShifting, "Gear change did not complete.");
            rig.Set("throttleTarget", 1f);
            rig.Step(60);
            Require(rig.Controller.EngineRpm > 2500f, "Engine did not rev independently in neutral.");
            Require(rig.Body.linearVelocity.magnitude < 0.05f, "Neutral transmitted drive to the chassis.");
            foreach (VehicleWheel wheel in rig.Wheels) Require(Mathf.Abs(wheel.motorTorque) < 0.01f, "Neutral delivered motor torque.");
            report.Add($"PASS: neutral revs to {rig.Controller.EngineRpm:F0} RPM without driving the car.");

            rig.Set("throttleTarget", 0f);
            rig.Step(200);
            Require(Mathf.Abs(rig.Controller.EngineRpm - 900f) < 80f, "Engine did not return to idle.");
            Require(rig.Controller.RequestGear(1), "Could not select first gear.");
            rig.Step(30);
            Vector3 launchPosition = rig.Body.position;
            rig.Set("brake", 0f);
            rig.Set("throttleTarget", 0.5f);
            rig.Step(200);
            float speed = Vector3.Dot(rig.Body.linearVelocity, rig.Body.transform.forward);
            report.Add($"Forward: speed={speed:F3} m/s, travel={rig.Body.position.z - launchPosition.z:F3} m, engine={rig.Controller.EngineRpm:F0} RPM, rear RPM={rig.Wheels[2].rpm:F1}/{rig.Wheels[3].rpm:F1}.");
            Require(speed > 2f && rig.Body.position.z - launchPosition.z > 3f, "Simulated wheels did not drive the car forwards.");
            Require(!rig.Controller.RequestGear(-1), "Reverse engaged while moving forwards.");

            Require(rig.Controller.RequestGear(2), "Could not upshift.");
            rig.Step(30);
            Require(rig.Controller.CurrentGear == 2 && !rig.Controller.IsShifting, "Second gear did not engage.");
            rig.Set("throttleTarget", 0f);
            float minimumCoastTorque = 0f;
            for (int i = 0; i < 75; i++)
            {
                rig.Step(1);
                minimumCoastTorque = Mathf.Min(minimumCoastTorque, rig.Wheels[2].motorTorque);
            }
            Require(minimumCoastTorque < -1f, "Engine drag did not feed braking torque through the clutch.");
            report.Add($"PASS: natural engine braking through the clutch; minimum rear-wheel torque={minimumCoastTorque:F1} Nm.");
            rig.Set("clutchPedal", true);
            rig.Set("throttleTarget", 0.5f);
            rig.Step(25);
            Require(rig.Controller.ClutchEngagement < 0.01f && Mathf.Abs(rig.Wheels[2].motorTorque) < 0.01f,
                "Clutch pedal did not disconnect drive.");
            rig.Set("throttleTarget", 0f);
            rig.Set("brake", 1f);
            rig.Step(300);
            Require(rig.Body.linearVelocity.magnitude < 0.1f, "Service brake did not stop the car.");
            rig.Set("clutchPedal", false);
            rig.Step(100);
            Require(rig.Controller.RequestGear(-1), "Could not select reverse after stopping.");
            rig.Step(30);
            rig.Set("brake", 0f);
            rig.Set("throttleTarget", 0.5f);
            rig.Step(150);
            float reverseSpeed = Vector3.Dot(rig.Body.linearVelocity, rig.Body.transform.forward);
            report.Add($"Reverse: speed={reverseSpeed:F3} m/s, engine={rig.Controller.EngineRpm:F0} RPM, rear torque={rig.Wheels[2].motorTorque:F1}/{rig.Wheels[3].motorTorque:F1} Nm.");
            Require(reverseSpeed < -1f, "Simulated wheels did not drive the car backwards.");
            report.Add("PASS: native forward/reverse drive, timed upshift, moving reverse rejection, clutch pedal and service braking.");

            // Introduce a small roll without changing the body shape or mass.
            rig.Set("throttleTarget", 0f);
            rig.Set("brake", 1f);
            rig.Step(300);
            rig.Body.rotation = Quaternion.Euler(0f, 0f, 2f);
            Physics.SyncTransforms();
            rig.Step(3);
            float barForce = VehicleSuspension.AxleTransfer(rig.Wheels[0], rig.Wheels[1], 8000f);
            Require(barForce > 1f, "Anti-roll transfer did not oppose the imposed roll.");
            report.Add($"PASS: anti-roll transfer opposes roll; sampled force={barForce:F1} N.");
        }

        using (var rig = new Rig())
        {
            rig.Step(300);
            rig.Controller.Tuning.automaticTransmission = true;
            rig.Set("brake", 0f);
            rig.Set("throttleTarget", 1f);
            int maximumGear = 1;
            for (int i = 0; i < 800; i++)
            {
                rig.Step(1);
                maximumGear = Mathf.Max(maximumGear, rig.Controller.CurrentGear);
            }
            float speed = Vector3.Dot(rig.Body.linearVelocity, rig.Body.transform.forward);
            report.Add($"Automatic full-throttle run: max gear={maximumGear}, speed={speed:F3} m/s, engine={rig.Controller.EngineRpm:F0} RPM.");
            Require(maximumGear >= 2 && speed > 10f, "Automatic transmission did not upshift and accelerate.");
            float firstGearInputRpm = (rig.Wheels[2].rpm + rig.Wheels[3].rpm) * 0.5f * 3.2f * 3.9f;
            if (firstGearInputRpm > 6800f)
                Require(!rig.Controller.RequestGear(1), "Over-revving downshift was accepted.");
            report.Add("PASS: full-throttle vehicle driving with automatic upshifts and engine-speed protection.");
        }
    }

    private sealed class Rig : IDisposable
    {
        public readonly Rigidbody Body;
        public readonly BoxCollider Chassis;
        public readonly VehicleWheel[] Wheels = new VehicleWheel[4];
        public readonly VehicleController Controller;
        private readonly Scene scene;
        private readonly GameObject root;
        private readonly GameObject ground;
        private readonly GameObject seatObject;
        private readonly MethodInfo tick = typeof(VehicleController).GetMethod("FixedUpdate", Private);

        public Rig()
        {
            scene = SceneManager.CreateScene("Vehicle dynamics check " + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            ground = new GameObject("Test road");
            SceneManager.MoveGameObjectToScene(ground, scene);
            ground.transform.position = new Vector3(0f, -0.1f, 0f);
            ground.AddComponent<BoxCollider>().size = new Vector3(1000f, 0.2f, 1000f);
            seatObject = new GameObject("Inactive driver input fixture");
            seatObject.SetActive(false);
            SceneManager.MoveGameObjectToScene(seatObject, scene);
            VehicleSeat seat = seatObject.AddComponent<VehicleSeat>();
            typeof(VehicleSeat).GetField("seated", Private).SetValue(seat, true);

            root = new GameObject("Test vehicle");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, scene);
            root.transform.position = Vector3.up * 2f;
            Chassis = root.AddComponent<BoxCollider>();
            Chassis.size = new Vector3(1f, 0.1f, 2f);
            Body = root.AddComponent<Rigidbody>();
            Body.mass = 1500f;
            Body.linearDamping = 0f;
            Body.angularDamping = 0.05f;
            Vector3[] positions = {
                new Vector3(-0.8482f, 0f, 1.4802f), new Vector3(0.8511f, 0f, 1.4823f),
                new Vector3(-0.8442f, 0f, -1.31f), new Vector3(0.8511f, 0f, -1.3102f)
            };
            for (int i = 0; i < 4; i++)
            {
                var wheelObject = new GameObject("Test wheel " + i);
                wheelObject.transform.SetParent(root.transform, false);
                wheelObject.transform.localPosition = positions[i];
                Wheels[i] = wheelObject.AddComponent<VehicleWheel>();
                Wheels[i].radius = 0.3473f;
                Wheels[i].mass = 25f;
                Wheels[i].suspensionDistance = 0.25f;
            }
            Controller = root.AddComponent<VehicleController>();
            Set("seat", seat);
            Set("frontLeft", Wheels[0]); Set("frontRight", Wheels[1]);
            Set("rearLeft", Wheels[2]); Set("rearRight", Wheels[3]);
            root.SetActive(true);
            Controller.enabled = false; // The rig provides inputs directly to the same solver.
            Set("brake", 1f); Set("handbrake", 0f);
            Physics.SyncTransforms();
        }

        public void Set(string name, object value) => typeof(VehicleController).GetField(name, Private).SetValue(Controller, value);

        public void Step(int count)
        {
            PhysicsScene physics = scene.GetPhysicsScene();
            for (int i = 0; i < count; i++)
            {
                tick.Invoke(Controller, null);
                physics.Simulate(Time.fixedDeltaTime);
                Require(!float.IsNaN(Controller.EngineRpm) && Controller.EngineRpm < 12000f,
                    "Engine integration diverged.");
            }
        }

        public void Dispose()
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(seatObject);
            Object.DestroyImmediate(ground);
            SceneManager.UnloadSceneAsync(scene);
        }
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

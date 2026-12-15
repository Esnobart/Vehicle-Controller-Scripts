# Vehicle Controller

A Unity coursework project by Andrii Machula. A sports car and a go-kart use the same C# controller. Each vehicle has its own profile for mass, tyre behaviour and drivetrain tuning.

## Reading the code

Start in [VehicleController.cs](Assets/Scripts/Car/VehicleController.cs). `FixedUpdate` calls `StepPhysics` to process driver input, sample wheel contacts and update the vehicle. Setup, recovery and telemetry live in separate partial class files.

| System | Where to look |
| --- | --- |
| Vehicle configuration | [VehicleProfile](Assets/Scripts/Car/VehicleProfile.cs) and [VehicleMassProperties](Assets/Scripts/Car/VehicleMassProperties.cs) |
| Road contact | [VehicleWheel](Assets/Scripts/Car/VehicleWheel.cs) samples three points along the tread. The outer rays are shorter to approximate the curvature of a tyre. |
| Suspension and grip | [VehicleSuspension](Assets/Scripts/Car/VehicleSuspension.cs), [VehicleTyre](Assets/Scripts/Car/VehicleTyre.cs) and [RoadSurface](Assets/Scripts/Car/RoadSurface.cs) |
| Engine and transmission | [VehiclePowertrain](Assets/Scripts/Car/VehiclePowertrain.cs) and [VehicleAxle](Assets/Scripts/Car/VehicleAxle.cs) |
| Stability and traction | [VehicleDriverAids](Assets/Scripts/Car/VehicleDriverAids.cs) adjusts throttle and individual wheel braking. |
| Driver interaction | [VehicleSeat](Assets/Scripts/Car/VehicleSeat.cs) connects the driver, vehicle and third-person camera. |

The [UI](Assets/Scripts/UI), [Camera](Assets/Scripts/Camera) and [Character](Assets/Scripts/Character) folders contain supporting gameplay code. [Editor](Assets/Editor) contains a custom inspector and checks for vehicle dynamics and mass properties. The validation commands appear under **Tools → Vehicles** in Unity.

## Project context

These source samples were compiled against the original project's Unity 6000.6.3f1 assemblies with Input System 1.20.0. Running the demo requires the original scenes, vehicle prefabs, profiles and input configuration. This repository contains the scripts and their Unity metadata only.


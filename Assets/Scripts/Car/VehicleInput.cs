using UnityEngine;
using UnityEngine.InputSystem;

internal struct VehicleInput
{
    public float gas, brake, handbrake, steering;
    public bool clutch, details, forces, assists, recover;
    public int? gearRequest;

    public static VehicleInput Read(bool driving, int gear, VehicleTuning tune)
    {
        var k = Keyboard.current;

        if (!driving || k == null || !Application.isFocused)
            return new VehicleInput { brake = 1f, handbrake = 1f };

        var command = new VehicleInput
        {
            gas = !k.wKey.isPressed ? 0f : k.shiftKey.isPressed ? tune.partialThrottle : 1f,
            brake = k.sKey.isPressed ? 1f : 0f,
            handbrake = k.spaceKey.isPressed ? 1f : 0f,
            steering = (k.dKey.isPressed ? 1 : 0) - (k.aKey.isPressed ? 1 : 0),
            clutch = k.ctrlKey.isPressed,
            details = k.f3Key.wasPressedThisFrame,
            forces = k.f4Key.wasPressedThisFrame,
            assists = k.vKey.wasPressedThisFrame,
            recover = k.backspaceKey.wasPressedThisFrame
        };

        if (k.nKey.wasPressedThisFrame) command.gearRequest = 0;
        else if (k.rKey.wasPressedThisFrame) command.gearRequest = gear < 0 ? 1 : -1;
        else if (k.xKey.wasPressedThisFrame && (!tune.automaticTransmission || gear <= 0))
            command.gearRequest = Mathf.Clamp(gear + 1, 1, tune.gears.Length);
        else if (!tune.automaticTransmission && k.zKey.wasPressedThisFrame && gear > 0)
            command.gearRequest = gear - 1;
        return command;
    }
}

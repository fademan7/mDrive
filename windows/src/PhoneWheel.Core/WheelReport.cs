using System.Runtime.InteropServices;

namespace PhoneWheel.Core;

// vJoy 2.2.1 public.h, JOYSTICK_POSITION_V3. The x64 Windows LONG is 4 bytes.
[StructLayout(LayoutKind.Explicit, Size = 124)]
public struct WheelReport
{
    [FieldOffset(0)] public byte Device;
    [FieldOffset(16)] public int Steering;
    [FieldOffset(20)] public int Throttle;
    [FieldOffset(24)] public int Brake;
    [FieldOffset(28)] public int LookX;
    [FieldOffset(32)] public int LookY;
    [FieldOffset(76)] public uint Buttons;
    [FieldOffset(80)] public uint Hat1;
    [FieldOffset(84)] public uint Hat2;
    [FieldOffset(88)] public uint Hat3;
    [FieldOffset(92)] public uint Hat4;

    public static WheelReport FromControls(Controls c, WheelAxes axes)
    {
        c.Validate();
        return new WheelReport {
            Device = 1, Steering = axes.X.Map((c.Steer + 1) * .5),
            Throttle = axes.Y.Map(c.Throttle), Brake = axes.Z.Map(c.Brake),
            LookX = axes.Rx.Map((c.LookX + 1) * .5), LookY = axes.Ry.Map((1 - c.LookY) * .5),
            Buttons = c.Buttons, Hat1 = uint.MaxValue, Hat2 = uint.MaxValue,
            Hat3 = uint.MaxValue, Hat4 = uint.MaxValue
        };
    }
}

public readonly record struct WheelAxis(int Min, int Max)
{
    public int Map(double fraction) => Min + (int)Math.Round((Max - (double)Min) * fraction, MidpointRounding.AwayFromZero);
}
public readonly record struct WheelAxes(WheelAxis X, WheelAxis Y, WheelAxis Z, WheelAxis Rx, WheelAxis Ry);

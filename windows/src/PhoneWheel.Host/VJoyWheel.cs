using System.Runtime.InteropServices;
using PhoneWheel.Core;

namespace PhoneWheel.Host;

internal sealed class VJoyWheel : IGamepadOutput
{
    private const uint Device = 1;
    internal static readonly string LibraryPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "vJoy", "x64", "vJoyInterface.dll");
    private readonly WheelAxes axes;
    private bool acquired;
    public string Name => "vJoy wheel (experimental)";

    static VJoyWheel()
    {
        NativeLibrary.SetDllImportResolver(typeof(VJoyWheel).Assembly, (name, _, _) =>
            name == "vJoyInterface" ? NativeLibrary.Load(LibraryPath) : IntPtr.Zero);
    }

    public VJoyWheel()
    {
        if (!File.Exists(LibraryPath)) throw new InvalidOperationException("Install signed x64 vJoy 2.2.2 in Program Files, then reopen mDrive.");
        if (!DriverMatch(out var version, out _) || version is not (0x221 or 0x222))
            throw new InvalidOperationException("Enable vJoy 2.2.2 or 2.2.1 and use its matching 64-bit interface.");
        axes = new(ReadAxis(0x30), ReadAxis(0x31), ReadAxis(0x32), ReadAxis(0x33), ReadAxis(0x34));
        if (GetVJDButtonNumber(Device) < 16)
            throw new InvalidOperationException("Enable at least 16 buttons on vJoy Device 1.");
        if (!AcquireVJD(Device)) throw new InvalidOperationException("vJoy Device 1 is unavailable. Close other feeders and try again.");
        acquired = true;
        try { Neutralize(); }
        catch { RelinquishVJD(Device); acquired = false; throw; }
    }

    private static WheelAxis ReadAxis(uint usage)
    {
        if (!GetVJDAxisExist(Device, usage) || !GetVJDAxisMin(Device, usage, out var min) ||
            !GetVJDAxisMax(Device, usage, out var max) || max <= min)
            throw new InvalidOperationException("In Configure vJoy, enable X, Y, Z, Rx and Ry axes on Device 1.");
        return new(min, max);
    }

    public void Write(Controls controls)
    {
        ObjectDisposedException.ThrowIf(!acquired, this);
        var report = WheelReport.FromControls(controls, axes);
        if (!UpdateVJD(Device, ref report)) throw new IOException("vJoy rejected the wheel report.");
    }
    public void Neutralize() => Write(Controls.Neutral);
    public void Dispose()
    {
        if (!acquired) return;
        try { Neutralize(); }
        finally { RelinquishVJD(Device); acquired = false; }
    }

    [DllImport("vJoyInterface")] private static extern bool DriverMatch(out ushort library, out ushort driver);
    [DllImport("vJoyInterface")] private static extern bool AcquireVJD(uint id);
    [DllImport("vJoyInterface")] private static extern void RelinquishVJD(uint id);
    [DllImport("vJoyInterface")] private static extern bool GetVJDAxisExist(uint id, uint usage);
    [DllImport("vJoyInterface")] private static extern bool GetVJDAxisMin(uint id, uint usage, out int min);
    [DllImport("vJoyInterface")] private static extern bool GetVJDAxisMax(uint id, uint usage, out int max);
    [DllImport("vJoyInterface")] private static extern int GetVJDButtonNumber(uint id);
    [DllImport("vJoyInterface")] private static extern bool UpdateVJD(uint id, ref WheelReport report);
}

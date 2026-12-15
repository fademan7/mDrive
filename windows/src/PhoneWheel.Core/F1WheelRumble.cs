using System.Buffers.Binary;

namespace PhoneWheel.Core;

// One telemetry writer. The ACK loop only reads the latest immutable cue.
// Times are monotonic milliseconds. Never use feedback to alter control input.
public sealed class F1WheelRumble
{
    private sealed record Cue(double Sample, double Session, byte Level, double Until, double PeakUntil);
    private Cue? cue;
    private readonly F1RaceState race = new();
    private uint? motionFrame;
    private uint carFrame;
    private double slipAt = double.NegativeInfinity;
    private float frontSlip, rearSlip;
    private int gear;
    private double mediumUntil, strongUntil;
    private long samples;
    public long Samples => Interlocked.Read(ref samples);
    private static bool Fresh(Cue c, double now) =>
        F1RaceState.Fresh(c.Sample, now, 150) && F1RaceState.Fresh(c.Session, now, 1500);
    public bool Connected(double now) => Volatile.Read(ref cue) is { } c && Fresh(c, now);
    public byte Read(double now, bool active)
    {
        var c = Volatile.Read(ref cue);
        if (!active || c == null || !Fresh(c, now)) return 0;
        return now < c.PeakUntil ? (byte)3 : now < c.Until ? c.Level : (byte)0;
    }

    private void Silence()
    {
        Volatile.Write(ref cue, null);
        slipAt = double.NegativeInfinity;
        gear = 0;
        mediumUntil = strongUntil = 0;
    }

    public bool Ingest(ReadOnlySpan<byte> data, double now)
    {
        if (data.Length < 29) return false;
        var id = data[6];
        var frame = BinaryPrimitives.ReadUInt32LittleEndian(data[23..]);
        if (id == 13)
        {
            // Motion Ex is player-only. Never let an old motion frame refresh a car sample.
            if (data.Length != 273 || BinaryPrimitives.ReadUInt16LittleEndian(data) != 2025 ||
                data[5] != 1 || data[27] != race.Player || (data[28] != 255 && data[28] >= 22) ||
                BinaryPrimitives.ReadUInt64LittleEndian(data[7..]) != race.Session || !race.Live(now) ||
                motionFrame is uint previous && !SafetyGate.IsNewer(frame, previous)) return false;
            var time = BinaryPrimitives.ReadSingleLittleEndian(data[15..]);
            if (!float.IsFinite(time) || time < 0) return false;
            Span<float> slips = stackalloc float[4];
            for (int i = 0; i < slips.Length; i++)
            {
                slips[i] = Math.Abs(BinaryPrimitives.ReadSingleLittleEndian(data[(93 + i * 4)..]));
                if (!float.IsFinite(slips[i])) return false;
            }
            rearSlip = Math.Max(slips[0], slips[1]);
            frontSlip = Math.Max(slips[2], slips[3]);
            motionFrame = frame;
            slipAt = now;
        }
        else
        {
            if (id is not (1 or 3 or 6)) return false;
            var generation = race.Generation;
            if (!race.Ingest(data, now)) return false;
            if (generation != race.Generation) { Silence(); motionFrame = null; }
            if (!race.Live(now)) { Silence(); return true; }
            if (id != 6) return true;
            Interlocked.Increment(ref samples);
            carFrame = frame;
            if (!Connected(now)) { gear = 0; mediumUntil = strongUntil = 0; }
            var surfaces = data.Slice(29 + race.Player * 60 + 56, 4);
            if (race.SpeedKph >= 10)
            {
                // Preserve short kerb contacts and gear changes across the 20 ms send tick.
                if (surfaces.ContainsAny((byte)1, (byte)7, (byte)11)) mediumUntil = now + 95;
                if (surfaces.ContainsAny((byte)4, (byte)5, (byte)6)) strongUntil = now + 95;
                if (gear > 0 && race.Gear > 0 && gear != race.Gear)
                    mediumUntil = Math.Max(mediumUntil, now + 55);
            }
            gear = race.Gear;
        }
        if (!F1RaceState.Fresh(race.TelemetryMs, now, 150)) return true;
        if (motionFrame is uint motion && unchecked((int)(motion - carFrame)) is >= -3 and <= 3 &&
            F1RaceState.Fresh(slipAt, now, 65) && race.SpeedKph >= 20 &&
            ((race.Brake >= .25f && Math.Max(frontSlip, rearSlip) >= .35f) ||
             (race.Throttle >= .3f && rearSlip >= .30f)))
            strongUntil = now + 90;

        var engine = race.SpeedKph < 70 && race.Throttle >= .18f && race.Rpm >= 5500;
        var level = mediumUntil > now ? (byte)2 : engine ? (byte)1 : (byte)0;
        Volatile.Write(ref cue, new Cue(race.TelemetryMs, race.SessionMs, level,
            level == 2 ? mediumUntil : race.TelemetryMs + 150, strongUntil));
        return true;
    }
}

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using PhoneWheel.Core;
using PhoneWheel.Host;

internal static class WheelRumbleTests
{
    private static byte[] Packet(byte kind, uint frame, ulong session = 7)
    {
        var data = new byte[kind switch { 1 => 753, 6 => 1352, 13 => 273, _ => 45 }];
        BinaryPrimitives.WriteUInt16LittleEndian(data, 2025);
        data[5] = 1; data[6] = kind; data[27] = 3; data[28] = 255;
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(7), session);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(23), frame);
        return data;
    }

    private static byte[] Car(uint frame, ushort speed = 120, byte surface = 0, float gas = 0, float brake = 0)
    {
        var data = Packet(6, frame);
        var p = data.AsSpan(29 + 3 * 60);
        BinaryPrimitives.WriteUInt16LittleEndian(p, speed);
        BinaryPrimitives.WriteSingleLittleEndian(p[2..], gas);
        BinaryPrimitives.WriteSingleLittleEndian(p[10..], brake);
        BinaryPrimitives.WriteUInt16LittleEndian(p[16..], 9000);
        p[59] = surface;
        return data;
    }

    public static void Cues()
    {
        var r = new F1WheelRumble();
        void Level(int now, int expected)
        {
            if (r.Read(now, true) != expected || r.Read(now, false) != 0)
                throw new Exception($"wheel cue at {now} expected {expected}");
        }
        r.Ingest(Car(1, 0, gas: .6f), 0); Level(0, 0);
        r.Ingest(Packet(1, 2), 1);
        r.Ingest(Car(3, 0, gas: .6f), 2); Level(2, 1);
        var other = Car(4); other[29 + 56] = 1;
        r.Ingest(other, 12); Level(12, 0);
        r.Ingest(Car(5, surface: 1), 30);
        r.Ingest(Car(6), 40); Level(80, 2); Level(126, 0);
        r.Ingest(Car(7, surface: 4), 140); Level(140, 3);
        if (r.Ingest(Car(7, surface: 4), 215)) throw new Exception("duplicate");
        Level(235, 0);
        r.Ingest(Car(8, brake: .7f), 250);
        var motion = Packet(13, 8);
        BinaryPrimitives.WriteSingleLittleEndian(motion.AsSpan(101), -.8f);
        r.Ingest(motion, 251); Level(251, 3);
        var pause = Packet(1, 9); pause[43] = 1;
        r.Ingest(pause, 255); Level(255, 0);
        r.Ingest(Packet(1, 10), 260); Level(260, 0);
        r.Ingest(Car(11, gas: 1), 265); Level(265, 0);
        motion = Packet(13, 11);
        BinaryPrimitives.WriteSingleLittleEndian(motion.AsSpan(93), .55f);
        r.Ingest(motion, 267); Level(267, 3);
        r.Ingest(Car(12, 0, gas: .6f), 370); Level(370, 1);
        if (r.Ingest(Car(13, gas: float.NaN), 490)) throw new Exception("invalid");
        Level(520, 0);
        r.Ingest(Car(14, surface: 1), 525); Level(525, 2);
        var flashback = Packet(3, 15); "FLBK"u8.CopyTo(flashback.AsSpan(29));
        r.Ingest(flashback, 530); Level(530, 0);
        r.Ingest(Packet(1, 16), 535); r.Ingest(Car(17, surface: 1), 540); Level(540, 2);
        r.Ingest(Packet(1, 1, session: 8), 550); Level(550, 0);
        r.Ingest(Packet(1, 18), 560); r.Ingest(Car(19, surface: 1), 2050);
        Level(2050, 2); Level(2060, 0);
        r.Ingest(Packet(1, 20), 2080);
        var fourth = Car(21); fourth[29 + 3 * 60 + 15] = 4;
        var fifth = Car(22); fifth[29 + 3 * 60 + 15] = 5;
        r.Ingest(fourth, 2090); Level(2090, 0);
        r.Ingest(fifth, 2140); Level(2140, 2); Level(2195, 0);
        var spectator = Packet(1, 23); spectator[44] = 1;
        r.Ingest(spectator, 2200); r.Ingest(Car(24, surface: 4), 2220); Level(2220, 0);
        r.Ingest(Packet(1, 25), 2230); r.Ingest(Car(26, brake: 1), 2240);
        var badMotion = Packet(13, 26);
        BinaryPrimitives.WriteSingleLittleEndian(badMotion.AsSpan(93), float.NaN);
        if (r.Ingest(badMotion, 2250)) throw new Exception("invalid motion");
        var oldMotion = Packet(13, 19);
        BinaryPrimitives.WriteSingleLittleEndian(oldMotion.AsSpan(101), -.9f);
        r.Ingest(oldMotion, 2255); Level(2255, 0);
    }

    public static void SharedFeed()
    {
        var tcp = new TcpListener(IPAddress.Loopback, 0); tcp.Start();
        int port = ((IPEndPoint)tcp.LocalEndpoint).Port; tcp.Stop();
        using var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var endpoint = (IPEndPoint)probe.Client.LocalEndPoint!;
        probe.Close();
        using var sender = new UdpClient();
        using var feed = new F1WheelFeed(endpoint.Port);
        using var service = new WendyService(IPAddress.Loopback, new byte[32], port, endpoint.Port, wheelFeed: feed);
        uint frame = 0;
        foreach (var enabled in new[] { false, true, false })
        {
            service.SetEnabled(enabled);
            var expected = enabled ? 3 : 2;
            if (!SpinWait.SpinUntil(() => {
                sender.Send(Packet(1, ++frame), endpoint);
                sender.Send(Car(frame, surface: enabled ? (byte)4 : (byte)1), endpoint);
                Thread.Sleep(15);
                return feed.Read(true) == expected && feed.Read(false) == 0 &&
                    (enabled ? service.Display.Contains("Telemetry: Connected") : !service.Enabled);
            }, 3000)) throw new Exception($"shared UDP failed, {feed.Status}, {service.Display}");
        }
        Thread.Sleep(200);
        if (feed.Read(true) != 0) throw new Exception("stale rumble");
    }
}

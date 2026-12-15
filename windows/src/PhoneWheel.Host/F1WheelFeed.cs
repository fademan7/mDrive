using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using PhoneWheel.Core;

namespace PhoneWheel.Host;

// Wheel mode owns the single F1 port for its lifetime, even with voice off.
// A slow voice consumer can drop telemetry without stalling feedback or controls.
internal sealed class F1WheelFeed : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly Task pump;
    private readonly F1WheelRumble rumble = new();
    private volatile Channel<UdpReceiveResult>? subscriber;
    private volatile bool unavailable;
    public F1WheelFeed(int port) => pump = Task.Run(() => Run(port, stop.Token));
    public byte Read(bool active) => rumble.Read(Environment.TickCount64, active);
    public string Status => unavailable ? "Port unavailable" :
        rumble.Connected(Environment.TickCount64) ? $"Connected · {rumble.Samples} samples" : "Waiting";

    public async Task Forward(Action<UdpReceiveResult> consume, CancellationToken token)
    {
        var queue = Channel.CreateBounded<UdpReceiveResult>(new BoundedChannelOptions(64)
            { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.DropOldest });
        subscriber = queue;
        try { await foreach (var packet in queue.Reader.ReadAllAsync(token)) consume(packet); }
        finally { subscriber = null; }
    }

    private async Task Run(int port, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
                udp.Client.ReceiveBufferSize = 65536;
                unavailable = false;
                IPEndPoint? source = null;
                long sourceAt = 0;
                while (!token.IsCancellationRequested)
                {
                    var packet = await udp.ReceiveAsync(token);
                    var now = Environment.TickCount64;
                    if (source != null && !packet.RemoteEndPoint.Equals(source) && now - sourceAt < 3000) continue;
                    if (rumble.Ingest(packet.Buffer, now)) { source = packet.RemoteEndPoint; sourceAt = now; }
                    if (packet.Buffer.Length >= 29 && packet.Buffer[6] is 1 or 2 or 3 or 5 or 6 or 7 or 10)
                        subscriber?.Writer.TryWrite(packet);
                }
            }
            catch (SocketException) { unavailable = true; await Task.Delay(1500, token); }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        try { pump.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
        stop.Dispose();
    }
}

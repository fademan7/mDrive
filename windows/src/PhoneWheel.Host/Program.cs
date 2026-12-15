using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using PhoneWheel.Core;
using PhoneWheel.Output.ViGEm;
using PhoneWheel.Host;

Console.OutputEncoding = Encoding.UTF8;
var interactive = args.Length == 0;
int exitCode;
try { exitCode = await RunAsync(args, interactive); }
catch (Exception ex)
{
    Console.Error.WriteLine($"Unable to start receiver: {ex.Message}");
    Console.Error.WriteLine("Close any running receiver and try again.");
    exitCode = 1;
}
if ((interactive || args.Contains("--qr")) && exitCode == 1) MessageBox.Show("mDrive could not start. Close other receivers and check the network.","mDrive");
return exitCode;

static async Task<int> RunAsync(string[] args, bool interactive)
{
if(args.Length==2 && args[0]=="--vosk-worker")return VoskSpeechWorker.Run(args[1]);
if(args.Length==2 && args[0]=="--speech-benchmark")return VoskSpeechBenchmark.Run(args[1]);
if(args.Length==2 && args[0]=="--speech-stream-test")return VoskSpeechBenchmark.Stream(args[1]);
if(args.Contains("--voice-probe")) {
    using var synth=new System.Speech.Synthesis.SpeechSynthesizer();
    Console.WriteLine("Offline English model: "+(File.Exists(Path.Combine(VoskSpeechWorker.ModelPath,"am","final.mdl"))?"installed":"missing"));
    Console.WriteLine("English output voices: "+synth.GetInstalledVoices().Count(v=>v.Enabled&&v.VoiceInfo.Culture.TwoLetterISOLanguageName=="en"));
    return 0;
}
if (args.Any(a => a.StartsWith("--ocr-", StringComparison.OrdinalIgnoreCase))) {
    Console.Error.WriteLine("OCR was removed. Use F1 game radio; LB pauses Wendy."); return 3;
}
if (args.Contains("--usb") || args.Contains("--usb-test")) {
    Console.Error.WriteLine("USB mode was removed. Start mDrive normally for Wi-Fi pairing."); return 3;
}
var port = int.TryParse(GetOption(args, "--port"), out var p) ? p : 26760;
var showWindow = interactive || args.Contains("--qr");
var backend = GetOption(args, "--backend") ?? (showWindow ? OutputPicker.Choose() : "vigem");
if (backend == null) return 0;
// Installer guard only. No controller lock or change to session admission.
using var installGuard=backend is "vigem" or "wheel"?new Mutex(false,"Local\\mDrive.Receiver"):null;
var monitor = interactive || args.Contains("--monitor") || args.Contains("--qr");
var session = ulong.TryParse(GetOption(args, "--session-hex"), System.Globalization.NumberStyles.HexNumber, null, out var configuredSession)
    ? configuredSession : RandomNonZeroUInt64();
var key = GetOption(args, "--key-base64") is string configuredKey ? Convert.FromBase64String(configuredKey) : RandomNumberGenerator.GetBytes(32);
if (session == 0 || key.Length != 32) { Console.Error.WriteLine("Session must be nonzero and key must decode to 32 bytes."); return 1; }
var runSeconds = double.TryParse(GetOption(args, "--run-seconds"), out var configuredSeconds) ? configuredSeconds : 0;
var bindAddress = IPAddress.TryParse(GetOption(args, "--bind"), out var parsedAddress) ? parsedAddress : FindLocalAddress();
// Bind before creating the virtual controller so a second instance fails cleanly.
using IReceiverTransport socket = new WifiTransport(bindAddress, port);
IGamepadOutput output;
try
{
    output = backend switch
    {
        "null" => new NullGamepadOutput(),
        "csv" => new CsvGamepadOutput(GetOption(args, "--csv") ?? "host-output.csv"),
        "vigem" => new ViGEmGamepadOutput(),
        "wheel" => new VJoyWheel(),
        _ => throw new ArgumentException("Backend must be null, csv, vigem or wheel.")
    };
}
catch (Exception ex)
{
    Console.Error.WriteLine($"OUTPUT ERROR: {ex.GetType().Name}: {ex.Message}");
    if (showWindow) MessageBox.Show(ex.Message, $"mDrive · {backend} output");
    return 2;
}

if (!monitor)
    Console.WriteLine($"protocol=PWR1 pcIp={bindAddress} pcPort={port} sessionIdHex={session:X16} keyBase64={Convert.ToBase64String(key)}");
Console.WriteLine("PhoneWheel receiver | Keep this window open and connect the phone app.");
Console.WriteLine($"Output: {backend} | Transport: Wi-Fi UDP | Port: {port}");
Console.WriteLine($"PC IP       : {bindAddress}");
Console.WriteLine($"Session hex : {session:X16}");
Console.WriteLine($"Key Base64  : {Convert.ToBase64String(key)}");
Console.WriteLine("Enter these values in the phone connection settings. Never share or log the key.");
Console.WriteLine("Use the same Wi-Fi network. Allow only private networks in Windows Firewall.");

Console.WriteLine("Hold the wheel level and release controls to start. Brief proven jitter recovers automatically; hard faults require neutral. Exit: Q or Ctrl+C.");
Console.WriteLine( "If the app was closed, restart receiver and scan its new QR in Options.");
if (bindAddress.Equals(IPAddress.Loopback)) Console.WriteLine("No LAN address. Connect Wi-Fi and restart receiver.");
using var stop = new CancellationTokenSource();
using var pcVoice=new WindowsWendyVoice();
var telemetryPort = int.TryParse(GetOption(args, "--telemetry-port"), out var tp) && tp is > 0 and <= 65535 ? tp : 20777;
using var wheelFeed = output is VJoyWheel ? new F1WheelFeed(telemetryPort) : null;
using var wendy = new WendyService(bindAddress, key,
    int.TryParse(GetOption(args, "--engineer-port"), out var ep) ? ep : 26762,
    telemetryPort, pcVoice, wheelFeed);
var audio=WendyAudioPreferences.Load();wendy.ConfigureAudio(audio.Input,audio.Output,audio.Volume,audio.Voice);
if (args.Contains("--engineer")) wendy.SetEnabled(true);
using var pairingWindow = interactive || args.Contains("--qr")
    ? new PairingWindow(PairingPayload.Create(bindAddress, port, session, key), $"{bindAddress}:{port}", output.Name, () => { if (!stop.IsCancellationRequested) stop.Cancel(); }, wendy,args.Contains("--audio-check")) : null;
if (runSeconds > 0) stop.CancelAfter(TimeSpan.FromSeconds(runSeconds));
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
var diagnosticDirectory = GetOption(args, "--diagnostics-dir") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "mDrive", "diagnostics", "controller");
using var flight = new ControllerFlightRecorder(diagnosticDirectory);
var gate = new SafetyGate(session, key, flight: flight);
await using var worker = new GamepadWorker(output, flight);
worker.OutputError += ex => { gate.OutputFailed(); Console.Error.WriteLine($"OUTPUT ERROR: {ex.Message}"); };
IPEndPoint? phone = null;
long receivedPackets = 0;
long rejectedPackets = 0;
uint outboundSequence = 0;
var started = Stopwatch.GetTimestamp();
double NowMs() => Stopwatch.GetElapsedTime(started).TotalMilliseconds;
ulong NowUs() => checked((ulong)(NowMs() * 1000));


var receive = CriticalLoop.Run("mDrive controller receive", () =>
{
    while (!stop.IsCancellationRequested)
    {
        UdpReceiveResult result;
        try { result = socket.Receive(stop.Token); }
        catch (OperationCanceledException) { break; }
        catch (SocketException) when (!stop.IsCancellationRequested)
        {
            // Windows can surface an ICMP port-unreachable from a departed
            // phone as WSAECONNRESET. It is a disconnect, not a host crash;
            // the independent watchdog releases the controls.
            flight.Record(new(ControlEvent.TransportError));
            stop.Token.WaitHandle.WaitOne(5);
            continue;
        }
        try
        {
            Interlocked.Increment(ref receivedPackets);
            var kind = Pwr1Codec.PeekAuthenticatedHeader(result.Buffer, key, session).Kind;
            if (kind == PacketKind.Hello)
            {
                if ((phone is null || !gate.GetDiagnostics(NowMs()).HasRecentInput) && gate.AcceptInitialHello(result.Buffer, reconnect: phone != null))
                {
                    phone = result.RemoteEndPoint;
                    wendy.ControllerReconnected();
                    Console.WriteLine("Wi-Fi authenticated · waiting for neutral");
                }
                continue;
            }
            if (kind is not (PacketKind.Control or PacketKind.ControlLook) || phone is null || !result.RemoteEndPoint.Equals(phone)) {
                flight.Record(new(ControlEvent.Reject, Accepted: false, Rejection: PacketRejection.Peer)); continue;
            }
            if(gate.Ingest(result.Buffer, NowMs()))
                wendy.ControllerRadio((System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(result.Buffer.AsSpan(Pwr1Codec.HeaderSize+12)) & 0x0100)!=0);
        }
        catch (ProtocolException ex) { Interlocked.Increment(ref rejectedPackets); flight.Record(new(ControlEvent.Reject, Accepted: false, Rejection: SafetyGate.Classify(ex))); }
    }
});

var outputWasStalled = false;
var watchdog = CriticalLoop.Start("mDrive safety watchdog", 4, stop.Token, () => {
    var writeAge = worker.LastWriteAgeMs;
    if (worker.Faulted || writeAge > 150) gate.OutputFailed();
    if (writeAge > 150 && !outputWasStalled) flight.Record(new(ControlEvent.OutputStall, WriteAgeMs: writeAge), true);
    outputWasStalled = writeAge > 150;
    worker.Publish(gate.Tick(NowMs()));
});

var rumbleActive = false;
var lastHapticMs = double.NegativeInfinity;
long hapticPackets = 0;
byte transmittedRumble = 0;
    // More frequent ACK challenges tolerate isolated lost Wi-Fi replies without
    // increasing the 100 ms freshness window or the 150 ms safety timeout.
var status = CriticalLoop.Start("mDrive ACK and haptics", 20, stop.Token, () =>
    {
        if (phone is null) return;
        var seq = unchecked(++outboundSequence);
        var header = new PacketHeader(PacketKind.Status, session, seq, NowUs(), gate.LastAcceptedSequence);
        var health = gate.GetDiagnostics(NowMs());
        var outputUnavailable = worker.Faulted || worker.LastWriteAgeMs is > 150;
        var frame = new StatusFrame(header, health.Armed && !outputUnavailable ? HostState.Active : HostState.Released, outputUnavailable ? ReleaseReason.OutputError : health.Reason);
        gate.NoteServerSend(seq, NowMs());
        flight.Record(new(ControlEvent.StatusSend, Sequence: seq, Ack: header.AckSequence, Armed: health.Armed, Release: frame.Reason));
        try { socket.Send(Pwr1Codec.EncodeStatus(frame, key), phone, stop.Token); }
        catch (SocketException) when (!stop.IsCancellationRequested) { return; }
        if (NowMs() - lastHapticMs < 20) return;
        lastHapticMs = NowMs();
        var level = output is ViGEmGamepadOutput pad ? pad.ReadRumbleLevel(gate.Armed)
            : wheelFeed?.Read(gate.Armed && !outputUnavailable) ?? (byte)0;
        if (level != 0 || rumbleActive)
        {
            seq = unchecked(++outboundSequence);
            var hapticHeader = new PacketHeader(PacketKind.Haptic, session, seq, NowUs(), gate.LastAcceptedSequence);
            var haptic = new HapticFrame(hapticHeader, level == 0 ? HapticEvent.Stop : HapticEvent.GamepadRumble,
                level, level == 0 ? (ushort)0 : (ushort)100);
            gate.NoteServerSend(seq, NowMs());
            try { socket.Send(Pwr1Codec.EncodeHaptic(haptic, key), phone, stop.Token); Interlocked.Increment(ref hapticPackets); transmittedRumble = level; }
            catch (SocketException) when (!stop.IsCancellationRequested) { }
        }
        rumbleActive = level != 0;
});

// Console rendering is separate from networking and the 4 ms watchdog.
var display = Task.Run(async () =>
{
    if (!monitor) return;
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
    while (await timer.WaitForNextTickAsync(stop.Token))
    {
        var diagnostic = gate.GetDiagnostics(NowMs());
        var state = phone is null ? "Waiting for connection" : !diagnostic.HasRecentInput ? "Input stream lost · controls released" : diagnostic.Armed ? "Driving active" : $"Output blocked · {ExplainRelease(diagnostic.Reason)}";
        if (worker.Faulted) state = $"Gamepad output fault · retrying neutral ({worker.LastError})";
        else if (worker.LastWriteAgeMs is > 150) state = "Gamepad driver not responding · controls released";
        state = "Wi-Fi · " + state;
        string Values(Controls c) => $"Steering {c.Steer:P0}  Brake {c.Brake:P0}  Throttle {c.Throttle:P0}";
        var received = diagnostic.HasRecentInput ? Values(diagnostic.Received) : "No data (check connection / PC mode)";
        var line = $"{state}\nPhone input: {received}\nGame output: {Values(worker.Faulted ? Controls.Neutral : diagnostic.Output)}";
        line += $"\nStops {diagnostic.ReleaseCount} / {diagnostic.LastRelease} · Pad errors {worker.FailureCount} · ACK rejects {diagnostic.RejectedChallenges}";
        if (output is ViGEmGamepadOutput rumblePad) line += $"\nRumble: Xbox events {rumblePad.FeedbackCount} → phone packets {Interlocked.Read(ref hapticPackets)} · level {transmittedRumble}";
        if (wheelFeed != null) line += $"\nF1 rumble · {wheelFeed.Status} → phone packets {Interlocked.Read(ref hapticPackets)} · level {transmittedRumble}";
        line += $"\nRX max {gate.MaxReceiveGapMs:F0} ms · Write max {worker.MaxWriteMs:F1} ms · Trace {(flight.LastFile == null ? "armed" : "saved")} / dropped {flight.Dropped} / save errors {flight.SaveFailures}";
        if (phone is null) line += $"\nPackets received {Interlocked.Read(ref receivedPackets)} · Authentication rejected {Interlocked.Read(ref rejectedPackets)} (check new QR / connection mode)";
        pairingWindow?.Update(line);
        if (Console.IsOutputRedirected) Console.WriteLine(line);
        else Console.Write("\r" + line.Replace("\n", " | ") + "    ");
    }
}, stop.Token);

// Any failing worker cancels its peers, allowing the controller to be disposed.
async Task Supervise(Task task)
{
    try { await task; }
    catch { stop.Cancel(); throw; }
}
try { await Task.WhenAll(new[] { receive, watchdog, status, display }.Select(Supervise)); }
catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
catch (SocketException) when (stop.IsCancellationRequested) { } // UDP ICMP may race an intentional shutdown.
finally { worker.Publish(Controls.Neutral); Console.WriteLine("\nReceiver stopped · controls released"); }
return 0;
}

static IPAddress FindLocalAddress()
{
    var adapters = NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork));
    foreach (var adapter in adapters)
    foreach (var address in adapter.GetIPProperties().UnicastAddresses)
    {
        var ip = address.Address;
        if (ip.AddressFamily == AddressFamily.InterNetwork && !ip.ToString().StartsWith("169.254.")) return ip;
    }
    return IPAddress.Loopback;
}

static string ExplainRelease(ReleaseReason reason) => reason switch {
    ReleaseReason.User => "release controls and center to start",
    ReleaseReason.Sensor => "check sensor / centering",
    ReleaseReason.Calibration => "waiting for auto center / neutral",
    ReleaseReason.Inactive => "keep the phone app visible",
    ReleaseReason.Timeout => "connection lost · check receiver",
    ReleaseReason.Recovering => "neutral · verifying fresh input for recovery",
    ReleaseReason.OutputError => "virtual gamepad error",
    _ => reason.ToString()
};

static string? GetOption(string[] values, string name)
{
    var index = Array.IndexOf(values, name);
    return index >= 0 && index + 1 < values.Length ? values[index + 1] : null;
}
static ulong RandomNonZeroUInt64()
{
    ulong value;
    do { value = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8)); } while (value == 0);
    return value;
}

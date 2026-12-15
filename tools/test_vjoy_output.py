"""Exercise the actual local receiver and read back vJoy through Windows WinMM.

Close games first. Only run on a PC with a configured vJoy device 1.
"""
import argparse
import base64
import ctypes as ct
import hmac
import os
import socket
import struct
import subprocess
import time

from pwr1_mock_phone import CONTROL, HEADER, encode, decode_status


def telemetry(kind, frame, surface):
    data = bytearray(753 if kind == 1 else 1352)
    struct.pack_into("<HBBB", data, 0, 2025, 25, 1, 0)
    struct.pack_into("<BBQfIIBB", data, 5, 1, kind, 123, frame / 20, frame, frame, 0, 255)
    if kind == 6:
        struct.pack_into("<Hf", data, 29, 90 if surface else 0, .7)
        struct.pack_into("<H", data, 29 + 16, 9500)
        data[29 + 56] = surface
    return data


def decode_cue(data, session, key):
    if len(data) != 56 or not hmac.compare_digest(data[-16:], hmac.digest(key, data[:-16], "sha256")[:16]):
        raise ValueError("bad haptic size or MAC")
    if HEADER.unpack_from(data)[:5] != (b"PWR1", 1, 2, 8, session):
        raise ValueError("bad haptic header")
    event, level, lease, reserved = struct.unpack_from("<BBHI", data, HEADER.size)
    if reserved or (event, level, lease) not in [(0, 0, 0), (8, 1, 100), (8, 2, 100), (8, 3, 100)]:
        raise ValueError("bad haptic payload")
    return level


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("receiver")
    args = parser.parse_args()
    winmm = ct.WinDLL("winmm")
    matches = []
    for device in range(winmm.joyGetNumDevs()):
        caps = (ct.c_ubyte * 728)()  # JOYCAPSW
        if winmm.joyGetDevCapsW(device, ct.byref(caps), ct.sizeof(caps)) == 0:
            if bytes(caps[:4]) in (bytes.fromhex("3412adbe"), bytes.fromhex("3412fb0f")):
                matches.append(device)
    if len(matches) != 1:
        raise RuntimeError(f"Expected one Windows vJoy joystick, found {matches}")

    def read():
        info = (ct.c_uint32 * 13)(52, 0xff)  # JOYINFOEX, JOY_RETURNALL
        if winmm.joyGetPosEx(matches[0], ct.byref(info)):
            raise RuntimeError("Windows could not read vJoy")
        return tuple(round(v / 65535, 3) for v in info[2:5])

    addr = ("127.0.0.1", 28773)
    key = os.urandom(32)
    session = int.from_bytes(os.urandom(8), "little") or 1
    feed = ("127.0.0.1", 28774)
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock, subprocess.Popen(
        [args.receiver, "--backend", "wheel", "--bind", addr[0], "--port", str(addr[1]),
         "--telemetry-port", str(feed[1]),
         "--run-seconds", "7", "--session-hex", f"{session:X}", "--key-base64", base64.b64encode(key).decode()],
        stdout=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW
    ) as host:
        sock.settimeout(.1)
        seq = 0
        for _ in range(40):
            if host.poll() is not None:
                raise RuntimeError("Receiver exited before pairing")
            seq += 1
            sock.sendto(encode(0, session, seq, 0, b"", key), addr)
            try:
                ack = decode_status(sock.recv(128), session, key)[0]
                break
            except (socket.timeout, ConnectionResetError):
                time.sleep(.05)
                continue
        else:
            raise RuntimeError("No receiver ACK")
        cues, frame = [], 0
        def drive(steer, gas, brake, arm, seconds, surface=None):
            nonlocal seq, ack, frame
            until = time.monotonic() + seconds
            next_frame = time.monotonic()
            while time.monotonic() < until:
                if surface is not None and time.monotonic() >= next_frame:
                    frame += 1
                    if frame % 10 == 1:
                        sock.sendto(telemetry(1, frame, surface), feed)
                    sock.sendto(telemetry(6, frame, surface), feed)
                    next_frame += .05
                seq += 1
                payload = CONTROL.pack(steer, gas, brake, 0, 14 | arm, 1)
                sock.sendto(encode(1, session, seq, ack, payload, key), addr)
                packet = sock.recv(128)
                while packet[5] == 2:
                    cues.append(decode_cue(packet, session, key))
                    packet = sock.recv(128)
                ack, _, active, reason = decode_status(packet, session, key)
                if frame and not active:
                    raise AssertionError(f"Unexpected control release during feedback: {reason}")
        def verify(label, expected):
            actual = read()
            print(label, actual)
            if any(abs(a - b) > .012 for a, b in zip(actual, expected)):
                raise AssertionError(f"{label} expected {expected}, got {actual}")
        drive(0, 0, 0, False, .55)
        drive(0, 0, 0, True, .15)
        for steer, gas, brake in [(-1, 0, 1), (-.5, .3, .7), (0, 1, 1), (.5, .7, .3), (1, 1, 0)]:
            drive(steer, gas, brake, True, .15)
            verify(f"steer={steer} throttle={gas} brake={brake}", ((steer + 1) / 2, gas, brake))
        for surface, expected in [(0, 1), (1, 2), (4, 3), (None, 0)]:
            cues.clear()
            drive(.5, .7, .3, True, .35, surface)
            if not cues or cues[-1] != expected:
                raise AssertionError(f"Expected level {expected}, received {cues}")
            verify(f"20 Hz F1, Wendy off, level {expected}, {len(cues)} packets", (.75, .7, .3))
        drive(.5, .7, .3, True, .25, 4)
        sock.settimeout(.5)
        while True:
            packet = sock.recv(128)
            if packet[5] == 2 and decode_cue(packet, session, key) == 0:
                break
            if host.poll() is not None:
                raise AssertionError("missing stop on input timeout")
        time.sleep(.1)
        verify("packet timeout releases held controls", (.5, 0, 0))
        if host.wait(timeout=9):
            raise RuntimeError("Receiver shutdown failed")


if __name__ == "__main__":
    main()

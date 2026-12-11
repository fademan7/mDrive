"""Exercise the actual local receiver and read back vJoy through Windows WinMM.

Close games first. Only run on a PC with a configured vJoy device 1.
"""
import argparse
import base64
import ctypes as ct
import os
import socket
import subprocess
import time

from pwr1_mock_phone import CONTROL, encode, decode_status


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
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock, subprocess.Popen(
        [args.receiver, "--backend", "wheel", "--bind", addr[0], "--port", str(addr[1]),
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
        def drive(steer, gas, brake, arm, seconds):
            nonlocal seq, ack
            until = time.monotonic() + seconds
            while time.monotonic() < until:
                seq += 1
                payload = CONTROL.pack(steer, gas, brake, 0, 14 | arm, 1)
                sock.sendto(encode(1, session, seq, ack, payload, key), addr)
                ack = decode_status(sock.recv(128), session, key)[0]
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
        time.sleep(.35)
        verify("packet timeout releases held controls", (.5, 0, 0))
        if host.wait(timeout=9):
            raise RuntimeError("Receiver shutdown failed")


if __name__ == "__main__":
    main()

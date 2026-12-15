# mDrive Wheel · F1 25 / 2026 Season Pack

[mdrive_wheel.xml](mdrive_wheel.xml) describes the five axes and twelve buttons exposed by the phone. It uses F1 action names and the USB identifier reported by the test PC, VID 1234 / PID BEAD. It is a binding reference for creating a custom control scheme. Steam Workshop requires a scheme saved in F1. Copying this file into the game directory does not register a device.

Start the receiver in **Wheel** mode, pair the phone and create a separate custom scheme in **Settings → Controls, Vibration & Force Feedback**. Keep the original scheme. Bind the following inputs and save the copy as **mDrive Wheel**. The table uses Windows button numbers. The XML uses zero-based DirectInput indices.

| Phone | vJoy | Driving | Menus |
|---|---|---|---|
| Rotate left / right | X − / + | Steer left / right | |
| Throttle | Y + | Accelerate | Right trigger |
| Brake | Z + | Brake | Left trigger |
| Stick left / right | Rx − / + | Look left / right | Right stick left / right |
| Stick up / down | Ry − / + | Next camera / look back | Right stick up / down |
| D-pad up / down / left / right | 1 / 2 / 3 / 4 | MFD navigation | Navigate |
| Start | 5 | Pause | Start |
| Back | 6 | Replay / flashback | Special |
| LB | 9 | Radio | Left shoulder |
| RB | 10 | Overtake / pit turn-in | Right shoulder |
| A | 13 | Gear up / clutch | Accept |
| B | 14 | MFD | Back |
| X | 15 | Gear down | Extra 1 |
| Y | 16 | DRS / pit limiter | Extra 2 |

The dual assignments are for separate driving contexts. The available actions depend on the season and game mode. If F1 reports a conflict, check it before saving. Verify that both pedals rest at zero and reach 100% independently in calibration. Check right-stick direction before driving. For Wheel vibration, use the 0.5.21 receiver and [F1 UDP settings](../../README.md#configure-f1-telemetry).

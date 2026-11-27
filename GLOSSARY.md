# AudioShare

A WPF app that captures the audio Windows sends to one device (the relay device) and simultaneously mirrors it to two earphone endpoints, so two people can hear identical audio with no perceptible delay between them.

## Language

**Relay Device**:
The Windows audio endpoint used as the WASAPI loopback capture point. Windows routes all system audio to this device; the app captures that stream and fans it out. The relay device is muted by the app during routing so it does not audibly play — it acts as a silent pipe.
_Avoid_: Master Source, capture source, source device

**Earphone A / Earphone B**:
The two output endpoints that receive the captured audio. Both play identical audio simultaneously. Neither is a "source" — they are pure destinations.
_Avoid_: Device A, Device B, output channel

**Loopback Capture**:
A WASAPI technique that reads the audio mix Windows is rendering to a specific render endpoint, without touching the microphone or any input device. Requires the target endpoint to be actively rendering audio.

**Fan-out**:
The act of writing the same captured audio buffer into two independent ring buffers, one per earphone, so each output pipeline is fully decoupled.

**Drift Guard**:
A background timer that trims each ring buffer back to its target latency whenever hardware clock skew causes it to grow. Prevents the two earphones from gradually drifting out of sync.

**Volume Ramp**:
A per-sample linear interpolation inside `FloatVolumeProvider` that moves the applied gain toward the target volume at a fixed step (~10 ms to traverse the full 0→1 range). Prevents audible clicks when the volume slider changes suddenly.

**Mute Recovery**:
A small JSON file written to `%LOCALAPPDATA%\AudioShare\mute_recovery.json` at routing start, holding the relay device's original mute state. On next launch the app reads this file and restores the state, guarding against crashes that leave the relay device muted permanently.
_Avoid_: recovery file, crash guard

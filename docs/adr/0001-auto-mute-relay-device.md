# Auto-mute the relay device during routing

The app uses WASAPI loopback capture, which requires Windows to actively render audio to a real endpoint. We designate one device (the **relay device** — typically the laptop speakers) as that capture point, but the user must not hear audio from it; only the two earphones should play. We therefore mute the relay device's endpoint volume when routing starts and restore the original mute state when routing stops. A recovery file (`%LOCALAPPDATA%\AudioShare\mute_recovery.json`) persists the original state so a crash cannot leave the relay device permanently muted.

## Considered Options

- **Virtual audio cable (e.g. VB-Cable)** — would avoid muting real hardware, but requires the user to install third-party software and configure Windows routing manually. Rejected: too much friction.
- **Change the Windows default output device** to an earphone so Windows routes audio there natively, then loopback-capture the earphone. Rejected: changes the user's system audio default mid-session and disrupts other apps.
- **Auto-mute the relay device** — no extra software, fully reversible, crash-safe via recovery file. Accepted.

## Consequences

The relay device (speakers) is silenced while routing. If the user wants to use the laptop speakers for something else, they must stop sharing first.

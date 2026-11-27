# 🎧 AudioShare

Mirror audio to two earphones simultaneously — perfect for watching something together.

AudioShare captures the audio Windows sends to one device (the **relay device** — typically your laptop speakers) and fans it out to two earphones in real time. Both earphones stay perfectly in sync because they draw from the same loopback capture clock.

---

## Download & Run

1. Go to the [**Releases**](../../releases) page and download `AudioShare-vX.X.X-win-x64.zip`.
2. **Extract the zip** anywhere (e.g. your Desktop or `C:\Program Files\AudioShare`).
3. Run **`AudioShare.exe`** inside the extracted folder.

   Windows will show a SmartScreen warning because the app is unsigned:

   > **Windows protected your PC**

   Click **More info → Run anyway**. This is expected for open-source tools without a paid code-signing certificate.

> [!NOTE]
> Requires **Windows 10 or 11, 64-bit**. No .NET installation needed — the runtime is bundled.
>
> Keep all files in the zip together — the 5 `.dll` files next to `AudioShare.exe` are WPF rendering libraries required at runtime.

---

## How to Use

| Step | Setting | What to pick |
|------|---------|-------------|
| 1 | **Relay Device** | Your laptop speakers (or any spare output you don't mind being silenced) |
| 2 | **Earphone A** | First earphone |
| 3 | **Earphone B** | Second earphone |

Then press **▶ Start Audio Sharing**.

- The relay device is **muted automatically** while sharing — you won't hear it.
- It is **unmuted automatically** when you stop.
- If the app crashes, it restores the relay device's mute state on next launch.
- Adjust volume on each earphone independently with the sliders — changes apply live with a 10 ms fade to avoid clicks.
- Delay sliders are locked while sharing (they are baked in at start). Stop, adjust, then start again.

---

## How It Works

```
Windows audio → Relay Device (muted) ──loopback capture──▶ Earphone A
                                                       └──▶ Earphone B
```

AudioShare uses **WASAPI loopback capture** — a Windows API that reads the audio mix Windows is already rendering to a device, without touching any microphone. It then fans that stream into two independent ring buffers, one per earphone, so each output pipeline is completely decoupled and neither can stall the other.

A background **drift guard** trims each ring buffer every 250 ms to prevent the two earphones from gradually drifting out of sync due to hardware clock skew.

---

## Build from Source

```powershell
git clone https://github.com/rithinsai-dev/AudioShare.git
cd AudioShare/AudioShare
dotnet build          # debug build
dotnet publish -c Release -r win-x64 --self-contained   # release .exe
```

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

---

## License

MIT — see [LICENSE](LICENSE).

using System;
using System.IO;
using System.Text.Json;

namespace AudioShare
{
    /// <summary>
    /// Persists the relay device's original mute state to disk so a crash cannot
    /// leave it muted permanently.  Written on routing start, deleted on clean stop.
    /// On next launch the app calls TryRestore() before showing the main window.
    /// </summary>
    internal static class MuteStatePersistence
    {
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AudioShare", "mute_recovery.json");

        private record RecoveryRecord(string DeviceId, bool WasMuted);

        public static void Save(string deviceId, bool wasMuted)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var json = JsonSerializer.Serialize(new RecoveryRecord(deviceId, wasMuted));
                File.WriteAllText(FilePath, json);
            }
            catch (Exception ex)
            {
                DiagLog.Write("MuteStatePersistence.Save failed (non-fatal): " + ex.Message);
            }
        }

        public static void Clear()
        {
            try { File.Delete(FilePath); }
            catch { /* best-effort */ }
        }

        /// <summary>
        /// Called on app startup.  If a recovery file exists, tries to unmute the
        /// recorded device (the app crashed last run with the relay device muted).
        /// Returns a human-readable message to surface in the UI, or null if nothing
        /// needed restoring.
        /// </summary>
        public static string? TryRestore(NAudio.CoreAudioApi.MMDeviceEnumerator enumerator)
        {
            if (!File.Exists(FilePath)) return null;
            try
            {
                var json = File.ReadAllText(FilePath);
                var rec = JsonSerializer.Deserialize<RecoveryRecord>(json);
                if (rec == null) { Clear(); return null; }

                try
                {
                    var device = enumerator.GetDevice(rec.DeviceId);
                    device.AudioEndpointVolume.Mute = rec.WasMuted;
                    Clear();
                    return rec.WasMuted
                        ? null   // it was muted before we started — no message needed
                        : $"⚠ The app didn't exit cleanly last time. '{device.FriendlyName}' has been unmuted.";
                }
                catch
                {
                    // Device may no longer be connected — still clear the file.
                    Clear();
                    return null;
                }
            }
            catch
            {
                Clear();
                return null;
            }
        }
    }
}

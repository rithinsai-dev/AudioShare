using System;
using System.Collections.Generic;
using NAudio.CoreAudioApi;

namespace AudioShare
{
    /// <summary>WPF-friendly device wrapper (tuples don't bind to DisplayMemberPath).</summary>
    public class DeviceInfo
    {
        public MMDevice Device { get; }
        public string Name { get; }
        public DeviceInfo(MMDevice device) { Device = device; Name = device.FriendlyName; }
        public override string ToString() => Name;
    }

    /// <summary>Enumerates active render endpoints for the UI.</summary>
    public static class DeviceEnumeration
    {
        // PKEY_Device_ContainerId. Endpoints that belong to the same physical
        // device (a Bluetooth headset's A2DP "Headphones" and "Hands-Free"
        // endpoints, for example) share this GUID.
        private static readonly PropertyKey ContainerIdKey =
            new PropertyKey(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);

        // PKEY_Device_EnumeratorName — "BTHENUM"/"BTHHFENUM" for Bluetooth endpoints.
        private static readonly PropertyKey EnumeratorNameKey =
            new PropertyKey(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 24);

        private static readonly Guid NoContainer =
            new Guid("00000000-0000-0000-ffff-ffffffffffff");

        public static List<DeviceInfo> GetOutputDevices()
        {
            var result = new List<DeviceInfo>();
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                result.Add(new DeviceInfo(device));
            return result;
        }

        public static MMDevice? GetDefaultOutputDevice()
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
            }
            catch { return null; }
        }

        /// <summary>
        /// Physical-device container id, or null when Windows reports the
        /// "no container" placeholder. Equal ids mean the two endpoints are the
        /// same hardware (e.g. Bluetooth Headphones + Hands-Free).
        /// </summary>
        public static Guid? GetContainerId(MMDevice device)
        {
            try
            {
                if (device.Properties[ContainerIdKey]?.Value is Guid id &&
                    id != Guid.Empty && id != NoContainer)
                    return id;
            }
            catch { /* property store is best-effort */ }
            return null;
        }

        /// <summary>
        /// Returns true only when two endpoints share the same physical container AND
        /// at least one of them is Bluetooth.  Wired endpoints on the same chip
        /// (e.g. Realtek speakers + 3.5 mm headphone jack) share a ContainerId but
        /// Windows does NOT force-switch between them, so they can be used together
        /// without the Bluetooth A2DP↔Hands-Free profile conflict.
        /// </summary>
        public static bool SamePhysicalDevice(MMDevice? a, MMDevice? b)
        {
            if (a == null || b == null || a.ID == b.ID) return false;
            var containerA = GetContainerId(a);
            var containerB = GetContainerId(b);
            if (!containerA.HasValue || !containerB.HasValue || containerA.Value != containerB.Value)
                return false;
            // Only the Bluetooth profile-switch is dangerous; wired shared-chip
            // endpoints (Realtek speakers vs. headphone jack) are safe to use together.
            return IsBluetooth(a) || IsBluetooth(b);
        }

        public static bool IsBluetooth(MMDevice device)
        {
            try
            {
                var enumeratorName = device.Properties[EnumeratorNameKey]?.Value as string;
                return enumeratorName != null &&
                       enumeratorName.StartsWith("BTH", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }
}

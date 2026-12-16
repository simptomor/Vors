using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace Vors
{
    internal static class Audio
    {
        public static int Read(out bool muted)
        {
            bool value = false;
            int level = WithEndpoint(endpoint =>
            {
                float scalar;
                endpoint.GetMasterVolumeLevelScalar(out scalar);
                endpoint.GetMute(out value);
                return (int)Math.Round(scalar * 100);
            });
            muted = value;
            return level;
        }

        public static void Set(int level)
        {
            WithEndpoint(endpoint =>
            {
                endpoint.SetMasterVolumeLevelScalar(level / 100f, IntPtr.Zero);
                return true;
            });
        }

        public static void ToggleMute()
        {
            WithEndpoint(endpoint =>
            {
                bool muted;
                endpoint.GetMute(out muted);
                endpoint.SetMute(!muted, IntPtr.Zero);
                return true;
            });
        }

        public static string DefaultCaptureId()
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                enumerator.GetDefaultAudioEndpoint(1, 1, out device); // eCapture, eMultimedia
                string id;
                device.GetId(out id);
                int suffix = id.LastIndexOf('{');
                return suffix >= 0 ? id.Substring(suffix) : id;
            }
            catch (COMException) { return ""; }
            finally
            {
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        private static T WithEndpoint<T>(Func<IAudioEndpointVolume, T> action)
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice device = null;
            object endpoint = null;
            try
            {
                // eRender, eMultimedia, CLSCTX_ALL
                enumerator.GetDefaultAudioEndpoint(0, 1, out device);
                Guid id = typeof(IAudioEndpointVolume).GUID;
                device.Activate(ref id, 23, IntPtr.Zero, out endpoint);
                return action((IAudioEndpointVolume)endpoint);
            }
            finally
            {
                if (endpoint != null) Marshal.ReleaseComObject(endpoint);
                if (device != null) Marshal.ReleaseComObject(device);
                Marshal.ReleaseComObject(enumerator);
            }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, int stateMask, out IntPtr devices);
            void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            void Activate(ref Guid id, int context, IntPtr activationParameters,
                [MarshalAs(UnmanagedType.IUnknown)] out object endpoint);
            void OpenPropertyStore(int access, out IntPtr properties);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            void RegisterControlChangeNotify(IntPtr callback);
            void UnregisterControlChangeNotify(IntPtr callback);
            void GetChannelCount(out uint channels);
            void SetMasterVolumeLevel(float level, IntPtr eventContext);
            void SetMasterVolumeLevelScalar(float level, IntPtr eventContext);
            void GetMasterVolumeLevel(out float level);
            void GetMasterVolumeLevelScalar(out float level);
            void SetChannelVolumeLevel(uint channel, float level, IntPtr eventContext);
            void SetChannelVolumeLevelScalar(uint channel, float level, IntPtr eventContext);
            void GetChannelVolumeLevel(uint channel, out float level);
            void GetChannelVolumeLevelScalar(uint channel, out float level);
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, IntPtr eventContext);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
        }
    }

    internal sealed class BrightnessDisplay
    {
        public readonly string Id;
        public readonly string Name;
        public int Level { get; set; }
        public readonly Func<int, int> Set;

        public BrightnessDisplay(string id, string name, int level, Func<int, int> set)
        {
            Id = id;
            Name = name;
            Level = level;
            Set = set;
        }

        public override string ToString() { return Name; }
    }

    internal static class Brightness
    {
        private const string MonitorNamespace = @"root\WMI";

        public static List<BrightnessDisplay> List()
        {
            var displays = new List<BrightnessDisplay>();
            try
            {
                using (var search = new ManagementObjectSearcher(MonitorNamespace,
                    "SELECT * FROM WmiMonitorBrightness WHERE Active = TRUE"))
                using (var results = search.Get())
                {
                    foreach (ManagementObject monitor in results)
                    using (monitor)
                    {
                        string id = (string)monitor["InstanceName"];
                        var levels = (byte[])monitor["Level"];
                        displays.Add(new BrightnessDisplay(id, "Встроенный экран", (byte)monitor["CurrentBrightness"],
                            level => SetInternal(id, NearestLevel(level, levels))));
                    }
                }
            }
            catch (ManagementException) { }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }

            VisitMonitors((handle, device) =>
            {
                WithPhysicalMonitors(handle, monitors =>
                {
                    for (int index = 0; index < monitors.Length; index++)
                    {
                        var monitor = monitors[index];
                        uint minimum, current, maximum;
                        if (!GetMonitorBrightness(monitor.Handle, out minimum, out current, out maximum) ||
                            maximum <= minimum) continue;

                        int physicalIndex = index;
                        string name = String.IsNullOrWhiteSpace(monitor.Description) ? "Монитор " + (displays.Count + 1) : monitor.Description;
                        displays.Add(new BrightnessDisplay(device + "/" + index, name, ToPercent(minimum, current, maximum),
                            level => SetExternal(device, physicalIndex, level)));
                    }
                });
                return true;
            });
            return displays;
        }

        private static int NearestLevel(int value, byte[] levels)
        {
            if (levels == null || levels.Length == 0) return value;
            int best = levels[0];
            foreach (byte level in levels)
                if (Math.Abs(level - value) < Math.Abs(best - value)) best = level;
            return best;
        }

        private static int SetInternal(string id, int level)
        {
            using (var search = new ManagementObjectSearcher(MonitorNamespace,
                "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE"))
            using (var results = search.Get())
            {
                foreach (ManagementObject monitor in results)
                using (monitor)
                {
                    if (!String.Equals(id, (string)monitor["InstanceName"], StringComparison.OrdinalIgnoreCase)) continue;
                    using (var input = monitor.GetMethodParameters("WmiSetBrightness"))
                    {
                        input["Timeout"] = 0u;
                        input["Brightness"] = (byte)level;
                        using (var output = monitor.InvokeMethod("WmiSetBrightness", input, null))
                        {
                            // Some drivers report success without an output object.
                            object status = output == null ? null : output.Properties.Cast<PropertyData>()
                                .Where(property => property.Name == "ReturnValue").Select(property => property.Value).FirstOrDefault();
                            if (status != null && Convert.ToUInt32(status) != 0)
                                throw new InvalidOperationException("The brightness provider rejected the change.");
                        }
                    }
                    return level;
                }
            }
            throw new InvalidOperationException("The display is no longer connected.");
        }

        private static int SetExternal(string device, int index, int level)
        {
            int? applied = null;
            VisitMonitors((handle, name) =>
            {
                if (!String.Equals(device, name, StringComparison.OrdinalIgnoreCase)) return true;
                WithPhysicalMonitors(handle, monitors =>
                {
                    if (index >= monitors.Length) return;
                    var monitor = monitors[index].Handle;
                    uint minimum, current, maximum;
                    if (!GetMonitorBrightness(monitor, out minimum, out current, out maximum) || maximum <= minimum) return;
                    uint requested = minimum + (uint)Math.Round((maximum - minimum) * level / 100.0);
                    if (SetMonitorBrightness(monitor, requested)) applied = ToPercent(minimum, requested, maximum);
                });
                return false;
            });
            if (!applied.HasValue) throw new InvalidOperationException("The monitor rejected the brightness change.");
            return applied.Value;
        }

        private static int ToPercent(uint minimum, uint value, uint maximum)
        {
            return (int)Math.Round((Math.Max(minimum, Math.Min(maximum, value)) - minimum) * 100.0 / (maximum - minimum));
        }

        private static void VisitMonitors(Func<IntPtr, string, bool> visit)
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, dc, bounds, data) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
                return !GetMonitorInfo(handle, ref info) || visit(handle, info.Device);
            }, IntPtr.Zero);
        }

        private static void WithPhysicalMonitors(IntPtr handle, Action<PhysicalMonitor[]> action)
        {
            uint count;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(handle, out count) || count == 0) return;
            var monitors = new PhysicalMonitor[count];
            if (!GetPhysicalMonitorsFromHMONITOR(handle, count, monitors)) return;
            try { action(monitors); }
            finally { DestroyPhysicalMonitors(count, monitors); }
        }

        private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MonitorInfo
        {
            public int Size;
            public Native.Rect Monitor, Work;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string Device;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PhysicalMonitor
        {
            public IntPtr Handle;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string Description;
        }

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr handle, ref MonitorInfo info);
        [DllImport("dxva2.dll")]
        private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr handle, out uint count);
        [DllImport("dxva2.dll")]
        private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr handle, uint count, [Out] PhysicalMonitor[] monitors);
        [DllImport("dxva2.dll")]
        private static extern bool DestroyPhysicalMonitors(uint count, PhysicalMonitor[] monitors);
        [DllImport("dxva2.dll")]
        private static extern bool GetMonitorBrightness(IntPtr handle, out uint minimum, out uint current, out uint maximum);
        [DllImport("dxva2.dll")]
        private static extern bool SetMonitorBrightness(IntPtr handle, uint brightness);
    }
}

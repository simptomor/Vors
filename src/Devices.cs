using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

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
                enumerator.GetDefaultAudioEndpoint(1, 1, out device);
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
        public readonly bool IsSoftware;
        public int Level { get; set; }
        public readonly Func<int, int> Set;

        public BrightnessDisplay(string id, string name, int level, Func<int, int> set, bool isSoftware = false)
        {
            Id = id;
            Name = name;
            Level = level;
            Set = set;
            IsSoftware = isSoftware;
        }

        public override string ToString() { return Name; }
    }

    internal static class Brightness
    {
        private const string MonitorNamespace = @"root\WMI";
        private const byte VcpLuminance = 0x10;
        private static readonly object softwareLock = new object();
        private static readonly Dictionary<string, int> softwareLevels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Window> softwareOverlays = new Dictionary<string, Window>(StringComparer.OrdinalIgnoreCase);

        public static List<BrightnessDisplay> List()
        {
            var displays = new List<BrightnessDisplay>();
            var wmiKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                        string key = NormalizeDeviceKey(id);
                        if (!String.IsNullOrEmpty(key)) wmiKeys.Add(key);
                        var levels = (byte[])monitor["Level"];
                        displays.Add(new BrightnessDisplay(id, "Встроенный экран", (byte)monitor["CurrentBrightness"],
                            level => SetInternal(id, NearestLevel(level, levels))));
                    }
                }
            }
            catch (ManagementException) { }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }

            VisitMonitors((handle, info) =>
            {
                string device = info.Device;
                Native.Rect bounds = info.Monitor;
                string monitorKey = GetMonitorDeviceKey(device);
                bool addedHardware = false;
                string fallbackName = null;

                WithPhysicalMonitors(handle, monitors =>
                {
                    for (int index = 0; index < monitors.Length; index++)
                    {
                        var monitor = monitors[index];
                        if (fallbackName == null && !String.IsNullOrWhiteSpace(monitor.Description))
                            fallbackName = monitor.Description;

                        int physicalIndex = index;
                        uint minimum, current, maximum;
                        if (GetMonitorBrightness(monitor.Handle, out minimum, out current, out maximum) &&
                            maximum > minimum)
                        {
                            uint minVal = minimum;
                            uint maxVal = maximum;
                            string name = String.IsNullOrWhiteSpace(monitor.Description)
                                ? "Монитор " + (displays.Count + 1)
                                : monitor.Description;
                            displays.Add(new BrightnessDisplay(device + "/" + index, name, ToPercent(minVal, current, maxVal),
                                level => SetExternal(device, physicalIndex, minVal, maxVal, level)));
                            addedHardware = true;
                            continue;
                        }

                        uint vcpType;
                        if (GetVCPFeatureAndVCPFeatureReply(monitor.Handle, VcpLuminance, out vcpType, out current, out maximum) &&
                            maximum > 0)
                        {
                            uint maxVal = maximum;
                            string name = String.IsNullOrWhiteSpace(monitor.Description)
                                ? "Монитор " + (displays.Count + 1)
                                : monitor.Description;
                            displays.Add(new BrightnessDisplay(device + "/vcp/" + index, name, ToPercent(0, current, maxVal),
                                level => SetExternalVcp(device, physicalIndex, maxVal, level)));
                            addedHardware = true;
                        }
                    }
                });

                if (!addedHardware && (String.IsNullOrEmpty(monitorKey) || !wmiKeys.Contains(monitorKey)))
                {
                    string displayName = GetMonitorFriendlyName(device, fallbackName, displays.Count + 1);
                    displays.Add(new BrightnessDisplay("soft:" + device, displayName + " (экранная)",
                        GetSoftwareLevel(device), level => SetSoftware(device, bounds, level), true));
                }
                return true;
            });
            return displays;
        }

        public static void ClearSoftwareOverlays()
        {
            var app = Application.Current;
            if (app == null) return;
            Action closeAll = () =>
            {
                foreach (var overlay in softwareOverlays.Values) overlay.Close();
                softwareOverlays.Clear();
            };
            if (app.Dispatcher.CheckAccess()) closeAll();
            else app.Dispatcher.Invoke(closeAll);
        }

        private static int GetSoftwareLevel(string device)
        {
            lock (softwareLock)
            {
                int level;
                return softwareLevels.TryGetValue(device, out level) ? level : 100;
            }
        }

        private static int SetSoftware(string device, Native.Rect bounds, int level)
        {
            int clamped = Math.Max(0, Math.Min(100, level));
            lock (softwareLock)
            {
                softwareLevels[device] = clamped;
            }

            var app = Application.Current;
            if (app == null) return clamped;
            app.Dispatcher.Invoke(new Action(() =>
            {
                Window overlay;
                if (!softwareOverlays.TryGetValue(device, out overlay))
                {
                    if (clamped >= 100) return;
                    overlay = CreateOverlay();
                    softwareOverlays[device] = overlay;
                }

                if (clamped >= 100)
                {
                    overlay.Hide();
                    return;
                }

                overlay.Opacity = (100 - clamped) / 100.0 * 0.78;
                var hwnd = new WindowInteropHelper(overlay).EnsureHandle();
                if (!overlay.IsVisible) overlay.Show();
                SetWindowPos(hwnd, new IntPtr(-1), bounds.Left, bounds.Top,
                    bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, 0x0010 | 0x0040);
            }));
            return clamped;
        }

        private static Window CreateOverlay()
        {
            var overlay = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true,
                Background = Brushes.Black,
                ShowInTaskbar = false,
                Topmost = true,
                IsHitTestVisible = false,
                Focusable = false,
                ShowActivated = false,
                Width = 1,
                Height = 1
            };
            overlay.SourceInitialized += (sender, e) =>
            {
                var hwnd = new WindowInteropHelper(overlay).Handle;
                int exStyle = GetWindowLong(hwnd, -20);
                SetWindowLong(hwnd, -20, exStyle | 0x00000020 | 0x00000080 | 0x08000000);
                SetWindowDisplayAffinity(hwnd, 0x00000011);
            };
            return overlay;
        }

        private static string GetMonitorFriendlyName(string device, string fallback, int number)
        {
            var display = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
            if (EnumDisplayDevices(device, 0, ref display, 0) && !String.IsNullOrWhiteSpace(display.DeviceString))
                return display.DeviceString;
            return !String.IsNullOrWhiteSpace(fallback) ? fallback : "Монитор " + number;
        }

        private static string GetMonitorDeviceKey(string device)
        {
            var display = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
            return EnumDisplayDevices(device, 0, ref display, 1) ? NormalizeDeviceKey(display.DeviceID) : "";
        }

        private static string NormalizeDeviceKey(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return "";
            string cleaned = value.Replace('#', '\\');
            if (cleaned.StartsWith(@"\\?\")) cleaned = cleaned.Substring(4);
            string[] parts = cleaned.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return "";
            string instance = parts[2];
            int suffix = instance.LastIndexOf('_');
            if (suffix > 0) instance = instance.Substring(0, suffix);
            return (parts[0] + "\\" + parts[1] + "\\" + instance).ToUpperInvariant();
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

        private static int SetExternal(string device, int index, uint minimum, uint maximum, int level)
        {
            int? applied = null;
            VisitMonitors((handle, info) =>
            {
                if (!String.Equals(device, info.Device, StringComparison.OrdinalIgnoreCase)) return true;
                WithPhysicalMonitors(handle, monitors =>
                {
                    if (index >= monitors.Length) return;
                    var monitor = monitors[index].Handle;
                    uint requested = minimum + (uint)Math.Round((maximum - minimum) * level / 100.0);
                    if (SetMonitorBrightness(monitor, requested)) { applied = ToPercent(minimum, requested, maximum); return; }
                    Thread.Sleep(45);
                    if (SetMonitorBrightness(monitor, requested) || SetVCPFeature(monitor, VcpLuminance, requested))
                        applied = ToPercent(minimum, requested, maximum);
                });
                return false;
            });
            if (!applied.HasValue) throw new InvalidOperationException("The monitor rejected the brightness change.");
            return applied.Value;
        }

        private static int SetExternalVcp(string device, int index, uint maximum, int level)
        {
            int? applied = null;
            VisitMonitors((handle, info) =>
            {
                if (!String.Equals(device, info.Device, StringComparison.OrdinalIgnoreCase)) return true;
                WithPhysicalMonitors(handle, monitors =>
                {
                    if (index >= monitors.Length) return;
                    var monitor = monitors[index].Handle;
                    uint requested = (uint)Math.Round(maximum * level / 100.0);
                    if (SetVCPFeature(monitor, VcpLuminance, requested)) { applied = ToPercent(0, requested, maximum); return; }
                    Thread.Sleep(45);
                    if (SetVCPFeature(monitor, VcpLuminance, requested)) applied = ToPercent(0, requested, maximum);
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

        private static void VisitMonitors(Func<IntPtr, MonitorInfo, bool> visit)
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, dc, bounds, data) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
                return !GetMonitorInfo(handle, ref info) || visit(handle, info);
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
        private struct DisplayDevice
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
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
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplayDevices(string device, uint devNum, ref DisplayDevice displayDevice, uint flags);
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);
        [DllImport("user32.dll")]
        private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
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
        [DllImport("dxva2.dll")]
        private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr handle, byte vcpCode, out uint vcpType, out uint currentValue, out uint maximumValue);
        [DllImport("dxva2.dll")]
        private static extern bool SetVCPFeature(IntPtr handle, byte vcpCode, uint newValue);
    }
}
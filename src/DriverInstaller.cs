using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using NAudio.CoreAudioApi;

namespace MadiSoundboard
{
    internal static class DriverInstaller
    {
        private const string ArchiveHash = "BC44E8974191A5A2427D6C979E2DAB08DBB09925F3F435DFA2F0BA3E45B6EB90";
        public const int AlreadyInstalled = 0, RestartRequired = 10, Failed = 20;

        private static bool IsCable(MMDevice endpoint, DataFlow direction)
        {
            if (!IsStandardDriver(endpoint)) return false;
            string pin = direction == DataFlow.Render ? "CABLE Input" : "CABLE Output";
            return Named(endpoint, pin) || Named(endpoint, "MadiCable");
        }

        private static bool IsStandardDriver(MMDevice endpoint)
        {
            return string.Equals(endpoint.DeviceFriendlyName, "VB-Audio Virtual Cable", StringComparison.OrdinalIgnoreCase);
        }

        private static bool Named(MMDevice endpoint, string name)
        {
            return endpoint.FriendlyName.StartsWith(name + " (", StringComparison.OrdinalIgnoreCase)
                || string.Equals(endpoint.FriendlyName, name, StringComparison.OrdinalIgnoreCase);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            public Guid Format;
            public uint Id;
        }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PropertyValue
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Text;
        }

        private static void Rename(IPolicyConfig policy, string id, string label)
        {
            var key = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 2 };
            var value = new PropertyValue { Type = 31, Text = Marshal.StringToCoTaskMemUni(label) };
            try
            {
                Marshal.ThrowExceptionForHR(policy.SetPropertyValue(id, false, ref key, ref value));
            }
            finally { Marshal.FreeCoTaskMem(value.Text); }
        }

        public static void ConfigureCable(MMDeviceEnumerator devices)
        {
            string render = FindEndpoint(devices, DataFlow.Render);
            string capture = FindEndpoint(devices, DataFlow.Capture);
            if (render == null || capture == null) return;
            var policy = (IPolicyConfig)new PolicyConfig();
            try
            {
                foreach (var endpoint in devices.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active))
                using (endpoint)
                {
                    if (!IsStandardDriver(endpoint)) continue;
                    if ((endpoint.ID == render || endpoint.ID == capture) && !Named(endpoint, "MadiCable"))
                        Rename(policy, endpoint.ID, "MadiCable");
                    else if (endpoint.DataFlow == DataFlow.Render && Named(endpoint, "CABLE In 16ch"))
                        Marshal.ThrowExceptionForHR(policy.SetEndpointVisibility(endpoint.ID, false));
                }
            }
            finally { Marshal.ReleaseComObject(policy); }
        }

        public static string FindEndpoint(MMDeviceEnumerator devices, DataFlow flow)
        {
            foreach (var endpoint in devices.EnumerateAudioEndPoints(flow, DeviceState.Active))
                using (endpoint)
                    if (IsCable(endpoint, flow))
                        return endpoint.ID;
            return null;
        }

        public static int Install(string archive)
        {
            string unpacked = Path.Combine(Path.GetDirectoryName(archive), "VB-Audio-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var devices = new MMDeviceEnumerator())
                {
                    if (FindEndpoint(devices, DataFlow.Render) != null && FindEndpoint(devices, DataFlow.Capture) != null)
                        return AlreadyInstalled;
                    using (var stream = File.OpenRead(archive))
                    using (var sha = SHA256.Create())
                    {
                        string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                        if (!string.Equals(ArchiveHash, hash, StringComparison.Ordinal))
                            return Failed;
                    }

                    var defaults = CaptureDefaults(devices);
                    ZipFile.ExtractToDirectory(archive, unpacked);
                    var start = new ProcessStartInfo(Path.Combine(unpacked, "VBCABLE_Setup_x64.exe"), "-i -h")
                    {
                        WorkingDirectory = unpacked,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                    int result;
                    try
                    {
                        using (var installer = Process.Start(start))
                        {
                            installer.WaitForExit();
                            result = installer.ExitCode;
                        }
                    }
                    finally
                    {
                        // Let the audio service publish the new endpoints before restoring defaults.
                        for (int attempt = 0; attempt < 8; attempt++)
                        {
                            RestoreDefaults(devices, defaults);
                            if (FindEndpoint(devices, DataFlow.Render) != null && FindEndpoint(devices, DataFlow.Capture) != null)
                                break;
                            Thread.Sleep(250);
                        }
                    }
                    return result == 0 || result == 3010 ? RestartRequired : Failed;
                }
            }
            catch (Exception)
            {
                return Failed;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(unpacked))
                        Directory.Delete(unpacked, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private sealed class EndpointDefault
        {
            public DataFlow Flow;
            public Role Role;
            public string Id;
        }

        private static List<EndpointDefault> CaptureDefaults(MMDeviceEnumerator devices)
        {
            var defaults = new List<EndpointDefault>();
            foreach (var flow in new[] { DataFlow.Render, DataFlow.Capture })
                foreach (var role in new[] { Role.Console, Role.Multimedia, Role.Communications })
                {
                    try
                    {
                        using (var endpoint = devices.GetDefaultAudioEndpoint(flow, role))
                            if (!IsCable(endpoint, flow))
                                defaults.Add(new EndpointDefault { Flow = flow, Role = role, Id = endpoint.ID });
                    }
                    catch (COMException) { }
                }
            return defaults;
        }

        private static void RestoreDefaults(MMDeviceEnumerator devices, List<EndpointDefault> defaults)
        {
            IPolicyConfig policy = null;
            try
            {
                foreach (var previous in defaults)
                {
                    using (var current = devices.GetDefaultAudioEndpoint(previous.Flow, previous.Role))
                    {
                        if (!IsCable(current, previous.Flow))
                            continue;
                        if (policy == null)
                            policy = (IPolicyConfig)new PolicyConfig();
                        policy.SetDefaultEndpoint(previous.Id, previous.Role);
                    }
                }
            }
            catch (COMException) { }
            catch (InvalidCastException) { }
            finally
            {
                if (policy != null)
                    Marshal.ReleaseComObject(policy);
            }
        }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        private class PolicyConfig { }

        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            // These slots precede SetDefaultEndpoint in the Windows policy interface.
            void GetMixFormat();
            void GetDeviceFormat();
            void ResetDeviceFormat();
            void SetDeviceFormat();
            void GetProcessingPeriod();
            void SetProcessingPeriod();
            void GetShareMode();
            void SetShareMode();
            void GetPropertyValue();
            [PreserveSig]
            int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, bool effects,
                ref PropertyKey key, ref PropertyValue value);
            [PreserveSig]
            int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, Role role);
            [PreserveSig]
            int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceId, bool visible);
        }
    }
}

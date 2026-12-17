using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        internal static class CommunityPresetHardwareReader
        {
            const string DisplayDriverClassRoot = @"SYSTEM\CurrentControlSet\Control\Class\";
            const int ModelMaxLength = 120;
            const int GpuSummaryMaxLength = 240;
            const int MaxMemoryGb = 4096;

            internal static CommunityPresetHardware Read()
            {
                return new CommunityPresetHardware {
                    Cpu = ReadCpuModel(),
                    Gpu = ReadGpuModels(),
                    MemoryGb = ReadMemoryGb()
                };
            }

            static string ReadCpuModel()
            {
                try
                {
                    using (var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                        return cpu == null ? "" : CleanModel(cpu.GetValue("ProcessorNameString") as string);
                }
                catch { return ""; }
            }

            static string ReadGpuModels()
            {
                var models = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var presentDrivers = ReadPresentDisplayDriverSubkeys();
                if (presentDrivers != null && presentDrivers.Count != 0)
                {
                    try
                    {
                        using (var drivers = Registry.LocalMachine.OpenSubKey(DisplayDriverClassRoot + DisplayClassGuid.ToString("B")))
                        {
                            if (drivers != null)
                                foreach (string subkey in presentDrivers.Keys)
                                {
                                    try
                                    {
                                        using (var driver = drivers.OpenSubKey(subkey))
                                        {
                                            if (driver == null) continue;
                                            string model = CleanModel(driver.GetValue("DriverDesc") as string);
                                            string device = driver.GetValue("MatchingDeviceId") as string;
                                            AddGpuModel(models, model, device);
                                        }
                                    }
                                    catch { }
                                }
                        }
                    }
                    catch { }
                }
                if (models.Count == 0)
                {
                    string device, name;
                    ReadPrimaryDisplayAdapter(out device, out name);
                    string model = CleanModel(name);
                    AddGpuModel(models, model, device);
                }

                var summary = new StringBuilder();
                const string delimiter = " / ";
                foreach (var model in models.OrderByDescending(entry => entry.Value)
                    .ThenBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase).Select(entry => entry.Key))
                {
                    int delimiterLength = summary.Length == 0 ? 0 : delimiter.Length;
                    if (summary.Length + delimiterLength + model.Length > GpuSummaryMaxLength) break;
                    if (delimiterLength != 0) summary.Append(delimiter);
                    summary.Append(model);
                }
                return summary.ToString();
            }

            static void AddGpuModel(Dictionary<string, int> models, string model, string device)
            {
                if (model.Length == 0) return;
                int rank = PhysicalAdapterRank(model, device);
                int previous;
                if (rank >= 0 && (!models.TryGetValue(model, out previous) || rank > previous)) models[model] = rank;
            }

            static string CleanModel(string model)
            {
                if (string.IsNullOrWhiteSpace(model)) return "";
                var normalized = Regex.Replace(model, @"[\s\p{C}]+", " ").Trim();
                return normalized.Length <= ModelMaxLength ? normalized : normalized.Substring(0, ModelMaxLength).TrimEnd();
            }

            static int ReadMemoryGb()
            {
                const double kibPerGib = 1024.0 * 1024;
                try
                {
                    ulong installedKib;
                    if (GetPhysicallyInstalledSystemMemory(out installedKib) && installedKib != 0)
                        return RoundMemoryGb(installedKib / kibPerGib);
                }
                catch { }
                try
                {
                    var memory = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
                    return GlobalMemoryStatusEx(ref memory) ? RoundMemoryGb(memory.ullTotalPhys / (kibPerGib * 1024)) : 0;
                }
                catch { return 0; }
            }

            static int RoundMemoryGb(double gib)
            {
                double rounded = Math.Round(gib, MidpointRounding.AwayFromZero);
                return rounded > 0 && rounded <= MaxMemoryGb ? (int)rounded : 0;
            }

            [DllImport("kernel32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            static extern bool GetPhysicallyInstalledSystemMemory(out ulong totalMemoryInKilobytes);
        }
    }
}

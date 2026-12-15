using System;
using System.Globalization;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace OptScalerNR.Launcher
{
    internal static class CommunityPresetMachineToken
    {
        // The domain and canonical GUID representation are part of the usage
        // protocol. Keep them stable across launcher versions.
        const string UsageDomain = "RedOtter/community-preset-use/machine/v1/";
        static readonly Lazy<Guid?> MachineGuid = new Lazy<Guid?>(ReadMachineGuid);

        internal static string ForPreset(string id)
        {
            var machineGuid = MachineGuid.Value;
            return machineGuid.HasValue ? Derive(machineGuid.Value, id) : null;
        }

        internal static string Derive(string machineGuid, string id)
        {
            Guid parsed;
            return Guid.TryParse(machineGuid, out parsed) ? Derive(parsed, id) : null;
        }

        static string Derive(Guid machineGuid, string id)
        {
            long number;
            if (machineGuid == Guid.Empty ||
                !long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out number) ||
                number <= 0 || id != number.ToString(CultureInfo.InvariantCulture))
                return null;

            var key = Encoding.ASCII.GetBytes(machineGuid.ToString("N"));
            var message = Encoding.ASCII.GetBytes(UsageDomain + id);
            using (var hmac = new HMACSHA256(key))
            {
                var digest = hmac.ComputeHash(message);
                var token = new StringBuilder(digest.Length * 2);
                foreach (var value in digest)
                    token.Append(value.ToString("x2", CultureInfo.InvariantCulture));
                return token.ToString();
            }
        }

        static Guid? ReadMachineGuid()
        {
            return ReadMachineGuid(RegistryView.Registry64) ?? ReadMachineGuid(RegistryView.Registry32);
        }

        static Guid? ReadMachineGuid(RegistryView view)
        {
            try
            {
                using (var localMachine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (var key = localMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                {
                    Guid parsed;
                    if (key != null && Guid.TryParse(key.GetValue("MachineGuid") as string, out parsed) &&
                        parsed != Guid.Empty)
                        return parsed;
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            catch (IOException) { }
            return null;
        }
    }
}

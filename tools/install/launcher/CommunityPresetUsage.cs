using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace OptScalerNR.Launcher
{
    internal sealed class CommunityPresetUsage
    {
        const string MachinePending = ".machine-pending";
        readonly string _directory;

        internal CommunityPresetUsage(string settingsDirectory)
        {
            _directory = Path.Combine(settingsDirectory, "community-preset-uses");
        }

        static bool IsPresetId(string id)
        {
            long value;
            return long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
                value > 0 && id == value.ToString(CultureInfo.InvariantCulture);
        }

        string UsagePath(string id, string extension)
        {
            if (!IsPresetId(id)) throw new ArgumentException("Invalid preset ID.", "id");
            return Path.Combine(_directory, id + extension);
        }

        internal void Queue(string id)
        {
            if (!HasCompleted(id, CommunityPresetMachineToken.ForPreset(id)))
                CreateMarker(UsagePath(id, MachinePending));
        }

        bool HasCompleted(string id, string token)
        {
            return token != null && File.Exists(MachineReceiptPath(id, token));
        }

        string MachineReceiptPath(string id, string token)
        {
            return UsagePath(id, "." + token + ".machine-sent");
        }

        string ReadLegacyToken(string id, string suffix)
        {
            try
            {
                var token = File.ReadAllText(UsagePath(id, suffix));
                return CommunityPresetClient.IsUsageToken(token) ? token : null;
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        internal bool TryReadPending(string id, out string token, out string previous)
        {
            token = CommunityPresetMachineToken.ForPreset(id);
            previous = null;
            if (HasCompleted(id, token)) return false;
            previous = ReadLegacyToken(id, ".sent") ?? ReadLegacyToken(id, ".pending");
            return previous != null || File.Exists(UsagePath(id, MachinePending));
        }

        internal string[] PendingIds()
        {
            if (!Directory.Exists(_directory)) return new string[0];
            return Directory.EnumerateFiles(_directory)
                .Where(path =>
                {
                    var suffix = Path.GetExtension(path);
                    return suffix == MachinePending || suffix == ".pending" || suffix == ".sent";
                })
                .Select(Path.GetFileNameWithoutExtension)
                .Where(IsPresetId)
                .Distinct()
                .Where(id =>
                {
                    string token, previous;
                    return TryReadPending(id, out token, out previous);
                })
                .Take(5).ToArray();
        }

        internal void MarkComplete(string id, string token)
        {
            CreateMarker(MachineReceiptPath(id, token));
            File.Delete(UsagePath(id, MachinePending));
        }

        void CreateMarker(string path)
        {
            Directory.CreateDirectory(_directory);
            using (File.Open(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { }
        }
    }
}

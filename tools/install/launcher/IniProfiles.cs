using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;

namespace OptScalerNR.Launcher
{
    public sealed class IniProfileException : IOException
    {
        public string Code { get; private set; }
        public IniProfileException(string code) : base(code) { Code = code; }
    }

    [DataContract]
    public sealed class IniProfileMetadata
    {
        [DataMember(Name = "selectedByGame")] public Dictionary<string, string> SelectedByGame = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    // Independent of launcher settings: constructing or reading this store never writes preferences.
    public sealed class IniProfiles
    {
        IniProfileMetadata _metadata;
        readonly string _settingsDirectory;
        readonly string _fileName;
        readonly bool _asi;
        readonly bool _cf;
        public string RootDirectory { get; private set; }
        public string MetadataPath { get; private set; }

        public IniProfiles(string settingsDirectory) : this(settingsDirectory, "OptiScaler.ini") { }

        public IniProfiles(string settingsDirectory, string fileName)
        {
            if (fileName != "OptiScaler.ini" && fileName != "dlssnr-amd.ini" && fileName != "CameraFilters.ini") throw new ArgumentException("fileName");
            _fileName = fileName;
            _asi = fileName == "dlssnr-amd.ini";
            _cf = fileName == "CameraFilters.ini";
            var storeName = _asi ? "dlssnr-profiles" : _cf ? "camerafilters-profiles" : "ini-profiles";
            _settingsDirectory = Path.GetFullPath(settingsDirectory);
            var appRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OptScalerNR");
            var defaultSettings = Path.Combine(appRoot, "Launcher");
            RootDirectory = string.Equals(_settingsDirectory.TrimEnd('\\', '/'), Path.GetFullPath(defaultSettings).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(appRoot, storeName) : Path.Combine(_settingsDirectory, storeName);
            MetadataPath = Path.Combine(_settingsDirectory, storeName + ".json");
            _metadata = File.Exists(MetadataPath) ? JsonUtil.Read<IniProfileMetadata>(File.ReadAllText(MetadataPath, Encoding.UTF8)) : new IniProfileMetadata();
            if (_metadata == null) throw new IniProfileException("metadata");
            _metadata.SelectedByGame = _metadata.SelectedByGame == null ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(_metadata.SelectedByGame, StringComparer.OrdinalIgnoreCase);
        }

        public string[] List()
        {
            if (!Directory.Exists(RootDirectory)) return new string[0];
            var files = new DirectoryInfo(RootDirectory).GetFiles("*.ini", SearchOption.TopDirectoryOnly);
            Array.Sort(files, delegate(FileInfo a, FileInfo b) {
                var order = b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc);
                return order != 0 ? order : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            });
            var names = new List<string>();
            foreach (var file in files)
                if ((file.Attributes & FileAttributes.ReparsePoint) == 0) names.Add(Path.GetFileNameWithoutExtension(file.Name));
            return names.ToArray();
        }

        public string GetSelection(string gameKey)
        {
            string value;
            return !string.IsNullOrEmpty(gameKey) && _metadata.SelectedByGame.TryGetValue(gameKey, out value) ? value ?? "" : "";
        }
        public void SetSelection(string gameKey, string name)
        {
            if (string.IsNullOrEmpty(gameKey)) throw new IniProfileException("game");
            if (!string.IsNullOrEmpty(name)) ExistingProfile(name);
            if (GetSelection(gameKey) == (name ?? "")) return;
            var updated = CopyMetadata();
            updated.SelectedByGame[gameKey] = name ?? "";
            Persist(updated);
        }
        public static string CleanName(string name)
        {
            var value = Regex.Replace((name ?? "").Trim(), "[\\\\/:*?\"<>|\\x00-\\x1f]", "_");
            value = Regex.Replace(value, @"\s+", " ");
            if (value.Length > 80) value = value.Substring(0, 80);
            value = value.Trim('.', ' ');
            if (value.Length == 0) throw new IniProfileException("name");
            var device = value.Split('.')[0];
            if (Regex.IsMatch(device, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", RegexOptions.IgnoreCase)) value = "_" + value;
            return value;
        }

        string ProfilePath(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith(".") || name.EndsWith(" "))
                throw new IniProfileException("name");
            return Path.Combine(RootDirectory, name + ".ini");
        }
        string ExistingProfile(string name)
        {
            var path = ProfilePath(name);
            if (!File.Exists(path)) throw new IniProfileException("missing");
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IniProfileException("invalid");
            return path;
        }

        public string Save(string sourceIni, string name)
        {
            if (!File.Exists(sourceIni)) throw new IniProfileException(_asi ? "noasi" : _cf ? "nocf" : "noini");
            var bytes = File.ReadAllBytes(sourceIni);
            Validate(Document.Read(bytes).Text);
            return Add(bytes, name);
        }
        public string Import(string sourceIni, string name)
        {
            if (!string.Equals(Path.GetExtension(sourceIni), ".ini", StringComparison.OrdinalIgnoreCase)) throw new IniProfileException("extension");
            if (!File.Exists(sourceIni)) throw new IniProfileException("source");
            var bytes = File.ReadAllBytes(sourceIni);
            Validate(Document.Read(bytes).Text);
            return Add(bytes, string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(sourceIni) : name);
        }
        string Add(byte[] bytes, string name)
        {
            var clean = CleanName(name);
            Directory.CreateDirectory(RootDirectory);
            var candidate = clean;
            for (var number = 2; File.Exists(ProfilePath(candidate)) || Directory.Exists(ProfilePath(candidate)); number++) candidate = clean + " (" + number.ToString(CultureInfo.InvariantCulture) + ")";
            // CreateNew never overwrites another profile, even across launcher instances.
            WriteNew(ProfilePath(candidate), bytes);
            return candidate;
        }
        public void Rename(string oldName, string newName)
        {
            var source = ExistingProfile(oldName);
            var clean = CleanName(newName);
            if (oldName == clean) return;
            var destination = ProfilePath(clean);
            var caseOnly = string.Equals(oldName, clean, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && (File.Exists(destination) || Directory.Exists(destination))) throw new IniProfileException("exists");
            var updated = CopyMetadata();
            foreach (var key in new List<string>(updated.SelectedByGame.Keys))
                if (string.Equals(updated.SelectedByGame[key], oldName, StringComparison.OrdinalIgnoreCase)) updated.SelectedByGame[key] = clean;
            if (caseOnly)
            {
                var temporary = source + ".rename-" + Guid.NewGuid().ToString("N");
                File.Move(source, temporary);
                try { File.Move(temporary, destination); }
                catch { File.Move(temporary, source); throw; }
            }
            else File.Move(source, destination);
            try { Persist(updated); }
            catch { File.Move(destination, source); throw; }
        }

        public void Export(string name, string destination)
        {
            File.WriteAllBytes(destination, File.ReadAllBytes(ExistingProfile(name)));
        }
        public void Delete(string name)
        {
            var source = ExistingProfile(name);
            var updated = CopyMetadata();
            foreach (var key in new List<string>(updated.SelectedByGame.Keys))
                if (string.Equals(updated.SelectedByGame[key], name, StringComparison.OrdinalIgnoreCase)) updated.SelectedByGame[key] = "";
            // Retain the bytes until metadata and deletion have both succeeded.
            var bytes = File.ReadAllBytes(source);
            File.Delete(source);
            try { Persist(updated); }
            catch { WriteNew(source, bytes); throw; }
        }

        // The controller owns the target mutex and write-busy lifecycle. No game writes occur elsewhere.
        public string Apply(string gameDirectory, string profileName)
        {
            var target = Path.Combine(gameDirectory, _fileName);
            var targetExists = File.Exists(target);
            if (!targetExists)
            {
                if (!_cf || string.IsNullOrEmpty(profileName)) throw new IniProfileException(_asi ? "noasi" : _cf ? "nocf" : "noini");
                if (Directory.Exists(target)) throw new IniProfileException("invalid");
            }
            else if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0) throw new IniProfileException("invalid");
            var source = string.IsNullOrEmpty(profileName) ? target : ExistingProfile(profileName);
            var sourceBytes = File.ReadAllBytes(source);
            var document = Document.Read(sourceBytes);
            Validate(document.Text);
            // ASI plugins are on by default by design (this product ships an ASI component),
            // so applying a profile rewrites the flag to true even over an explicit false,
            // and repairs any dangling [Menu] TTFFontPath pointing to a missing file (e.g. from another game folder).
            var bytes = (_asi || _cf) ? sourceBytes : document.WithPlugins(true, gameDirectory);
            var temporary = target + ".stage-" + Guid.NewGuid().ToString("N");
            var backup = target + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            for (var i = 2; File.Exists(backup); i++) backup = target + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + i.ToString(CultureInfo.InvariantCulture);
            try
            {
                WriteNew(temporary, bytes);
                // Same-volume Replace atomically commits the staged INI and preserves the exact original.
                // Do not fall back to delete/copy: on failure the existing game INI must remain intact.
                if (targetExists)
                {
                    File.Replace(temporary, target, backup);
                    return backup;
                }
                File.Move(temporary, target);
                return "";
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        static readonly Regex DlssnrExclusiveSection = new Regex(
            @"(?im)^\s*\[(Network|Preprocess|RenoDX|wilsjo2|Layer[1-9]|NRControl|D3D12Passthrough|DlssNr|NR|AntiLatency)\][ \t]*(?:[;#][^\r\n]*)?\r?$");
        static readonly Regex OpenRrExclusiveSection = new Regex(
            @"(?im)^\s*\[(?:OpenRR|OtterRR)\][ \t]*(?:[;#][^\r\n]*)?\r?$");
        static readonly Regex CameraFiltersExclusiveSection = new Regex(
            @"(?im)^\s*\[CameraFilters\][ \t]*(?:[;#][^\r\n]*)?\r?$");
        static readonly Regex ReShadeExclusiveKey = new Regex(
            @"(?im)^\s*(EffectSearchPaths|TextureSearchPaths|PresetPath)\s*=");
        static readonly Regex OptiScalerExclusiveSection = new Regex(
            @"(?im)^\s*\[(OptiScaler|Upscalers|FrameGen|Plugins|Spoofing|NvApi|Fsr|XeSS|DLSS|CAS|Sharpness|OutputScaling|InitFlags|Libraries|Inputs|QualityOverrides|Framerate)\][ \t]*(?:[;#][^\r\n]*)?\r?$");
        static readonly Regex OptiScalerKnownSection = new Regex(
            @"(?im)^\s*\[(OptiScaler|Upscalers|FrameGen|FSRFG|XeFG|FlipMeter|DLSSG|OptiFG|FSRFGInputs|DLSSD|NvngxFG|Plugins|Plugin\.[^\]\r\n]+|Menu|Spoofing|fakenvapi|NvApi|Dx11withDx12|Fsr|XeSS|DLSS|CAS|Sharpness|OutputScaling|Magnifier|Log|InitFlags|UpscaleRatio|Hotkeys|Overlay|Libraries|Inputs|HDR|Hooks|QualityOverrides|DRS|V-Sync|Anisotropy|Mipmap|ProcessFilter|Hotfix|Framerate)\][ \t]*(?:[;#][^\r\n]*)?\r?$");

        public static string DetectIniKindFromFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "";
            try { return DetectIniKind(Document.Read(File.ReadAllBytes(path)).Text); }
            catch { return ""; }
        }

        public static string DetectIniKind(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('\0') >= 0) return "";
            if (DlssnrExclusiveSection.IsMatch(text)) return "dlssnr";
            if (OpenRrExclusiveSection.IsMatch(text)) return "openrr";
            if (CameraFiltersExclusiveSection.IsMatch(text)) return "camerafilters";
            if (ReShadeExclusiveKey.IsMatch(text)) return "reshade";
            if (OptiScalerExclusiveSection.IsMatch(text)) return "optiscaler";
            return "";
        }

        void Validate(string text)
        {
            if (text.IndexOf('\0') >= 0 || !Regex.IsMatch(text, @"(?m)^\s*\[[^\]\r\n]+\]") || !Regex.IsMatch(text, @"(?m)^\s*[^;#\[\r\n=]+=[^\r\n]*\r?$"))
                throw new IniProfileException("invalid");
            var detected = DetectIniKind(text);
            if (detected == "reshade") throw new IniProfileException("wrong-reshade");
            if (_cf)
            {
                if (detected == "dlssnr") throw new IniProfileException("wrong-dlssnr");
                if (detected == "optiscaler") throw new IniProfileException("wrong-optiscaler");
                if (detected == "openrr") throw new IniProfileException("wrong-openrr");
                if (!CameraFiltersExclusiveSection.IsMatch(text)) throw new IniProfileException("invalid");
                return;
            }
            if (_asi)
            {
                if (detected == "optiscaler") throw new IniProfileException("wrong-optiscaler");
                if (detected == "openrr") throw new IniProfileException("wrong-openrr");
                if (detected == "camerafilters") throw new IniProfileException("wrong-camerafilters");
                return;
            }
            if (detected == "dlssnr") throw new IniProfileException("wrong-dlssnr");
            if (detected == "openrr") throw new IniProfileException("wrong-openrr");
            if (detected == "camerafilters") throw new IniProfileException("wrong-camerafilters");
            if (!OptiScalerKnownSection.IsMatch(text))
                throw new IniProfileException("invalid");
        }
        static void WriteNew(string path, byte[] bytes)
        {
            var created = false;
            try
            {
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
            }
            catch
            {
                if (created) File.Delete(path);
                throw;
            }
        }
        IniProfileMetadata CopyMetadata()
        {
            return new IniProfileMetadata {
                SelectedByGame = new Dictionary<string, string>(_metadata.SelectedByGame, StringComparer.OrdinalIgnoreCase),
            };
        }
        void Persist(IniProfileMetadata updated)
        {
            Directory.CreateDirectory(_settingsDirectory);
            var temporary = MetadataPath + ".stage-" + Guid.NewGuid().ToString("N");
            try
            {
                WriteNew(temporary, new UTF8Encoding(false).GetBytes(JsonUtil.Write(updated)));
                if (File.Exists(MetadataPath)) File.Replace(temporary, MetadataPath, null);
                else File.Move(temporary, MetadataPath);
                _metadata = updated;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        internal sealed class Document
        {
            public string Text;
            Encoding _encoding;
            byte[] _preamble;
            public static Document Read(byte[] bytes)
            {
                Encoding encoding = new UTF8Encoding(false, true);
                var offset = 0;
                if (bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf) offset = 3;
                else if (bytes.Length >= 2 && bytes[0] == 0xff && bytes[1] == 0xfe) { encoding = new UnicodeEncoding(false, false, true); offset = 2; }
                else if (bytes.Length >= 2 && bytes[0] == 0xfe && bytes[1] == 0xff) { encoding = new UnicodeEncoding(true, false, true); offset = 2; }
                string text;
                try { text = encoding.GetString(bytes, offset, bytes.Length - offset); }
                catch (DecoderFallbackException) { throw new IniProfileException("invalid"); }
                var preamble = new byte[offset];
                if (offset > 0) Buffer.BlockCopy(bytes, 0, preamble, 0, offset);
                return new Document { Text = text, _encoding = encoding, _preamble = preamble };
            }
            public byte[] WithPlugins(bool enabled)
            {
                return WithPlugins(enabled, null);
            }
            public byte[] WithPlugins(bool enabled, string gameDirectory)
            {
                var newline = Text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : Text.IndexOf('\n') >= 0 ? "\n" : Text.IndexOf('\r') >= 0 ? "\r" : Environment.NewLine;
                var lines = new List<string>(Regex.Split(Text, "\\r\\n|\\r|\\n"));
                var inPlugins = false;
                var inMenu = false;
                var header = -1;
                var found = false;
                var value = enabled ? "true" : "false";
                for (var i = 0; i < lines.Count; i++)
                {
                    var section = Regex.Match(lines[i], @"^\s*\[([^\]]+)\]\s*(?:[;#].*)?$");
                    if (section.Success)
                    {
                        var secName = section.Groups[1].Value.Trim();
                        inPlugins = string.Equals(secName, "Plugins", StringComparison.OrdinalIgnoreCase);
                        inMenu = string.Equals(secName, "Menu", StringComparison.OrdinalIgnoreCase);
                        if (inPlugins) header = i;
                        continue;
                    }
                    if (inPlugins)
                    {
                        var key = Regex.Match(lines[i], @"^(\s*LoadAsiPlugins\s*=\s*)[^;#]*(.*)$", RegexOptions.IgnoreCase);
                        if (!key.Success) continue;
                        lines[i] = key.Groups[1].Value + value + (key.Groups[2].Value.Length > 0 ? " " + key.Groups[2].Value : "");
                        found = true;
                        continue;
                    }
                    if (inMenu && !string.IsNullOrEmpty(gameDirectory))
                    {
                        var ttf = Regex.Match(lines[i], @"^(\s*TTFFontPath\s*=\s*)(.*)$", RegexOptions.IgnoreCase);
                        if (!ttf.Success) continue;
                        var rawVal = ttf.Groups[2].Value.Trim();
                        var stripped = rawVal.Trim('"', '\'');
                        if (string.IsNullOrEmpty(stripped) || Regex.IsMatch(stripped, @"^auto(?:\s*[;#].*)?$", RegexOptions.IgnoreCase)) continue;
                        var exists = false;
                        var commentClean = Regex.Replace(rawVal, @"\s+[;#].*$", "").Trim().Trim('"', '\'');
                        foreach (var cand in new[] { stripped, commentClean })
                        {
                            if (string.IsNullOrEmpty(cand)) continue;
                            try
                            {
                                var check = Path.IsPathRooted(cand) ? cand : Path.Combine(gameDirectory, cand);
                                if (File.Exists(check)) { exists = true; break; }
                            }
                            catch { }
                        }
                        if (!exists)
                        {
                            var replacement = FindExistingGameFont(gameDirectory) ?? "auto";
                            lines[i] = ttf.Groups[1].Value + replacement;
                        }
                    }
                }
                if (!found)
                {
                    if (header >= 0) lines.Insert(header + 1, "LoadAsiPlugins=" + value);
                    else
                    {
                        if (lines.Count > 0 && lines[lines.Count - 1].Length != 0) lines.Add("");
                        lines.Add("[Plugins]");
                        lines.Add("LoadAsiPlugins=" + value);
                        lines.Add("");
                    }
                }
                var content = _encoding.GetBytes(string.Join(newline, lines.ToArray()));
                if (_preamble.Length == 0) return content;
                var result = new byte[_preamble.Length + content.Length];
                Buffer.BlockCopy(_preamble, 0, result, 0, _preamble.Length);
                Buffer.BlockCopy(content, 0, result, _preamble.Length, content.Length);
                return result;
            }
            static string FindExistingGameFont(string gameDirectory)
            {
                var rels = new[]
                {
                    @"OtterRR\lang\fonts\NotoSansCJKsc-Regular.ttf",
                    @"openrr-amd\lang\fonts\NotoSansCJKsc-Regular.ttf",
                    @"opensr-amd\lang\fonts\NotoSansCJKsc-Regular.ttf",
                    @"dlssnr-amd\lang\fonts\NotoSansCJKsc-Regular.ttf",
                    @"OptiScaler\fonts\NotoSansCJKsc-Regular.ttf"
                };
                for (var i = 0; i < rels.Length; i++)
                {
                    try
                    {
                        var full = Path.GetFullPath(Path.Combine(gameDirectory, rels[i]));
                        if (File.Exists(full)) return full;
                    }
                    catch { }
                }
                return null;
            }
        }
    }
}

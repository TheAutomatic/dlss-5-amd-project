using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OptScalerNR.Launcher
{
    [DataContract]
    internal sealed class CommunityPresetManifest
    {
        [DataMember(Name = "schema")] public int Schema { get; set; }
        [DataMember(Name = "enabled")] public bool Enabled { get; set; }
        [DataMember(Name = "indexUrls")] public string[] IndexUrls { get; set; }
        [DataMember(Name = "tagsUrl")] public string TagsUrl { get; set; }
        [DataMember(Name = "aliasesUrl")] public string AliasesUrl { get; set; }
        [DataMember(Name = "relayEndpoint")] public string RelayEndpoint { get; set; }
        [DataMember(Name = "minLauncherVersion")] public string MinLauncherVersion { get; set; }

        internal bool IsEnabledFor(string launcherVersion)
        {
            return Schema == 1 && Enabled && (string.IsNullOrWhiteSpace(MinLauncherVersion) ||
                (LauncherUpdateManager.CompareVersions(launcherVersion, MinLauncherVersion) ?? -1) >= 0);
        }

        internal static Uri HttpsUrl(string value, bool relay)
        {
            Uri uri;
            if (!Uri.TryCreate(value == null ? "" : value.Trim(), UriKind.Absolute, out uri) ||
                uri.Scheme != Uri.UriSchemeHttps || uri.Host.Length == 0 || uri.UserInfo.Length != 0 ||
                uri.Fragment.Length != 0 || (relay && (uri.Port != 443 || uri.Query.Length != 0))) return null;
            return uri;
        }
    }

    [DataContract]
    internal sealed class CommunityPreset
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "kind")] public string Kind { get; set; }
        [DataMember(Name = "exe")] public string Exe { get; set; }
        [DataMember(Name = "game")] public string Game { get; set; }
        [DataMember(Name = "gameName")] public string GameName { get; set; }
        [DataMember(Name = "gameNameZh")] public string GameNameZh { get; set; }
        [DataMember(Name = "gameNameEn")] public string GameNameEn { get; set; }
        [DataMember(Name = "code")] public string Code { get; set; }
        [DataMember(Name = "createdAt")] public string CreatedAt { get; set; }
        [DataMember(Name = "hardware")] public CommunityPresetHardware Hardware { get; set; }
        [DataMember(Name = "tags")] public string[] Tags { get; set; }
        [DataMember(Name = "launcherVersion")] public string LauncherVersion { get; set; }
        [DataMember(Name = "versions")] public CommunityPresetVersions Versions { get; set; }

        internal string DisplayName(bool chinese)
        {
            var preferred = CommunityPresetClient.DisplayText(chinese ? GameNameZh : GameNameEn, 120);
            if (preferred.Length != 0) return preferred;
            var common = CommunityPresetClient.DisplayText(GameName, 120);
            if (common.Length != 0) return common;
            var game = CommunityPresetClient.DisplayText(Game, 120);
            return game.Length != 0 ? game : CommunityPresetClient.DisplayText(Exe, 120);
        }
    }

    [DataContract]
    internal sealed class CommunityPresetVersions
    {
        [DataMember(Name = "launcher")] public string Launcher { get; set; }
        [DataMember(Name = "dlssnr")] public string Dlssnr { get; set; }
        [DataMember(Name = "cameraFilters")] public string CameraFilters { get; set; }
    }

    [DataContract]
    internal sealed class CommunityPresetHardware
    {
        [DataMember(Name = "cpu")] public string Cpu { get; set; }
        [DataMember(Name = "gpu")] public string Gpu { get; set; }
        [DataMember(Name = "memoryGb")] public int MemoryGb { get; set; }
    }

    [DataContract]
    internal class CommunityTagLabel
    {
        [DataMember(Name = "labelZh")] public string LabelZh;
        [DataMember(Name = "labelEn")] public string LabelEn;

        internal string Localize(bool chinese)
        {
            var preferred = CommunityPresetClient.DisplayText(chinese ? LabelZh : LabelEn, 60);
            return preferred.Length != 0 ? preferred : CommunityPresetClient.DisplayText(chinese ? LabelEn : LabelZh, 60);
        }
    }

    [DataContract]
    internal sealed class CommunityTag : CommunityTagLabel
    {
        [DataMember(Name = "id")] public string Id;
    }

    [DataContract]
    internal sealed class CommunityTagGroup : CommunityTagLabel
    {
        [DataMember(Name = "singleSelect")] public bool SingleSelect;
        [DataMember(Name = "tags")] public CommunityTag[] Tags;
    }

    [DataContract]
    internal sealed class CommunityTagCatalog
    {
        [DataMember(Name = "schema")] public int Schema;
        [DataMember(Name = "maxTagsPerPreset")] public int MaxTags;
        [DataMember(Name = "groups")] public CommunityTagGroup[] Groups;

        static readonly Regex TagId = new Regex(@"^[a-z0-9][a-z0-9_-]{0,31}$", RegexOptions.Compiled);

        internal static readonly CommunityTagCatalog Default = new CommunityTagCatalog {
            Schema = 1, MaxTags = 3, Groups = new[] {
                new CommunityTagGroup { LabelZh = "调校取向", LabelEn = "Tuning Focus", SingleSelect = true, Tags = new[] {
                    Tag("balanced", "均衡", "Balanced"),
                    Tag("quality", "画质优先", "Quality"),
                    Tag("performance", "性能优先", "Performance")
                } },
                new CommunityTagGroup { LabelZh = "色彩与光影", LabelEn = "Color & Lighting", Tags = new[] {
                    Tag("natural", "自然", "Natural"),
                    Tag("vivid", "鲜艳", "Vivid"),
                    Tag("warm", "暖色", "Warm"),
                    Tag("cool", "冷色", "Cool"),
                    Tag("cinematic", "电影感", "Cinematic"),
                    Tag("low-light", "暗光 / 夜景", "Low Light"),
                    Tag("shadow-lift", "暗部提亮", "Shadow Lift"),
                    Tag("high-contrast", "高对比", "High Contrast"),
                    Tag("dehaze", "去灰通透", "Dehaze"),
                    Tag("hdr", "HDR 适配", "HDR Tuned")
                } },
                new CommunityTagGroup { LabelZh = "画面质感", LabelEn = "Visual Feel", Tags = new[] {
                    Tag("sharp", "锐利清晰", "Sharp"),
                    Tag("soft", "柔和", "Soft"),
                    Tag("realistic", "写实", "Realistic"),
                    Tag("anime", "二次元 / 风格化", "Stylized / Anime"),
                    Tag("other", "其他", "Other")
                } }
            }
        };

        static CommunityTag Tag(string id, string zh, string en)
        {
            return new CommunityTag { Id = id, LabelZh = zh, LabelEn = en };
        }

        internal static CommunityTagCatalog Normalize(CommunityTagCatalog catalog)
        {
            if (catalog == null || catalog.Schema != 1 || catalog.Groups == null)
                throw new InvalidDataException("The tag catalog uses an unsupported format.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var groups = new List<CommunityTagGroup>();
            foreach (var group in catalog.Groups)
            {
                if (group == null || group.Tags == null || group.Localize(false).Length == 0) continue;
                group.Tags = group.Tags.Where(tag => tag != null && tag.Id != null && TagId.IsMatch(tag.Id) &&
                    tag.Localize(false).Length != 0 && ids.Add(tag.Id)).ToArray();
                if (group.Tags.Length != 0) groups.Add(group);
            }
            if (groups.Count == 0) throw new InvalidDataException("The tag catalog contains no usable tags.");
            catalog.Groups = groups.ToArray();
            if (catalog.MaxTags <= 0 || catalog.MaxTags > 3) catalog.MaxTags = 3;
            return catalog;
        }

        internal string Label(string id, bool chinese)
        {
            var tag = Groups.SelectMany(group => group.Tags).FirstOrDefault(candidate => candidate.Id == id);
            return tag != null ? tag.Localize(chinese) : null;
        }
    }

    [DataContract]
    internal sealed class CommunityAliasRule
    {
        [DataMember(Name = "canonicalExe")] public string CanonicalExe { get; set; }
        [DataMember(Name = "displayName")] public string DisplayName { get; set; }
        [DataMember(Name = "displayNameZh")] public string DisplayNameZh { get; set; }
        [DataMember(Name = "displayNameEn")] public string DisplayNameEn { get; set; }
        [DataMember(Name = "nicknames")] public string[] Nicknames { get; set; }
        [DataMember(Name = "names")] public string[] Names { get; set; }
    }

    [DataContract]
    internal sealed class CommunityAliasDocument
    {
        [DataMember(Name = "schema")] public int Schema { get; set; }
        [DataMember(Name = "aliases")] public Dictionary<string, CommunityAliasRule> Aliases { get; set; }
        [DataMember(Name = "nameAliases")] public CommunityAliasRule[] NameAliases { get; set; }
    }

    internal enum CommunityGameMatchKind
    {
        None,
        Exact,
        Fuzzy
    }

    internal sealed class CommunityGameEntry
    {
        internal string CanonicalExe;
        internal string DisplayName;
        internal string DisplayNameZh;
        internal string DisplayNameEn;
        internal HashSet<string> Exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> CanonicalKeys = new HashSet<string>(StringComparer.Ordinal);
        internal HashSet<string> ExactNicknameKeys = new HashSet<string>(StringComparer.Ordinal);
        internal HashSet<string> EntryNumbers = new HashSet<string>(StringComparer.Ordinal);
        internal List<string> CanonicalTerms = new List<string>();
        internal List<string> NicknameTerms = new List<string>();

        internal string LocalizedLabel(bool chinese)
        {
            var preferred = CommunityPresetClient.DisplayText(chinese ? DisplayNameZh : DisplayNameEn, 120);
            if (preferred.Length != 0) return preferred;
            var fallback = CommunityPresetClient.DisplayText(DisplayName, 120);
            if (fallback.Length != 0) return fallback;
            var other = CommunityPresetClient.DisplayText(chinese ? DisplayNameEn : DisplayNameZh, 120);
            return other.Length != 0 ? other : CanonicalExe;
        }

        internal string PromptLabel(bool chinese)
        {
            var zh = CommunityPresetClient.DisplayText(DisplayNameZh, 120);
            var en = CommunityPresetClient.DisplayText(DisplayNameEn, 120);
            if (en.Length == 0) en = CommunityPresetClient.DisplayText(DisplayName, 120);
            if (!chinese) return en.Length != 0 ? en : (zh.Length != 0 ? zh : CanonicalExe);
            if (zh.Length != 0 && en.Length != 0 && !string.Equals(zh, en, StringComparison.OrdinalIgnoreCase))
                return zh + "（" + en + "）";
            return zh.Length != 0 ? zh : (en.Length != 0 ? en : CanonicalExe);
        }
    }

    internal sealed class CommunityGameMatch
    {
        internal CommunityGameMatchKind Kind;
        internal CommunityGameEntry Entry;
        internal static readonly CommunityGameMatch None = new CommunityGameMatch { Kind = CommunityGameMatchKind.None };
    }

    internal sealed class CommunityPresetDuplicate
    {
        internal CommunityPreset Preset;
        internal bool IsSameGame;
    }

    internal sealed class CommunityGameCatalog
    {
        static readonly Regex AsciiWordTermRegex = new Regex(@"^[a-z0-9][a-z0-9 \-]*$", RegexOptions.Compiled);
        const string CjkNumerals = "一二三四五六七八九十";
        readonly List<CommunityGameEntry> _entries;
        readonly Dictionary<string, CommunityGameEntry> _byExe;

        internal static readonly CommunityGameCatalog Default = BuildDefault();

        CommunityGameCatalog(List<CommunityGameEntry> entries)
        {
            _entries = entries;
            _byExe = new Dictionary<string, CommunityGameEntry>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < entries.Count; i++)
            {
                foreach (var exe in entries[i].Exes)
                {
                    if (!string.IsNullOrEmpty(exe) && !CommunityPresetClient.IsGenericExeTag(exe) && !_byExe.ContainsKey(exe))
                        _byExe[exe] = entries[i];
                }
            }
        }

        static CommunityGameCatalog BuildDefault()
        {
            var map = new Dictionary<string, CommunityGameEntry>(StringComparer.OrdinalIgnoreCase);
            Action<string, string, string, string[], string[]> add = delegate (string canon, string zh, string en, string[] exes, string[] nicks)
            {
                var rule = new CommunityAliasRule {
                    CanonicalExe = canon,
                    DisplayName = en,
                    DisplayNameZh = zh,
                    DisplayNameEn = en,
                    Nicknames = nicks
                };
                MergeRule(map, rule, exes);
            };
            add("ZenlessZoneZero", "绝区零", "Zenless Zone Zero", new[] { "ZenlessZoneZero" }, new[] { "ZZZ", "绝区0", "絕區零", "绝区灵" });
            add("wuwa", "鸣潮", "Wuthering Waves", null, new[] { "Wuthering Waves", "WutheringWaves", "Wuthering Waves Game", "WuWa", "鳴潮", "鸣朝", "库洛鸣潮" });
            add("b1-Win64-Shipping", "黑神话：悟空", "Black Myth: Wukong", new[] { "b1-Win64-Shipping" }, new[] { "BMW", "Wukong", "黑猴", "黑猴子", "黑悟空", "黑神话悟空" });
            add("Cyberpunk2077", "赛博朋克 2077", "Cyberpunk 2077", new[] { "Cyberpunk2077" }, new[] { "CP2077", "2077", "Cyberpunk", "赛博朋克", "賽博龐克2077", "赛博朋客2077" });
            add("wwm", "燕云十六声", "Where Winds Meet", new[] { "yysls", "wwm" }, new[] { "WWM", "YYSLS", "燕云", "燕雲十六聲", "燕云16声", "燕云十六生" });
            add("HT-Win64-Shipping", "异环", "Neverness to Everness", new[] { "HT-Win64-Shipping" }, new[] { "NTE", "異環", "异幻", "NevernessToEverness" });
            add("SilverPalaceClient-Win64-Shipping", "白银之城", "Silver Palace", new[] { "SilverPalaceClient-Win64-Shipping" }, new[] { "白銀之城", "白银城", "SilverPalace" });
            add("Endfield", "明日方舟：终末地", "Arknights: Endfield", new[] { "Endfield" }, new[] { "Endfield", "终末地", "終末地", "方舟终末地" });
            add("AI-LIMIT", "无限机兵", "AI LIMIT", new[] { "AI-LIMIT" }, new[] { "無限機兵", "无限机冰", "AILimit" });
            add("GenshinImpact", "原神", "Genshin Impact", new[] { "GenshinImpact", "YuanShen" }, new[] { "Genshin", "YuanShen", "GenshinImpact" });
            add("StarRail", "崩坏：星穹铁道", "Honkai: Star Rail", new[] { "StarRail", "HonkaiStarRail" }, new[] { "HSR", "星铁", "崩铁", "星穹铁道" });
            add("SB-Win64-Shipping", "剑星", "Stellar Blade", new[] { "SB-Win64-Shipping" }, new[] { "劍星", "星刃", "StellarBlade" });
            add("PBZ", "影之刃零", "Phantom Blade Zero", new[] { "PBZ", "PBZ-Win64-Shipping" }, new[] { "PBZ", "PB0", "影之刃0", "PhantomBladeZero" });
            add("DevilMayCry5", "鬼泣 5", "Devil May Cry 5", new[] { "DevilMayCry5" }, new[] { "DMC5", "DMC 5", "鬼泣5", "惡魔獵人5" });
            add("eldenring", "艾尔登法环", "ELDEN RING", new[] { "eldenring" }, new[] { "法环", "老头环", "艾爾登法環", "老頭環", "艾尔登" });
            add("RDR2", "荒野大镖客：救赎 2", "Red Dead Redemption 2", new[] { "RDR2" }, new[] { "RDR2", "RDR 2", "大表哥2", "荒野大镖客2", "碧血狂殺2" });
            add("witcher3", "巫师 3：狂猎", "The Witcher 3: Wild Hunt", new[] { "witcher3" }, new[] { "TW3", "巫师3", "巫師3", "狂猎", "The Witcher 3", "Witcher 3" });
            add("MonsterHunterWilds", "怪物猎人：荒野", "Monster Hunter Wilds", new[] { "MonsterHunterWilds" }, new[] { "MHWilds", "MHWS", "怪猎荒野", "怪物猎人荒野" });
            add("bg3", "博德之门 3", "Baldur's Gate 3", new[] { "bg3", "bg3_dx11" }, new[] { "BG3", "博德3", "柏德之門3", "博得之门3", "博德之门3" });
            add("ForzaHorizon5", "极限竞速：地平线 5", "Forza Horizon 5", new[] { "ForzaHorizon5" }, new[] { "FH5", "地平线5" });
            add("ForzaHorizon6", "极限竞速：地平线 6", "Forza Horizon 6", new[] { "ForzaHorizon6", "ForzaHorizon6_loader" }, new[] { "FH6", "地平线6" });
            add("CrimsonDesert", "红色沙漠", "Crimson Desert", new[] { "CrimsonDesert" }, new[] { "紅色沙漠", "红沙" });
            add("FallenDoll-Win64-Shipping", "堕落玩偶", "Fallen Doll", new[] { "FallenDoll-Win64-Shipping", "FallenDoll", "FallenDollLauncher" }, new[] { "墮落玩偶", "堕落人偶", "Operation Lovecraft" });
            add("Diablo IV", "暗黑破坏神 4", "Diablo IV", new[] { "Diablo IV" }, new[] { "D4", "暗黑4", "暗黑破坏神4", "暗黑破壞神4" });
            return new CommunityGameCatalog(new List<CommunityGameEntry>(map.Values));
        }

        static void AddUniqueTerm(List<string> list, string raw)
        {
            var text = CommunityPresetClient.DisplayText(raw, 120);
            if (text.Length == 0) return;
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], text, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(text);
        }

        static void MergeRule(Dictionary<string, CommunityGameEntry> map, CommunityAliasRule rule, string[] exeKeys)
        {
            if (rule == null) return;
            var canon = CommunityPresetClient.DisplayText(rule.CanonicalExe, 80);
            if (canon.Length == 0 && exeKeys != null && exeKeys.Length > 0)
                canon = CommunityPresetClient.DisplayText(exeKeys[0], 80);
            if (canon.Length == 0) return;

            CommunityGameEntry entry;
            if (!map.TryGetValue(canon, out entry))
            {
                entry = new CommunityGameEntry { CanonicalExe = canon };
                map[canon] = entry;
            }
            var dn = CommunityPresetClient.DisplayText(rule.DisplayName, 120);
            var dz = CommunityPresetClient.DisplayText(rule.DisplayNameZh, 120);
            var de = CommunityPresetClient.DisplayText(rule.DisplayNameEn, 120);
            if (entry.DisplayName == null && dn.Length != 0) entry.DisplayName = dn;
            if (entry.DisplayNameZh == null && dz.Length != 0) entry.DisplayNameZh = dz;
            if (entry.DisplayNameEn == null && de.Length != 0) entry.DisplayNameEn = de;
            if (exeKeys != null)
            {
                for (int i = 0; i < exeKeys.Length; i++)
                {
                    var exe = MochizukiShareCode.NormalizeGameTag(exeKeys[i]);
                    if (exe.Length != 0 && !CommunityPresetClient.IsGenericExeTag(exe))
                        entry.Exes.Add(exe);
                }
            }
            string[] canonicals = { dn, dz, de };
            for (int i = 0; i < canonicals.Length; i++)
            {
                if (canonicals[i].Length == 0) continue;
                var nk = CommunityPresetClient.NormalizeNameKey(canonicals[i]);
                if (nk.Length >= 2) entry.CanonicalKeys.Add(nk);
                AddUniqueTerm(entry.CanonicalTerms, canonicals[i]);
            }
            if (rule.Nicknames != null)
                for (int i = 0; i < rule.Nicknames.Length; i++)
                {
                    AddUniqueTerm(entry.NicknameTerms, rule.Nicknames[i]);
                    var nk = CommunityPresetClient.NormalizeNameKey(rule.Nicknames[i]);
                    if (nk.Length >= 2) entry.ExactNicknameKeys.Add(nk);
                }
            if (rule.Names != null)
                for (int i = 0; i < rule.Names.Length; i++)
                {
                    AddUniqueTerm(entry.NicknameTerms, rule.Names[i]);
                    var nk = CommunityPresetClient.NormalizeNameKey(rule.Names[i]);
                    if (nk.Length >= 2) entry.ExactNicknameKeys.Add(nk);
                }
            for (int i = 0; i < entry.CanonicalTerms.Count; i++)
                foreach (var num in CommunityPresetClient.ExtractSequelNumbers(CommunityPresetClient.FoldText(entry.CanonicalTerms[i])))
                    entry.EntryNumbers.Add(num);
            for (int i = 0; i < entry.NicknameTerms.Count; i++)
                foreach (var num in CommunityPresetClient.ExtractSequelNumbers(CommunityPresetClient.FoldText(entry.NicknameTerms[i])))
                    entry.EntryNumbers.Add(num);
        }

        internal static CommunityGameCatalog FromDocument(CommunityAliasDocument doc)
        {
            if (doc == null || doc.Schema != 1)
                throw new InvalidDataException("The game aliases catalog uses an unsupported format.");
            var map = new Dictionary<string, CommunityGameEntry>(StringComparer.OrdinalIgnoreCase);
            if (doc.Aliases != null)
            {
                foreach (var pair in doc.Aliases)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value == null) continue;
                    var rule = pair.Value;
                    if (string.IsNullOrWhiteSpace(rule.CanonicalExe)) rule.CanonicalExe = pair.Key;
                    MergeRule(map, rule, new[] { pair.Key });
                }
            }
            if (doc.NameAliases != null)
            {
                for (int i = 0; i < doc.NameAliases.Length; i++)
                    MergeRule(map, doc.NameAliases[i], null);
            }
            if (map.Count == 0)
                throw new InvalidDataException("The game aliases catalog contains no usable entries.");
            return new CommunityGameCatalog(new List<CommunityGameEntry>(map.Values));
        }

        internal CommunityGameEntry FindByExe(string exeTag)
        {
            var norm = MochizukiShareCode.NormalizeGameTag(exeTag);
            if (norm.Length == 0 || CommunityPresetClient.IsGenericExeTag(norm)) return null;
            CommunityGameEntry entry;
            return _byExe.TryGetValue(norm, out entry) ? entry : null;
        }

        internal CommunityGameEntry FindByCanonicalOrExe(string tag)
        {
            var norm = MochizukiShareCode.NormalizeGameTag(tag);
            if (norm.Length == 0) return null;
            CommunityGameEntry entry;
            if (!CommunityPresetClient.IsGenericExeTag(norm) && _byExe.TryGetValue(norm, out entry))
                return entry;
            for (int i = 0; i < _entries.Count; i++)
                if (string.Equals(_entries[i].CanonicalExe, norm, StringComparison.OrdinalIgnoreCase))
                    return _entries[i];
            return null;
        }

        internal CommunityGameEntry MatchDeterministic(string input, string exeTag)
        {
            var normInput = CommunityPresetClient.NormalizeNameKey(input);
            if (normInput.Length < 2) return null;
            var normExe = MochizukiShareCode.NormalizeGameTag(exeTag);

            CommunityGameEntry best = null;
            bool bestExe = false;
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (!entry.CanonicalKeys.Contains(normInput)) continue;
                bool exeHit = normExe.Length != 0 && entry.Exes.Contains(normExe);
                if (best == null || (exeHit && !bestExe)) { best = entry; bestExe = exeHit; }
            }
            if (best != null) return best;

            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (!entry.ExactNicknameKeys.Contains(normInput)) continue;
                bool exeHit = normExe.Length != 0 && entry.Exes.Contains(normExe);
                if (best == null || (exeHit && !bestExe)) { best = entry; bestExe = exeHit; }
            }
            return best;
        }

        static bool IsCjkChar(char ch)
        {
            return (ch >= '\u4E00' && ch <= '\u9FFF') ||
                   (ch >= '\u3400' && ch <= '\u4DBF') ||
                   (ch >= '\uF900' && ch <= '\uFAFF');
        }

        static int CountCjk(string s)
        {
            int count = 0;
            for (int i = 0; i < s.Length; i++)
                if (IsCjkChar(s[i])) count++;
            return count;
        }

        static bool IsNumericPair(char a, char b)
        {
            if (char.IsDigit(a) || char.IsDigit(b)) return true;
            return CjkNumerals.IndexOf(a) >= 0 && CjkNumerals.IndexOf(b) >= 0;
        }

        static bool IsWithinOneEdit(string a, string b)
        {
            int la = a.Length, lb = b.Length;
            if (la == lb)
            {
                int diff = -1;
                for (int i = 0; i < la; i++)
                {
                    if (a[i] != b[i])
                    {
                        if (diff >= 0 || IsNumericPair(a[i], b[i])) return false;
                        diff = i;
                    }
                }
                return diff >= 0;
            }
            if (Math.Abs(la - lb) != 1) return false;
            string s = la < lb ? a : b;
            string l = la < lb ? b : a;
            int si = 0, li = 0;
            bool skipped = false;
            while (si < s.Length && li < l.Length)
            {
                if (s[si] == l[li]) { si++; li++; continue; }
                if (skipped || char.IsDigit(l[li])) return false;
                skipped = true;
                li++;
            }
            if (!skipped && li < l.Length && char.IsDigit(l[li])) return false;
            return true;
        }

        static bool ContainsWithDigitBoundary(string haystack, string needle)
        {
            bool leadDigit = char.IsDigit(needle[0]);
            bool trailDigit = char.IsDigit(needle[needle.Length - 1]);
            int start = 0;
            while (start <= haystack.Length - needle.Length)
            {
                int idx = haystack.IndexOf(needle, start, StringComparison.Ordinal);
                if (idx < 0) return false;
                bool leftOk = !leadDigit || idx == 0 || !char.IsDigit(haystack[idx - 1]);
                int end = idx + needle.Length;
                bool rightOk = !trailDigit || end >= haystack.Length || !char.IsDigit(haystack[end]);
                if (leftOk && rightOk) return true;
                start = idx + 1;
            }
            return false;
        }

        static bool HasNumberConflict(HashSet<string> inputNums, HashSet<string> entryNums)
        {
            if (inputNums.Count == 0) return false;
            foreach (var n in inputNums)
                if (!entryNums.Contains(n)) return true;
            return false;
        }

        static int ScoreTerm(string foldedInput, string normInput, string term, bool isNickname)
        {
            var termFolded = CommunityPresetClient.FoldText(term);
            var termNorm = CommunityPresetClient.NormalizeNameKey(termFolded);
            if (termNorm.Length < 2) return 0;
            if (isNickname && normInput == termNorm)
                return 1000 + termNorm.Length;

            int best = 0;
            if (AsciiWordTermRegex.IsMatch(termFolded))
            {
                var pattern = @"(?<![a-z0-9])" + Regex.Escape(termFolded) + @"(?![a-z0-9])";
                if (Regex.IsMatch(foldedInput, pattern, RegexOptions.CultureInvariant))
                {
                    int score = 700 + termNorm.Length * 10;
                    if (score > best) best = score;
                }
            }
            int cjkCount = CountCjk(termNorm);
            if ((cjkCount >= 2 || termNorm.Length >= 5) && ContainsWithDigitBoundary(normInput, termNorm))
            {
                int score = 500 + termNorm.Length * 10;
                if (score > best) best = score;
            }
            bool typoEligible = (cjkCount >= 3 && normInput.Length >= 3) ||
                                (cjkCount == 0 && termNorm.Length >= 5 && normInput.Length >= 4);
            if (typoEligible && Math.Abs(normInput.Length - termNorm.Length) <= 1 && IsWithinOneEdit(normInput, termNorm))
            {
                int score = 300 + termNorm.Length * 10;
                if (score > best) best = score;
            }
            return best;
        }

        internal CommunityGameMatch Match(string input, string exeTag)
        {
            var raw = CommunityPresetClient.DisplayText(input, 120);
            var foldedInput = CommunityPresetClient.FoldText(raw);
            var normInput = CommunityPresetClient.NormalizeNameKey(foldedInput);
            if (normInput.Length == 0) return CommunityGameMatch.None;
            var normExe = MochizukiShareCode.NormalizeGameTag(exeTag);

            // 1. Exact canonical match (no confirmation prompt needed)
            CommunityGameEntry exact = null;
            bool exactExeMatch = false;
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (!entry.CanonicalKeys.Contains(normInput)) continue;
                bool exeHit = normExe.Length != 0 && entry.Exes.Contains(normExe);
                if (exact == null || (exeHit && !exactExeMatch))
                {
                    exact = entry;
                    exactExeMatch = exeHit;
                }
            }
            if (exact != null)
                return new CommunityGameMatch { Kind = CommunityGameMatchKind.Exact, Entry = exact };

            // 2. Fuzzy / regex / nickname / typo match (strict sequel-number guard)
            var inputNums = CommunityPresetClient.ExtractSequelNumbers(foldedInput);
            CommunityGameEntry bestEntry = null;
            int bestScore = 0;
            bool bestExeMatch = false;
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (HasNumberConflict(inputNums, entry.EntryNumbers)) continue;
                int score = 0;
                for (int j = 0; j < entry.CanonicalTerms.Count; j++)
                {
                    int s = ScoreTerm(foldedInput, normInput, entry.CanonicalTerms[j], false);
                    if (s > score) score = s;
                }
                for (int j = 0; j < entry.NicknameTerms.Count; j++)
                {
                    int s = ScoreTerm(foldedInput, normInput, entry.NicknameTerms[j], true);
                    if (s > score) score = s;
                }
                if (score <= 0) continue;
                bool exeHit = normExe.Length != 0 && entry.Exes.Contains(normExe);
                if (bestEntry == null || score > bestScore || (score == bestScore && exeHit && !bestExeMatch))
                {
                    bestEntry = entry;
                    bestScore = score;
                    bestExeMatch = exeHit;
                }
            }
            if (bestEntry != null)
                return new CommunityGameMatch { Kind = CommunityGameMatchKind.Fuzzy, Entry = bestEntry };
            return CommunityGameMatch.None;
        }
    }

    internal sealed class CommunityPresetServiceException : IOException
    {
        public HttpStatusCode StatusCode { get; private set; }
        public string ServerError { get; private set; }

        public CommunityPresetServiceException(HttpStatusCode statusCode, string serverError)
            : base("The preset service returned HTTP " + (int)statusCode + ".")
        {
            StatusCode = statusCode;
            ServerError = serverError;
        }
    }

    internal sealed class CommunityPresetClient
    {
        internal const string PresetKind = "dlssnr-mz5";
        internal const string PresetKindDlssnrMz6 = "dlssnr-mz6";
        internal const string PresetKindCombined = "dlssnr-cf-mz6";
        internal const string PresetKindCameraFilters = "camerafilters-mz6";
        const int RequestTimeoutMs = 15000;
        const int MaxRequestBytes = 72 * 1024;
        const int MaxResponseBytes = 4 * 1024 * 1024;
        static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly Regex DisplaySeparators = new Regex(@"[\s\p{Cc}\p{Cf}]+", RegexOptions.Compiled);
        readonly CommunityPresetManifest _manifest;
        readonly UpdateProxyConfig _proxy;
        readonly LauncherUpdateManager _updates;

        static CommunityPresetClient()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
        }

        [DataContract]
        sealed class PresetList
        {
            [DataMember(Name = "schema")] public int Schema { get; set; }
            [DataMember(Name = "presets", IsRequired = true)] public CommunityPreset[] Presets { get; set; }
        }

        [DataContract]
        sealed class SubmissionReceipt
        {
            [DataMember(Name = "status")] public string Status { get; set; }
            [DataMember(Name = "relayId")] public string RelayId { get; set; }
        }

        [DataContract]
        sealed class PresetSubmission
        {
            [DataMember(Name = "kind")] public string Kind { get; set; }
            [DataMember(Name = "exe")] public string Exe { get; set; }
            [DataMember(Name = "game")] public string Game { get; set; }
            [DataMember(Name = "gameName")] public string GameName { get; set; }
            [DataMember(Name = "code")] public string Code { get; set; }
            [DataMember(Name = "hardware", EmitDefaultValue = false)] public CommunityPresetHardware Hardware { get; set; }
            [DataMember(Name = "tags", EmitDefaultValue = false)] public string[] Tags { get; set; }
            [DataMember(Name = "launcherVersion", EmitDefaultValue = false)] public string LauncherVersion { get; set; }
            [DataMember(Name = "versions")] public CommunityPresetVersions Versions { get; set; }
        }

        [DataContract]
        sealed class ServiceError
        {
            [DataMember(Name = "error")] public string Error { get; set; }
            [DataMember(Name = "message")] public string Message { get; set; }
        }

        internal CommunityPresetClient(CommunityPresetManifest manifest, UpdateProxyConfig proxy, LauncherUpdateManager updates = null)
        {
            _manifest = manifest;
            _proxy = proxy;
            _updates = updates;
        }

        internal async Task<CommunityPreset[]> ListAsync(CancellationToken cancellationToken)
        {
            Exception failure = null;
            foreach (var url in _manifest.IndexUrls ?? new string[0])
            {
                var uri = CommunityPresetManifest.HttpsUrl(url, false);
                if (uri == null) continue;
                try
                {
                    var list = await SendAsync<PresetList>(uri, null, cancellationToken).ConfigureAwait(false);
                    if (list.Presets == null || (list.Schema != 0 && list.Schema != 1))
                        throw new InvalidDataException("The preset index uses an unsupported format.");
                    return list.Presets;
                }
                catch (Exception ex)
                {
                    if (!IsRequestFailure(ex)) throw;
                    failure = ex;
                }
            }
            if (failure != null) throw failure;
            throw new InvalidDataException("The manifest contains no usable preset index URL.");
        }

        internal async Task<CommunityTagCatalog> LoadTagsAsync(CancellationToken cancellationToken)
        {
            var uri = CommunityPresetManifest.HttpsUrl(_manifest.TagsUrl, false);
            if (uri != null)
            {
                try
                {
                    var catalog = await SendAsync<CommunityTagCatalog>(uri, null, cancellationToken).ConfigureAwait(false);
                    return CommunityTagCatalog.Normalize(catalog);
                }
                catch (Exception ex)
                {
                    if (!IsRequestFailure(ex)) throw;
                }
            }
            return CommunityTagCatalog.Default;
        }

        internal async Task<CommunityGameCatalog> LoadAliasesAsync(CancellationToken cancellationToken)
        {
            var uri = CommunityPresetManifest.HttpsUrl(_manifest.AliasesUrl, false);
            if (uri != null)
            {
                try
                {
                    var doc = await SendAsync<CommunityAliasDocument>(uri, null, cancellationToken).ConfigureAwait(false);
                    return CommunityGameCatalog.FromDocument(doc);
                }
                catch (Exception ex)
                {
                    if (!IsRequestFailure(ex)) throw;
                }
            }
            return CommunityGameCatalog.Default;
        }

        internal Task<string> PublishAsync(string game, string gameName, string code,
            CommunityPresetHardware hardware, string[] tags, CommunityPresetVersions versions, CancellationToken cancellationToken)
        {
            return PublishAsync(PresetKind, game, gameName, code, hardware, tags, versions, cancellationToken);
        }

        internal async Task<string> PublishAsync(string kind, string game, string gameName, string code,
            CommunityPresetHardware hardware, string[] tags, CommunityPresetVersions versions, CancellationToken cancellationToken)
        {
            var relay = CommunityPresetManifest.HttpsUrl(_manifest.RelayEndpoint, true);
            if (relay == null) throw new InvalidOperationException("The preset relay is unavailable.");
            var normalizedKind = string.IsNullOrWhiteSpace(kind) ? PresetKind : kind.Trim();
            if (normalizedKind != PresetKind && normalizedKind != PresetKindDlssnrMz6 &&
                normalizedKind != PresetKindCombined && normalizedKind != PresetKindCameraFilters)
                throw new InvalidDataException("Unsupported community preset kind.");
            var submission = new PresetSubmission {
                Kind = normalizedKind, Exe = game, Game = game, GameName = gameName, Code = code, Hardware = hardware,
                Tags = tags, LauncherVersion = versions.Launcher, Versions = versions
            };
            var uri = new Uri(relay.AbsoluteUri.TrimEnd('/') + "/api/presets");
            var body = Utf8.GetBytes(JsonUtil.Write(submission));
            var receipt = await SendAsync<SubmissionReceipt>(uri, body, cancellationToken).ConfigureAwait(false);
            if (receipt.Status != "accepted" || string.IsNullOrWhiteSpace(receipt.RelayId))
                throw new InvalidDataException("The preset relay did not acknowledge the submission.");
            return receipt.RelayId.Trim();
        }

        internal static bool UsesTunnelProxy(UpdateProxyConfig proxy)
        {
            return proxy != null && (proxy.Mode == "https" || proxy.Mode == "socks4" || proxy.Mode == "socks5");
        }

        internal static bool IsRequestFailure(Exception error)
        {
            return error is IOException || error is InvalidDataException || error is WebException || error is TimeoutException || error is SocketException;
        }

        internal static string DisplayText(string value, int maximum)
        {
            if (maximum <= 0) return "";
            var result = DisplaySeparators.Replace(value ?? "", " ").Trim();
            if (result.Length <= maximum) return result;
            int length = char.IsHighSurrogate(result[maximum - 1]) ? maximum - 1 : maximum;
            return result.Substring(0, length).TrimEnd();
        }

        internal static CommunityPreset[] SelectPresets(IEnumerable<CommunityPreset> entries, string game)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var rows = entries.Where(preset => IsSupportedPreset(preset) &&
                (string.IsNullOrEmpty(game) || MatchesGameTag(preset.Exe, game) || MatchesGameTag(preset.Game, game)) && ids.Add(preset.Id));
            return rows.OrderByDescending(preset => ParseDate(preset.CreatedAt))
                .ThenByDescending(preset => long.Parse(preset.Id, CultureInfo.InvariantCulture)).ToArray();
        }

        static bool IsSupportedPreset(CommunityPreset preset)
        {
            long number;
            return preset != null &&
                (string.IsNullOrEmpty(preset.Kind) || preset.Kind == PresetKind ||
                 preset.Kind == PresetKindDlssnrMz6 || preset.Kind == PresetKindCombined ||
                 preset.Kind == PresetKindCameraFilters) &&
                long.TryParse(preset.Id, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0 &&
                preset.Id == number.ToString(CultureInfo.InvariantCulture) &&
                (!string.IsNullOrWhiteSpace(preset.Exe) || !string.IsNullOrWhiteSpace(preset.Game)) &&
                !string.IsNullOrWhiteSpace(preset.Code);
        }

        internal static bool MatchesKindAndCode(string kind, MochizukiShareCode.DecodedCode decoded)
        {
            if (decoded == null) return false;
            var k = string.IsNullOrEmpty(kind) ? PresetKind : kind;
            if (k == PresetKind) return decoded.Version <= 5 && !decoded.HasCameraFilters;
            if (k == PresetKindDlssnrMz6) return decoded.Version == 6 && decoded.HasDlssnr && !decoded.HasCameraFilters;
            if (k == PresetKindCombined) return decoded.Version == 6 && decoded.HasDlssnr && decoded.HasCameraFilters;
            if (k == PresetKindCameraFilters) return decoded.Version == 6 && !decoded.HasDlssnr && decoded.HasCameraFilters;
            return false;
        }

        internal static bool MatchesGameTag(string name, string gameTag)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(gameTag) ||
                name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0) return false;
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            return string.Equals(name, gameTag, StringComparison.OrdinalIgnoreCase);
        }

        static readonly HashSet<string> GenericExeTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "client-win64-shipping",
            "client-wingdk-shipping",
            "client-win32-shipping",
            "game-win64-shipping",
            "game-wingdk-shipping",
            "game-win32-shipping",
            "shipping-win64-shipping",
            "unrealgame-win64-shipping",
            "client",
            "game",
            "launcher",
            "start",
            "main",
            "app",
            "bootstrap",
            "nvremixbridge"
        };

        static string StripExeSuffix(string value)
        {
            var text = (value ?? "").Trim();
            return text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? text.Substring(0, text.Length - 4) : text;
        }

        internal static bool IsGenericExeTag(string tag)
        {
            var norm = MochizukiShareCode.NormalizeGameTag(tag);
            return !string.IsNullOrEmpty(norm) && GenericExeTags.Contains(norm);
        }

        static readonly Regex CompactRomanLongRegex = new Regex(
            @"(?<![a-z0-9])(ff|dmc|gow|gta|tes|kcd|tlou|civ|mgs)(xviii|xvii|xvi|xiv|xix|xiii|xii|viii|vii|iii|xx|xv|xi|ix|vi|iv|ii|x|v|i)(?=$|[\s:\-·：_\u4e00-\u9fff])",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex CompactRomanShortRegex = new Regex(
            @"(?<![a-z0-9])(re|sh|ds|ac)(xviii|xvii|xvi|xiv|xix|xiii|xii|viii|vii|iii|xx|xv|xi|ix|vi|iv|ii)(?=$|[\s:\-·：_\u4e00-\u9fff])",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex RomanNumeralRegex = new Regex(
            @"(?<=[\s:\-·：_\u4e00-\u9fff])(xviii|xvii|xvi|xiv|xix|xiii|xii|viii|vii|iii|xx|xv|xi|ix|vi|iv|ii|x|v|i)(?=$|[\s:\-·：_\u4e00-\u9fff])",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Dictionary<string, string> RomanToDigit = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "i", "1" }, { "ii", "2" }, { "iii", "3" }, { "iv", "4" }, { "v", "5" },
            { "vi", "6" }, { "vii", "7" }, { "viii", "8" }, { "ix", "9" }, { "x", "10" },
            { "xi", "11" }, { "xii", "12" }, { "xiii", "13" }, { "xiv", "14" }, { "xv", "15" },
            { "xvi", "16" }, { "xvii", "17" }, { "xviii", "18" }, { "xix", "19" }, { "xx", "20" }
        };
        static readonly Regex CjkSequelNumeralRegex = new Regex(
            @"([\u4e00-\u9fff])[ \t]*([二三四五六七八九])(?=$|[\s:\-·：_]|重制|重製|重置|年度|豪华|豪華|终极|終極|完全|完整|高清|加强|加強|典藏|导演|導演|特别|特別|版|pc|端游|端遊)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Dictionary<char, char> CjkToDigit = new Dictionary<char, char>
        {
            { '二', '2' }, { '三', '3' }, { '四', '4' }, { '五', '5' },
            { '六', '6' }, { '七', '7' }, { '八', '8' }, { '九', '9' }
        };
        static readonly Regex DecimalVersionRegex = new Regex(
            @"\b\d+\.\d+(?:\.\d+)*\b",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex NoiseNumericTokenRegex = new Regex(
            @"(?<![a-z0-9])(?:4k|2k|8k|1080p|1440p|2160p|dx11|dx12|win64|win32|x64|x86)(?![a-z0-9])",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex IntegerRunRegex = new Regex(@"\d+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        internal static string FoldText(string value)
        {
            var text = DisplayText(value, 120);
            if (text.Length == 0) return "";
            text = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
            text = CompactRomanLongRegex.Replace(text, m => m.Groups[1].Value + RomanToDigit[m.Groups[2].Value]);
            text = CompactRomanShortRegex.Replace(text, m => m.Groups[1].Value + RomanToDigit[m.Groups[2].Value]);
            text = RomanNumeralRegex.Replace(text, m => RomanToDigit[m.Groups[1].Value]);
            text = CjkSequelNumeralRegex.Replace(text, m => m.Groups[1].Value + CjkToDigit[m.Groups[2].Value[0]]);
            return text;
        }

        internal static HashSet<string> ExtractSequelNumbers(string folded)
        {
            var nums = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(folded)) return nums;
            var cleaned = DecimalVersionRegex.Replace(folded, " ");
            cleaned = NoiseNumericTokenRegex.Replace(cleaned, " ");
            var matches = IntegerRunRegex.Matches(cleaned);
            for (int i = 0; i < matches.Count; i++)
                nums.Add(matches[i].Value);
            return nums;
        }

        internal static string NormalizeNameKey(string value)
        {
            var text = FoldText(value);
            if (text.Length == 0) return "";
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
                if (char.IsLetterOrDigit(text[i])) sb.Append(text[i]);
            return sb.ToString();
        }

        internal static bool IsUsableCustomGameName(string candidate, string gameTag)
        {
            var text = DisplayText(candidate, 120);
            if (text.Length == 0) return false;
            var normTag = StripExeSuffix(MochizukiShareCode.NormalizeGameTag(gameTag));
            if (!string.IsNullOrEmpty(normTag) && string.Equals(text, normTag, StringComparison.OrdinalIgnoreCase))
                return false;
            var stripped = StripExeSuffix(text);
            if (stripped.Length > 0 && GenericExeTags.Contains(stripped)) return false;
            if (GamePaths.IsGenericSubdirName(text)) return false;
            return true;
        }

        internal static string ResolvePublishGameName(GameInfo game, string gameTag)
        {
            var normTag = MochizukiShareCode.NormalizeGameTag(gameTag);
            if (game != null && !string.IsNullOrWhiteSpace(game.CustomName) && IsUsableCustomGameName(game.CustomName, normTag))
                return DisplayText(game.CustomName, 120);

            var catId = BuiltInAsiPresets.DetectCategory(game);
            if (!string.IsNullOrEmpty(catId))
            {
                var cat = BuiltInAsiPresets.FindCategory(catId);
                var labelEn = cat != null ? DisplayText(cat.LabelEn, 120) : "";
                if (labelEn.Length != 0) return labelEn;
            }

            var display = game != null ? DisplayText(game.DisplayName, 120) : "";
            if (IsUsableCustomGameName(display, normTag)) return display;
            if (!IsGenericExeTag(normTag) && display.Length != 0 && !GamePaths.IsGenericSubdirName(display) &&
                !string.Equals(display, normTag, StringComparison.OrdinalIgnoreCase))
                return display;

            if (game != null)
            {
                var inferred = DisplayText(GamePaths.InferGameNameFromExe(game.Exe, game.RootDirectory), 120);
                if (IsUsableCustomGameName(inferred, normTag)) return inferred;
            }

            if (display.Length != 0 && !GamePaths.IsGenericSubdirName(display)) return display;
            return !string.IsNullOrEmpty(normTag) ? normTag : "";
        }

        internal static string ScopeBadge(string kind, bool chinese)
        {
            if (string.Equals(kind, PresetKindCombined, StringComparison.OrdinalIgnoreCase))
                return chinese ? "NR + 滤镜" : "NR + CF";
            if (string.Equals(kind, PresetKindCameraFilters, StringComparison.OrdinalIgnoreCase))
                return chinese ? "仅滤镜" : "CF Only";
            return null;
        }

        static readonly Regex ExactIdTokenRegex = new Regex(@"^#[0-9]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        internal static bool MatchesSearch(CommunityPreset preset, string query, CommunityTagCatalog tagCatalog, bool chinese)
        {
            if (string.IsNullOrWhiteSpace(query)) return true;
            if (preset == null) return false;
            var idText = preset.Id ?? "";
            var exactIdTag = idText.Length > 0 ? "#" + idText : "";
            var tokens = query.Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var remaining = new List<string>(tokens.Length);
            for (int i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i];
                if (ExactIdTokenRegex.IsMatch(token))
                {
                    if (!string.Equals(token, exactIdTag, StringComparison.Ordinal))
                        return false;
                }
                else
                {
                    remaining.Add(token);
                }
            }
            if (remaining.Count == 0) return true;
            var catalog = tagCatalog ?? CommunityTagCatalog.Default;
            var tagTexts = (preset.Tags ?? new string[0])
                .SelectMany(id => new[] { id, catalog.Label(id, chinese) ?? "", catalog.Label(id, !chinese) ?? "" })
                .ToArray();
            var fields = new List<string>(tagTexts.Length + 12) {
                idText,
                exactIdTag,
                preset.DisplayName(chinese), preset.DisplayName(!chinese),
                preset.GameName, preset.GameNameZh, preset.GameNameEn,
                preset.Game, preset.Exe, preset.Kind,
                ScopeBadge(preset.Kind, chinese) ?? "",
                ScopeBadge(preset.Kind, !chinese) ?? ""
            };
            fields.AddRange(tagTexts);
            return PresetBrowserChrome.MatchesQuery(string.Join(" ", remaining.ToArray()), fields.ToArray());
        }

        static string ResolvePresetCanonical(CommunityPreset preset, CommunityGameCatalog catalog)
        {
            if (preset == null) return null;
            var presetExeRaw = preset.Exe ?? "";
            var presetGameRaw = preset.Game ?? "";
            if (!string.IsNullOrEmpty(presetExeRaw) && !IsGenericExeTag(presetExeRaw))
            {
                var pByExe = catalog.FindByExe(presetExeRaw);
                if (pByExe != null) return pByExe.CanonicalExe;
            }
            if (!string.IsNullOrEmpty(presetGameRaw))
            {
                var pByGame = catalog.FindByCanonicalOrExe(presetGameRaw);
                if (pByGame != null) return pByGame.CanonicalExe;
            }
            string[] pTitles = { preset.GameName, preset.GameNameEn, preset.GameNameZh };
            for (int i = 0; i < pTitles.Length; i++)
            {
                var pByTitle = catalog.MatchDeterministic(pTitles[i], presetExeRaw);
                if (pByTitle != null) return pByTitle.CanonicalExe;
            }
            return null;
        }

        static bool IsSameGameForPublish(
            CommunityPreset preset,
            string gameTag,
            string typedGameName,
            GameInfo selectedGame,
            string detectedCategory,
            string resolvedGameName,
            CommunityGameCatalog catalog)
        {
            if (preset == null) return false;
            if (string.Equals(preset.Game, "unclassified", StringComparison.OrdinalIgnoreCase))
                return false;

            var normTag = MochizukiShareCode.NormalizeGameTag(gameTag);
            bool isGeneric = IsGenericExeTag(normTag);
            var typed = DisplayText(typedGameName, 120);

            string targetCanon = null;
            if (!isGeneric && normTag.Length != 0)
            {
                var byExe = catalog.FindByExe(normTag);
                if (byExe != null) targetCanon = byExe.CanonicalExe;
            }
            if (string.IsNullOrEmpty(targetCanon) && typed.Length != 0)
            {
                var exact = catalog.Match(typed, normTag);
                if (exact.Kind == CommunityGameMatchKind.Exact && exact.Entry != null)
                    targetCanon = exact.Entry.CanonicalExe;
            }

            var presetCanon = ResolvePresetCanonical(preset, catalog);
            if (!string.IsNullOrEmpty(targetCanon) && !string.IsNullOrEmpty(presetCanon))
                return string.Equals(targetCanon, presetCanon, StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(targetCanon) || !string.IsNullOrEmpty(presetCanon))
            {
                if (typed.Length == 0 && normTag.Length != 0)
                    return MatchesCurrentGame(preset, selectedGame, normTag, detectedCategory, resolvedGameName, catalog);
                return false;
            }

            if (!isGeneric && normTag.Length != 0)
            {
                if (MatchesGameTag(preset.Exe, normTag) || MatchesGameTag(preset.Game, normTag))
                    return true;
                if (typed.Length == 0)
                    return MatchesCurrentGame(preset, selectedGame, normTag, detectedCategory, resolvedGameName, catalog);
                return false;
            }

            if (typed.Length != 0)
            {
                if (!IsUsableCustomGameName(typed, normTag)) return false;
                var key = NormalizeNameKey(typed);
                if (key.Length < 2) return false;
                var presetGame = preset.Game ?? "";
                return NormalizeNameKey(preset.GameName) == key ||
                       NormalizeNameKey(preset.GameNameEn) == key ||
                       NormalizeNameKey(preset.GameNameZh) == key ||
                       (!IsGenericExeTag(presetGame) && NormalizeNameKey(presetGame) == key);
            }

            return normTag.Length != 0 &&
                   MatchesCurrentGame(preset, selectedGame, normTag, detectedCategory, resolvedGameName, catalog);
        }

        internal static CommunityPresetDuplicate FindDuplicatePreset(
            CommunityPreset[] presets,
            string[] fingerprints,
            string fingerprint,
            string gameTag,
            string typedGameName,
            GameInfo selectedGame,
            string detectedCategory,
            string resolvedGameName,
            CommunityGameCatalog gameCatalog = null)
        {
            if (presets == null || fingerprints == null || string.IsNullOrEmpty(fingerprint))
                return null;
            var catalog = gameCatalog ?? CommunityGameCatalog.Default;
            int count = Math.Min(presets.Length, fingerprints.Length);
            CommunityPreset crossGame = null;
            for (int i = 0; i < count; i++)
            {
                var preset = presets[i];
                if (preset == null || !string.Equals(fingerprints[i], fingerprint, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (IsSameGameForPublish(preset, gameTag, typedGameName, selectedGame, detectedCategory, resolvedGameName, catalog))
                    return new CommunityPresetDuplicate { Preset = preset, IsSameGame = true };
                if (crossGame == null)
                    crossGame = preset;
            }
            return crossGame != null ? new CommunityPresetDuplicate { Preset = crossGame, IsSameGame = false } : null;
        }

        internal static bool MatchesCurrentGame(
            CommunityPreset preset, GameInfo selectedGame, string gameTag, string detectedCategory, string resolvedGameName, CommunityGameCatalog gameCatalog = null)
        {
            if (preset == null || string.IsNullOrEmpty(gameTag)) return false;
            if (string.Equals(preset.Game, "unclassified", StringComparison.OrdinalIgnoreCase))
                return false;
            var catalog = gameCatalog ?? CommunityGameCatalog.Default;
            var presetExeRaw = preset.Exe ?? "";
            var presetGameRaw = preset.Game ?? "";

            // 1. Unified deterministic catalog canonical match (handles YuanShen <-> GenshinImpact, ZZZ <-> 绝区零, etc.)
            string localCanon = null;
            if (!IsGenericExeTag(gameTag))
            {
                var localByExe = catalog.FindByExe(gameTag);
                if (localByExe != null) localCanon = localByExe.CanonicalExe;
            }
            if (string.IsNullOrEmpty(localCanon) && selectedGame != null)
            {
                var byDisplay = catalog.MatchDeterministic(selectedGame.DisplayName, gameTag);
                if (byDisplay != null) localCanon = byDisplay.CanonicalExe;
            }
            if (string.IsNullOrEmpty(localCanon) && !string.IsNullOrEmpty(resolvedGameName))
            {
                var byResolved = catalog.MatchDeterministic(resolvedGameName, gameTag);
                if (byResolved != null) localCanon = byResolved.CanonicalExe;
            }
            if (string.IsNullOrEmpty(localCanon) && !string.IsNullOrEmpty(detectedCategory))
            {
                var byCat = catalog.FindByCanonicalOrExe(detectedCategory);
                if (byCat != null) localCanon = byCat.CanonicalExe;
                else
                {
                    var catInfo = BuiltInAsiPresets.FindCategory(detectedCategory);
                    if (catInfo != null)
                    {
                        var byCatLabel = catalog.MatchDeterministic(catInfo.LabelEn, gameTag) ?? catalog.MatchDeterministic(catInfo.LabelZh, gameTag);
                        if (byCatLabel != null) localCanon = byCatLabel.CanonicalExe;
                    }
                }
            }

            string presetCanon = ResolvePresetCanonical(preset, catalog);
            if (!string.IsNullOrEmpty(localCanon) && !string.IsNullOrEmpty(presetCanon))
                return string.Equals(localCanon, presetCanon, StringComparison.OrdinalIgnoreCase);

            // 2. Fallback for games outside the catalog
            if (!string.IsNullOrEmpty(detectedCategory))
            {
                if (MatchesGameTag(presetGameRaw, detectedCategory))
                    return true;
                var cat = BuiltInAsiPresets.FindCategory(detectedCategory);
                if (cat != null)
                {
                    var keyEn = NormalizeNameKey(cat.LabelEn);
                    var keyZh = NormalizeNameKey(cat.LabelZh);
                    string[] presetNames = { preset.GameName, preset.GameNameEn, preset.GameNameZh, presetGameRaw };
                    for (int i = 0; i < presetNames.Length; i++)
                    {
                        var pk = NormalizeNameKey(presetNames[i]);
                        if (pk.Length < 2) continue;
                        if ((keyEn.Length >= 2 && pk == keyEn) || (keyZh.Length >= 2 && pk == keyZh))
                            return true;
                    }
                }
                var presetExe = IsGenericExeTag(presetExeRaw) ? "" : presetExeRaw;
                if (!string.IsNullOrEmpty(presetExe))
                {
                    var presetExeCat = BuiltInAsiPresets.DetectCategory("", presetExe, "", "");
                    if (string.Equals(presetExeCat, detectedCategory, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                string[] titleCandidates = { preset.GameName, preset.GameNameEn, preset.GameNameZh };
                for (int i = 0; i < titleCandidates.Length; i++)
                {
                    var title = DisplayText(titleCandidates[i], 120);
                    if (title.Length == 0) continue;
                    var presetTitleCat = BuiltInAsiPresets.DetectCategory("", "", "", title);
                    if (string.Equals(presetTitleCat, detectedCategory, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            if (!IsGenericExeTag(gameTag))
                return MatchesGameTag(presetExeRaw, gameTag) || MatchesGameTag(presetGameRaw, gameTag);
            if (IsUsableCustomGameName(resolvedGameName, gameTag))
            {
                var key = NormalizeNameKey(resolvedGameName);
                if (key.Length >= 2)
                {
                    if (NormalizeNameKey(preset.GameName) == key ||
                        NormalizeNameKey(preset.GameNameEn) == key ||
                        NormalizeNameKey(preset.GameNameZh) == key ||
                        NormalizeNameKey(presetGameRaw) == key)
                        return true;
                }
            }
            return false;
        }

        static DateTimeOffset ParseDate(string value)
        {
            DateTimeOffset date;
            return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out date)
                ? date : DateTimeOffset.MinValue;
        }

        async Task<T> SendAsync<T>(Uri uri, byte[] body, CancellationToken cancellationToken) where T : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (LauncherUpdateManager.IsNetworkDisabled()) throw new IOException("Network is disabled.");
            if (body != null && body.Length > MaxRequestBytes) throw new InvalidDataException("The preset service request is too large.");
            if (UsesTunnelProxy(_proxy))
            {
                if (_updates == null) throw new InvalidOperationException("Tunnel proxy requires update manager.");
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    deadline.CancelAfter(RequestTimeoutMs);
                    try
                    {
                        var result = await Task.Run(delegate
                        {
                            return _updates.SendHttpsJsonOverTunnel(uri, body, MaxResponseBytes, 4096, RequestTimeoutMs, _proxy, "RedOtter/CommunityPresets", deadline.Token);
                        }, deadline.Token).ConfigureAwait(false);
                        if (result.StatusCode < 200 || result.StatusCode >= 300)
                        {
                            string error = null;
                            if (result.Body != null && result.Body.Length > 0)
                            {
                                try
                                {
                                    var errorResult = DecodeJson<ServiceError>(result.Body, result.Body.Length);
                                    error = DisplayText(string.IsNullOrWhiteSpace(errorResult.Message) ? errorResult.Error : errorResult.Message, 200);
                                }
                                catch (InvalidDataException) { }
                            }
                            throw new CommunityPresetServiceException((HttpStatusCode)result.StatusCode, error);
                        }
                        if (result.Body == null) throw new InvalidDataException("The preset service sent no data.");
                        return DecodeJson<T>(result.Body, result.Body.Length);
                    }
                    catch (Exception ex)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (deadline.IsCancellationRequested) throw new TimeoutException("The preset service did not respond in time.", ex);
                        throw;
                    }
                }
            }
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.Method = body == null ? "GET" : "POST";
            request.Accept = "application/json";
            request.UserAgent = "RedOtter/CommunityPresets";
            request.AllowAutoRedirect = false;
            if (_proxy != null && _proxy.Mode == "direct") request.Proxy = null;
            else if (_proxy != null && _proxy.Mode == "http")
                request.Proxy = new WebProxy(new UriBuilder(Uri.UriSchemeHttp, _proxy.Host, _proxy.Port).Uri);
            if (body != null)
            {
                request.ContentType = "application/json; charset=utf-8";
                request.ContentLength = body.Length;
            }

            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            using (deadline.Token.Register(request.Abort))
            {
                deadline.CancelAfter(RequestTimeoutMs);
                try
                {
                    using (var response = await GetResponseAsync(request, body, deadline.Token).ConfigureAwait(false))
                    {
                        var status = (int)response.StatusCode;
                        if (status < 200 || status >= 300)
                        {
                            string error = null;
                            try
                            {
                                var errorResult = await ReadJsonAsync<ServiceError>(response, 4096, deadline.Token).ConfigureAwait(false);
                                error = DisplayText(string.IsNullOrWhiteSpace(errorResult.Message) ? errorResult.Error : errorResult.Message, 200);
                            }
                            catch (InvalidDataException) { }
                            throw new CommunityPresetServiceException(response.StatusCode, error);
                        }
                        return await ReadJsonAsync<T>(response, MaxResponseBytes, deadline.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (deadline.IsCancellationRequested) throw new TimeoutException("The preset service did not respond in time.", ex);
                    throw;
                }
            }
        }

        static async Task<HttpWebResponse> GetResponseAsync(HttpWebRequest request, byte[] body, CancellationToken cancellationToken)
        {
            try
            {
                if (body != null)
                {
                    using (var stream = await request.GetRequestStreamAsync().ConfigureAwait(false))
                        await stream.WriteAsync(body, 0, body.Length, cancellationToken).ConfigureAwait(false);
                }
                return (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false);
            }
            catch (WebException ex)
            {
                var response = ex.Response as HttpWebResponse;
                if (response == null) throw;
                return response;
            }
        }

        static async Task<T> ReadJsonAsync<T>(HttpWebResponse response, int maxBytes, CancellationToken cancellationToken) where T : class
        {
            if (response.ContentLength > maxBytes) throw new InvalidDataException("The preset service response is too large.");
            using (var input = response.GetResponseStream())
            using (var buffer = new MemoryStream())
            {
                if (input == null) throw new InvalidDataException("The preset service sent no data.");
                var chunk = new byte[8192];
                int count;
                while ((count = await input.ReadAsync(chunk, 0, chunk.Length, cancellationToken).ConfigureAwait(false)) != 0)
                {
                    if (buffer.Length + count > maxBytes) throw new InvalidDataException("The preset service response is too large.");
                    buffer.Write(chunk, 0, count);
                }
                cancellationToken.ThrowIfCancellationRequested();
                return DecodeJson<T>(buffer.GetBuffer(), (int)buffer.Length);
            }
        }

        static T DecodeJson<T>(byte[] bytes, int count) where T : class
        {
            try
            {
                var result = JsonUtil.Read<T>(Utf8.GetString(bytes, 0, count));
                if (result == null) throw new InvalidDataException("The preset service sent no data.");
                return result;
            }
            catch (SerializationException ex) { throw new InvalidDataException("The preset service sent invalid JSON.", ex); }
            catch (DecoderFallbackException ex) { throw new InvalidDataException("The preset service sent invalid UTF-8.", ex); }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace OptScalerNR.Launcher
{
    public enum RtTriageSeverity
    {
        Unknown = 0,
        Green = 1,
        Yellow = 2,
        Red = 3
    }

    public sealed class RtTriageFinding
    {
        public RtTriageSeverity Severity;
        public string Category;
        public string Code;
        public string TitleZh;
        public string TitleEn;
        public string DetailZh;
        public string DetailEn;
        public string Evidence;
    }

    public sealed class RtTriageReport
    {
        public RtTriageSeverity Status = RtTriageSeverity.Unknown;
        public int FilesScanned;
        public bool? PhysicalGpuAmd;
        public readonly List<RtTriageFinding> Findings = new List<RtTriageFinding>();

        public string FormatText(bool includeBothLanguages = true, bool preferChinese = true)
        {
            var sb = new StringBuilder();
            var label = Status.ToString().ToUpperInvariant();
            sb.AppendLine("RedRT Triage Verdict: [" + label + "]  |  files=" + FilesScanned.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine(new string('=', 72));
            if (Findings.Count == 0)
            {
                if (includeBothLanguages)
                {
                    sb.AppendLine("未发现 RT / OtterRR / Vulkan Validation 诊断日志。");
                    sb.AppendLine("No RT / OtterRR / Vulkan Validation logs found.");
                }
                else
                {
                    sb.AppendLine(preferChinese ? "未发现 RT / OtterRR / Vulkan Validation 诊断日志。" : "No RT / OtterRR / Vulkan Validation logs found.");
                }
                return sb.ToString();
            }
            foreach (var f in Findings)
            {
                var sev = f.Severity.ToString().ToUpperInvariant();
                if (includeBothLanguages)
                {
                    sb.AppendLine("[" + sev + "] (" + f.Code + ") " + f.TitleZh + " / " + f.TitleEn);
                    sb.AppendLine("  ZH: " + f.DetailZh);
                    sb.AppendLine("  EN: " + f.DetailEn);
                }
                else
                {
                    sb.AppendLine("[" + sev + "] (" + f.Code + ") " + (preferChinese ? f.TitleZh : f.TitleEn));
                    sb.AppendLine("  " + (preferChinese ? f.DetailZh : f.DetailEn));
                }
                if (!string.IsNullOrEmpty(f.Evidence))
                    sb.AppendLine("  evidence: " + f.Evidence);
            }
            return sb.ToString();
        }

        public string FormatJson()
        {
            var dto = new RtTriageReportDto
            {
                Schema = 1,
                Status = Status.ToString().ToLowerInvariant(),
                FilesScanned = FilesScanned,
                PhysicalGpuAmd = PhysicalGpuAmd,
                Findings = new RtTriageFindingDto[Findings.Count]
            };
            for (int i = 0; i < Findings.Count; i++)
            {
                var f = Findings[i];
                dto.Findings[i] = new RtTriageFindingDto
                {
                    Severity = f.Severity.ToString().ToLowerInvariant(),
                    Category = f.Category,
                    Code = f.Code,
                    TitleZh = f.TitleZh,
                    TitleEn = f.TitleEn,
                    DetailZh = f.DetailZh,
                    DetailEn = f.DetailEn,
                    Evidence = f.Evidence ?? ""
                };
            }
            using (var ms = new MemoryStream())
            {
                var ser = new DataContractJsonSerializer(typeof(RtTriageReportDto));
                ser.WriteObject(ms, dto);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }

    [DataContract]
    sealed class Dx12RtSummaryDto
    {
        [DataMember(Name = "schema")] public int Schema = 0;
        [DataMember(Name = "api")] public string Api = "";
        [DataMember(Name = "process")] public string Process = "";
        [DataMember(Name = "adapter_vendor_id")] public string AdapterVendorId = "";
        [DataMember(Name = "adapter_name")] public string AdapterName = "";
        [DataMember(Name = "raytracing_tier")] public string RaytracingTier = "";
        [DataMember(Name = "hooks_installed")] public bool HooksInstalled = false;
        [DataMember(Name = "tlas_builds")] public long TlasBuilds = 0;
        [DataMember(Name = "blas_builds")] public long BlasBuilds = 0;
        [DataMember(Name = "as_builds_tlas")] public long AsBuildsTlas = 0;
        [DataMember(Name = "as_builds_blas")] public long AsBuildsBlas = 0;
        [DataMember(Name = "as_builds_total")] public long AsBuildsTotal = 0;
        [DataMember(Name = "dispatch_rays")] public long DispatchRays = 0;
        [DataMember(Name = "rt_state_objects")] public long RtStateObjects = 0;
        [DataMember(Name = "rayquery_psos")] public long RayqueryPsos = 0;
        [DataMember(Name = "tlas_srvs")] public long TlasSrvs = 0;
    }

    [DataContract]
    sealed class VkRtSummaryDto
    {
        [DataMember(Name = "schema")] public int Schema = 0;
        [DataMember(Name = "api")] public string Api = "";
        [DataMember(Name = "process")] public string Process = "";
        [DataMember(Name = "adapter_vendor_id")] public string AdapterVendorId = "";
        [DataMember(Name = "subgroup_size")] public int SubgroupSize = 0;
        [DataMember(Name = "rt_pipelines_created")] public long RtPipelinesCreated = 0;
        [DataMember(Name = "as_builds_tlas")] public long AsBuildsTlas = 0;
        [DataMember(Name = "as_builds_total")] public long AsBuildsTotal = 0;
        [DataMember(Name = "trace_rays_calls")] public long TraceRaysCalls = 0;
        [DataMember(Name = "trace_rays_indirect_calls")] public long TraceRaysIndirectCalls = 0;
        [DataMember(Name = "rayquery_compute_pipelines")] public long RayqueryComputePipelines = 0;
        [DataMember(Name = "unlocked_ballot_compute_pipelines")] public long UnlockedBallotComputePipelines = 0;
    }

    [DataContract]
    sealed class RedRtAuditLineDto
    {
        [DataMember(Name = "has_ballot")] public bool HasBallot = false;
        [DataMember(Name = "applied_req_subgroup_size")] public int AppliedReqSubgroupSize = 0;
    }

    [DataContract]
    sealed class RtTriageFindingDto
    {
        [DataMember(Name = "severity")] public string Severity;
        [DataMember(Name = "category")] public string Category;
        [DataMember(Name = "code")] public string Code;
        [DataMember(Name = "title_zh")] public string TitleZh;
        [DataMember(Name = "title_en")] public string TitleEn;
        [DataMember(Name = "detail_zh")] public string DetailZh;
        [DataMember(Name = "detail_en")] public string DetailEn;
        [DataMember(Name = "evidence")] public string Evidence;
    }

    [DataContract]
    sealed class RtTriageReportDto
    {
        [DataMember(Name = "schema")] public int Schema;
        [DataMember(Name = "status")] public string Status;
        [DataMember(Name = "files_scanned")] public int FilesScanned;
        [DataMember(Name = "physical_gpu_amd")] public bool? PhysicalGpuAmd;
        [DataMember(Name = "findings")] public RtTriageFindingDto[] Findings;
    }

    internal static class RtLogTriage
    {
        static readonly Regex VuidRegex = new Regex(@"\b(VUID-[A-Za-z0-9_.:-]+|SYNC-HAZARD-[A-Za-z0-9_.:-]+)\b", RegexOptions.Compiled);
        static readonly Regex PackMsRegex = new Regex(@"\bpack(?:_ms)?[=:]\s*([0-9]+(?:\.[0-9]+)?)\s*(?:ms)?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex OptiLogRegex = new Regex(@"^optiscaler(?:\.\d+)?\.log$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex BootstrapQuirksRegex = new Regex(@"CheckQuirks\s+Game\s+Name\s*:\s*BootstrapPackagedGame\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex OpenRrErrRegex = new Regex(@"(?:\[error\]|\b(?:fatal|abort|failed|initialization error)\b)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static RtTriageReport AnalyzeDirectory(string rootDir, string gameExe = null)
        {
            var report = new RtTriageReport();
            if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
                return report;

            var files = CollectFiles(rootDir);
            report.FilesScanned = files.Count;
            report.PhysicalGpuAmd = DetectAmdPhysicalGpu(files);

            Dx12RtSummaryDto bestDx12;
            var dx12 = AnalyzeDx12Summaries(files, report.PhysicalGpuAmd, gameExe, out bestDx12);
            bool flaggedBallot;
            var vk = AnalyzeVkSummaries(files, gameExe, out flaggedBallot);
            var opti = AnalyzeOptiScaler(files, gameExe, dx12, bestDx12);
            var openrr = AnalyzeOpenRr(files);
            var dred = AnalyzeDredDumps(files);
            var val = AnalyzeVulkanAndRemix(files, flaggedBallot);

            report.Findings.AddRange(dx12);
            report.Findings.AddRange(vk);
            report.Findings.AddRange(opti);
            report.Findings.AddRange(openrr);
            report.Findings.AddRange(dred);
            report.Findings.AddRange(val);

            var status = RtTriageSeverity.Unknown;
            foreach (var f in report.Findings)
                if ((int)f.Severity > (int)status) status = f.Severity;
            report.Status = status;
            return report;
        }

        static List<FileInfo> CollectFiles(string rootDir)
        {
            var list = new List<FileInfo>();
            try
            {
                foreach (var path in Directory.EnumerateFiles(rootDir, "*", SearchOption.AllDirectories))
                {
                    try { list.Add(new FileInfo(path)); } catch { }
                }
            }
            catch { }
            return list;
        }

        static string DecodeBytesWithBom(byte[] data, int count)
        {
            if (count <= 0) return "";
            if (count >= 2 && data[0] == 0xFF && data[1] == 0xFE)
                return Encoding.Unicode.GetString(data, 2, count - 2).TrimStart('\uFEFF');
            if (count >= 2 && data[0] == 0xFE && data[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(data, 2, count - 2).TrimStart('\uFEFF');
            if (count >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
                return Encoding.UTF8.GetString(data, 3, count - 3).TrimStart('\uFEFF');
            return Encoding.UTF8.GetString(data, 0, count).TrimStart('\uFEFF');
        }

        static int ReadExactOrEof(FileStream fs, byte[] buf, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                int n = fs.Read(buf, offset, count - offset);
                if (n <= 0) break;
                offset += n;
            }
            return offset;
        }

        internal static string ReadTextLimited(string path, int maxBytes)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long totalLen = fs.Length;
                    if (totalLen <= maxBytes)
                    {
                        var buf = new byte[(int)totalLen];
                        int read = ReadExactOrEof(fs, buf, buf.Length);
                        return DecodeBytesWithBom(buf, read);
                    }
                    int headCap = Math.Min(512 * 1024, maxBytes / 2);
                    int tailCap = Math.Max(0, maxBytes - headCap);
                    var headBuf = new byte[headCap];
                    int headRead = ReadExactOrEof(fs, headBuf, headCap);
                    string headTxt = DecodeBytesWithBom(headBuf, headRead);
                    if (tailCap <= 0) return headTxt;

                    long tailStart = Math.Max(0L, totalLen - tailCap);
                    fs.Seek(tailStart, SeekOrigin.Begin);
                    var tailBuf = new byte[tailCap];
                    int tailRead = ReadExactOrEof(fs, tailBuf, tailCap);

                    string tailTxt;
                    if (headRead >= 2 && ((headBuf[0] == 0xFF && headBuf[1] == 0xFE) || (headBuf[0] == 0xFE && headBuf[1] == 0xFF)))
                    {
                        Encoding enc = (headBuf[0] == 0xFF) ? Encoding.Unicode : Encoding.BigEndianUnicode;
                        int startOff = (tailStart % 2L == 1L && tailRead > 1) ? 1 : 0;
                        int len = ((tailRead - startOff) / 2) * 2;
                        tailTxt = enc.GetString(tailBuf, startOff, len);
                    }
                    else
                    {
                        tailTxt = Encoding.UTF8.GetString(tailBuf, 0, tailRead);
                    }
                    return headTxt + "\n... [truncated middle] ...\n" + tailTxt;
                }
            }
            catch { return ""; }
        }

        static string ReadIniLimitedText(string path, int maxBytes)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int toRead = (int)Math.Min(maxBytes, fs.Length);
                    var buf = new byte[toRead];
                    int read = ReadExactOrEof(fs, buf, toRead);
                    if (read < buf.Length) Array.Resize(ref buf, read);
                    return IniProfiles.Document.Read(buf).Text;
                }
            }
            catch { return ""; }
        }

        static T ParseJson<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var clean = json.TrimStart('\uFEFF');
                using (var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(clean)))
                {
                    var ser = new DataContractJsonSerializer(typeof(T));
                    return ser.ReadObject(ms) as T;
                }
            }
            catch { return null; }
        }

        static List<string> ExtractGpuRegistryLines(string text)
        {
            var lines = Regex.Split(text ?? "", @"\r\n|\r|\n");
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Trim().StartsWith("GPU (registry):", StringComparison.OrdinalIgnoreCase))
                {
                    var sec = new List<string>();
                    for (int j = i + 1; j < lines.Length; j++)
                    {
                        var trimmed = lines[j].Trim();
                        if (trimmed.Length == 0) break;
                        var low = trimmed.ToLowerInvariant();
                        if (low.StartsWith("ram:", StringComparison.Ordinal) ||
                            low.StartsWith("cpu:", StringComparison.Ordinal) ||
                            low.StartsWith("os:", StringComparison.Ordinal) ||
                            low.StartsWith("display:", StringComparison.Ordinal) ||
                            low.StartsWith("driver:", StringComparison.Ordinal))
                            break;
                        sec.Add(trimmed);
                    }
                    return sec;
                }
            }
            var fallback = new List<string>();
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].IndexOf("[present]", StringComparison.OrdinalIgnoreCase) >= 0)
                    fallback.Add(lines[i].Trim());
            }
            return fallback;
        }

        static bool? DetectAmdPhysicalGpu(List<FileInfo> files)
        {
            bool sawAmd = false;
            bool sawNvidia = false;
            foreach (var f in files)
            {
                if (f.Name.Equals("system.txt", StringComparison.OrdinalIgnoreCase))
                {
                    var lines = ExtractGpuRegistryLines(ReadTextLimited(f.FullName, 512 * 1024));
                    for (int i = 0; i < lines.Count; i++)
                    {
                        var l = lines[i].ToLowerInvariant();
                        if (!l.Contains("[present]")) continue;
                        if (l.Contains("[not present]") || l.Contains("[present, not started]")) continue;
                        if (l.Contains("amd") || l.Contains("radeon")) sawAmd = true;
                        if (l.Contains("nvidia") || l.Contains("geforce")) sawNvidia = true;
                    }
                }
            }

            if (sawAmd && sawNvidia) return null;
            if (sawAmd) return true;
            if (sawNvidia) return false;

            foreach (var f in files)
            {
                var low = f.Name.ToLowerInvariant();
                if (low.StartsWith("vk_rt_summary", StringComparison.Ordinal) &&
                    f.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
                {
                    var vk = ParseJson<VkRtSummaryDto>(ReadTextLimited(f.FullName, 512 * 1024));
                    if (vk != null && string.Equals(vk.Api, "vulkan", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals((vk.AdapterVendorId ?? "").Trim(), "0x1002", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                else if (low == "otterrr.log" || low == "openrr-amd.log" || low == "openrr_rr.log" || low == "opennr_rr.log")
                {
                    var l = ReadTextLimited(f.FullName, 512 * 1024).ToLowerInvariant();
                    if (l.Contains("amd") || l.Contains("radeon") || l.Contains("rdna")) return true;
                }
            }
            return null;
        }

        static bool MatchesExeToken(string summaryProcess, string gameExeToken)
        {
            if (string.IsNullOrEmpty(gameExeToken) || string.IsNullOrEmpty(summaryProcess)) return false;
            return string.Equals(RedRtDiagnostics.SanitizeDiagFileToken(summaryProcess), gameExeToken, StringComparison.OrdinalIgnoreCase);
        }

        static List<RtTriageFinding> AnalyzeDx12Summaries(List<FileInfo> files, bool? physIsAmd, string gameExe, out Dx12RtSummaryDto bestOut)
        {
            bestOut = null;
            var outList = new List<RtTriageFinding>();
            var cands = new List<FileInfo>();
            foreach (var f in files)
                if (f.Name.StartsWith("dx12_rt_summary", StringComparison.OrdinalIgnoreCase) &&
                    f.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
                    cands.Add(f);
            if (cands.Count == 0) return outList;

            string wantToken = string.IsNullOrWhiteSpace(gameExe) ? "" : RedRtDiagnostics.SanitizeDiagFileToken(gameExe);
            Dx12RtSummaryDto best = null;
            string bestName = "";
            int bestHooks = -1;
            int bestActive = -1;
            long bestActivity = -1;
            int bestExeMatch = -1;
            long bestTicks = -1;

            foreach (var c in cands)
            {
                var dto = ParseJson<Dx12RtSummaryDto>(ReadTextLimited(c.FullName, 512 * 1024));
                if (dto == null || !string.Equals(dto.Api, "dx12", StringComparison.OrdinalIgnoreCase))
                    continue;
                int hooks = dto.HooksInstalled ? 1 : 0;
                long tlasCand = dto.TlasBuilds > 0 ? dto.TlasBuilds : dto.AsBuildsTlas;
                long blasCand = dto.BlasBuilds > 0 ? dto.BlasBuilds : dto.AsBuildsBlas;
                int active = (tlasCand > 0 && (dto.DispatchRays + dto.RtStateObjects + dto.RayqueryPsos + dto.TlasSrvs) > 0) ? 1 : 0;
                long activity = tlasCand + blasCand + dto.DispatchRays + dto.RtStateObjects + dto.RayqueryPsos + dto.TlasSrvs;
                int exeMatch = MatchesExeToken(dto.Process, wantToken) ? 1 : 0;
                long ticks = c.LastWriteTimeUtc.Ticks;

                bool better = best == null ||
                    hooks > bestHooks ||
                    (hooks == bestHooks && active > bestActive) ||
                    (hooks == bestHooks && active == bestActive && activity > bestActivity) ||
                    (hooks == bestHooks && active == bestActive && activity == bestActivity && exeMatch > bestExeMatch) ||
                    (hooks == bestHooks && active == bestActive && activity == bestActivity && exeMatch == bestExeMatch && ticks > bestTicks);
                if (better)
                {
                    best = dto;
                    bestName = c.Name;
                    bestHooks = hooks;
                    bestActive = active;
                    bestActivity = activity;
                    bestExeMatch = exeMatch;
                    bestTicks = ticks;
                }
            }
            if (best == null) return outList;
            bestOut = best;

            long tlas = best.TlasBuilds > 0 ? best.TlasBuilds : best.AsBuildsTlas;
            long blas = best.BlasBuilds > 0 ? best.BlasBuilds : best.AsBuildsBlas;
            string vendor = (best.AdapterVendorId ?? "").Trim();
            string tier = string.IsNullOrEmpty(best.RaytracingTier) ? "0" : best.RaytracingTier.Trim();
            string ev = string.Format(CultureInfo.InvariantCulture,
                "{0}: vendor={1} ({2}), tier={3}, tlas={4}, blas={5}, dispatch_rays={6}, rt_so={7}, rq_pso={8}, tlas_srv={9}",
                bestName, vendor, best.AdapterName ?? "", tier, tlas, blas, best.DispatchRays, best.RtStateObjects, best.RayqueryPsos, best.TlasSrvs);

            if (!best.HooksInstalled)
            {
                outList.Add(new RtTriageFinding {
                    Severity = RtTriageSeverity.Yellow, Category = "hw_rt", Code = "DX12_HOOKS_NOT_INSTALLED",
                    TitleZh = "DX12 探针未完成挂接",
                    TitleEn = "DX12 probe hooks were not installed",
                    DetailZh = "未检测到 D3D12Core.dll 初始化（游戏可能未走 DX12 或未完成渲染器初始化）。",
                    DetailEn = "D3D12Core.dll initialization was not observed.",
                    Evidence = ev
                });
                return outList;
            }

            if (tlas > 0 && (best.DispatchRays > 0 || best.RtStateObjects > 0 || best.RayqueryPsos > 0 || best.TlasSrvs > 0))
            {
                var zh = new List<string>();
                var en = new List<string>();
                if (best.DispatchRays > 0 || best.RtStateObjects > 0) { zh.Add("DXR 1.0 TraceRays"); en.Add("DXR 1.0 DispatchRays"); }
                if (best.RayqueryPsos > 0 || best.TlasSrvs > 0) { zh.Add("DXR 1.1 Inline RayQuery"); en.Add("DXR 1.1 Inline RayQuery"); }
                outList.Add(new RtTriageFinding {
                    Severity = RtTriageSeverity.Green, Category = "hw_rt", Code = "DX12_HW_RT_ACTIVE",
                    TitleZh = "DX12 硬件光追正常生效（" + string.Join(" + ", zh) + "）",
                    TitleEn = "DX12 hardware ray tracing active (" + string.Join(" + ", en) + ")",
                    DetailZh = "已实测触发硬件 TLAS 构建（TLAS=" + tlas + "）与光追遍历调用，未回退软件光追。",
                    DetailEn = "Hardware TLAS builds (" + tlas + ") and RT traversal calls observed; no software fallback.",
                    Evidence = ev
                });
            }
            else if (tlas + blas > 0)
            {
                outList.Add(new RtTriageFinding {
                    Severity = RtTriageSeverity.Yellow, Category = "hw_rt", Code = "DX12_AS_NO_TRACE",
                    TitleZh = "DX12 已建加速结构但未观测到光追着色器调用",
                    TitleEn = "DX12 AS built without RT traversal calls seen",
                    DetailZh = "可能仅停留在主菜单，建议进入 3D 场景走动后再打包日志。",
                    DetailEn = "Capture may have stayed in menus before 3D RT passes ran.",
                    Evidence = ev
                });
            }
            else if (string.Equals(vendor, "0x10DE", StringComparison.OrdinalIgnoreCase) && physIsAmd == true)
            {
                outList.Add(new RtTriageFinding {
                    Severity = RtTriageSeverity.Red, Category = "hw_rt", Code = "DX12_SPOOFED_SW_RT_FALLBACK",
                    TitleZh = "疑似 N 卡 DXGI 伪装导致硬件光追失效（TLAS=0）",
                    TitleEn = "Suspected software-RT fallback caused by NVIDIA DXGI spoof (TLAS=0)",
                    DetailZh = "物理显卡为 AMD，但游戏看到了 0x10DE N 卡且 0 次硬件 TLAS 构建。请关闭 OptiScaler Dxgi 伪装（仅保留 StreamlineSpoofing）。",
                    DetailEn = "AMD GPU saw 0x10DE spoof with 0 hardware TLAS builds. Disable OptiScaler Dxgi spoofing (keep StreamlineSpoofing if needed).",
                    Evidence = ev
                });
            }
            else if (tier == "0")
            {
                outList.Add(new RtTriageFinding {
                    Severity = RtTriageSeverity.Red, Category = "hw_rt", Code = "DX12_DXR_TIER_ZERO",
                    TitleZh = "DXR 硬件光追能力为 0（被隐藏或不支持）",
                    TitleEn = "DX12 RaytracingTier reported as 0",
                    DetailZh = "设备被报告为不支持 DXR，请检查显卡驱动或伪装插件设置。",
                    DetailEn = "D3D12_OPTIONS5 reported RaytracingTier=0.",
                    Evidence = ev
                });
            }
            else
            {
                outList.Add(new RtTriageFinding {
                    Severity = RtTriageSeverity.Yellow, Category = "hw_rt", Code = "DX12_NO_HW_RT_DETECTED",
                    TitleZh = "未观测到 DX12 硬件光追调用",
                    TitleEn = "No DX12 hardware ray tracing calls detected",
                    DetailZh = "游戏内可能未开光追、未进 3D 场景，或引擎仅运行软件/计算着色器光追。",
                    DetailEn = "RT may be disabled in-game, capture stayed in menus, or the engine used software RT.",
                    Evidence = ev
                });
            }
            return outList;
        }

        static List<RtTriageFinding> AnalyzeVkSummaries(List<FileInfo> files, string gameExe, out bool flaggedBallot)
        {
            flaggedBallot = false;
            var outList = new List<RtTriageFinding>();
            var cands = new List<FileInfo>();
            foreach (var f in files)
                if (f.Name.StartsWith("vk_rt_summary", StringComparison.OrdinalIgnoreCase) &&
                    f.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
                    cands.Add(f);
            if (cands.Count == 0) return outList;

            string wantToken = string.IsNullOrWhiteSpace(gameExe) ? "" : RedRtDiagnostics.SanitizeDiagFileToken(gameExe);
            VkRtSummaryDto best = null;
            string bestName = "";
            int bestActive = -1;
            long bestActivity = -1;
            int bestExeMatch = -1;
            long bestTicks = -1;

            foreach (var c in cands)
            {
                var dto = ParseJson<VkRtSummaryDto>(ReadTextLimited(c.FullName, 512 * 1024));
                if (dto == null || !string.Equals(dto.Api, "vulkan", StringComparison.OrdinalIgnoreCase))
                    continue;
                long traceCand = dto.TraceRaysCalls + dto.TraceRaysIndirectCalls;
                int active = (dto.AsBuildsTotal > 0 && (traceCand + dto.RtPipelinesCreated + dto.RayqueryComputePipelines) > 0) ? 1 : 0;
                long activity = dto.AsBuildsTotal + dto.RtPipelinesCreated + traceCand + dto.RayqueryComputePipelines;
                int exeMatch = MatchesExeToken(dto.Process, wantToken) ? 1 : 0;
                long ticks = c.LastWriteTimeUtc.Ticks;

                bool better = best == null ||
                    active > bestActive ||
                    (active == bestActive && activity > bestActivity) ||
                    (active == bestActive && activity == bestActivity && exeMatch > bestExeMatch) ||
                    (active == bestActive && activity == bestActivity && exeMatch == bestExeMatch && ticks > bestTicks);
                if (better)
                {
                    best = dto;
                    bestName = c.Name;
                    bestActive = active;
                    bestActivity = activity;
                    bestExeMatch = exeMatch;
                    bestTicks = ticks;
                }
            }
            if (best == null) return outList;

            long trace = best.TraceRaysCalls + best.TraceRaysIndirectCalls;
            string ev = string.Format(CultureInfo.InvariantCulture,
                "{0}: sg={1}, as_total={2} (tlas={3}), rt_pipes={4}, trace={5}, rq_cs={6}, unlocked_ballot={7}",
                bestName, best.SubgroupSize, best.AsBuildsTotal, best.AsBuildsTlas, best.RtPipelinesCreated, trace, best.RayqueryComputePipelines, best.UnlockedBallotComputePipelines);

            if (best.AsBuildsTotal > 0 && (trace > 0 || best.RtPipelinesCreated > 0 || best.RayqueryComputePipelines > 0))
            {
                outList.Add(new RtTriageFinding {
                    Severity = RtTriageSeverity.Green, Category = "hw_rt", Code = "VK_HW_RT_ACTIVE",
                    TitleZh = "Vulkan 硬件光追正常生效",
                    TitleEn = "Vulkan hardware ray tracing active",
                    DetailZh = "检测到硬件加速结构构建（total=" + best.AsBuildsTotal + "）与光追管线/RayQuery 执行。",
                    DetailEn = "Hardware acceleration structure builds (" + best.AsBuildsTotal + ") and RT/RayQuery pipelines observed.",
                    Evidence = ev
                });
            }
            else if (best.AsBuildsTotal > 0)
            {
                outList.Add(new RtTriageFinding {
                    Severity = RtTriageSeverity.Yellow, Category = "hw_rt", Code = "VK_AS_NO_TRACE",
                    TitleZh = "Vulkan 已建加速结构但未检测到光追发射",
                    TitleEn = "Vulkan AS built without trace/RayQuery observed",
                    DetailZh = "可能未进入光追渲染场景，或 TraceRays 通过次级路径执行。",
                    DetailEn = "AS builds occurred without TraceRays or RayQuery CS in the summary.",
                    Evidence = ev
                });
            }
            else
            {
                outList.Add(new RtTriageFinding {
                    Severity = RtTriageSeverity.Yellow, Category = "hw_rt", Code = "VK_NO_HW_RT_DETECTED",
                    TitleZh = "未观测到 Vulkan 硬件光追调用",
                    TitleEn = "No Vulkan hardware ray tracing calls detected",
                    DetailZh = "请确认游戏内光追开关是否开启，并已进入 3D 场景。",
                    DetailEn = "No Vulkan acceleration-structure builds or TraceRays calls were observed.",
                    Evidence = ev
                });
            }

            if (best.UnlockedBallotComputePipelines > 0)
            {
                flaggedBallot = true;
                outList.Add(new RtTriageFinding {
                    Severity = RtTriageSeverity.Yellow, Category = "wave32", Code = "VK_UNLOCKED_BALLOT_CS",
                    TitleZh = "发现 " + best.UnlockedBallotComputePipelines + " 个未锁 Wave32 的 Ballot Compute 管线",
                    TitleEn = "Detected " + best.UnlockedBallotComputePipelines + " Ballot compute pipelines without Wave32 control",
                    DetailZh = "请确认是否触发了 Wave64 稀疏光追禁用，或需要对应的 RedRT Profile 规则。",
                    DetailEn = "Ballot compute shaders without requiredSubgroupSize=32 may misbehave under Wave64.",
                    Evidence = ev
                });
            }
            return outList;
        }

        static bool ContainsAvatarHint(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("afop.exe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("Frontiers of Pandora", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("阿凡达", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("avatar", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static List<RtTriageFinding> AnalyzeOptiScaler(List<FileInfo> files, string gameExe, List<RtTriageFinding> dx12Findings, Dx12RtSummaryDto bestDx12)
        {
            var outList = new List<RtTriageFinding>();
            bool hasSpoofFallback = dx12Findings.Exists(delegate(RtTriageFinding f) { return f.Code == "DX12_SPOOFED_SW_RT_FALLBACK"; });
            bool hasHwDxr = dx12Findings.Exists(delegate(RtTriageFinding f) { return f.Code == "DX12_HW_RT_ACTIVE"; });

            bool isAvatar = ContainsAvatarHint(gameExe) ||
                            (bestDx12 != null && ContainsAvatarHint(bestDx12.Process));

            if (!isAvatar)
            {
                foreach (var f in files)
                {
                    if (f.Name.Equals("system.txt", StringComparison.OrdinalIgnoreCase) &&
                        ContainsAvatarHint(ReadTextLimited(f.FullName, 256 * 1024)))
                    {
                        isAvatar = true;
                        break;
                    }
                    if (OptiLogRegex.IsMatch(f.Name) &&
                        ContainsAvatarHint(ReadTextLimited(f.FullName, 512 * 1024)))
                    {
                        isAvatar = true;
                        break;
                    }
                }
            }

            bool flaggedUeBootstrapper = false;
            foreach (var f in files)
            {
                if (f.Name.Equals("OptiScaler.ini", StringComparison.OrdinalIgnoreCase))
                {
                    var iniText = ReadIniLimitedText(f.FullName, 512 * 1024);
                    var dxgi = StripIniComment(UnlockerPlugin.Setting(iniText, "Spoofing", "Dxgi")).ToLowerInvariant();
                    var sl = StripIniComment(UnlockerPlugin.Setting(iniText, "Spoofing", "StreamlineSpoofing")).ToLowerInvariant();
                    var vendor = StripIniComment(UnlockerPlugin.Setting(iniText, "Spoofing", "SpoofedVendorId"));
                    if ((dxgi == "true" || dxgi == "1" || dxgi == "auto") && !hasSpoofFallback && !hasHwDxr)
                    {
                        string ev = f.Name + ": Dxgi=" + dxgi +
                                    ", StreamlineSpoofing=" + (sl.Length > 0 ? sl : "unset") +
                                    ", Vendor=" + (vendor.Length > 0 ? vendor : "default");
                        if (isAvatar)
                        {
                            outList.Add(new RtTriageFinding {
                                Severity = RtTriageSeverity.Red, Category = "spoofing", Code = "AVATAR_DXGI_SPOOF_CONFLICT",
                                TitleZh = "《阿凡达》检测到 OptiScaler 开启了 Dxgi 显卡伪装",
                                TitleEn = "Avatar: Frontiers of Pandora has OptiScaler Dxgi spoofing enabled",
                                DetailZh = "实测在 A 卡上开启 Dxgi=true 会导致游戏回退到软件光追（~7.6ms）；建议设为 Dxgi=false 且保持 StreamlineSpoofing=true。",
                                DetailEn = "Dxgi=true causes Snowdrop to drop HW DXR 1.1 and fall back to ~7.6ms software BVH. Set Dxgi=false + StreamlineSpoofing=true.",
                                Evidence = ev
                            });
                        }
                        else
                        {
                            outList.Add(new RtTriageFinding {
                                Severity = RtTriageSeverity.Yellow, Category = "spoofing", Code = "OPTISCALER_DXGI_SPOOF_ENABLED",
                                TitleZh = "OptiScaler 当前启用了 Dxgi N 卡伪装",
                                TitleEn = "OptiScaler Dxgi NVIDIA spoofing is enabled",
                                DetailZh = "对于原生支持 AMD 硬件光追的游戏，建议结合 DX12 探针确认 TLAS 构建数是否正常。",
                                DetailEn = "Full Dxgi spoofing can disable native AMD HW DXR in some engines; confirm TLAS builds stay non-zero.",
                                Evidence = ev
                            });
                        }
                    }
                }
                else if (OptiLogRegex.IsMatch(f.Name))
                {
                    var text = ReadTextLimited(f.FullName, 2 * 1024 * 1024);
                    int totalErrs = 0;
                    var errs = new List<string>();
                    foreach (var line in Regex.Split(text, @"\r\n|\r|\n"))
                    {
                        if (!flaggedUeBootstrapper && BootstrapQuirksRegex.IsMatch(line))
                        {
                            flaggedUeBootstrapper = true;
                            var trimmedBoot = line.Trim();
                            outList.Add(new RtTriageFinding {
                                Severity = RtTriageSeverity.Red, Category = "install", Code = "OPTISCALER_UE_BOOTSTRAPPER",
                                TitleZh = "OptiScaler / NR 被安装到了虚幻引擎启动壳（BootstrapPackagedGame）",
                                TitleEn = "OptiScaler / NR was installed into an Unreal Engine bootstrapper stub (BootstrapPackagedGame)",
                                DetailZh = "日志显示进程为外层启动壳（BootstrapPackagedGame），而非真正渲染游戏的主程序。请先卸载当前目录，再将游戏 EXE 更换为 <游戏目录>\\<项目名>\\Binaries\\Win64\\*-Win64-Shipping.exe（或 WinGDK）后重新安装。",
                                DetailEn = "OptiScaler loaded inside the Unreal Engine bootstrapper stub (BootstrapPackagedGame) instead of the real game binary. Uninstall from this directory, switch the game EXE to <Game>\\<Project>\\Binaries\\Win64\\*-Win64-Shipping.exe (or WinGDK), and reinstall.",
                                Evidence = f.Name + ": " + (trimmedBoot.Length > 160 ? trimmedBoot.Substring(0, 160) : trimmedBoot)
                            });
                        }
                        var l = line.ToLowerInvariant();
                        if (l.Contains("[error]") || l.Contains("critical"))
                        {
                            totalErrs++;
                            if (errs.Count < 3)
                            {
                                var trimmed = line.Trim();
                                errs.Add(trimmed.Length > 160 ? trimmed.Substring(0, 160) : trimmed);
                            }
                        }
                    }
                    if (totalErrs > 0)
                    {
                        outList.Add(new RtTriageFinding {
                            Severity = RtTriageSeverity.Yellow, Category = "spoofing", Code = "OPTISCALER_LOG_ERRORS",
                            TitleZh = "OptiScaler 日志包含 " + totalErrs + " 条错误",
                            TitleEn = "OptiScaler log reports " + totalErrs + " error lines",
                            DetailZh = "请检查是否出现后端初始化失败或 DLSSD 引导资源缺失。",
                            DetailEn = "Check for upscaler backend init or DLSSD guide initialization failures.",
                            Evidence = string.Join("; ", errs)
                        });
                    }
                }
            }
            return outList;
        }

        static string StripIniComment(string val)
        {
            if (string.IsNullOrEmpty(val)) return "";
            var idx = val.IndexOfAny(new[] { ';', '#' });
            return (idx >= 0 ? val.Substring(0, idx) : val).Trim();
        }

        static List<RtTriageFinding> AnalyzeOpenRr(List<FileInfo> files)
        {
            var outList = new List<RtTriageFinding>();
            foreach (var f in files)
            {
                var lowName = f.Name.ToLowerInvariant();
                if (!f.Extension.Equals(".log", StringComparison.OrdinalIgnoreCase)) continue;
                if (lowName != "otterrr.log" && !lowName.StartsWith("otterrr", StringComparison.Ordinal) &&
                    lowName != "openrr-amd.log" && lowName != "openrr_rr.log" && lowName != "opennr_rr.log" &&
                    !lowName.StartsWith("openrr-amd", StringComparison.Ordinal))
                    continue;
                var text = ReadTextLimited(f.FullName, 4 * 1024 * 1024);
                if (string.IsNullOrWhiteSpace(text)) continue;
                var low = text.ToLowerInvariant();
                bool hadIssue = false;

                int errCount = 0;
                var errSamples = new List<string>();
                foreach (var line in Regex.Split(text, @"\r\n|\r|\n"))
                {
                    if (OpenRrErrRegex.IsMatch(line))
                    {
                        errCount++;
                        if (errSamples.Count < 3)
                        {
                            var tr = line.Trim();
                            errSamples.Add(tr.Length > 140 ? tr.Substring(0, 140) : tr);
                        }
                    }
                }
                if (errCount > 0)
                {
                    hadIssue = true;
                    outList.Add(new RtTriageFinding {
                        Severity = RtTriageSeverity.Yellow, Category = "openrr", Code = "OPENRR_LOG_ERRORS",
                        TitleZh = "OtterRR 日志报告 " + errCount + " 条错误/失败信息",
                        TitleEn = "OtterRR log reports " + errCount + " error/failure entries",
                        DetailZh = "检测到初始化或运行时错误记录，请检查日志详细信息。",
                        DetailEn = "Initialization or runtime failure entries found in OtterRR log.",
                        Evidence = f.Name + ": " + string.Join("; ", errSamples)
                    });
                }

                if (low.Contains("direct_output=0") || low.Contains("direct_output: 0"))
                {
                    hadIssue = true;
                    outList.Add(new RtTriageFinding {
                        Severity = RtTriageSeverity.Yellow, Category = "openrr", Code = "OPENRR_DIRECT_OUTPUT_OFF",
                        TitleZh = "OtterRR 未走 direct_output 直写路径（命中拷贝回退）",
                        TitleEn = "OtterRR direct_output=0 (copy fallback active)",
                        DetailZh = "会引入额外拷贝与耗时，请检查输出贴图格式/UAV 兼容性。",
                        DetailEn = "Direct UAV output is disabled, incurring copy overhead.",
                        Evidence = f.Name
                    });
                }
                if (low.Contains("sampler=0") || low.Contains("use_sampler=0"))
                {
                    hadIssue = true;
                    outList.Add(new RtTriageFinding {
                        Severity = RtTriageSeverity.Yellow, Category = "openrr", Code = "OPENRR_SAMPLER_OFF",
                        TitleZh = "OtterRR sampler=0（打包路径退化）",
                        TitleEn = "OtterRR sampler=0 active",
                        DetailZh = "请确认是否存在 pack 耗时升高或未启用最新采样器优化。",
                        DetailEn = "Sampler fast path is disabled (sampler=0).",
                        Evidence = f.Name
                    });
                }
                if ((low.Contains("exceeded") && low.Contains("vram")) || low.Contains("out of memory") || low.Contains("vk_error_out_of_device_memory"))
                {
                    hadIssue = true;
                    outList.Add(new RtTriageFinding {
                        Severity = RtTriageSeverity.Red, Category = "openrr", Code = "OPENRR_VRAM_PRESSURE",
                        TitleZh = "OtterRR 日志出现显存超限/分配失败",
                        TitleEn = "OtterRR VRAM budget exceeded or OOM reported",
                        DetailZh = "请适当降低游戏内纹理解析池（Texture Pool）或超分质量档位。",
                        DetailEn = "Reduce texture pool size or RT resolution scale to free VRAM.",
                        Evidence = f.Name
                    });
                }

                double maxPack = 0;
                foreach (Match m in PackMsRegex.Matches(text))
                {
                    double val;
                    if (double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out val) && val > maxPack)
                        maxPack = val;
                }
                if (maxPack > 1.5)
                {
                    hadIssue = true;
                    outList.Add(new RtTriageFinding {
                        Severity = RtTriageSeverity.Yellow, Category = "openrr", Code = "OPENRR_SLOW_PACK",
                        TitleZh = string.Format(CultureInfo.InvariantCulture, "OtterRR pack 耗时偏高（峰值 {0:0.00} ms）", maxPack),
                        TitleEn = string.Format(CultureInfo.InvariantCulture, "OtterRR high pack latency (peak {0:0.00} ms)", maxPack),
                        DetailZh = "可能未命中 FP8 / direct_output 优化，建议更新 OtterRR。",
                        DetailEn = "Pack latency exceeded 1.5 ms; verify FP8/direct path.",
                        Evidence = f.Name
                    });
                }

                if (low.Contains("d3d12 backend off, vulkan from now on"))
                {
                    hadIssue = true;
                    outList.Add(new RtTriageFinding {
                        Severity = RtTriageSeverity.Yellow, Category = "openrr", Code = "OPENRR_D3D12_FALLBACK",
                        TitleZh = "OtterRR D3D12 直写核构建失败，已回退至 Vulkan 桥接",
                        TitleEn = "OtterRR D3D12 Direct kernel build failed; fell back to Vulkan bridge",
                        DetailZh = "至少一个 D3D12 内核未通过构建/校验，运行时已切换至 Vulkan 桥接路径；请查看 evidence 中的具体内核与报错。",
                        DetailEn = "A D3D12 Direct kernel failed to build or validate, triggering fallback to the Vulkan bridge; inspect evidence for the kernel and reason.",
                        Evidence = FirstMatchingLine(text, "d3d12 backend off, vulkan from now on", f.Name)
                    });
                }
                if (low.Contains("cannot split command list"))
                {
                    hadIssue = true;
                    string splitEvidence = null;
                    bool persistentSplit = false;
                    foreach (var line in Regex.Split(text, @"\r\n|\r|\n"))
                    {
                        if (line.IndexOf("cannot split command list", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        var trimmed = line.Trim();
                        var formatted = f.Name + ": " + (trimmed.Length > 220 ? trimmed.Substring(0, 220) : trimmed);
                        if (splitEvidence == null) splitEvidence = formatted;
                        if (IsPersistentSplitRefusal(trimmed.ToLowerInvariant()))
                        {
                            persistentSplit = true;
                            splitEvidence = formatted;
                            break;
                        }
                    }
                    if (persistentSplit)
                    {
                        outList.Add(new RtTriageFinding {
                            Severity = RtTriageSeverity.Red, Category = "openrr", Code = "OPENRR_SPLIT_FAILED",
                            TitleZh = "OtterRR Vulkan 桥接无法拆分命令列表，光线重建每帧失败",
                            TitleEn = "OtterRR Vulkan bridge cannot split command list (RR fails every frame)",
                            DetailZh = "Vulkan 桥接未能拆分 D3D12 命令列表，光线重建评估将持续失败（0xbad00000）。请确认是否存在 dlssnr-amd 共存限制或更新 OtterRR。",
                            DetailEn = "The Vulkan interop bridge could not split the D3D12 command list, causing Ray Reconstruction evaluation to fail persistently (0xbad00000). Check coexistence rules or update OtterRR.",
                            Evidence = splitEvidence ?? f.Name
                        });
                    }
                    else
                    {
                        outList.Add(new RtTriageFinding {
                            Severity = RtTriageSeverity.Yellow, Category = "openrr", Code = "OPENRR_SPLIT_FAILED",
                            TitleZh = "OtterRR Vulkan 桥接曾出现命令列表拆分失败",
                            TitleEn = "OtterRR Vulkan bridge reported a command-list split failure",
                            DetailZh = "日志记录了一次命令列表拆分失败（可能仅影响单帧，例如存在未关闭的 Query、Render Pass 或 Split Barrier，也可能是持续限制）；请结合 evidence 确认。",
                            DetailEn = "A command-list split failure was logged (may affect only individual frames, such as an open query, render pass, or split barrier, or persist). Inspect evidence for the exact reason.",
                            Evidence = splitEvidence ?? f.Name
                        });
                    }
                }

                if (!hadIssue && (low.Contains("otterrr") || low.Contains("openrr") || low.Contains("fp8") || low.Contains("wmma") || low.Contains("fmt=")))
                {
                    outList.Add(new RtTriageFinding {
                        Severity = RtTriageSeverity.Green, Category = "openrr", Code = "OPENRR_HEALTHY",
                        TitleZh = "OtterRR 光线重建日志未见异常",
                        TitleEn = "OtterRR Ray Reconstruction log healthy",
                        DetailZh = "未发现错误、direct_output=0、sampler=0、爆显存或异常 pack 耗时。",
                        DetailEn = "No errors, copy fallback, VRAM exhaustion, or slow pack stalls detected.",
                        Evidence = f.Name
                    });
                }
            }
            return outList;
        }

        static bool IsPersistentSplitRefusal(string lowerLine)
        {
            return lowerLine.Contains("disabled by coexistence rule") ||
                   lowerLine.Contains("already hooked by another module") ||
                   lowerLine.Contains("could not be written") ||
                   lowerLine.Contains("too many command list classes") ||
                   lowerLine.Contains("too many command list vtables") ||
                   lowerLine.Contains("too many device classes") ||
                   lowerLine.Contains("too many command queue classes") ||
                   lowerLine.Contains("x86-64 only") ||
                   lowerLine.Contains("device was removed") ||
                   lowerLine.Contains("no memory for the command list stubs") ||
                   lowerLine.Contains("could not create a probe command queue") ||
                   lowerLine.Contains("waiting for the command list's next reset");
        }

        static string FirstMatchingLine(string text, string needle, string fileName)
        {
            foreach (var line in Regex.Split(text, @"\r\n|\r|\n"))
            {
                if (line.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var tr = line.Trim();
                    return fileName + ": " + (tr.Length > 220 ? tr.Substring(0, 220) : tr);
                }
            }
            return fileName;
        }

        static List<RtTriageFinding> AnalyzeDredDumps(List<FileInfo> files)
        {
            var outList = new List<RtTriageFinding>();
            var names = new List<string>();
            foreach (var f in files)
            {
                var low = f.Name.ToLowerInvariant();
                if (low.EndsWith(".dred", StringComparison.Ordinal) &&
                    (low.StartsWith("optiscaler", StringComparison.Ordinal) ||
                     low.StartsWith("otterrr", StringComparison.Ordinal) ||
                     low.StartsWith("openrr-amd", StringComparison.Ordinal)))
                {
                    names.Add(f.Name + " (" + f.Length + " B)");
                }
            }
            if (names.Count > 0)
            {
                outList.Add(new RtTriageFinding
                {
                    Severity = RtTriageSeverity.Red,
                    Category = "dred",
                    Code = "DRED_DUMP_PRESENT",
                    TitleZh = "检测到 DRED 显卡挂起/TDR 现场转储（" + names.Count + " 个文件）",
                    TitleEn = "DRED GPU hang/TDR dump captured (" + names.Count + " file(s))",
                    DetailZh = "已随日志包收集 .dred 现场文件，请连同此压缩包一并反馈；若伴随进程闪退（CTD），可按 system.txt 中的 WER LocalDumps 提示收集崩溃转储。",
                    DetailEn = "Captured .dred GPU hang dump(s) in this bundle; share this archive for triage, and see the WER LocalDumps hint in system.txt if the process also hard-crashed.",
                    Evidence = string.Join(", ", names.ToArray())
                });
            }
            return outList;
        }

        static List<RtTriageFinding> AnalyzeVulkanAndRemix(List<FileInfo> files, bool alreadyFlaggedBallot)
        {
            var outList = new List<RtTriageFinding>();
            var valLogs = new List<FileInfo>();
            foreach (var f in files)
            {
                var lowName = f.Name.ToLowerInvariant();
                if (lowName.Contains("vk_validation") && (f.Extension.Equals(".log", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase)))
                    valLogs.Add(f);
            }
            valLogs.Sort(delegate(FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });

            foreach (var f in valLogs)
            {
                var text = ReadTextLimited(f.FullName, 6 * 1024 * 1024);
                if (string.IsNullOrWhiteSpace(text)) continue;

                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                var criticalVuids = new HashSet<string>(StringComparer.Ordinal);
                var genericErrs = new List<string>();
                int genericErrTotal = 0;

                foreach (var line in Regex.Split(text, @"\r\n|\r|\n"))
                {
                    var trimmed = line.Trim();
                    var low = trimmed.ToLowerInvariant();
                    bool isWarnOrInfo = low.Contains("validation performance warning") ||
                                        low.Contains("validation warning") ||
                                        low.StartsWith("warning:", StringComparison.Ordinal) ||
                                        low.StartsWith("info:", StringComparison.Ordinal);

                    var matches = VuidRegex.Matches(trimmed);
                    if (matches.Count > 0)
                    {
                        foreach (Match m in matches)
                        {
                            var v = m.Groups[1].Value;
                            int prev;
                            counts.TryGetValue(v, out prev);
                            counts[v] = prev + 1;
                            if (!isWarnOrInfo)
                            {
                                var kl = v.ToLowerInvariant();
                                if (kl.Contains("00877") || kl.Contains("00895") || kl.Contains("imageusage") || kl.Contains("layout") ||
                                    kl.Contains("sync-hazard") || kl.Contains("pattachments") ||
                                    low.Contains("usage") || low.Contains("layout") || low.Contains("attachment") || low.Contains("hazard"))
                                {
                                    criticalVuids.Add(v);
                                }
                            }
                        }
                    }
                    else if (!isWarnOrInfo && low.Contains("validation error"))
                    {
                        genericErrTotal++;
                        if (genericErrs.Count < 3)
                            genericErrs.Add(trimmed.Length > 160 ? trimmed.Substring(0, 160) : trimmed);
                    }
                }

                if (counts.Count == 0 && genericErrTotal == 0)
                {
                    outList.Add(new RtTriageFinding {
                        Severity = RtTriageSeverity.Green, Category = "vulkan_api", Code = "VK_VALIDATION_CLEAN",
                        TitleZh = "Vulkan Validation 校验通过（0 个 VUID 报错）",
                        TitleEn = "Vulkan Validation passed (0 VUID errors)",
                        DetailZh = "未抓到 ImageUsage / Layout / 同步冒险等 API 违规。",
                        DetailEn = "No ImageUsage, Layout, or synchronization validation VUIDs recorded.",
                        Evidence = f.Name
                    });
                }
                else if (counts.Count > 0)
                {
                    var sorted = new List<KeyValuePair<string, int>>(counts);
                    sorted.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b) {
                        int cmp = b.Value.CompareTo(a.Value);
                        return cmp != 0 ? cmp : string.Compare(a.Key, b.Key, StringComparison.Ordinal);
                    });
                    var top = new List<string>();
                    for (int i = 0; i < sorted.Count && i < 5; i++)
                        top.Add(sorted[i].Key + "(x" + sorted[i].Value + ")");
                    outList.Add(new RtTriageFinding {
                        Severity = criticalVuids.Count > 0 ? RtTriageSeverity.Red : RtTriageSeverity.Yellow,
                        Category = "vulkan_api",
                        Code = "VK_VALIDATION_VUID_ERRORS",
                        TitleZh = "Vulkan Validation 捕获 " + counts.Count + " 类 API/同步违规",
                        TitleEn = "Vulkan Validation caught " + counts.Count + " unique VUID issues",
                        DetailZh = "此类违规常导致 N 卡驱动自动兜底放行，但 A 卡直接发黑、丢远景或闪烁。",
                        DetailEn = "Spec violations often pass on NVIDIA but cause missing/dark geometry or flicker on AMD.",
                        Evidence = string.Join(", ", top)
                    });
                }
                else
                {
                    outList.Add(new RtTriageFinding {
                        Severity = RtTriageSeverity.Yellow,
                        Category = "vulkan_api",
                        Code = "VK_VALIDATION_ERRORS",
                        TitleZh = "Vulkan Validation 捕获 " + genericErrTotal + " 条无 VUID 错误",
                        TitleEn = "Vulkan Validation reported " + genericErrTotal + " error lines without VUID",
                        DetailZh = "检测到 Validation Error 行但未解析出标准 VUID 编号，请查看原始日志。",
                        DetailEn = "Validation Error entries were found without standard VUID identifiers.",
                        Evidence = string.Join("; ", genericErrs)
                    });
                }
                break;
            }

            foreach (var f in files)
            {
                var lowName = f.Name.ToLowerInvariant();
                if (lowName == "remix-dxvk.log" || lowName == "d3d9.log" || lowName == "dxvk_remix.log")
                {
                    var text = ReadTextLimited(f.FullName, 4 * 1024 * 1024);
                    foreach (var line in Regex.Split(text, @"\r\n|\r|\n"))
                    {
                        var l = line.ToLowerInvariant();
                        if (l.Contains("subgroup size is 64") && l.Contains("disabled"))
                        {
                            var tr = line.Trim();
                            outList.Add(new RtTriageFinding {
                                Severity = RtTriageSeverity.Red, Category = "wave32", Code = "REMIX_SPARSE_DISABLED_SG64",
                                TitleZh = "RTX Remix 稀疏光追因 subgroupSize=64 被静默禁用",
                                TitleEn = "RTX Remix sparse rendering disabled due to subgroupSize=64",
                                DetailZh = "请确保 RedRT Layer 已安装并匹配该 Remix 进程，以解锁 Compute Wave32。",
                                DetailEn = "Install/enable RedRT Layer profile so the compaction shader runs at Wave32.",
                                Evidence = tr.Length > 180 ? tr.Substring(0, 180) : tr
                            });
                            break;
                        }
                    }
                }
            }

            if (!alreadyFlaggedBallot)
            {
                int unlocked = 0;
                foreach (var f in files)
                {
                    if (f.Name.IndexOf("redrt_audit", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        f.Extension.Equals(".jsonl", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var line in Regex.Split(ReadTextLimited(f.FullName, 4 * 1024 * 1024), @"\r\n|\r|\n"))
                        {
                            if (string.IsNullOrWhiteSpace(line)) continue;
                            var rec = ParseJson<RedRtAuditLineDto>(line);
                            if (rec != null && rec.HasBallot && rec.AppliedReqSubgroupSize == 0)
                                unlocked++;
                        }
                    }
                }
                if (unlocked > 0)
                {
                    outList.Add(new RtTriageFinding {
                        Severity = RtTriageSeverity.Yellow, Category = "wave32", Code = "REDRT_AUDIT_UNLOCKED_BALLOT",
                        TitleZh = "RedRT 审计记录存在 " + unlocked + " 条未锁 Wave32 的 Ballot 着色器",
                        TitleEn = "RedRT audit recorded " + unlocked + " Ballot shaders without Wave32 control",
                        DetailZh = "若为 RTX Remix / Wave32 假设游戏，建议检查 RedRT Profile 是否生效。",
                        DetailEn = "Verify whether a RedRT Wave32 profile should match this application.",
                        Evidence = "count=" + unlocked
                    });
                }
            }
            return outList;
        }
    }
}

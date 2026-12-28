using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        ProxyRecommendations _recommendations;
        readonly Dictionary<string,string> _proxyChoices=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,bool> _optiPatcherByGame=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,bool> _openRrByGame=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,string> _openRrSpoofByGame=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,bool> _openSrByGame=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,bool> _cameraFiltersByGame=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        bool _selectingOptiPatcher;
        bool _selectingOpenRr;
        bool _selectingOpenRrSpoof;
        bool _selectingOpenSr;
        bool _selectingCameraFilters;
        bool _selectingProxy;
        Button _refreshProfilesButton,_useRecommendationButton;
        TextBlock _profileStatus;
        void InitRecommendations()
        {
            _recommendations=new ProxyRecommendations(_settingsDir);
            _refreshProfilesButton=(Button)_window.FindName("RefreshProfilesButton");
            _useRecommendationButton=(Button)_window.FindName("UseRecommendationButton");
            _profileStatus=(TextBlock)_window.FindName("ProfileStatus");
            ((System.Windows.Documents.Hyperlink)_window.FindName("WikiDetailsLink")).RequestNavigate += delegate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e) { OpenUrl(e.Uri.AbsoluteUri); e.Handled = true; };
            if(_refreshProfilesButton!=null)_refreshProfilesButton.Click+=(s,e)=>RefreshProfiles();
            if(_useRecommendationButton!=null)_useRecommendationButton.Click+=delegate{
                if(_selectedGame==null)return;_proxyChoices.Remove(_selectedGame.Id);SaveSettings();UpdateProxyRecommendation();
            };
        }
        HashSet<string> _optiPatcherSupportedExes;
        string _optiPatcherExesSource;
        long _optiPatcherExesStamp;
        bool _optiPatcherExesLoaded;
        void InvalidateOptiPatcherCache()
        {
            _optiPatcherExesLoaded = false;
            _optiPatcherExesSource = null;
            _optiPatcherExesStamp = 0;
            _optiPatcherSupportedExes = null;
        }
        HashSet<string> GetOptiPatcherSupportedExes()
        {
            string path = _updates != null ? _updates.ResolveActiveOptiPatcherPath(_packageRoot) : null;
            if (path == null && !string.IsNullOrEmpty(_packageRoot))
            {
                foreach (var rel in new[] {
                    Path.Combine("OptiScaler", "plugins", "OptiPatcher.asi"),
                    Path.Combine("cache", "upstream", "optipatcher", "OptiScaler", "plugins", "OptiPatcher.asi")
                })
                {
                    var cand = Path.Combine(_packageRoot, rel);
                    if (File.Exists(cand)) { path = cand; break; }
                }
            }
            if (path == null) return null;
            long stamp = 0;
            try
            {
                var fi = new FileInfo(path);
                stamp = fi.LastWriteTimeUtc.Ticks ^ (fi.Length * 397L);
            }
            catch { }
            if (_optiPatcherExesLoaded && _optiPatcherExesStamp == stamp && string.Equals(_optiPatcherExesSource, path, StringComparison.OrdinalIgnoreCase))
                return _optiPatcherSupportedExes;
            try
            {
                var text = Encoding.ASCII.GetString(File.ReadAllBytes(path));
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match m in Regex.Matches(text, @"[A-Za-z0-9_.\-+()]+\.exe", RegexOptions.CultureInvariant))
                    set.Add(m.Value);
                _optiPatcherSupportedExes = set;
                _optiPatcherExesSource = path;
                _optiPatcherExesStamp = stamp;
                _optiPatcherExesLoaded = true;
                return set;
            }
            catch
            {
                _optiPatcherSupportedExes = null;
                _optiPatcherExesSource = path;
                _optiPatcherExesStamp = stamp;
                _optiPatcherExesLoaded = true;
                return null;
            }
        }
        bool IsOptiPatcherSupported(GameInfo game,ProxyProfile profile)
        {
            if(game==null||!game.HasExecutable||game.IsRtxRemixMinecraft)return false;
            if(profile!=null&&profile.OptiPatcher)return true;
            var exes=GetOptiPatcherSupportedExes();
            if(exes==null||exes.Count==0)return true;
            return exes.Contains(Path.GetFileName(game.Exe));
        }
        void ApplyOptiPatcherTooltip(bool supported)
        {
            if(_optiPatcherToggle==null)return;
            var profile = _selectedGame == null || _recommendations == null ? null : _recommendations.Match(_selectedGame);
            bool fromOverride = profile != null && profile.OptiPatcherFromOverride;
            SetLabel("OptiPatcherWikiTag", fromOverride ? "启动器推荐" : "Wiki 推荐", fromOverride ? "Launcher recommended" : "Wiki recommended");
            ((TextBlock)_window.FindName("OptiPatcherWikiTag")).Visibility = supported && profile != null && profile.OptiPatcher ? Visibility.Visible : Visibility.Collapsed;
            _optiPatcherToggle.ToolTip=supported
                ?L("增强 DLSS 显卡伪装，按 Wiki 推荐预选。优先下载最新版本（30 秒时限），失败时回退包内离线副本，并启用 LoadAsiPlugins。","Enhances DLSS GPU spoofing and is preselected by Wiki recommendation. Downloads the latest version with a 30-second limit, falls back to the bundled offline copy, and enables LoadAsiPlugins.")
                :L("当前游戏不在内置 OptiPatcher 支持名单内，已自动禁用。","This game is not in the bundled OptiPatcher support list and has been disabled.");
        }
        void RememberOptiPatcherChoice()
        {
            if(!IsOptiScalerSelectedMode()||IsRtxRemixMinecraftSelected()){_decisions.OptiPatcher="skip";return;}
            bool active=_optiPatcherToggle!=null&&_optiPatcherToggle.IsEnabled&&_optiPatcherToggle.IsChecked==true;
            _decisions.OptiPatcher=active?"install":"skip";
            if(_selectingOptiPatcher||_loadingSettings||_applyingLanguage||_selectedGame==null||string.IsNullOrEmpty(_selectedGame.Id))return;
            if(_optiPatcherToggle!=null&&!_optiPatcherToggle.IsEnabled)return;
            _optiPatcherByGame[_selectedGame.Id]=active;
            SaveSettings();
        }
        void RememberOpenRrChoice()
        {
            if(!IsOptiScalerSelectedMode()||IsOpenRrUnsupportedLocked()){_decisions.OpenRr="skip";return;}
            _decisions.OpenRr=_openRrToggle!=null&&_openRrToggle.IsChecked==true?"install":"skip";
            if(_selectingOpenRr||_loadingSettings||_applyingLanguage||_selectedGame==null||string.IsNullOrEmpty(_selectedGame.Id))return;
            _openRrByGame[_selectedGame.Id]=_openRrToggle.IsChecked==true;
            SaveSettings();
        }
        void RememberOpenSrChoice()
        {
            if(!IsOptiScalerSelectedMode()||IsRtxRemixMinecraftSelected()){_decisions.OpenSr="skip";return;}
            _decisions.OpenSr=_openSrToggle!=null&&_openSrToggle.IsChecked==true?"install":"skip";
            if(_selectingOpenSr||_loadingSettings||_applyingLanguage||_selectedGame==null||string.IsNullOrEmpty(_selectedGame.Id))return;
            _openSrByGame[_selectedGame.Id]=_openSrToggle.IsChecked==true;
            SaveSettings();
        }
        void RememberCameraFiltersChoice()
        {
            if(!IsOptiScalerSelectedMode()||IsRtxRemixMinecraftSelected()){_decisions.CameraFilters="skip";return;}
            _decisions.CameraFilters=_cameraFiltersToggle!=null&&_cameraFiltersToggle.IsChecked==true?"install":"skip";
            if(_selectingCameraFilters||_loadingSettings||_applyingLanguage||_selectedGame==null||string.IsNullOrEmpty(_selectedGame.Id))return;
            _cameraFiltersByGame[_selectedGame.Id]=_cameraFiltersToggle.IsChecked==true;
            SaveSettings();
        }
        void RememberOpenRrSpoofChoice()
        {
            if(_selectingOpenRrSpoof||_loadingSettings||_applyingLanguage||_selectedGame==null||string.IsNullOrEmpty(_selectedGame.Id))return;
            if(_openRrAutoSpoofToggle==null||!_openRrAutoSpoofToggle.IsEnabled){
                _decisions.OpenRrSpoof=GetOpenRrSpoof(_selectedGame)=="full"?"full":"auto";
                return;
            }
            _decisions.OpenRrSpoof=_openRrAutoSpoofToggle.IsChecked==true?"full":"auto";
            _openRrSpoofByGame[_selectedGame.Id]=_decisions.OpenRrSpoof;
            SaveSettings();
        }
        // Per-game GUI choice. Defaults to auto (respects OptiScaler CheckQuirks & OptiPatcher; Vulkan stays true)
        // unless launcher-overrides.json requests full spoofing by default (openRrFullSpoofExes).
        // Explicit user choices in _openRrSpoofByGame always win and are sent explicitly to the installer.
        string GetOpenRrSpoof(GameInfo game)
        {
            string mode;
            if (game != null && !string.IsNullOrEmpty(game.Id) && _openRrSpoofByGame.TryGetValue(game.Id, out mode))
                return mode;
            if (game != null && _recommendations != null && _recommendations.ShouldDefaultOpenRrFullSpoof(game))
                return "full";
            return "auto";
        }
        internal enum ProxyResolutionKind
        {
            None,
            WikiMatch,
            ManualOverride,
            Manual,
            LocalDetected,
            DefaultFallback,
            ConflictBlocked
        }
        internal enum ProxyBlockReason
        {
            None,
            MultipleOwnedProxies,
            ForeignDxgiConflict,
            Unselected
        }
        internal sealed class ProxyResolution
        {
            public string SelectedProxy;
            public ProxyResolutionKind Kind;
            public ProxyBlockReason BlockReason;
            public string RecommendedProxy;
            public bool IsOverrideProfile;
            public bool IsManual;
            public string[] OwnedProxies;
        }
        ProxyResolution _lastProxyResolution;
        internal static ProxyResolution ResolveOptiScalerProxy(
            string manualProxy,
            string profilePreferred,
            bool profileIsOverride,
            string detectedCandidate,
            string[] ownedOptiProxies,
            bool hasForeignDxgiConflict)
        {
            bool hasManual = ProxyRecommendations.Supports(manualProxy);
            bool hasProfile = ProxyRecommendations.Supports(profilePreferred);
            bool hasDetected = ProxyRecommendations.Supports(detectedCandidate);
            var owned = ownedOptiProxies ?? new string[0];
            var res = new ProxyResolution
            {
                RecommendedProxy = hasProfile ? profilePreferred : null,
                IsOverrideProfile = hasProfile && profileIsOverride,
                OwnedProxies = owned
            };
            if (hasManual)
            {
                res.SelectedProxy = manualProxy;
                res.IsManual = true;
                if (hasProfile && string.Equals(manualProxy, profilePreferred, StringComparison.OrdinalIgnoreCase))
                    res.Kind = ProxyResolutionKind.WikiMatch;
                else if (hasProfile)
                    res.Kind = ProxyResolutionKind.ManualOverride;
                else
                    res.Kind = ProxyResolutionKind.Manual;
                return res;
            }
            if (owned.Length > 1)
            {
                res.SelectedProxy = "";
                res.Kind = ProxyResolutionKind.ConflictBlocked;
                res.BlockReason = ProxyBlockReason.MultipleOwnedProxies;
                return res;
            }
            if (hasProfile)
            {
                res.SelectedProxy = profilePreferred;
                res.Kind = ProxyResolutionKind.WikiMatch;
                return res;
            }
            if (hasDetected)
            {
                res.SelectedProxy = detectedCandidate;
                res.Kind = ProxyResolutionKind.LocalDetected;
                return res;
            }
            if (hasForeignDxgiConflict)
            {
                res.SelectedProxy = "";
                res.Kind = ProxyResolutionKind.ConflictBlocked;
                res.BlockReason = ProxyBlockReason.ForeignDxgiConflict;
                return res;
            }
            res.SelectedProxy = "dxgi.dll";
            res.Kind = ProxyResolutionKind.DefaultFallback;
            return res;
        }
        bool HasForeignDxgiConflictForSelectedGame()
        {
            if (_selectedGame == null || !_selectedGame.HasExecutable) return false;
            var installedMode = CurrentInstalledModeForSelectedGame();
            if (!string.IsNullOrEmpty(installedMode) &&
                (string.Equals(installedMode, "standalone", StringComparison.OrdinalIgnoreCase) ||
                 installedMode.StartsWith("reshade", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
            if (_lastInspectResult != null && _lastInspectResult.Conflicts != null)
            {
                foreach (var c in _lastInspectResult.Conflicts)
                {
                    if (c != null && string.Equals(c.Name, "dxgi.dll", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            try
            {
                var dir = Path.GetDirectoryName(_selectedGame.Exe);
                if (!string.IsNullOrEmpty(dir) && PeProbe.HasForeignProxyFile(dir, "dxgi.dll"))
                    return true;
            }
            catch { }
            return false;
        }
        void RememberProxyChoice()
        {
            if(_selectingProxy||_loadingSettings||_applyingLanguage||_selectedGame==null||string.IsNullOrEmpty(_selectedGame.Id))return;
            var proxy=CurrentSelectedProxy;
            if(ProxyRecommendations.Supports(proxy)){_proxyChoices[_selectedGame.Id]=proxy;SaveSettings();UpdateProxyRecommendation();}
        }
        void UpdateProxyRecommendation(string quickCandidate=null)
        {
            RefreshProxySummary();
            if(_recommendations==null)return;
            if(_refreshProfilesButton!=null)_refreshProfilesButton.Content=L("更新推荐资料","Refresh recommendations");
            if(_useRecommendationButton!=null){_useRecommendationButton.Content=L("使用推荐","Use suggestion");_useRecommendationButton.IsEnabled=_selectedGame!=null&&!_writeBusy;}
            if(_profileStatus!=null){
                var origin=_recommendations.UsingCache?L("缓存资料","Cached data"):L("随包资料","Bundled data");
                _profileStatus.Text=string.Format(L("{0} · {1} 款游戏","{0} · {1} games"),origin,_recommendations.Count);
                var overrideCount = _recommendations.ActiveOverrideCount;
                var overrideNote = overrideCount > 0
                    ? string.Format(L("（含 {0} 条启动器优先推荐）", " (incl. {0} launcher overrides)"), overrideCount)
                    : "";
                _profileStatus.ToolTip=string.Format(L("推荐规则来源：{0} · 共 {1} 款游戏 · 复核于 {2}","Recommendation source: {0} · {1} games · reviewed {2}"),origin,_recommendations.Count,_recommendations.Reviewed??"")+overrideNote;
            }
            var profile=_selectedGame==null?null:_recommendations.Match(_selectedGame);
            var wikiLink = (System.Windows.Documents.Hyperlink)_window.FindName("WikiDetailsLink");
            Uri source = null;
            bool hasLink = profile != null && Uri.TryCreate(profile.Source, UriKind.Absolute, out source) && (source.Scheme == Uri.UriSchemeHttps || source.Scheme == Uri.UriSchemeHttp);
            ((TextBlock)_window.FindName("WikiDetailsText")).Visibility = hasLink ? Visibility.Visible : Visibility.Collapsed;
            wikiLink.NavigateUri = hasLink ? source : null;
            wikiLink.Inlines.Clear();
            wikiLink.Inlines.Add(L("查看详情", "View details"));
            if(!IsOptiScalerSelectedMode()){
                _lastProxyResolution=null;
                _selectingOptiPatcher=true;_selectingOpenRr=true;_selectingOpenRrSpoof=true;_selectingOpenSr=true;_selectingCameraFilters=true;
                try{
                    if(_optiPatcherToggle!=null)_optiPatcherToggle.IsChecked=false;
                    if(_openRrToggle!=null)_openRrToggle.IsChecked=false;
                    if(_openRrAutoSpoofToggle!=null)_openRrAutoSpoofToggle.IsChecked=false;
                    if(_openSrToggle!=null)_openSrToggle.IsChecked=false;
                    if(_cameraFiltersToggle!=null)_cameraFiltersToggle.IsChecked=false;
                }finally{_selectingOptiPatcher=false;_selectingOpenRr=false;_selectingOpenRrSpoof=false;_selectingOpenSr=false;_selectingCameraFilters=false;}
                _decisions.OptiPatcher="skip";_decisions.OpenRr="skip";_decisions.OpenRrSpoof="auto";_decisions.OpenSr="skip";_decisions.CameraFilters="skip";
                RefreshOpenRrCard();
                RefreshOpenSrCard();
                RefreshCameraFiltersCard();
                RefreshProxySummary();
                return;
            }
            bool optiSupported=IsOptiPatcherSupported(_selectedGame,profile);
            bool optiPatcher=false;
            if(optiSupported&&(_selectedGame==null||!_optiPatcherByGame.TryGetValue(_selectedGame.Id,out optiPatcher)))
                optiPatcher=profile!=null&&profile.OptiPatcher;
            if(!optiSupported)optiPatcher=false;
            _selectingOptiPatcher=true;
            try{
                if(_optiPatcherToggle!=null){
                    _optiPatcherToggle.IsEnabled=optiSupported&&!_writeBusy;
                    _optiPatcherToggle.IsChecked=optiPatcher;
                }
            }finally{_selectingOptiPatcher=false;}
            ApplyOptiPatcherTooltip(optiSupported);
            _decisions.OptiPatcher=optiPatcher?"install":"skip";
            bool openRrLocked=IsOpenRrUnsupportedLocked();
            bool openRr=false,savedOpenRr;
            if(!openRrLocked&&_selectedGame!=null&&_openRrByGame.TryGetValue(_selectedGame.Id,out savedOpenRr))openRr=savedOpenRr;
            _selectingOpenRr=true;
            try{
                if(_openRrToggle!=null){
                    _openRrToggle.IsEnabled=!openRrLocked;
                    _openRrToggle.IsChecked=openRr;
                }
            }
            finally{_selectingOpenRr=false;}
            _decisions.OpenRr=openRr?"install":"skip";
            bool openRrForceSpoof=GetOpenRrSpoof(_selectedGame)=="full";
            _selectingOpenRrSpoof=true;
            try{if(_openRrAutoSpoofToggle!=null)_openRrAutoSpoofToggle.IsChecked=openRrForceSpoof;}
            finally{_selectingOpenRrSpoof=false;}
            _decisions.OpenRrSpoof=openRrForceSpoof?"full":"auto";
            bool openSr=false,savedOpenSr;
            bool isRtxMc=IsRtxRemixMinecraftSelected();
            if(!isRtxMc&&_selectedGame!=null){
                if(_openSrByGame.TryGetValue(_selectedGame.Id,out savedOpenSr))openSr=savedOpenSr;
                else if(_selectedGame.HasExecutable){
                    try{
                        var gDir=Path.GetDirectoryName(_selectedGame.Exe);
                        if(!string.IsNullOrEmpty(gDir)&&File.Exists(Path.Combine(gDir,"OptiScaler","plugins","opensr-amd.asi")))openSr=true;
                    }catch{}
                }
            }
            _selectingOpenSr=true;
            try{
                if(_openSrToggle!=null){
                    _openSrToggle.IsEnabled=!isRtxMc;
                    _openSrToggle.IsChecked=openSr;
                }
            }finally{_selectingOpenSr=false;}
            _decisions.OpenSr=openSr?"install":"skip";
            bool cameraFilters=false,savedCameraFilters;
            if(!isRtxMc&&_selectedGame!=null){
                if(_cameraFiltersByGame.TryGetValue(_selectedGame.Id,out savedCameraFilters))cameraFilters=savedCameraFilters;
                else if(_selectedGame.HasExecutable){
                    try{
                        var gDir=Path.GetDirectoryName(_selectedGame.Exe);
                        if(!string.IsNullOrEmpty(gDir)&&File.Exists(Path.Combine(gDir,"OptiScaler","plugins","CameraFilters.asi")))cameraFilters=true;
                    }catch{}
                }
            }
            _selectingCameraFilters=true;
            try{
                if(_cameraFiltersToggle!=null){
                    _cameraFiltersToggle.IsEnabled=!isRtxMc;
                    _cameraFiltersToggle.IsChecked=cameraFilters;
                }
            }finally{_selectingCameraFilters=false;}
            _decisions.CameraFilters=cameraFilters?"install":"skip";
            RefreshOpenRrCard();
            RefreshOpenSrCard();
            RefreshCameraFiltersCard();
            if(isRtxMc){_lastProxyResolution=null;RefreshProxySummary();return;}
            if(_selectedGame==null||!_selectedGame.HasExecutable){_lastProxyResolution=null;SelectProxy("");AppendMochizukiNote();return;}
            string manual;
            var hasManual=_proxyChoices.TryGetValue(_selectedGame.Id,out manual)&&ProxyRecommendations.Supports(manual);
            var guess=_lastInspectResult!=null?_lastInspectResult.Recommend:quickCandidate;
            string gameDir=null;
            try{gameDir=Path.GetDirectoryName(_selectedGame.Exe);}catch{}
            var ownedProxies=PeProbe.GetOwnedOptiScalerProxies(gameDir);
            var hasForeignDxgi=HasForeignDxgiConflictForSelectedGame();
            var resolution=ResolveOptiScalerProxy(
                hasManual?manual:null,
                profile!=null?profile.Preferred:null,
                profile!=null&&profile.IsOverride,
                guess,
                ownedProxies,
                hasForeignDxgi);
            _lastProxyResolution=resolution;
            SelectProxy(resolution.SelectedProxy);
            if(_injectRecommendation!=null){
                if(resolution.Kind==ProxyResolutionKind.WikiMatch){
                    var prefix=resolution.IsOverrideProfile
                        ? L("启动器推荐 · ","Launcher recommended · ")
                        : L("Wiki：可用 · 推荐 ","Wiki: available · Recommended ");
                    _injectRecommendation.Text=hasManual
                        ? prefix+resolution.SelectedProxy+L("（已手动确认，与推荐一致）"," (manually confirmed, matches recommendation)")
                        : prefix+resolution.SelectedProxy;
                }else if(resolution.Kind==ProxyResolutionKind.ManualOverride){
                    _injectRecommendation.Text=L("手动代理：","Manual proxy: ")+resolution.SelectedProxy
                        +L("（当前推荐："," (recommended: ")+resolution.RecommendedProxy+L("）",")");
                }else if(resolution.Kind==ProxyResolutionKind.Manual){
                    _injectRecommendation.Text=L("手动代理：","Manual proxy: ")+resolution.SelectedProxy;
                }else if(resolution.Kind==ProxyResolutionKind.LocalDetected){
                    _injectRecommendation.Text=L("本地候选：","Local candidate: ")+resolution.SelectedProxy;
                }else if(resolution.Kind==ProxyResolutionKind.DefaultFallback){
                    _injectRecommendation.Text=L("未识别到 PE 导入候选，已默认预选 dxgi.dll；如未生效请改选其他代理。","No PE import candidate detected; defaulted to dxgi.dll. Try another proxy if it does not load.");
                }else if(resolution.BlockReason==ProxyBlockReason.MultipleOwnedProxies){
                    _injectRecommendation.Text=L("目录中存在多个本项目代理（"+string.Join(", ",resolution.OwnedProxies??new string[0])+"），请手动选择要保留的代理。","Multiple project proxies found ("+string.Join(", ",resolution.OwnedProxies??new string[0])+"). Choose which proxy to keep.");
                }else if(resolution.BlockReason==ProxyBlockReason.ForeignDxgiConflict){
                    _injectRecommendation.Text=L("目录中已存在非本项目的 dxgi.dll（可能为其他 Mod），未自动预选；请选择其他代理或手动指定。","A foreign dxgi.dll already exists in this folder (possibly another mod), so dxgi.dll was not auto-selected. Choose another proxy or pick manually.");
                }else{
                    _injectRecommendation.Text=L("无推荐，请选择代理", "No recommendation. Choose a proxy.");
                }
                _injectRecommendation.ToolTip = profile == null ? L("本地检测尚未验证注入兼容性。", "Local detection does not verify injection compatibility.")
                    : (_language=="zh"?profile.NotesZh:profile.NotesEn) + "\n" + string.Join(", ", profile.Alternatives) + "\n" + profile.Source;
                AppendMochizukiNote();
            }
            if(_injectIcon!=null){
                bool confirmed=resolution.Kind==ProxyResolutionKind.WikiMatch||resolution.Kind==ProxyResolutionKind.Manual||resolution.Kind==ProxyResolutionKind.ManualOverride;
                _injectIcon.Text=confirmed?"✓":"ℹ";
                _injectIcon.Foreground=confirmed?ReadyBrush:WarningBrush;
            }
        }
        // Idempotent: every refresh of the recommendation text re-appends the coexistence note when
        // the last inspection found a Mochizuki installation, so no caller order can drop it.
        void AppendMochizukiNote()
        {
            if(_injectRecommendation==null)return;
            var mochi=_lastInspectResult==null?null:_lastInspectResult.MochizukiInstall;
            if(mochi==null||!mochi.Detected)return;
            var tooltip = Convert.ToString(_injectRecommendation.ToolTip);
            if(tooltip.Contains("DLSSNR-AMD"))return;
            _injectRecommendation.ToolTip=tooltip+"\n"+L("注意：检测到 Mochizuki（DLSSNR-AMD）自己的安装（"+string.Join(", ",mochi.Files??new string[0])+"）。同类 NR 模组共存可能冲突；安装器不会移动或删除这些文件。","Note: a Mochizuki (DLSSNR-AMD) installation is in this folder ("+string.Join(", ",mochi.Files??new string[0])+"). The same kind of NR mod twice can conflict; the installer never moves or deletes these files.");
            }
        async void RefreshProfiles()
        {
            if(_recommendations==null)return;
            if(_refreshProfilesButton!=null)_refreshProfilesButton.IsEnabled=false;
            if(_statusText!=null)SetStatus("正在从 OptiScaler 官方 Wiki 同步推荐资料…","Syncing recommendations from the official OptiScaler Wiki…");
            if(_statusLed!=null)_statusLed.Fill=WarningBrush;
            try{
                var outcome=await _recommendations.RefreshAsync(_updates, CurrentUpdateProxy());
                if(_window.Dispatcher.HasShutdownStarted)return;
                await TryRefreshOverridesAlongsideWikiAsync();
                if(_window.Dispatcher.HasShutdownStarted)return;
                // Do not revise a choice while an installation or confirmation is in progress.
                if(!_writeBusy && _targetMutex==null && _window.OwnedWindows.Count==0)UpdateProxyRecommendation();
                RefreshUpdatesUi();
                AppendLog("recommendations: "+outcome);
                ShowRecommendationOutcome(outcome);
            }finally{if(_refreshProfilesButton!=null)_refreshProfilesButton.IsEnabled=true;}
        }
        void ShowRecommendationOutcome(string outcome)
        {
            var colon=outcome.IndexOf(':');
            int count;
            int.TryParse(colon<0?"":outcome.Substring(colon+1),out count);
            var kind=colon<0?outcome:outcome.Substring(0,colon);
            switch(kind){
                case "updated":
                    if(_statusText!=null)SetStatus(string.Format("已从 OptiScaler 官方 Wiki 同步 {0} 条游戏推荐规则。", count), string.Format("Synced {0} game recommendation rules from the official OptiScaler Wiki.", count));
                    if(_statusLed!=null)_statusLed.Fill=ReadyBrush;
                    break;
                case "not-modified":
                    if(_statusText!=null)SetStatus(string.Format("推荐资料已是最新（{0} 条规则）。", count), string.Format("Recommendations are already up to date ({0} rules).", count));
                    if(_statusLed!=null)_statusLed.Fill=ReadyBrush;
                    break;
                case "offline":
                    if(_statusText!=null)SetStatus("无法连接 OptiScaler Wiki，继续使用本地推荐资料。","Could not reach the OptiScaler Wiki; keeping local recommendations.");
                    if(_statusLed!=null)_statusLed.Fill=WarningBrush;
                    break;
                case "timeout":
                    if(_statusText!=null)SetStatus("连接 OptiScaler Wiki 超时，继续使用本地推荐资料。","Timed out contacting the OptiScaler Wiki; keeping local recommendations.");
                    if(_statusLed!=null)_statusLed.Fill=WarningBrush;
                    break;
                case "invalid":
                    if(_statusText!=null)SetStatus("OptiScaler Wiki 返回无法解析的内容，继续使用本地推荐资料。","The OptiScaler Wiki returned unusable content; keeping local recommendations.");
                    if(_statusLed!=null)_statusLed.Fill=WarningBrush;
                    break;
                case "busy":
                    if(_statusText!=null)SetStatus("正在同步推荐资料，请稍候。","Recommendation sync is already running.");
                    break;
            }
        }
    }
}

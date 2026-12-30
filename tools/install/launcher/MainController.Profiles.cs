using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        IniProfiles _iniProfiles;
        IniProfiles _asiProfiles;
        IniProfiles _cfProfiles;
        ComboBox _asiProfileCombo;
        ComboBox _cfProfileCombo;
        string _asiSelectedProfile = "";
        string _cfSelectedProfile = "";
        bool _asiUpdating;
        bool _cfUpdating;
        ComboBox _iniProfileCombo;
        TextBox _iniSearchBox;
        TextBlock _iniProfileStatus;
        Button _iniSaveButton, _iniQuickSaveButton, _iniImportButton, _iniExportButton, _iniRenameButton, _iniDeleteButton, _iniApplyButton, _iniFolderButton;
        Button _iniAsiExportButton, _iniAsiImportButton, _iniCfExportButton, _iniCfImportButton, _presetLibraryButton;
        string[] _iniProfileNames = new string[0];
        string _iniSelectedProfile = "";
        bool _iniUpdating, _iniInitialized;
        int _iniSelectionGeneration;
        string _iniStatus = "", _iniStatusDetail = "";

        sealed class IniGameIdentity
        {
            public string Key, Directory, Name;
            public int Generation;
        }

        void InitProfiles()
        {
            if (_iniInitialized) return;
            _iniInitialized = true;
            _iniProfileCombo = _window.FindName("IniProfileCombo") as ComboBox;
            _iniSearchBox = _window.FindName("IniSearchBox") as TextBox;
            _iniProfileStatus = _window.FindName("IniProfileStatus") as TextBlock;
            _iniSaveButton = _window.FindName("IniSaveButton") as Button;
            _iniQuickSaveButton = _window.FindName("IniQuickSaveButton") as Button;
            _iniImportButton = _window.FindName("IniImportButton") as Button;
            _iniExportButton = _window.FindName("IniExportButton") as Button;
            _iniRenameButton = _window.FindName("IniRenameButton") as Button;
            _iniDeleteButton = _window.FindName("IniDeleteButton") as Button;
            _iniApplyButton = _window.FindName("IniApplyButton") as Button;
            _iniFolderButton = _window.FindName("IniFolderButton") as Button;
            _iniAsiExportButton = _window.FindName("IniAsiExportButton") as Button;
            _iniAsiImportButton = _window.FindName("IniAsiImportButton") as Button;
            _iniCfExportButton = _window.FindName("IniCfExportButton") as Button;
            _iniCfImportButton = _window.FindName("IniCfImportButton") as Button;
            var more = (Popup)_window.FindName("ProfileMorePopup");
            AlignProfilePopup(more);
            ((Button)_window.FindName("ProfileMoreButton")).Click += delegate { more.IsOpen = !more.IsOpen; };
            ((StackPanel)_window.FindName("ProfileOverflowActions")).AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate { more.IsOpen = false; }));
            InitShareCode();
            InitMochiHotkeys();
            InitModelImport();
            InitUnlockerPlugin();
            try { _iniProfiles = new IniProfiles(_settingsDir); }
            catch (Exception ex) { IniFailure(ex); }
            InitAsiProfiles();
            InitCfProfiles();
            if (_iniProfileCombo != null) _iniProfileCombo.SelectionChanged += delegate { IniSelectionChanged(); };
            if (_iniSearchBox != null) _iniSearchBox.TextChanged += delegate { if (!_iniUpdating) PopulateIniProfiles(); };
            if (_iniSaveButton != null) _iniSaveButton.Click += delegate { PromptSaveIniProfile(); };
            if (_iniQuickSaveButton != null) _iniQuickSaveButton.Click += delegate {
                var game = CaptureIniGame();
                if (!CanUseIniGame(game)) return;
                SaveIniProfileCore(game, game.Name + L(" 保存配置", " profile"));
            };
            if (_iniImportButton != null) _iniImportButton.Click += delegate { PromptImportIniProfile(); };
            if (_iniExportButton != null) _iniExportButton.Click += delegate { PromptExportIniProfile(); };
            if (_iniRenameButton != null) _iniRenameButton.Click += delegate { PromptRenameIniProfile(); };
            if (_iniDeleteButton != null) _iniDeleteButton.Click += delegate { PromptDeleteIniProfile(); };
            if (_iniApplyButton != null) _iniApplyButton.Click += delegate { ApplyIniProfile(); };
            if (_iniFolderButton != null) _iniFolderButton.Click += delegate {
                if (IniBusy() || _iniProfiles == null) return;
                try {
                    Directory.CreateDirectory(_iniProfiles.RootDirectory);
                    Process.Start(new ProcessStartInfo { FileName = _iniProfiles.RootDirectory, UseShellExecute = true });
                } catch (Exception ex) { IniFailure(ex); }
            };
            RefreshProfilesLanguage();
            SelectGameProfiles();
        }

        void RefreshProfilesLanguage()
        {
            SetLabel("InstallOptionsHeading", "安装选项", "Install options");
            ((TextBlock)_window.FindName("InstallOptionsHeading")).ToolTip = L("下次安装或更新时生效", "Applied on the next install or update");
            SetLabel("IniHeading", "画面风格与配置", "Look & config");
            SetLabel("OptiScalerConfigHeading", "OptiScaler 配置", "OptiScaler config");
            SetLabel("AsiProfilesHeading", "dlssnr-amd 配置", "dlssnr-amd config");
            SetLabel("AsiProfileApplyButton", "应用", "Apply");
            SetLabel("AsiProfileSaveButton", "保存", "Save");
            SetLabel("IniAsiImportButton", "导入…", "Import…");
            SetLabel("IniAsiExportButton", "导出…", "Export…");
            SetLabel("AsiProfileRenameButton", "重命名…", "Rename…");
            SetLabel("AsiProfileDeleteButton", "删除", "Delete");
            SetLabel("AsiProfileQuickSaveButton", "快速保存", "Quick save");
            SetLabel("AsiProfileFolderButton", "配置文件夹", "Profiles folder");
            ((Button)_window.FindName("AsiProfileMoreButton")).ToolTip = L("更多 dlssnr-amd.ini 配置操作", "More dlssnr-amd.ini profile actions");
            SetLabel("CfProfilesHeading", "CameraFilters 配置", "CameraFilters config");
            SetLabel("CfProfileApplyButton", "应用", "Apply");
            SetLabel("CfProfileSaveButton", "保存", "Save");
            SetLabel("IniCfImportButton", "导入…", "Import…");
            SetLabel("IniCfExportButton", "导出…", "Export…");
            SetLabel("CfProfileRenameButton", "重命名…", "Rename…");
            SetLabel("CfProfileDeleteButton", "删除", "Delete");
            SetLabel("CfProfileQuickSaveButton", "快速保存", "Quick save");
            SetLabel("CfProfileFolderButton", "配置文件夹", "Profiles folder");
            ((Button)_window.FindName("CfProfileMoreButton")).ToolTip = L("更多 CameraFilters.ini 配置操作", "More CameraFilters.ini profile actions");
            SetLabel("IniSelectHint", "", "");
            SetLabel("PluginHeading", "第三方插件", "Third-party plugins");
            if (_iniSaveButton != null) _iniSaveButton.Content = L("保存", "Save");
            if (_iniQuickSaveButton != null) _iniQuickSaveButton.Content = L("快速保存", "Quick save");
            if (_iniImportButton != null) _iniImportButton.Content = L("导入…", "Import…");
            if (_iniExportButton != null) _iniExportButton.Content = L("导出…", "Export…");
            if (_iniRenameButton != null) _iniRenameButton.Content = L("重命名…", "Rename…");
            if (_iniDeleteButton != null) _iniDeleteButton.Content = L("删除", "Delete");
            if (_iniApplyButton != null) _iniApplyButton.Content = L("应用", "Apply");
            ((Button)_window.FindName("ProfileMoreButton")).ToolTip = L("更多配置操作", "More profile actions");
            if (_iniFolderButton != null) _iniFolderButton.Content = L("配置文件夹", "Profiles folder");
            if (_iniSearchBox != null) _iniSearchBox.ToolTip = L("搜索已保存方案", "Search saved profiles");
            RefreshModelImportLanguage();
            RefreshUnlockerLanguage();
            PopulateIniProfiles();
            RenderIniStatus();
            RefreshProfileActions();
        }

        // Called synchronously immediately after _selectedGame is changed, including null selections.
        void SelectGameProfiles()
        {
            _iniSelectionGeneration++;
            var asiGame = CaptureIniGame();
            _asiSelectedProfile = _asiProfiles == null || asiGame == null ? "" : _asiProfiles.GetSelection(asiGame.Key);
            _cfSelectedProfile = _cfProfiles == null || asiGame == null ? "" : _cfProfiles.GetSelection(asiGame.Key);
            if (!string.IsNullOrEmpty(_cfSelectedProfile) && _cfProfiles != null)
            {
                var found = false;
                try
                {
                    foreach (var item in _cfProfiles.List())
                        if (string.Equals(item, _cfSelectedProfile, StringComparison.OrdinalIgnoreCase)) { _cfSelectedProfile = item; found = true; break; }
                }
                catch { }
                if (!found) _cfSelectedProfile = "";
            }
            _iniUpdating = true;
            try
            {
                _iniSelectedProfile = "";
                _iniProfileNames = new string[0];
                _iniStatus = "";
                _iniStatusDetail = "";
                if (_iniProfileCombo != null) { _iniProfileCombo.SelectedIndex = -1; _iniProfileCombo.Items.Clear(); }
                if (_iniSearchBox != null) _iniSearchBox.Text = "";
                if (_iniProfiles != null)
                {
                    _iniProfileNames = _iniProfiles.List();
                    var game = CaptureIniGame();
                    if (game != null)
                    {
                        var saved = _iniProfiles.GetSelection(game.Key);
                        _iniSelectedProfile = FindIniName(saved);
                    }
                }
            }
            catch (Exception ex) { IniFailure(ex); }
            finally { _iniUpdating = false; }
            PopulateIniProfiles();
            RenderIniStatus();
            RefreshProfileActions();
        }

        void RefreshProfileActions()
        {
            RefreshSectionCards();
            if (!_iniInitialized) return;
            var available = _iniProfiles != null && !IniBusy();
            var game = CaptureIniGame();
            var hasGame = available && game != null;
            var hasIni = hasGame && File.Exists(Path.Combine(game.Directory, "OptiScaler.ini"));
            var activeAsiIni = game != null ? DlssnrLocalData.ResolveActiveDlssnrIni(game.Directory, _selectedGame != null ? _selectedGame.Exe : null) : null;
            var hasShareSource = game != null && (
                (activeAsiIni != null && File.Exists(activeAsiIni)) ||
                File.Exists(Path.Combine(game.Directory, "CameraFilters.ini")) ||
                File.Exists(Path.Combine(game.Directory, "OptiScaler", "plugins", "CameraFilters.asi")));
            RefreshShareCode(hasShareSource && !IniBusy());
            RefreshMochiHotkeys(!IniBusy());
            RefreshModelImportBar();
            var selected = hasGame && !string.IsNullOrEmpty(_iniSelectedProfile);
            if (_iniProfileCombo != null) _iniProfileCombo.IsEnabled = hasGame;
            if (_iniSearchBox != null) _iniSearchBox.IsEnabled = available;
            if (_iniSaveButton != null) _iniSaveButton.IsEnabled = hasIni;
            if (_iniQuickSaveButton != null) _iniQuickSaveButton.IsEnabled = hasIni;
            if (_iniImportButton != null) _iniImportButton.IsEnabled = hasGame;
            if (_iniExportButton != null) _iniExportButton.IsEnabled = hasGame && HasIniExportSource(game, _iniSelectedProfile);
            var asiIni = activeAsiIni;
            if (_iniAsiExportButton != null) {
                _iniAsiExportButton.ToolTip = L("完整导出 dlssnr-amd.ini（ASI NR 配置），与 OptiScaler.ini 无关", "Export complete dlssnr-amd.ini (ASI NR configuration), independent of OptiScaler.ini");
                _iniAsiExportButton.IsEnabled = hasGame && asiIni != null && File.Exists(asiIni);
            }
            if (_iniAsiImportButton != null) {
                _iniAsiImportButton.ToolTip = L("保存完整的 dlssnr-amd.ini 配置；点击“应用”时备份并替换游戏 INI。", "Save a complete dlssnr-amd.ini profile; Apply backs up and replaces the game INI.");
                _iniAsiImportButton.IsEnabled = hasGame;
            }
            if (_iniCfExportButton != null) {
                _iniCfExportButton.ToolTip = L("完整导出 CameraFilters.ini（滤镜配置），包含 HDR / Bloom / 景深等全部参数", "Export complete CameraFilters.ini (filter configuration), including HDR / Bloom / DoF and all settings");
            }
            if (_iniCfImportButton != null) {
                _iniCfImportButton.ToolTip = L("保存完整的 CameraFilters.ini 配置；点击“应用”时备份并写入游戏目录。", "Save a complete CameraFilters.ini profile; Apply backs up and writes the game INI.");
            }
            if (_iniRenameButton != null) _iniRenameButton.IsEnabled = selected;
            if (_iniDeleteButton != null) _iniDeleteButton.IsEnabled = selected;
            if (_iniApplyButton != null) _iniApplyButton.IsEnabled = hasIni;
            if (_iniFolderButton != null) _iniFolderButton.IsEnabled = available;
            // Single source of truth: the game-available gate AND the OptiPatcher pin are decided
            // together, so a profile-actions refresh can never re-enable a toggle the installer
            // would force back on.
            RefreshUnlockerPlugin();
            RefreshAsiProfiles();
            RefreshCfProfiles();
        }

        bool IniBusy() { return _writeBusy || (_session != null && (_presentationBusy || !_session.CanKill)) || _folderScan != null; }
        IniGameIdentity CaptureIniGame()
        {
            var game = _selectedGame;
            if (game == null) return null;
            try
            {
                var directory = string.IsNullOrWhiteSpace(game.Exe) ? game.RootDirectory : Path.GetDirectoryName(game.Exe);
                if (string.IsNullOrWhiteSpace(directory)) return null;
                directory = Path.GetFullPath(directory);
                var key = string.IsNullOrEmpty(game.Id) ? "path:" + Path.GetFullPath(EntryLocation(game)).ToLowerInvariant() : game.Id;
                return new IniGameIdentity { Key = key, Directory = directory, Name = game.DisplayName ?? L("游戏", "Game"), Generation = _iniSelectionGeneration };
            }
            catch { return null; }
        }
        bool CanUseIniGame(IniGameIdentity captured)
        {
            if (IniBusy()) { SetIniStatus("busy", ""); return false; }
            var current = CaptureIniGame();
            if (_iniProfiles == null) { SetIniStatus("metadata", ""); return false; }
            if (captured == null || current == null) { SetIniStatus("game", ""); return false; }
            if (captured.Generation != current.Generation || !string.Equals(captured.Key, current.Key, StringComparison.OrdinalIgnoreCase) || !SamePath(captured.Directory, current.Directory))
            { SetIniStatus("changed", ""); return false; }
            return true;
        }
        string FindIniName(string name)
        {
            foreach (var item in _iniProfileNames) if (string.Equals(item, name, StringComparison.OrdinalIgnoreCase)) return item;
            return "";
        }
        void PopulateIniProfiles()
        {
            if (_iniProfileCombo == null) return;
            _iniUpdating = true;
            try
            {
                var query = _iniSearchBox == null ? "" : _iniSearchBox.Text.Trim();
                _iniProfileCombo.Items.Clear();
                var current = new ComboBoxItem { Content = L("当前游戏 OptiScaler.ini", "Current game OptiScaler.ini"), ToolTip = L("仅插件设置", "Plugin setting only"), Tag = "" };
                _iniProfileCombo.Items.Add(current);
                ComboBoxItem chosen = string.IsNullOrEmpty(_iniSelectedProfile) ? current : null;
                foreach (var name in _iniProfileNames)
                {
                    var isSelected = string.Equals(name, _iniSelectedProfile, StringComparison.OrdinalIgnoreCase);
                    // Keep the active selection visible while filtering; Apply must never have a hidden target.
                    if (!isSelected && query.Length > 0 && name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var item = new ComboBoxItem { Content = name, Tag = name };
                    _iniProfileCombo.Items.Add(item);
                    if (isSelected) chosen = item;
                }
                _iniProfileCombo.SelectedItem = chosen ?? current;
            }
            finally { _iniUpdating = false; }
        }
        void IniSelectionChanged()
        {
            if (_iniUpdating || _iniProfileCombo == null) return;
            var game = CaptureIniGame();
            var selected = _iniProfileCombo.SelectedItem as ComboBoxItem;
            if (selected == null) return;
            if (!CanUseIniGame(game)) { PopulateIniProfiles(); return; }
            try
            {
                var name = selected.Tag as string ?? "";
                _iniProfiles.SetSelection(game.Key, name);
                _iniSelectedProfile = name;
                SetIniStatus("pending", "");
            }
            catch (Exception ex) { PopulateIniProfiles(); IniFailure(ex); }
            RefreshProfileActions();
        }
        string PromptIniName(string title, string initial)
        {
            var dialog = DialogTheme.Create(_window, title, 450);
            var panel = new StackPanel { Margin = new Thickness(22) };
            panel.Children.Add(new TextBlock { Text = L("配置名称", "Profile name"), Margin = new Thickness(0, 0, 0, 8) });
            var name = new TextBox { Text = initial, MaxLength = 80 };
            panel.Children.Add(name);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var cancel = new Button { Content = L("取消", "Cancel"), IsCancel = true, MinWidth = 85, Margin = new Thickness(4) };
            var accept = new Button { Content = L("确定", "OK"), IsDefault = true, MinWidth = 85, Margin = new Thickness(4) };
            accept.Click += delegate { if (!string.IsNullOrWhiteSpace(name.Text)) dialog.DialogResult = true; };
            DialogTheme.Primary(dialog, accept);
            buttons.Children.Add(cancel); buttons.Children.Add(accept); panel.Children.Add(buttons);
            DialogTheme.SetContent(dialog, panel);
            dialog.Loaded += delegate { name.Focus(); name.SelectAll(); };
            return dialog.ShowDialog() == true ? name.Text : null;
        }
        void PromptSaveIniProfile()
        {
            var game = CaptureIniGame();
            if (!CanUseIniGame(game)) return;
            var name = PromptIniName(L("保存方案", "Save profile"), game.Name + L(" 保存配置", " profile"));
            if (name != null) SaveIniProfileCore(game, name);
        }
        void AlignProfilePopup(Popup popup)
        {
            popup.CustomPopupPlacementCallback = delegate(Size popupSize, Size targetSize, Point offset) {
                var root = (FrameworkElement)_window.Content;
                var position = popup.PlacementTarget.TranslatePoint(new Point(), root);
                var y = position.Y + targetSize.Height + popupSize.Height + 4 <= root.ActualHeight ? targetSize.Height + 4 : -popupSize.Height - 4;
                return new[] { new CustomPopupPlacement(new Point(targetSize.Width - popupSize.Width, y), PopupPrimaryAxis.Vertical) };
            };
        }
        void InitAsiProfiles()
        {
            try { _asiProfiles = new IniProfiles(_settingsDir, "dlssnr-amd.ini"); }
            catch (Exception ex) { IniFailure(ex); }
            _presetLibraryButton = _window.FindName("PresetLibraryButton") as Button;
            if (_presetLibraryButton != null) _presetLibraryButton.Click += delegate { OpenPresetLibraryDialog(); };
            _asiProfileCombo = (ComboBox)_window.FindName("AsiProfileCombo");
            _asiProfileCombo.SelectionChanged += delegate {
                if (_asiUpdating) return;
                var game = CaptureIniGame();
                var item = _asiProfileCombo.SelectedItem as ComboBoxItem;
                if (item == null || !CanUseAsiProfileGame(game)) return;
                try {
                    var tag = (string)item.Tag ?? "";
                    _asiProfiles.SetSelection(game.Key, tag);
                    _asiSelectedProfile = tag;
                    SetIniStatus("pending", "");
                } catch (Exception ex) { IniFailure(ex); }
                RefreshAsiProfiles();
            };
            var popup = (Popup)_window.FindName("AsiProfileMorePopup");
            AlignProfilePopup(popup);
            ((Button)_window.FindName("AsiProfileMoreButton")).Click += delegate { popup.IsOpen = !popup.IsOpen; };
            ((StackPanel)_window.FindName("AsiProfileOverflowActions")).AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate { popup.IsOpen = false; }));
            ((Button)_window.FindName("AsiProfileApplyButton")).Click += delegate { AsiProfileAction("apply"); };
            ((Button)_window.FindName("AsiProfileSaveButton")).Click += delegate { AsiProfileAction("save"); };
            _iniAsiImportButton.Click += delegate { AsiProfileAction("import"); };
            _iniAsiExportButton.Click += delegate { AsiProfileAction("export"); };
            ((Button)_window.FindName("AsiProfileRenameButton")).Click += delegate { AsiProfileAction("rename"); };
            ((Button)_window.FindName("AsiProfileDeleteButton")).Click += delegate { AsiProfileAction("delete"); };
            ((Button)_window.FindName("AsiProfileQuickSaveButton")).Click += delegate { AsiProfileAction("quick-save"); };
            ((Button)_window.FindName("AsiProfileFolderButton")).Click += delegate { AsiProfileAction("folder"); };
        }
        bool CanUseAsiProfileGame(IniGameIdentity game)
        {
            if (IniBusy()) { SetIniStatus("busy", ""); return false; }
            if (_asiProfiles == null) { SetIniStatus("metadata", ""); return false; }
            var current = CaptureIniGame();
            if (game == null || current == null) { SetIniStatus("game", ""); return false; }
            if (game.Generation != current.Generation || game.Key != current.Key || !SamePath(game.Directory, current.Directory))
            { SetIniStatus("changed", ""); return false; }
            return true;
        }
        string ActiveAsiProfilePath(IniGameIdentity game)
        {
            return game == null ? null : DlssnrLocalData.ResolveActiveDlssnrIni(game.Directory, _selectedGame == null ? null : _selectedGame.Exe);
        }
        void UpdatePresetLibraryButtonLabel(bool available)
        {
            if (_mochiShareCodeButton != null)
            {
                _mochiShareCodeButton.Content = SparkleLabel(L("推荐预设", "Curated"));
                _mochiShareCodeButton.ToolTip = L(
                    "按游戏分类浏览并一键应用推荐预设（Al菲比 调校，保留原有快捷键与语言）",
                    "Browse and apply curated presets by game category (tuned by Al菲比; preserves hotkeys and language)");
                _mochiShareCodeButton.IsEnabled = available;
            }
            if (_presetLibraryButton == null) return;
            bool zh = L("zh", "en") == "zh";
            var presets = BuiltInAsiPresets.GetAll();
            var total = presets.Count(p => p.TierZh == null) + (presets.Any(p => p.TierZh != null) ? 1 : 0);
            var matchedCat = BuiltInAsiPresets.FindCategory(BuiltInAsiPresets.DetectCategory(_selectedGame));
            if (matchedCat != null && matchedCat.Id != "all" && matchedCat.Id != "universal")
            {
                var catZh = matchedCat.LabelZh ?? "";
                var sep = catZh.Length > 0 && catZh[catZh.Length - 1] < 128 ? " " : "";
                _presetLibraryButton.Content = zh
                    ? "推荐预设 (" + total + " · 含" + catZh + sep + "特调)…"
                    : "Curated Presets (" + total + " · " + matchedCat.LabelEn + ")…";
            }
            else
            {
                _presetLibraryButton.Content = zh
                    ? "推荐预设 (" + total + ")…"
                    : "Curated Presets (" + total + ")…";
            }
            _presetLibraryButton.ToolTip = L(
                "按游戏分类浏览并一键应用推荐预设（Al菲比 调校，保留原有快捷键与语言）",
                "Browse and apply curated presets by game category (tuned by Al菲比; preserves hotkeys and language)");
            _presetLibraryButton.IsEnabled = available;
        }
        void RefreshAsiProfiles()
        {
            if (_asiProfileCombo == null) return;
            var game = CaptureIniGame();
            var available = _asiProfiles != null && !IniBusy();
            var path = ActiveAsiProfilePath(game);
            var hasIni = available && path != null && File.Exists(path);
            UpdatePresetLibraryButtonLabel(!IniBusy());
            _asiUpdating = true;
            try {
                _asiProfileCombo.Items.Clear();
                var current = new ComboBoxItem { Content = L("当前游戏 dlssnr-amd.ini", "Current game dlssnr-amd.ini"), Tag = "" };
                _asiProfileCombo.Items.Add(current);
                _asiProfileCombo.SelectedItem = current;
                foreach (var name in _asiProfiles == null ? new string[0] : _asiProfiles.List()) {
                    var item = new ComboBoxItem { Content = name, Tag = name };
                    _asiProfileCombo.Items.Add(item);
                    if (name == _asiSelectedProfile) _asiProfileCombo.SelectedItem = item;
                }
            } catch (Exception ex) { IniFailure(ex); }
            finally { _asiUpdating = false; }
            _asiProfileCombo.IsEnabled = hasIni;
            foreach (var name in new[] { "AsiProfileApplyButton", "AsiProfileSaveButton", "AsiProfileQuickSaveButton", "IniAsiImportButton", "IniAsiExportButton" })
                ((Button)_window.FindName(name)).IsEnabled = hasIni;
            foreach (var name in new[] { "AsiProfileRenameButton", "AsiProfileDeleteButton" })
                ((Button)_window.FindName(name)).IsEnabled = hasIni && !string.IsNullOrEmpty(_asiSelectedProfile) && !BuiltInAsiPresets.IsBuiltInTag(_asiSelectedProfile);
            ((Button)_window.FindName("AsiProfileFolderButton")).IsEnabled = available;
        }
        void InitCfProfiles()
        {
            try { _cfProfiles = new IniProfiles(_settingsDir, "CameraFilters.ini"); }
            catch (Exception ex) { IniFailure(ex); }
            _cfProfileCombo = (ComboBox)_window.FindName("CfProfileCombo");
            _cfProfileCombo.SelectionChanged += delegate {
                if (_cfUpdating) return;
                var game = CaptureIniGame();
                var item = _cfProfileCombo.SelectedItem as ComboBoxItem;
                if (item == null || !CanUseCfProfileGame(game)) return;
                try {
                    var tag = (string)item.Tag ?? "";
                    _cfProfiles.SetSelection(game.Key, tag);
                    _cfSelectedProfile = tag;
                    SetIniStatus("pending", "");
                } catch (Exception ex) { IniFailure(ex); }
                RefreshCfProfiles();
            };
            var popup = (Popup)_window.FindName("CfProfileMorePopup");
            AlignProfilePopup(popup);
            ((Button)_window.FindName("CfProfileMoreButton")).Click += delegate { popup.IsOpen = !popup.IsOpen; };
            ((StackPanel)_window.FindName("CfProfileOverflowActions")).AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate { popup.IsOpen = false; }));
            ((Button)_window.FindName("CfProfileApplyButton")).Click += delegate { CfProfileAction("apply"); };
            ((Button)_window.FindName("CfProfileSaveButton")).Click += delegate { CfProfileAction("save"); };
            _iniCfImportButton.Click += delegate { CfProfileAction("import"); };
            _iniCfExportButton.Click += delegate { CfProfileAction("export"); };
            ((Button)_window.FindName("CfProfileRenameButton")).Click += delegate { CfProfileAction("rename"); };
            ((Button)_window.FindName("CfProfileDeleteButton")).Click += delegate { CfProfileAction("delete"); };
            ((Button)_window.FindName("CfProfileQuickSaveButton")).Click += delegate { CfProfileAction("quick-save"); };
            ((Button)_window.FindName("CfProfileFolderButton")).Click += delegate { CfProfileAction("folder"); };
        }
        bool CanUseCfProfileGame(IniGameIdentity game)
        {
            if (IniBusy()) { SetIniStatus("busy", ""); return false; }
            if (_cfProfiles == null) { SetIniStatus("metadata", ""); return false; }
            var current = CaptureIniGame();
            if (game == null || current == null) { SetIniStatus("game", ""); return false; }
            if (game.Generation != current.Generation || !string.Equals(game.Key, current.Key, StringComparison.OrdinalIgnoreCase) || !SamePath(game.Directory, current.Directory))
            { SetIniStatus("changed", ""); return false; }
            return true;
        }
        string ActiveCfProfilePath(IniGameIdentity game)
        {
            return game == null ? null : Path.Combine(game.Directory, "CameraFilters.ini");
        }
        void RefreshCfProfiles()
        {
            if (_cfProfileCombo == null) return;
            var game = CaptureIniGame();
            var available = _cfProfiles != null && !IniBusy();
            var hasGame = available && game != null;
            var path = ActiveCfProfilePath(game);
            var hasIni = hasGame && path != null && File.Exists(path);
            var hasSelected = false;
            _cfUpdating = true;
            try {
                _cfProfileCombo.Items.Clear();
                var current = new ComboBoxItem { Content = L("当前游戏 CameraFilters.ini", "Current game CameraFilters.ini"), Tag = "" };
                _cfProfileCombo.Items.Add(current);
                _cfProfileCombo.SelectedItem = current;
                foreach (var name in _cfProfiles == null ? new string[0] : _cfProfiles.List()) {
                    var item = new ComboBoxItem { Content = name, Tag = name };
                    _cfProfileCombo.Items.Add(item);
                    if (string.Equals(name, _cfSelectedProfile, StringComparison.OrdinalIgnoreCase)) {
                        _cfProfileCombo.SelectedItem = item;
                        _cfSelectedProfile = name;
                        hasSelected = true;
                    }
                }
                if (!hasSelected) _cfSelectedProfile = "";
            } catch (Exception ex) { IniFailure(ex); }
            finally { _cfUpdating = false; }
            hasSelected = hasGame && !string.IsNullOrEmpty(_cfSelectedProfile);
            _cfProfileCombo.IsEnabled = hasGame;
            ((Button)_window.FindName("IniCfImportButton")).IsEnabled = hasGame;
            ((Button)_window.FindName("IniCfExportButton")).IsEnabled = hasGame && (hasIni || hasSelected);
            ((Button)_window.FindName("CfProfileApplyButton")).IsEnabled = hasGame && (hasIni || hasSelected);
            ((Button)_window.FindName("CfProfileSaveButton")).IsEnabled = hasIni;
            ((Button)_window.FindName("CfProfileQuickSaveButton")).IsEnabled = hasIni;
            ((Button)_window.FindName("CfProfileRenameButton")).IsEnabled = hasSelected;
            ((Button)_window.FindName("CfProfileDeleteButton")).IsEnabled = hasSelected;
            ((Button)_window.FindName("CfProfileFolderButton")).IsEnabled = available;
        }
        void CfProfileAction(string operation)
        {
            var game = CaptureIniGame();
            if (!CanUseCfProfileGame(game)) return;
            var source = _cfSelectedProfile;
            string value = "";
            if (operation == "save" || operation == "rename") {
                value = PromptIniName(operation == "save" ? L("保存 CameraFilters.ini 配置", "Save CameraFilters.ini profile") : L("重命名配置", "Rename profile"),
                    operation == "save" ? game.Name + L(" 滤镜配置", " filter profile") : source);
                if (value == null) return;
            } else if (operation == "import") {
                var picker = new OpenFileDialog { Title = L("导入 CameraFilters.ini 配置", "Import CameraFilters.ini profile"), Filter = "INI (*.ini)|*.ini", CheckFileExists = true, RestoreDirectory = true };
                if (picker.ShowDialog(_window) != true) return;
                source = picker.FileName;
                if (!ConfirmIniImportFile(source, "camerafilters")) return;
                value = Path.GetFileNameWithoutExtension(source);
            } else if (operation == "export") {
                var picker = new SaveFileDialog { FileName = "CameraFilters.ini", Filter = "INI (*.ini)|*.ini", OverwritePrompt = true, RestoreDirectory = true };
                if (picker.ShowDialog(_window) != true) return;
                value = picker.FileName;
            } else if (operation == "delete" && DialogTheme.Show(_window,
                L("删除已保存方案？游戏 INI 不会改变。", "Delete this saved profile? The game INI will not change."), L("删除配置", "Delete profile"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            RunCfProfileAction(game, operation, value, source);
        }
        bool RunCfProfileAction(IniGameIdentity game, string operation, string value, string source)
        {
            if (!CanUseCfProfileGame(game)) return false;
            bool locked = false, busy = false;
            try {
                if (operation == "folder") {
                    Directory.CreateDirectory(_cfProfiles.RootDirectory);
                    Process.Start(new ProcessStartInfo { FileName = _cfProfiles.RootDirectory, UseShellExecute = true });
                    return true;
                }
                var target = ActiveCfProfilePath(game);
                var status = "";
                switch (operation) {
                    case "save": case "quick-save":
                        if (target == null || !File.Exists(target)) { SetIniStatus("nocf", ""); return false; }
                        _cfSelectedProfile = _cfProfiles.Save(target, operation == "save" ? value : game.Name + L(" 滤镜配置", " filter profile"));
                        status = "saved"; break;
                    case "import":
                        _cfSelectedProfile = _cfProfiles.Import(source, value);
                        status = "imported"; break;
                    case "rename":
                        _cfProfiles.Rename(source, value);
                        _cfSelectedProfile = _cfProfiles.GetSelection(game.Key);
                        status = "renamed"; break;
                    case "delete":
                        _cfProfiles.Delete(source);
                        _cfSelectedProfile = "";
                        status = "deleted"; break;
                    case "export":
                        if (string.IsNullOrEmpty(source)) {
                            if (target == null || !File.Exists(target)) { SetIniStatus("nocf", ""); return false; }
                            File.WriteAllBytes(value, File.ReadAllBytes(target));
                        } else {
                            _cfProfiles.Export(source, value);
                        }
                        SetIniStatus("cf-exported", Path.GetFileName(value));
                        return true;
                    case "apply":
                        locked = TryLockTarget(game.Directory);
                        if (!locked) { SetIniStatus("locked", ""); return false; }
                        SetBusy(true, "cf-profile"); busy = true; RefreshProfileActions();
                        var backup = _cfProfiles.Apply(game.Directory, source);
                        if (string.IsNullOrEmpty(backup)) SetIniStatus("cf-applied-new", "");
                        else SetIniStatus("cf-applied", Path.GetFileName(backup));
                        return true;
                    default: return false;
                }
                _cfProfiles.SetSelection(game.Key, _cfSelectedProfile);
                SetIniStatus(status, _cfSelectedProfile);
                return true;
            } catch (Exception ex) {
                var error = ex as IniProfileException;
                if (error != null && error.Code == "invalid") SetIniStatus("invalidcf", "");
                else IniFailure(ex);
                return false;
            }
            finally {
                if (locked) ReleaseLock();
                if (busy) { SetBusy(false, ""); UpdatePrimaryButtonState(); }
                RefreshProfileActions();
            }
        }
        bool SaveCfProfile(string name) { return RunCfProfileAction(CaptureIniGame(), "save", name, ""); }
        bool ApplyCfProfile() { return RunCfProfileAction(CaptureIniGame(), "apply", "", _cfSelectedProfile); }
        void OpenPresetLibraryDialog()
        {
            var dialog = BuildPresetLibraryDialog();
            if (dialog != null) dialog.ShowDialog();
        }
        Window BuildPresetLibraryDialog()
        {
            if (IniBusy()) { SetIniStatus("busy", ""); return null; }
            bool zh = L("zh", "en") == "zh";
            var game = CaptureIniGame();
            var targetPath = ActiveAsiProfilePath(game);
            var hasIni = game != null && targetPath != null && File.Exists(targetPath);
            var matchedCategory = BuiltInAsiPresets.DetectCategory(_selectedGame);
            var activeCategory = string.IsNullOrEmpty(matchedCategory) ? "all" : matchedCategory;

            var allPresets = BuiltInAsiPresets.GetAll();
            var universalVariants = allPresets.Where(p => p.TierZh != null).ToArray();
            var tiers = universalVariants.GroupBy(p => zh ? p.TierZh : p.TierEn).ToArray();
            var universalCard = tiers.Length == 0 ? null : tiers[0].First();
            var universalSearchBlob = string.Join(" ", universalVariants.SelectMany(v => new[] {
                v.TierZh, v.TierEn, v.TitleZh, v.TitleEn,
                v.BadgeZh, v.BadgeEn, v.ModelTagZh, v.ModelTagEn,
                v.Author, v.TipsZh, v.TipsEn
            }).Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
            var nonTier = allPresets.Where(p => p.TierZh == null);
            var presets = universalCard != null
                ? new[] { universalCard }.Concat(nonTier).ToArray()
                : nonTier.ToArray();
            var universalTitle = L("通用参数", "Universal Parameters");
            var universalNotice = L(
                "预设参数为热心社区作者提供，仅作快速上手参考，因各游戏画面差异较大，不代表画质水准",
                "Community-contributed presets are for quick-start reference only. Visual results vary across games and do not represent final image quality.");
            if (presets.Length == 0) return null;

            BuiltInAsiPreset selectedCard = presets[0];
            for (var i = 0; i < presets.Length; i++)
            {
                if (activeCategory == "all" || string.Equals(presets[i].Category, activeCategory, StringComparison.OrdinalIgnoreCase))
                {
                    selectedCard = presets[i];
                    break;
                }
            }

            var dialog = DialogTheme.Create(_window, L("推荐预设", "Curated Presets"), 760);
            var root = new StackPanel { Margin = new Thickness(20) };

            root.Children.Add(new TextBlock {
                Text = L(
                    "收录 " + presets.Length + " 个 Al菲比 调校预设条目；可随时按顶部分类自由切换。",
                    presets.Length + " curated preset entries by Al菲比. Switch categories freely at any time."),
                FontSize = 11.5,
                Foreground = TryFindResourceString("ThemeMuted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });

            var filterBar = PresetBrowserChrome.CreateFilterBar(
                TryFindResourceString,
                L("搜索游戏、预设名或标签…", "Search game, preset, or tag…"),
                L("选择预设分类或游戏", "Select preset category or game"),
                L("搜索推荐预设", "Search curated presets"));
            root.Children.Add(filterBar.Root);

            var split = new Grid { Height = 390 };
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(255) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var listPanel = new StackPanel();
            var listScroll = new ScrollViewer {
                Content = listPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var listBorder = new Border {
                Background = TryFindResourceString("ThemeLayer"),
                BorderBrush = TryFindResourceString("ThemeBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6),
                Child = listScroll
            };
            Grid.SetColumn(listBorder, 0);
            split.Children.Add(listBorder);

            var detailPanel = new StackPanel();
            var chooserPanel = new StackPanel();
            var detailContent = new StackPanel();
            detailContent.Children.Add(chooserPanel);
            detailContent.Children.Add(detailPanel);
            var detailScroll = new ScrollViewer {
                Content = detailContent,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var detailBorder = new Border {
                Background = TryFindResourceString("ThemeCardBg"),
                BorderBrush = TryFindResourceString("ThemeBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14),
                Child = detailScroll
            };
            Grid.SetColumn(detailBorder, 2);
            split.Children.Add(detailBorder);
            root.Children.Add(split);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var exportBtn = new Button { Name = "PresetLibraryExport", Content = L("导出为 INI…", "Export INI…"), MinWidth = 100, Margin = new Thickness(4) };
            var closeBtn = new Button { Content = L("关闭", "Close"), IsCancel = true, MinWidth = 85, Margin = new Thickness(4) };
            var applyBtn = new Button { Name = "PresetLibraryApply", Content = L("应用到当前游戏", "Apply to game"), MinWidth = 120, Margin = new Thickness(4), IsEnabled = hasIni };
            DialogTheme.Primary(dialog, applyBtn);
            buttons.Children.Add(exportBtn);
            buttons.Children.Add(closeBtn);
            buttons.Children.Add(applyBtn);

            Action renderDetail = null;
            Action renderList = null;
            Action renderCategories = null;
            BuiltInAsiPreset selectedVariant = null;
            BuiltInAsiPreset renderedDetailCard = null;
            Func<BuiltInAsiPreset> selectedPayload = () => selectedCard == universalCard ? selectedVariant : selectedCard;

            Action renderPresetDetail = delegate {
                detailPanel.Children.Clear();
                var selectedPreset = selectedPayload();
                exportBtn.Content = (selectedPreset != null && selectedPreset.HasCameraFilters)
                    ? L("导出预设包 (.zip)…", "Export ZIP…")
                    : L("导出为 INI…", "Export INI…");
                exportBtn.IsEnabled = selectedPreset != null;
                applyBtn.IsEnabled = hasIni && selectedPreset != null;
                if (selectedPreset == null) return;
                var notice = zh ? selectedPreset.GameNoticeZh : selectedPreset.GameNoticeEn;
                var duplicateUniversalNotice = selectedCard == universalCard && !string.IsNullOrEmpty(notice) &&
                    string.Equals(notice.Trim(), universalNotice.Trim(), StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(notice) && !duplicateUniversalNotice)
                {
                    var noticeBorder = new Border {
                        Background = TryFindResourceString("ThemeWarningBg"),
                        BorderBrush = TryFindResourceString("ThemeWarning"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 8, 10, 8),
                        Margin = new Thickness(0, 0, 0, 10)
                    };
                    noticeBorder.Child = new TextBlock {
                        Text = "⚠ " + notice,
                        Foreground = TryFindResourceString("ThemeWarning"),
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap
                    };
                    detailPanel.Children.Add(noticeBorder);
                }

                var titleRow = new WrapPanel { Orientation = Orientation.Horizontal };
                titleRow.Children.Add(new TextBlock {
                    Text = zh ? selectedPreset.TitleZh : selectedPreset.TitleEn,
                    FontSize = 15,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = TryFindResourceString("ThemeInk"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 8, 0)
                });
                if (selectedPreset.HasCameraFilters)
                {
                    var cfBadgeBg = new SolidColorBrush(LauncherTheme.IsDark ? Color.FromArgb(0x28, 0x60, 0xA5, 0xFA) : Color.FromArgb(0x1C, 0x25, 0x63, 0xEB)); cfBadgeBg.Freeze();
                    var cfBadgeBorder = new SolidColorBrush(LauncherTheme.IsDark ? Color.FromArgb(0x70, 0x60, 0xA5, 0xFA) : Color.FromArgb(0x66, 0x25, 0x63, 0xEB)); cfBadgeBorder.Freeze();
                    var cfBadgeFg = new SolidColorBrush(LauncherTheme.IsDark ? Color.FromRgb(0x60, 0xA5, 0xFA) : Color.FromRgb(0x25, 0x63, 0xEB)); cfBadgeFg.Freeze();
                    titleRow.Children.Add(new Border {
                        Background = cfBadgeBg,
                        BorderBrush = cfBadgeBorder,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(6, 1, 6, 1),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = L("+ 滤镜", "+ CameraFilters"), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = cfBadgeFg }
                    });
                }
                detailPanel.Children.Add(titleRow);

                if (selectedPreset.HasCameraFilters && game != null &&
                    !File.Exists(Path.Combine(game.Directory, "OptiScaler", "plugins", "CameraFilters.asi")))
                {
                    var cfWarnBorder = new Border {
                        Background = TryFindResourceString("ThemeLayer"),
                        BorderBrush = new SolidColorBrush(LauncherTheme.IsDark ? Color.FromArgb(0x70, 0x60, 0xA5, 0xFA) : Color.FromArgb(0x66, 0x25, 0x63, 0xEB)),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 7, 10, 7),
                        Margin = new Thickness(0, 6, 0, 6)
                    };
                    cfWarnBorder.Child = new TextBlock {
                        Text = L("此预设配合 CameraFilters 滤镜插件调校；当前游戏尚未安装滤镜插件，应用后会先写入 CameraFilters.ini，请在主界面勾选 CameraFilters 并重新安装后生效。",
                                 "This preset is tuned with CameraFilters. The plugin is not installed in this game yet; applying will write CameraFilters.ini now, and you can enable CameraFilters and reinstall on the main page for full effect."),
                        Foreground = TryFindResourceString("ThemeInk"),
                        FontSize = 11.5,
                        TextWrapping = TextWrapping.Wrap
                    };
                    detailPanel.Children.Add(cfWarnBorder);
                }

                var summaryText = FormatPresetMeta(selectedPreset, null, zh);
                try {
                    var decoded = MochizukiShareCode.Decode(selectedPreset.GetShareCode());
                    summaryText = FormatPresetMeta(selectedPreset, decoded, zh);
                    if (game != null)
                    {
                        var missingWarning = MissingModelWarning(game.Directory, decoded).TrimStart('\r', '\n');
                        if (!string.IsNullOrEmpty(missingWarning))
                        {
                            detailPanel.Children.Add(new TextBlock {
                                Text = summaryText,
                                FontSize = 11.5,
                                Foreground = TryFindResourceString("ThemeMuted"),
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(0, 3, 0, 8)
                            });
                            summaryText = null;
                            detailPanel.Children.Add(new TextBlock {
                                Text = missingWarning,
                                FontSize = 12,
                                Foreground = TryFindResourceString("ThemeWarning"),
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(0, 0, 0, 10)
                            });
                        }
                    }
                } catch { }
                if (summaryText != null)
                {
                    detailPanel.Children.Add(new TextBlock {
                        Text = summaryText,
                        FontSize = 11.5,
                        Foreground = TryFindResourceString("ThemeMuted"),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 3, 0, 10)
                    });
                }

                var tips = zh ? selectedPreset.TipsZh : selectedPreset.TipsEn;
                if (!string.IsNullOrEmpty(tips))
                {
                    var tipsBorder = new Border {
                        Background = TryFindResourceString("ThemeLayer"),
                        BorderBrush = TryFindResourceString("ThemeBorder"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(11, 9, 11, 9),
                        Margin = new Thickness(0, 0, 0, 10)
                    };
                    tipsBorder.Child = new TextBlock {
                        Text = tips,
                        FontSize = 12,
                        LineHeight = 19,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = TryFindResourceString("ThemeInk")
                    };
                    detailPanel.Children.Add(tipsBorder);
                }

                if (!hasIni)
                {
                    var exportLabel = selectedPreset.HasCameraFilters
                        ? L("导出预设包 (.zip)…", "Export ZIP…")
                        : L("导出为 INI…", "Export INI…");
                    detailPanel.Children.Add(new TextBlock {
                        Text = L("当前游戏尚未生成 dlssnr-amd.ini，请先安装 Mochizuki NR 后再应用；您也可以直接点击下方「" + exportLabel + "」。",
                                 "This game does not have dlssnr-amd.ini yet. Install Mochizuki NR first to apply, or click \"" + exportLabel + "\" below."),
                        FontSize = 11.5,
                        Foreground = TryFindResourceString("ThemeWarning"),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 6)
                    });
                }

                detailPanel.Children.Add(new TextBlock {
                    Text = L("应用后将保留你原有的快捷键与语言设置，并自动备份当前 dlssnr-amd.ini（重启游戏后生效）。",
                             "Your existing hotkeys and language settings are preserved, and the current dlssnr-amd.ini is backed up automatically (restart the game to take effect)."),
                    FontSize = 11.5,
                    Foreground = TryFindResourceString("ThemeMuted"),
                    TextWrapping = TextWrapping.Wrap
                });
            };

            renderDetail = delegate {
                if (selectedCard == universalCard && universalCard != null &&
                    renderedDetailCard == universalCard && chooserPanel.Children.Count > 0)
                {
                    renderPresetDetail();
                    return;
                }
                renderedDetailCard = selectedCard;
                chooserPanel.Children.Clear();
                selectedVariant = null;
                if (selectedCard == universalCard && universalCard != null)
                {
                    chooserPanel.Children.Add(new TextBlock {
                        Text = universalTitle, FontSize = 15, FontWeight = FontWeights.SemiBold,
                        Foreground = TryFindResourceString("ThemeInk")
                    });
                    chooserPanel.Children.Add(new TextBlock {
                        Name = "UniversalPresetNotice",
                        Text = universalNotice,
                        Foreground = TryFindResourceString("ThemeWarning"), TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 6, 0, 10)
                    });
                    var tierPicker = new ComboBox { Name = "UniversalPresetTier", Margin = new Thickness(0, 3, 0, 10) };
                    var effectPicker = new ComboBox {
                        Name = "UniversalPresetEffect", IsEnabled = false, Margin = new Thickness(0, 3, 0, 10)
                    };
                    var tierLabel = L("性能档位", "Performance tier");
                    var effectLabel = L("画面效果", "Visual Effect");
                    var chooseTierFirst = L("请先选择性能档位", "Choose a performance tier first");
                    var chooseEffect = L("请选择画面效果", "Choose a visual effect");
                    Func<string, string, string> formatTierLabel = delegate(string tZh, string tEn) {
                        if (zh)
                        {
                            if (tZh == "原生") return "原生（最高画质）";
                            if (tZh == "质量") return "质量（高画质）";
                            if (tZh == "平衡") return "平衡（画质与帧数均衡）";
                            if (tZh == "性能") return "性能（更高帧数）";
                            if (tZh == "超级性能") return "超级性能（最高帧数）";
                            return tZh;
                        }
                        if (tZh == "原生") return "Native (Highest quality)";
                        if (tZh == "质量") return "Quality (High quality)";
                        if (tZh == "平衡") return "Balanced (Quality & FPS balanced)";
                        if (tZh == "性能") return "Performance (Higher FPS)";
                        if (tZh == "超级性能") return "Ultra Performance (Highest FPS)";
                        return tEn;
                    };
                    System.Windows.Automation.AutomationProperties.SetName(tierPicker, tierLabel);
                    System.Windows.Automation.AutomationProperties.SetName(effectPicker, effectLabel);
                    chooserPanel.Children.Add(new TextBlock { Text = tierLabel, Foreground = TryFindResourceString("ThemeInk") });
                    chooserPanel.Children.Add(tierPicker);
                    chooserPanel.Children.Add(new TextBlock { Text = effectLabel, Foreground = TryFindResourceString("ThemeInk") });
                    chooserPanel.Children.Add(effectPicker);
                    tierPicker.Items.Add(L("请选择性能档位", "Choose a performance tier"));
                    foreach (var tier in tiers)
                    {
                        var sample = tier.First();
                        tierPicker.Items.Add(formatTierLabel(sample.TierZh, sample.TierEn));
                    }
                    tierPicker.SelectedIndex = 0;
                    effectPicker.Items.Add(new ComboBoxItem { Content = chooseTierFirst });
                    effectPicker.SelectedIndex = 0;
                    var updatingEffects = false;
                    effectPicker.SelectionChanged += delegate {
                        if (updatingEffects) return;
                        var item = effectPicker.SelectedItem as ComboBoxItem;
                        selectedVariant = item == null ? null : item.Tag as BuiltInAsiPreset;
                        renderPresetDetail();
                    };
                    tierPicker.SelectionChanged += delegate {
                        updatingEffects = true;
                        try
                        {
                            selectedVariant = null;
                            effectPicker.Items.Clear();
                            effectPicker.IsEnabled = tierPicker.SelectedIndex > 0;
                            if (effectPicker.IsEnabled)
                            {
                                effectPicker.Items.Add(new ComboBoxItem { Content = chooseEffect });
                                foreach (var variant in tiers[tierPicker.SelectedIndex - 1])
                                    effectPicker.Items.Add(new ComboBoxItem {
                                        Content = zh ? variant.TitleZh : variant.TitleEn, Tag = variant
                                    });
                            }
                            else
                            {
                                effectPicker.Items.Add(new ComboBoxItem { Content = chooseTierFirst });
                            }
                            effectPicker.SelectedIndex = 0;
                        }
                        finally { updatingEffects = false; }
                        renderPresetDetail();
                    };
                }
                renderPresetDetail();
            };

            var dark = LauncherTheme.IsDark;
            var goldBg = new SolidColorBrush(dark ? Color.FromRgb(0x2A, 0x26, 0x1D) : Color.FromRgb(0xFF, 0xFC, 0xF3)); goldBg.Freeze();
            var goldBgSel = new SolidColorBrush(dark ? Color.FromRgb(0x33, 0x2D, 0x20) : Color.FromRgb(0xFF, 0xFD, 0xF7)); goldBgSel.Freeze();
            var goldBorder = new SolidColorBrush(dark ? Color.FromRgb(0x73, 0x5D, 0x25) : Color.FromRgb(0xD8, 0xB4, 0x54)); goldBorder.Freeze();
            var goldBorderSel = new SolidColorBrush(dark ? Color.FromRgb(0xD6, 0xAA, 0x3A) : Color.FromRgb(0xC5, 0x95, 0x1A)); goldBorderSel.Freeze();
            var goldTagBg = new SolidColorBrush(dark ? Color.FromRgb(0x3E, 0x33, 0x1A) : Color.FromRgb(0xFB, 0xF2, 0xD4)); goldTagBg.Freeze();
            var goldTagBorder = new SolidColorBrush(dark ? Color.FromRgb(0x8F, 0x70, 0x26) : Color.FromRgb(0xDF, 0xC0, 0x63)); goldTagBorder.Freeze();
            var goldTagFg = new SolidColorBrush(dark ? Color.FromRgb(0xEC, 0xCB, 0x70) : Color.FromRgb(0x8A, 0x61, 0x00)); goldTagFg.Freeze();

            renderList = delegate {
                listPanel.Children.Clear();
                var query = filterBar.Query;
                var filtered = new List<BuiltInAsiPreset>();
                for (var i = 0; i < presets.Length; i++)
                {
                    var cand = presets[i];
                    if (activeCategory != "all" && !string.Equals(cand.Category, activeCategory, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var catInfo = BuiltInAsiPresets.FindCategory(cand.Category);
                    bool isUni = cand == universalCard;
                    if (!PresetBrowserChrome.MatchesQuery(query,
                        isUni ? universalTitle : cand.TitleZh,
                        isUni ? "Universal Parameters" : cand.TitleEn,
                        cand.TitleZh, cand.TitleEn,
                        catInfo != null ? catInfo.LabelZh : cand.Category,
                        catInfo != null ? catInfo.LabelEn : cand.Category,
                        cand.BadgeZh, cand.BadgeEn,
                        cand.ModelTagZh, cand.ModelTagEn,
                        cand.Author, cand.TipsZh, cand.TipsEn,
                        isUni ? ("通用 universal " + universalSearchBlob) : "",
                        cand.HasCameraFilters ? "CameraFilters CF 滤镜" : ""))
                        continue;
                    filtered.Add(cand);
                }
                if (filtered.Count == 0)
                {
                    selectedCard = null;
                    renderedDetailCard = null;
                    selectedVariant = null;
                    listPanel.Children.Add(new TextBlock {
                        Text = L("暂无匹配的推荐预设", "No matching curated presets"),
                        FontSize = 12,
                        Foreground = TryFindResourceString("ThemeMuted"),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(8, 24, 8, 0)
                    });
                    chooserPanel.Children.Clear();
                    detailPanel.Children.Clear();
                    exportBtn.Content = L("导出为 INI…", "Export INI…");
                    exportBtn.IsEnabled = false;
                    applyBtn.IsEnabled = false;
                    return;
                }
                if (selectedCard == null || !filtered.Contains(selectedCard))
                    selectedCard = filtered[0];

                foreach (var preset in filtered)
                {
                    var captured = preset;
                    var isSel = captured == selectedCard;
                    var isUniversal = captured == universalCard;
                    var itemContent = new StackPanel();
                    itemContent.Children.Add(new TextBlock {
                        Text = isUniversal ? universalTitle : zh ? captured.TitleZh : captured.TitleEn,
                        FontSize = 12.5,
                        FontWeight = isSel ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = TryFindResourceString("ThemeInk"),
                        TextWrapping = TextWrapping.Wrap
                    });
                    var meta = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
                    var modelLabel = zh ? captured.ModelTagZh : captured.ModelTagEn;
                    var sceneLabel = zh ? captured.BadgeZh : captured.BadgeEn;
                    if (!string.IsNullOrEmpty(modelLabel))
                    {
                        meta.Children.Add(new Border {
                            Background = TryFindResourceString("ThemeSubtle"),
                            BorderBrush = TryFindResourceString("ThemeBorder"),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(5, 1, 5, 1),
                            Margin = new Thickness(0, 0, 5, 0),
                            Child = new TextBlock { Text = modelLabel, FontSize = 10.5, Foreground = TryFindResourceString("ThemeMuted") }
                        });
                    }
                    if (!string.IsNullOrEmpty(sceneLabel))
                    {
                        meta.Children.Add(new Border {
                            Background = isUniversal ? (isSel ? goldTagBg : TryFindResourceString("ThemeSubtle")) : (isSel ? TryFindResourceString("ThemeAccentSoft") : TryFindResourceString("ThemeSubtle")),
                            BorderBrush = isUniversal ? (isSel ? goldTagBorder : TryFindResourceString("ThemeBorder")) : (isSel ? TryFindResourceString("ThemeAccentBorder") : TryFindResourceString("ThemeBorder")),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(5, 1, 5, 1),
                            Margin = new Thickness(0, 0, 5, 0),
                            Child = new TextBlock { Text = sceneLabel, FontSize = 10.5, Foreground = isUniversal ? (isSel ? goldTagFg : TryFindResourceString("ThemeMuted")) : (isSel ? TryFindResourceString("ThemeAccentText") : TryFindResourceString("ThemeMuted")) }
                        });
                    }
                    if (captured.HasCameraFilters)
                    {
                        var cfBg = new SolidColorBrush(dark ? Color.FromArgb(0x28, 0x60, 0xA5, 0xFA) : Color.FromArgb(0x1C, 0x25, 0x63, 0xEB)); cfBg.Freeze();
                        var cfBorder = new SolidColorBrush(dark ? Color.FromArgb(0x70, 0x60, 0xA5, 0xFA) : Color.FromArgb(0x66, 0x25, 0x63, 0xEB)); cfBorder.Freeze();
                        var cfFg = new SolidColorBrush(dark ? Color.FromRgb(0x60, 0xA5, 0xFA) : Color.FromRgb(0x25, 0x63, 0xEB)); cfFg.Freeze();
                        meta.Children.Add(new Border {
                            Background = cfBg,
                            BorderBrush = cfBorder,
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(5, 1, 5, 1),
                            Child = new TextBlock { Text = L("+ 滤镜", "+ CF"), FontSize = 10.5, Foreground = cfFg }
                        });
                    }
                    itemContent.Children.Add(meta);

                    var card = new Border {
                        Tag = captured.Id,
                        Background = isUniversal ? (isSel ? goldBgSel : goldBg) : (isSel ? TryFindResourceString("ThemeCardBg") : Brushes.Transparent),
                        BorderBrush = isUniversal ? (isSel ? goldBorderSel : goldBorder) : (isSel ? TryFindResourceString("ThemeAccent") : Brushes.Transparent),
                        BorderThickness = new Thickness(isUniversal && isSel ? 1.5 : 1),
                        CornerRadius = new CornerRadius(7),
                        Padding = isUniversal && isSel ? new Thickness(8.5, 6.5, 8.5, 6.5) : new Thickness(9, 7, 9, 7),
                        Margin = new Thickness(0, 0, 0, 4),
                        Cursor = System.Windows.Input.Cursors.Hand,
                        Child = itemContent
                    };
                    card.MouseLeftButtonUp += delegate {
                        if (selectedCard == captured) return;
                        selectedCard = captured;
                        renderList();
                        renderDetail();
                    };
                    listPanel.Children.Add(card);
                }
            };

            renderCategories = delegate {
                var catItems = new List<PresetBrowserCategory>();
                foreach (var cat in BuiltInAsiPresets.GetCategories())
                {
                    var count = 0;
                    for (var i = 0; i < presets.Length; i++)
                        if (cat.Id == "all" || string.Equals(presets[i].Category, cat.Id, StringComparison.OrdinalIgnoreCase))
                            count++;
                    bool isMatched = !string.IsNullOrEmpty(matchedCategory) && string.Equals(matchedCategory, cat.Id, StringComparison.OrdinalIgnoreCase);
                    bool isUniversalCat = string.Equals(cat.Id, "universal", StringComparison.OrdinalIgnoreCase);
                    catItems.Add(new PresetBrowserCategory {
                        Key = cat.Id,
                        Label = zh ? cat.LabelZh : cat.LabelEn,
                        Count = count,
                        IsCurrentGame = isMatched,
                        IsPinned = isUniversalCat,
                        UseSparkle = isUniversalCat
                    });
                }
                var ordered = PresetBrowserChrome.OrderCategories(catItems);
                filterBar.SetCategories(ordered, activeCategory, zh);
            };
            filterBar.Changed = delegate {
                activeCategory = filterBar.SelectedCategory;
                renderCategories();
                renderList();
                renderDetail();
            };

            exportBtn.Click += delegate {
                var selectedPreset = selectedPayload();
                if (selectedPreset == null) return;
                if (selectedPreset.HasCameraFilters)
                {
                    var zipPicker = new SaveFileDialog {
                        Title = L("导出推荐预设包 (.zip)", "Export curated preset bundle (.zip)"),
                        FileName = selectedPreset.Id + ".zip",
                        Filter = "ZIP (*.zip)|*.zip",
                        OverwritePrompt = true,
                        RestoreDirectory = true
                    };
                    if (zipPicker.ShowDialog(dialog) != true) return;
                    string tempZip = null;
                    try
                    {
                        var dest = zipPicker.FileName;
                        if (File.Exists(dest) && (File.GetAttributes(dest) & FileAttributes.ReparsePoint) != 0)
                            throw new IniProfileException("invalid");
                        if (Directory.Exists(dest))
                            throw new IniProfileException("invalid");
                        byte[] nrBytes = (hasIni && File.Exists(targetPath))
                            ? MochizukiShareCode.Apply(File.ReadAllBytes(targetPath), selectedPreset.GetShareCode())
                            : System.Text.Encoding.UTF8.GetBytes(selectedPreset.IniSource);
                        // Always export pure preset CameraFilters.ini (never merge local [Games] / paths / language).
                        byte[] cfBytes = BuiltInAsiPresets.MergeCameraFiltersIniBytes(null, selectedPreset.CameraFiltersIni);
                        tempZip = dest + ".stage-" + Guid.NewGuid().ToString("N");
                        using (var fs = new FileStream(tempZip, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        using (var archive = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create, false))
                        {
                            var nrEntry = archive.CreateEntry("dlssnr-amd.ini", System.IO.Compression.CompressionLevel.Optimal);
                            using (var es = nrEntry.Open()) { es.Write(nrBytes, 0, nrBytes.Length); }
                            var cfEntry = archive.CreateEntry("CameraFilters.ini", System.IO.Compression.CompressionLevel.Optimal);
                            using (var es = cfEntry.Open()) { es.Write(cfBytes, 0, cfBytes.Length); }
                            fs.Flush(true);
                        }
                        if (File.Exists(dest)) File.Replace(tempZip, dest, null);
                        else File.Move(tempZip, dest);
                        tempZip = null;
                        SetIniStatus("asi-exported", Path.GetFileName(dest));
                    }
                    catch (Exception ex) { IniFailure(ex); }
                    finally { if (tempZip != null && File.Exists(tempZip)) { try { File.Delete(tempZip); } catch { } } }
                    return;
                }
                var picker = new SaveFileDialog {
                    Title = L("导出内置预设为 dlssnr-amd.ini", "Export built-in preset as dlssnr-amd.ini"),
                    FileName = "dlssnr-amd.ini",
                    Filter = "INI (*.ini)|*.ini",
                    OverwritePrompt = true,
                    RestoreDirectory = true
                };
                if (picker.ShowDialog(dialog) != true) return;
                try
                {
                    if (File.Exists(picker.FileName) && (File.GetAttributes(picker.FileName) & FileAttributes.ReparsePoint) != 0)
                        throw new IniProfileException("invalid");
                    byte[] bytes;
                    if (hasIni && File.Exists(targetPath))
                        bytes = MochizukiShareCode.Apply(File.ReadAllBytes(targetPath), selectedPreset.GetShareCode());
                    else
                        bytes = System.Text.Encoding.UTF8.GetBytes(selectedPreset.IniSource);
                    File.WriteAllBytes(picker.FileName, bytes);
                    SetIniStatus("asi-exported", Path.GetFileName(picker.FileName));
                }
                catch (Exception ex) { IniFailure(ex); }
            };

            applyBtn.Click += delegate {
                var selectedPreset = selectedPayload();
                if (!hasIni || selectedPreset == null) return;
                if (RunAsiProfileAction(game, "apply", "", selectedPreset.Tag))
                    dialog.DialogResult = true;
            };

            renderCategories();
            renderList();
            renderDetail();
            DialogTheme.SetContent(dialog, root, buttons);
            return dialog;
        }
        static string FormatPresetMeta(BuiltInAsiPreset preset, MochizukiShareCode.DecodedCode decoded, bool zh)
        {
            var parts = new List<string>();
            parts.Add((zh ? "预设作者：" : "Author: ") + preset.Author);
            parts.Add(zh ? "ASI 画面" : "ASI look");
            if (decoded == null) return string.Join("  ·  ", parts.ToArray());

            var activeLayers = new List<int>();
            var layerInfo = new List<string>();
            string firstModel = "";
            if (decoded.LayerCount > 0)
            {
                foreach (var layerNum in decoded.LayerNumbers)
                {
                    bool enabled = true;
                    string proc = "", place = "", net = "";
                    foreach (var e in decoded.Entries)
                    {
                        if (e.Layer != layerNum) continue;
                        if (string.Equals(e.Key, "Enabled", StringComparison.OrdinalIgnoreCase))
                            enabled = !string.Equals(e.Value, "false", StringComparison.OrdinalIgnoreCase) && e.Value != "0";
                        else if (string.Equals(e.Key, "Processing", StringComparison.OrdinalIgnoreCase))
                            proc = e.Value;
                        else if (string.Equals(e.Key, "Placement", StringComparison.OrdinalIgnoreCase))
                            place = e.Value;
                        else if (string.Equals(e.Key, "Network", StringComparison.OrdinalIgnoreCase))
                            net = e.Value;
                    }
                    if (!enabled) continue;
                    activeLayers.Add(layerNum);
                    if (firstModel.Length == 0 && !string.IsNullOrEmpty(net)) firstModel = net;
                    if (!string.IsNullOrEmpty(proc))
                    {
                        var placeLabel = "";
                        if (string.Equals(place, "present", StringComparison.OrdinalIgnoreCase)) placeLabel = "Present";
                        else if (string.Equals(place, "before", StringComparison.OrdinalIgnoreCase)) placeLabel = "Before";
                        else if (string.Equals(place, "after", StringComparison.OrdinalIgnoreCase)) placeLabel = "After";
                        else if (!string.IsNullOrEmpty(place)) placeLabel = place;
                        layerInfo.Add(placeLabel.Length > 0 ? proc + " (" + placeLabel + ")" : proc);
                    }
                    if (!decoded.LayersEnabled) break;
                }
            }
            if (firstModel.Length == 0) firstModel = decoded.Network;
            if (!string.IsNullOrEmpty(firstModel)) parts.Add(firstModel);
            if (activeLayers.Count > 0)
                parts.Add(zh ? activeLayers.Count + " 个图层" : activeLayers.Count + (activeLayers.Count == 1 ? " layer" : " layers"));
            if (layerInfo.Count > 0)
                parts.Add(string.Join(" + ", layerInfo.ToArray()));
            return string.Join("  ·  ", parts.ToArray());
        }
        static string ApplyVisualFilesAtomic(string nrTarget, byte[] nrUpdated, string gameDir, string cfPresetIni, out string nrBackup, out string cfBackup)
        {
            nrBackup = null;
            cfBackup = null;
            bool doNr = nrTarget != null && nrUpdated != null;
            bool doCf = !string.IsNullOrWhiteSpace(gameDir) && !string.IsNullOrWhiteSpace(cfPresetIni);
            if (!doNr && !doCf) return "";

            string cfTarget = null;
            bool cfExists = false;
            byte[] cfUpdated = null;

            // Phase 1: preflight and prepare ALL target bytes before writing anything.
            if (doNr)
            {
                if (Directory.Exists(nrTarget) || !File.Exists(nrTarget)) throw new IniProfileException("invalid");
                if ((File.GetAttributes(nrTarget) & FileAttributes.ReparsePoint) != 0) throw new IniProfileException("invalid");
            }
            if (doCf)
            {
                cfTarget = Path.Combine(gameDir, "CameraFilters.ini");
                if (Directory.Exists(cfTarget)) throw new IniProfileException("invalid");
                cfExists = File.Exists(cfTarget);
                byte[] existingCf = null;
                if (cfExists)
                {
                    if ((File.GetAttributes(cfTarget) & FileAttributes.ReparsePoint) != 0) throw new IniProfileException("invalid");
                    existingCf = File.ReadAllBytes(cfTarget);
                }
                cfUpdated = BuiltInAsiPresets.MergeCameraFiltersIniBytes(existingCf, cfPresetIni);
            }

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            string nrTemp = null, cfTemp = null;
            bool nrCommitted = false;
            try
            {
                // Phase 2: stage BOTH temp files with fsync before committing either.
                if (doNr)
                {
                    nrTemp = nrTarget + ".stage-" + Guid.NewGuid().ToString("N");
                    using (var stream = new FileStream(nrTemp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(nrUpdated, 0, nrUpdated.Length);
                        stream.Flush(true);
                    }
                    nrBackup = nrTarget + ".bak-" + stamp;
                }
                if (doCf)
                {
                    cfTemp = cfTarget + ".stage-" + Guid.NewGuid().ToString("N");
                    using (var stream = new FileStream(cfTemp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(cfUpdated, 0, cfUpdated.Length);
                        stream.Flush(true);
                    }
                    if (cfExists) cfBackup = cfTarget + ".bak-" + stamp;
                }

                // Phase 3: commit NR, then CF; roll back NR if CF fails.
                if (doNr)
                {
                    File.Replace(nrTemp, nrTarget, nrBackup);
                    nrTemp = null;
                    nrCommitted = true;
                }
                if (doCf)
                {
                    try
                    {
                        if (cfExists) File.Replace(cfTemp, cfTarget, cfBackup);
                        else File.Move(cfTemp, cfTarget);
                        cfTemp = null;
                    }
                    catch (Exception cfEx)
                    {
                        if (nrCommitted && !string.IsNullOrEmpty(nrBackup) && File.Exists(nrBackup))
                        {
                            string rbTemp = nrTarget + ".rollback-" + Guid.NewGuid().ToString("N");
                            try
                            {
                                var bakBytes = File.ReadAllBytes(nrBackup);
                                using (var rs = new FileStream(rbTemp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                                {
                                    rs.Write(bakBytes, 0, bakBytes.Length);
                                    rs.Flush(true);
                                }
                                File.Replace(rbTemp, nrTarget, null);
                                rbTemp = null;
                            }
                            catch (Exception rbEx)
                            {
                                throw new IOException("CameraFilters.ini update failed and dlssnr-amd.ini rollback also failed. Backup: " + Path.GetFileName(nrBackup), rbEx);
                            }
                            finally
                            {
                                if (rbTemp != null && File.Exists(rbTemp)) { try { File.Delete(rbTemp); } catch { } }
                            }
                        }
                        throw cfEx;
                    }
                }
                return nrBackup ?? cfBackup ?? "";
            }
            finally
            {
                if (nrTemp != null && File.Exists(nrTemp)) { try { File.Delete(nrTemp); } catch { } }
                if (cfTemp != null && File.Exists(cfTemp)) { try { File.Delete(cfTemp); } catch { } }
            }
        }
        static string ApplyBuiltInCameraFiltersIni(string gameDir, string presetCameraFiltersIni)
        {
            string nrBak, cfBak;
            return ApplyVisualFilesAtomic(null, null, gameDir, presetCameraFiltersIni, out nrBak, out cfBak);
        }
        static string ApplyBuiltInAsiPresetBytes(string target, BuiltInAsiPreset preset)
        {
            string nrBak, cfBak;
            var bytes = MochizukiShareCode.Apply(File.ReadAllBytes(target), preset.GetShareCode());
            ApplyVisualFilesAtomic(target, bytes, null, null, out nrBak, out cfBak);
            return nrBak;
        }
        void AsiProfileAction(string operation)
        {
            var game = CaptureIniGame();
            if (!CanUseAsiProfileGame(game)) return;
            var source = _asiSelectedProfile;
            var builtIn = BuiltInAsiPresets.FindByTag(source);
            string value = "";
            if ((operation == "rename" || operation == "delete") && builtIn != null) return;
            if (operation == "save" || operation == "rename") {
                value = PromptIniName(operation == "save" ? L("保存 dlssnr-amd.ini 配置", "Save dlssnr-amd.ini profile") : L("重命名配置", "Rename profile"),
                    operation == "save" ? game.Name + L(" 保存配置", " profile") : source);
                if (value == null) return;
            } else if (operation == "import") {
                var picker = new OpenFileDialog { Title = L("导入 dlssnr-amd.ini 配置", "Import dlssnr-amd.ini profile"), Filter = "INI (*.ini)|*.ini", CheckFileExists = true, RestoreDirectory = true };
                if (picker.ShowDialog(_window) != true) return;
                source = picker.FileName;
                if (!ConfirmIniImportFile(source, true)) return;
                value = Path.GetFileNameWithoutExtension(source);
            } else if (operation == "export") {
                var picker = new SaveFileDialog { FileName = "dlssnr-amd.ini", Filter = "INI (*.ini)|*.ini", OverwritePrompt = true, RestoreDirectory = true };
                if (picker.ShowDialog(_window) != true) return;
                value = picker.FileName;
            } else if (operation == "delete" && DialogTheme.Show(_window,
                L("删除已保存方案？游戏 INI 不会改变。", "Delete this saved profile? The game INI will not change."), L("删除配置", "Delete profile"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            RunAsiProfileAction(game, operation, value, source);
        }
        bool RunAsiProfileAction(IniGameIdentity game, string operation, string value, string source)
        {
            if (!CanUseAsiProfileGame(game)) return false;
            bool locked = false, busy = false;
            try {
                if (operation == "folder") {
                    Directory.CreateDirectory(_asiProfiles.RootDirectory);
                    Process.Start(new ProcessStartInfo { FileName = _asiProfiles.RootDirectory, UseShellExecute = true });
                    return true;
                }
                var target = ActiveAsiProfilePath(game);
                if (target == null || !File.Exists(target)) { SetIniStatus("noasi", ""); return false; }
                var builtIn = BuiltInAsiPresets.FindByTag(source);
                var status = "";
                switch (operation) {
                    case "save": case "quick-save":
                        _asiSelectedProfile = _asiProfiles.Save(target, operation == "save" ? value : game.Name + L(" 保存配置", " profile"));
                        status = "saved"; break;
                    case "import": _asiSelectedProfile = _asiProfiles.Import(source, value); status = "imported"; break;
                    case "rename":
                        if (builtIn != null) return false;
                        _asiProfiles.Rename(source, value); _asiSelectedProfile = _asiProfiles.GetSelection(game.Key); status = "renamed"; break;
                    case "delete":
                        if (builtIn != null) return false;
                        _asiProfiles.Delete(source); _asiSelectedProfile = ""; status = "deleted"; break;
                    case "export":
                        if (builtIn != null) File.WriteAllBytes(value, MochizukiShareCode.Apply(File.ReadAllBytes(target), builtIn.GetShareCode()));
                        else if (string.IsNullOrEmpty(source)) File.WriteAllBytes(value, File.ReadAllBytes(target));
                        else _asiProfiles.Export(source, value);
                        SetIniStatus("asi-exported", Path.GetFileName(value)); return true;
                    case "apply":
                        locked = TryLockTarget(game.Directory);
                        if (!locked) { SetIniStatus("locked", ""); return false; }
                        SetBusy(true, "asi-profile"); busy = true; RefreshProfileActions();
                        if (builtIn != null) {
                            if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0) throw new IniProfileException("invalid");
                            var nrUpdated = MochizukiShareCode.Apply(File.ReadAllBytes(target), builtIn.GetShareCode());
                            string nrBak, cfBak;
                            ApplyVisualFilesAtomic(target, nrUpdated, builtIn.HasCameraFilters ? game.Directory : null, builtIn.HasCameraFilters ? builtIn.CameraFiltersIni : null, out nrBak, out cfBak);
                            var appliedLabel = L(builtIn.TitleZh, builtIn.TitleEn);
                            var backupParts = new List<string>(2);
                            if (!string.IsNullOrEmpty(nrBak)) backupParts.Add(Path.GetFileName(nrBak));
                            if (builtIn.HasCameraFilters) {
                                appliedLabel += " + CameraFilters.ini";
                                if (!string.IsNullOrEmpty(cfBak)) backupParts.Add(Path.GetFileName(cfBak));
                            }
                            RefreshMochiHotkeyHint();
                            SetIniStatus("preset-applied", appliedLabel + " · " + string.Join(" + ", backupParts.ToArray()));
                            return true;
                        }
                        var backup = _asiProfiles.Apply(Path.GetDirectoryName(target), source);
                        RefreshMochiHotkeyHint();
                        SetIniStatus("asi-imported", Path.GetFileName(backup)); return true;
                    default: return false;
                }
                _asiProfiles.SetSelection(game.Key, _asiSelectedProfile);
                SetIniStatus(status, _asiSelectedProfile);
                return true;
            } catch (Exception ex) {
                var error = ex as IniProfileException;
                if (error != null && error.Code == "invalid") SetIniStatus("invalidasi", "");
                else IniFailure(ex);
                return false;
            }
            finally {
                if (locked) ReleaseLock();
                if (busy) { SetBusy(false, ""); UpdatePrimaryButtonState(); }
                RefreshProfileActions();
            }
        }

        bool SaveAsiProfile(string name) { return RunAsiProfileAction(CaptureIniGame(), "save", name, ""); }
        bool ApplyAsiProfile() { return RunAsiProfileAction(CaptureIniGame(), "apply", "", _asiSelectedProfile); }

        bool ConfirmIniImportFile(string sourcePath, bool isAsi)
        {
            return ConfirmIniImportFile(sourcePath, isAsi ? "dlssnr" : "optiscaler");
        }

        bool ConfirmIniImportFile(string sourcePath, string expectedKind)
        {
            var fileName = Path.GetFileName(sourcePath) ?? "";
            var expectedName = expectedKind == "dlssnr" ? "dlssnr-amd.ini" : expectedKind == "camerafilters" ? "CameraFilters.ini" : "OptiScaler.ini";
            var detected = IniProfiles.DetectIniKindFromFile(sourcePath);

            if (expectedKind != "dlssnr" && detected == "dlssnr")
            {
                DialogTheme.Show(_window,
                    L("检测到你选择的文件「" + fileName + "」是 dlssnr-amd.ini（神经渲染配置），不能导入到 " + expectedName + " 中！\n\n请改用「dlssnr-amd 配置 → 导入…」导入该文件，或重新选择正确的 " + expectedName + "。",
                      "The selected file \"" + fileName + "\" is a dlssnr-amd.ini (Neural Rendering config) and cannot be imported as " + expectedName + ".\n\nUse \"dlssnr-amd config -> Import…\" instead, or choose a valid " + expectedName + "."),
                    L("配置文件类型错误", "Wrong configuration file"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
                SetIniStatus("wrong-dlssnr", "");
                return false;
            }
            if (expectedKind != "camerafilters" && detected == "camerafilters")
            {
                DialogTheme.Show(_window,
                    L("检测到你选择的文件「" + fileName + "」是 CameraFilters.ini（滤镜配置），不能导入到 " + expectedName + " 中！\n\n请改用「CameraFilters 配置 → 导入…」导入该文件，或重新选择正确的 " + expectedName + "。",
                      "The selected file \"" + fileName + "\" is a CameraFilters.ini (filter config) and cannot be imported as " + expectedName + ".\n\nUse \"CameraFilters config -> Import…\" instead, or choose a valid " + expectedName + "."),
                    L("配置文件类型错误", "Wrong configuration file"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
                SetIniStatus("wrong-camerafilters", "");
                return false;
            }
            if (expectedKind != "optiscaler" && detected == "optiscaler")
            {
                DialogTheme.Show(_window,
                    L("检测到你选择的文件「" + fileName + "」是 OptiScaler.ini，不能导入到 " + expectedName + " 中！\n\n请改用「OptiScaler 配置 → 导入…」导入该文件，或重新选择正确的 " + expectedName + "。",
                      "The selected file \"" + fileName + "\" is an OptiScaler.ini and cannot be imported as " + expectedName + ".\n\nUse \"OptiScaler config -> Import…\" instead, or choose a valid " + expectedName + "."),
                    L("配置文件类型错误", "Wrong configuration file"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
                SetIniStatus("wrong-optiscaler", "");
                return false;
            }
            if (detected == "openrr")
            {
                DialogTheme.Show(_window,
                    L("检测到你选择的文件「" + fileName + "」是 OtterRR.ini / openrr-amd.ini（OtterRR 光线重建配置），不能导入为 " + expectedName + "！\n\n请重新选择正确的 " + expectedName + "。",
                      "The selected file \"" + fileName + "\" is an OtterRR.ini / openrr-amd.ini (OtterRR Ray Reconstruction config) and cannot be imported as " + expectedName + ".\n\nPlease choose a valid " + expectedName + "."),
                    L("配置文件类型错误", "Wrong configuration file"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
                SetIniStatus("wrong-openrr", "");
                return false;
            }
            if (detected == "reshade")
            {
                DialogTheme.Show(_window,
                    L("检测到你选择的文件「" + fileName + "」是 ReShade.ini，不能导入为 " + expectedName + "！\n\n请重新选择正确的 " + expectedName + "。",
                      "The selected file \"" + fileName + "\" is a ReShade.ini and cannot be imported as " + expectedName + ".\n\nPlease choose a valid " + expectedName + "."),
                    L("配置文件类型错误", "Wrong configuration file"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
                SetIniStatus("wrong-reshade", "");
                return false;
            }

            if (!string.Equals(fileName, expectedName, StringComparison.OrdinalIgnoreCase))
            {
                string prompt;
                if (expectedKind == "dlssnr")
                {
                    prompt = L("你选择的文件名为「" + fileName + "」，不是标准的 dlssnr-amd.ini。\n\n请确认这确实是 dlssnr-amd（神经渲染）配置文件，不要把 CameraFilters.ini、OptiScaler.ini、OtterRR.ini / openrr-amd.ini 或 ReShade.ini 导错位置。\n\n确认无误并继续导入吗？",
                        "The selected file is named \"" + fileName + "\", not \"dlssnr-amd.ini\".\n\nPlease make sure this is actually a dlssnr-amd (Neural Rendering) configuration file and not CameraFilters.ini, OptiScaler.ini, OtterRR.ini / openrr-amd.ini, or ReShade.ini.\n\nContinue importing it as dlssnr-amd.ini?");
                }
                else if (expectedKind == "camerafilters")
                {
                    prompt = L("你选择的文件名为「" + fileName + "」，不是标准的 CameraFilters.ini。\n\n请确认这确实是包含 [CameraFilters] 的完整滤镜配置文件（不是 presets.ini 基础预设库或其他插件 INI）。\n\n确认无误并继续导入吗？",
                        "The selected file is named \"" + fileName + "\", not \"CameraFilters.ini\".\n\nPlease make sure this is actually a complete filter configuration file containing [CameraFilters] (not the presets.ini basic preset library or another plugin INI).\n\nContinue importing it as CameraFilters.ini?");
                }
                else
                {
                    prompt = L("你选择的文件名为「" + fileName + "」，不是标准的 OptiScaler.ini。\n\n请确认这确实是 OptiScaler 配置文件，不要把 dlssnr-amd.ini、CameraFilters.ini、OtterRR.ini / openrr-amd.ini 或 ReShade.ini 导错位置，否则会导致 OptiScaler 无法正常工作。\n\n确认无误并继续导入吗？",
                        "The selected file is named \"" + fileName + "\", not \"OptiScaler.ini\".\n\nPlease make sure this is actually an OptiScaler configuration file and not dlssnr-amd.ini, CameraFilters.ini, OtterRR.ini / openrr-amd.ini, or ReShade.ini—importing the wrong INI can break OptiScaler.\n\nContinue importing it as OptiScaler.ini?");
                }
                if (DialogTheme.Show(_window, prompt, L("请确认配置文件名称", "Confirm configuration file"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return false;
            }
            return true;
        }

        void PromptImportIniProfile()
        {
            var game = CaptureIniGame();
            if (!CanUseIniGame(game)) return;
            var picker = new OpenFileDialog { Title = L("导入 OptiScaler.ini 配置", "Import OptiScaler.ini profile"), Filter = "INI (*.ini)|*.ini", CheckFileExists = true, RestoreDirectory = true };
            if (picker.ShowDialog(_window) != true || !CanUseIniGame(game)) return;
            var source = picker.FileName;
            if (!ConfirmIniImportFile(source, false)) return;
            var name = PromptIniName(L("导入方案", "Import profile"), Path.GetFileNameWithoutExtension(source));
            if (name != null) ImportIniProfileCore(game, source, name);
        }
        bool HasIniExportSource(IniGameIdentity game, string name)
        {
            return game != null && _iniProfiles != null && File.Exists(string.IsNullOrEmpty(name)
                ? Path.Combine(game.Directory, "OptiScaler.ini")
                : Path.Combine(_iniProfiles.RootDirectory, name + ".ini"));
        }
        SaveFileDialog CreateIniExportPicker()
        {
            return new SaveFileDialog { Title = L("导出 OptiScaler.ini 配置", "Export OptiScaler.ini profile"), FileName = "OptiScaler.ini",
                Filter = "INI (*.ini)|*.ini", OverwritePrompt = true, RestoreDirectory = true };
        }
        void PromptExportIniProfile()
        {
            var game = CaptureIniGame();
            var name = _iniSelectedProfile;
            if (!CanUseIniGame(game) || !HasIniExportSource(game, name)) return;
            var picker = CreateIniExportPicker();
            if (picker.ShowDialog(_window) == true) ExportIniProfileCore(game, name, picker.FileName);
        }
        bool ExportIniProfileCore(IniGameIdentity game, string name, string destination)
        {
            if (!CanUseIniGame(game)) return false;
            if (!HasIniExportSource(game, name)) { SetIniStatus(string.IsNullOrEmpty(name) ? "noini" : "missing", ""); return false; }
            try {
                if (string.IsNullOrEmpty(name)) File.WriteAllBytes(destination, File.ReadAllBytes(Path.Combine(game.Directory, "OptiScaler.ini")));
                else _iniProfiles.Export(name, destination);
                SetIniStatus("exported", Path.GetFileName(destination));
                return true;
            } catch (Exception ex) { IniFailure(ex); return false; }
        }
        void PromptRenameIniProfile()
        {
            var game = CaptureIniGame();
            var oldName = _iniSelectedProfile;
            if (!CanUseIniGame(game) || string.IsNullOrEmpty(oldName)) return;
            var name = PromptIniName(L("重命名方案", "Rename profile"), oldName);
            if (name != null) RenameIniProfileCore(game, oldName, name);
        }
        void PromptDeleteIniProfile()
        {
            var game = CaptureIniGame();
            var name = _iniSelectedProfile;
            if (!CanUseIniGame(game) || string.IsNullOrEmpty(name)) return;
            if (DialogTheme.Show(_window, L("删除已保存方案“", "Delete saved profile \"") + name + L("”？所有游戏的该配置选择都会清除，游戏 INI 不会改变。", "\"? Its selection will be cleared for every game. Game INI files are not changed."),
                L("删除配置", "Delete profile"), MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                DeleteIniProfileCore(game, name);
        }

        // Noninteractive entry points share the exact same guards and operations as the dialog handlers.
        bool SaveIniProfile(string name) { return SaveIniProfileCore(CaptureIniGame(), name); }
        bool ImportIniProfile(string source, string name) { return ImportIniProfileCore(CaptureIniGame(), source, name); }
        bool RenameIniProfile(string newName) { return RenameIniProfileCore(CaptureIniGame(), _iniSelectedProfile, newName); }
        bool DeleteIniProfile() { return DeleteIniProfileCore(CaptureIniGame(), _iniSelectedProfile); }
        bool SaveIniProfileCore(IniGameIdentity game, string name)
        {
            if (!CanUseIniGame(game)) return false;
            try {
                var saved = _iniProfiles.Save(Path.Combine(game.Directory, "OptiScaler.ini"), name);
                _iniProfiles.SetSelection(game.Key, saved);
                ReloadIniProfiles(saved);
                SetIniStatus("saved", saved);
                return true;
            } catch (Exception ex) { IniFailure(ex); return false; }
        }
        bool ImportIniProfileCore(IniGameIdentity game, string source, string name)
        {
            if (!CanUseIniGame(game)) return false;
            try {
                var imported = _iniProfiles.Import(source, name);
                _iniProfiles.SetSelection(game.Key, imported);
                ReloadIniProfiles(imported);
                SetIniStatus("imported", imported);
                return true;
            } catch (Exception ex) { IniFailure(ex); return false; }
        }
        bool RenameIniProfileCore(IniGameIdentity game, string oldName, string newName)
        {
            if (!CanUseIniGame(game) || string.IsNullOrEmpty(oldName)) return false;
            try {
                _iniProfiles.Rename(oldName, newName);
                ReloadIniProfiles(_iniProfiles.GetSelection(game.Key));
                SetIniStatus("renamed", IniProfiles.CleanName(newName));
                return true;
            } catch (Exception ex) { IniFailure(ex); return false; }
        }
        bool DeleteIniProfileCore(IniGameIdentity game, string name)
        {
            if (!CanUseIniGame(game) || string.IsNullOrEmpty(name)) return false;
            try {
                _iniProfiles.Delete(name);
                ReloadIniProfiles(_iniProfiles.GetSelection(game.Key));
                SetIniStatus("deleted", name);
                return true;
            } catch (Exception ex) { IniFailure(ex); return false; }
        }
        bool ApplyIniProfile()
        {
            var game = CaptureIniGame();
            var name = _iniSelectedProfile;
            if (!CanUseIniGame(game)) return false;
            var locked = false;
            var busy = false;
            try
            {
                if (!Directory.Exists(game.Directory)) throw new IniProfileException("game");
                locked = TryLockTarget(game.Directory);
                if (!locked) { SetIniStatus("locked", ""); return false; }
                SetBusy(true, "ini-profile");
                busy = true;
                RefreshProfileActions();
                var backup = _iniProfiles.Apply(game.Directory, name);
                RefreshOpenRrCard();
                SetIniStatus("applied", Path.GetFileName(backup));
                return true;
            }
            catch (Exception ex) { IniFailure(ex); return false; }
            finally
            {
                if (locked) ReleaseLock();
                if (busy)
                {
                    SetBusy(false, "");
                    UpdatePrimaryButtonState();
                }
                RefreshProfileActions();
            }
        }
        void ReloadIniProfiles(string selected)
        {
            _iniProfileNames = _iniProfiles.List();
            _iniSelectedProfile = FindIniName(selected);
            PopulateIniProfiles();
            RefreshProfileActions();
        }
        void IniFailure(Exception error)
        {
            var specific = error as IniProfileException;
            SetIniStatus(specific == null ? "io" : specific.Code, "");
        }
        void SetIniStatus(string status, string detail)
        {
            _iniStatus = status;
            _iniStatusDetail = detail ?? "";
            RenderIniStatus();
        }
        void RenderIniStatus()
        {
            if (_iniProfileStatus == null) return;
            string text;
            switch (_iniStatus)
            {
                case "busy": text = L("操作正在进行，请稍候。", "An operation is in progress. Please wait."); break;
                case "locked": text = L("游戏文件夹已被另一个启动器锁定。", "The game folder is locked by another launcher."); break;
                case "changed": text = L("游戏选择已改变，操作已取消。", "Game selection changed; operation cancelled."); break;
                case "game": text = L("请先选择游戏文件夹。", "Select a game folder first."); break;
                case "metadata": text = L("无法读取配置记录，请检查配置记录文件。", "Cannot read profile records. Check the profile metadata file."); break;
                case "noini": text = L("游戏没有 OptiScaler.ini，请先安装。", "No game OptiScaler.ini. Install first."); break;
                case "noasi": text = L("游戏没有 dlssnr-amd.ini，请先安装 ASI 组件。", "No game dlssnr-amd.ini. Install the ASI component first."); break;
                case "nocf": text = L("游戏尚未生成 CameraFilters.ini，请先启动一次游戏或导入一个配置方案。", "No game CameraFilters.ini yet. Launch the game once or import a saved profile."); break;
                case "asi-exported": text = L("已完整导出 dlssnr-amd.ini：", "Exported complete dlssnr-amd.ini: ") + _iniStatusDetail; break;
                case "cf-exported": text = L("已完整导出 CameraFilters.ini：", "Exported complete CameraFilters.ini: ") + _iniStatusDetail; break;
                case "exported": text = L("已导出 OptiScaler.ini：", "Exported OptiScaler.ini: ") + _iniStatusDetail; break;
                case "asi-imported": text = L("已完整导入 dlssnr-amd.ini，重启 NR 后生效。原文件备份：", "Imported complete dlssnr-amd.ini; restart NR. Original backup: ") + _iniStatusDetail; break;
                case "cf-applied": text = L("已应用 CameraFilters.ini，请重启游戏。原文件备份：", "Applied CameraFilters.ini; restart the game. Original backup: ") + _iniStatusDetail; break;
                case "cf-applied-new": text = L("已写入 CameraFilters.ini，重启游戏后生效。", "Wrote CameraFilters.ini; restart the game to take effect."); break;
                case "invalid": text = L("不是有效的 OptiScaler.ini。", "Not a valid OptiScaler.ini."); break;
                case "invalidasi": text = L("不是有效的 dlssnr-amd.ini。", "Not a valid dlssnr-amd.ini."); break;
                case "invalidcf": text = L("不是有效的 CameraFilters.ini（需包含 [CameraFilters] 配置节）。", "Not a valid CameraFilters.ini (missing [CameraFilters] section)."); break;
                case "wrong-dlssnr": text = L("已阻止导入：该文件是 dlssnr-amd.ini，请改用「dlssnr-amd 配置 → 导入…」。", "Import blocked: this file is dlssnr-amd.ini. Use \"dlssnr-amd config -> Import…\" instead."); break;
                case "wrong-camerafilters": text = L("已阻止导入：该文件是 CameraFilters.ini，请改用「CameraFilters 配置 → 导入…」。", "Import blocked: this file is CameraFilters.ini. Use \"CameraFilters config -> Import…\" instead."); break;
                case "wrong-optiscaler": text = L("已阻止导入：该文件是 OptiScaler.ini，请改用「OptiScaler 配置 → 导入…」。", "Import blocked: this file is OptiScaler.ini. Use \"OptiScaler config -> Import…\" instead."); break;
                case "wrong-openrr": text = L("已阻止导入：该文件是 OtterRR.ini / openrr-amd.ini，请勿导入到此处。", "Import blocked: this file is OtterRR.ini / openrr-amd.ini and cannot be imported here."); break;
                case "wrong-reshade": text = L("已阻止导入：该文件是 ReShade.ini，请勿导入到此处。", "Import blocked: this file is ReShade.ini and cannot be imported here."); break;
                case "extension": text = L("只能导入 .ini 文件。", "Only .ini files can be imported."); break;
                case "source": text = L("导入文件不存在。", "The import file does not exist."); break;
                case "missing": text = L("配置已不存在，请重新选择游戏以刷新列表。", "Profile no longer exists. Reselect the game to refresh."); break;
                case "name": text = L("请输入有效的配置名称。", "Enter a valid profile name."); break;
                case "exists": text = L("已有同名配置，请使用其他名称。", "That profile name already exists. Choose another name."); break;
                case "pending": text = L("已保存选择；点击“应用”后修改游戏 INI。", "Selection saved; click Apply to change the game INI."); break;
                case "preset-pending": text = L("已选择内置预设：", "Selected built-in preset: ") + _iniStatusDetail + L("；点击“应用”查看提示并写入游戏 INI。", "; click Apply to review notes and write to the game INI."); break;
                case "preset-applied": text = L("已应用推荐预设，重启游戏后生效：", "Curated preset applied; restart the game: ") + _iniStatusDetail; break;
                case "saved": text = L("已保存方案：", "Saved profile: ") + _iniStatusDetail; break;
                case "imported": text = L("已导入：", "Imported: ") + _iniStatusDetail + L("。点击“应用”切换。", ". Click Apply to switch."); break;
                case "renamed": text = L("已重命名：", "Renamed: ") + _iniStatusDetail; break;
                case "deleted": text = L("已删除方案：", "Deleted profile: ") + _iniStatusDetail; break;
                case "applied": text = L("已应用，请重启游戏。原 INI 备份：", "Applied; restart the game. Original INI backup: ") + _iniStatusDetail; break;
                case "share-imported": text = L("已换上同款画面，重启游戏后生效", "New look applied; restart the game."); break;
                case "share-error": text = _iniStatusDetail; break;
                case "unlocker": text = _iniStatusDetail; break;
                case "plugins-missing": text = L("未检测到插件目录，请先安装本工具", "Plugins folder not found; install this tool first."); break;
                case "io": text = L("配置操作失败，请检查文件权限与可用空间。", "Profile operation failed. Check file permissions and free space."); break;
                default: text = _iniProfiles == null ? L("配置库不可用。", "Profile library unavailable.") : ""; break;
            }
            _iniProfileStatus.Text = text;
            _iniProfileStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}

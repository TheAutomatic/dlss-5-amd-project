using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OptScalerNR.Launcher
{
    public sealed partial class MainController
    {
        Button _addFolderButton, _addRtxRemixMcButton, _manageGameButton, _hiddenGamesButton;
        ContextMenu _manageGameMenu;
        MenuItem _changeExeMenuItem, _scanExeMenuItem, _editGameMenuItem, _removeSelectedGameMenuItem, _launchSteamMenuItem;
        CancellationTokenSource _folderScan;
        static string EntryLocation(GameInfo game) { return game == null ? null : !string.IsNullOrEmpty(game.Exe) ? game.Exe : game.RootDirectory; }
        static string PathKey(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try { return Path.GetFullPath(path).TrimEnd('\\', '/'); }
            catch { return null; }
        }
        static bool SamePath(string a, string b)
        {
            var key = PathKey(a);
            return key != null && string.Equals(key, PathKey(b), StringComparison.OrdinalIgnoreCase);
        }

        // Older Xbox rows and hidden entries used only the package folder name.
        // Compare them by their own XboxGames path, without changing saved IDs.
        static string LibraryId(string id, string location)
        {
            if (string.IsNullOrEmpty(id) || !id.StartsWith("xbox:", StringComparison.OrdinalIgnoreCase) ||
                id.IndexOf('\\') >= 0 || id.IndexOf('/') >= 0) return id;
            var path = PathKey(location);
            if (path == null) return id;
            var folder = Path.GetPathRoot(path) + @"XboxGames\" + id.Substring(5);
            return string.Equals(path, folder, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(folder + @"\", StringComparison.OrdinalIgnoreCase) ? "xbox:" + folder : id;
        }

        // Several keys can match different rows. List.Find used the earliest matching
        // row, including a root-only entry matched against a later executable.
        sealed class LibraryIndex
        {
            sealed class Slots : Dictionary<string, SortedSet<int>>
            {
                public Slots() : base(StringComparer.OrdinalIgnoreCase) { }

                public int First(string key)
                {
                    SortedSet<int> slots;
                    return key != null && TryGetValue(key, out slots) ? slots.Min : int.MaxValue;
                }

                public void Set(string key, int slot, bool add)
                {
                    if (key == null) return;
                    SortedSet<int> slots;
                    if (add)
                    {
                        if (!TryGetValue(key, out slots)) this[key] = slots = new SortedSet<int>();
                        slots.Add(slot);
                    }
                    else if (TryGetValue(key, out slots))
                    {
                        slots.Remove(slot);
                        if (slots.Count == 0) Remove(key);
                    }
                }
            }

            readonly Slots ids = new Slots(), exes = new Slots(), roots = new Slots(), rootsWithoutExe = new Slots();

            public int Find(GameInfo game)
            {
                var rootIndex = string.IsNullOrEmpty(game.Exe) ? roots : rootsWithoutExe;
                int first = Math.Min(ids.First(LibraryId(game.Id, game.RootDirectory)), Math.Min(exes.First(PathKey(game.Exe)), rootIndex.First(PathKey(game.RootDirectory))));
                return first == int.MaxValue ? -1 : first;
            }

            public void Set(GameInfo game, int slot, bool add)
            {
                if (!string.IsNullOrEmpty(game.Id)) ids.Set(LibraryId(game.Id, game.RootDirectory), slot, add);
                exes.Set(PathKey(game.Exe), slot, add);
                var root = PathKey(game.RootDirectory);
                roots.Set(root, slot, add);
                if (string.IsNullOrEmpty(game.Exe)) rootsWithoutExe.Set(root, slot, add);
            }
        }
        void InitLibraryActions()
        {
            _addFolderButton=(Button)_window.FindName("AddFolderButton");
            _addRtxRemixMcButton=(Button)_window.FindName("AddRtxRemixMcButton");
            _manageGameButton=(Button)_window.FindName("ManageGameButton");
            _hiddenGamesButton=(Button)_window.FindName("HiddenGamesButton");
            if(_addFolderButton!=null)_addFolderButton.Click+=(s,e)=>AddFolder();
            if(_addRtxRemixMcButton!=null)_addRtxRemixMcButton.Click+=(s,e)=>AddRtxRemixMinecraftInstance();
            if(_hiddenGamesButton!=null)_hiddenGamesButton.Click+=(s,e)=>ShowHiddenGamesDialog();
            if(_manageGameButton!=null)
            {
                var itemStyle=(Style)_window.FindResource("GameContextMenuItem");
                _manageGameMenu=new ContextMenu{Style=(Style)_window.FindResource("GameContextMenu")};
                _launchSteamMenuItem=new MenuItem{Style=itemStyle};_launchSteamMenuItem.Click+=(s,e)=>LaunchSelectedGameViaSteam();
                _changeExeMenuItem=new MenuItem{Style=itemStyle};_changeExeMenuItem.Click+=(s,e)=>ChangeExe();
                _scanExeMenuItem=new MenuItem{Style=itemStyle};_scanExeMenuItem.Click+=(s,e)=>ScanExecutables();
                _editGameMenuItem=new MenuItem{Style=itemStyle};_editGameMenuItem.Click+=(s,e)=>EditSelectedGame();
                _removeSelectedGameMenuItem=new MenuItem{Style=itemStyle};_removeSelectedGameMenuItem.Click+=(s,e)=>RemoveGame(_selectedGame);
                _manageGameMenu.Items.Add(_launchSteamMenuItem);
                _manageGameMenu.Items.Add(_changeExeMenuItem);
                _manageGameMenu.Items.Add(_scanExeMenuItem);
                _manageGameMenu.Items.Add(_editGameMenuItem);
                _manageGameMenu.Items.Add(new Separator{Style=(Style)_window.FindResource("GameContextMenuSeparator")});
                _manageGameMenu.Items.Add(_removeSelectedGameMenuItem);
                _manageGameButton.ContextMenu=_manageGameMenu;
                _manageGameButton.ContextMenuOpening+=(s,e)=>{
                    if(_folderScan!=null||_selectedGame==null){e.Handled=true;return;}
                    RefreshLibraryActions();
                };
                _manageGameButton.Click+=(s,e)=>{
                    if(_folderScan!=null){ScanExecutables();return;}
                    if(_selectedGame==null||_manageGameMenu==null)return;
                    RefreshLibraryActions();
                    _manageGameMenu.PlacementTarget=_manageGameButton;
                    _manageGameMenu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
                    _manageGameMenu.IsOpen=true;
                };
            }
        }
        void RefreshLibraryActions()
        {
            bool busy=_writeBusy||(_session!=null&&_session.IsRunning&&(_presentationBusy||!_session.CanKill))||_folderScan!=null;
            bool canManage=_selectedGame!=null&&!busy;
            if(_addFolderButton!=null){_addFolderButton.Content=L("添加文件夹…","Add folder…");_addFolderButton.IsEnabled=!busy;}
            if(_addRtxRemixMcButton!=null){_addRtxRemixMcButton.Content=L("添加 RTX Remix Minecraft 实例…","Add RTX Remix Minecraft instance…");_addRtxRemixMcButton.IsEnabled=!busy;}
            if(_manageGameButton!=null){
                _manageGameButton.Content=_folderScan!=null?L("取消扫描","Cancel scan"):L("管理","Manage");
                _manageGameButton.IsEnabled=_folderScan!=null||canManage;
                if(!canManage&&_manageGameMenu!=null)_manageGameMenu.IsOpen=false;
            }
            bool isSteam = _selectedGame != null && !string.IsNullOrEmpty(_selectedGame.Id) && _selectedGame.Id.StartsWith("steam:", StringComparison.OrdinalIgnoreCase);
            bool isRtxMc = _selectedGame != null && _selectedGame.IsRtxRemixMinecraft;
            if(_launchSteamMenuItem!=null){_launchSteamMenuItem.Header=L("通过 Steam 启动…","Launch via Steam…");_launchSteamMenuItem.Visibility=isSteam?Visibility.Visible:Visibility.Collapsed;_launchSteamMenuItem.IsEnabled=canManage;}
            if(_changeExeMenuItem!=null){_changeExeMenuItem.Header=L("更换 EXE…","Change EXE…");_changeExeMenuItem.Visibility=isRtxMc?Visibility.Collapsed:Visibility.Visible;_changeExeMenuItem.IsEnabled=canManage&&!isRtxMc;}
            if(_scanExeMenuItem!=null){_scanExeMenuItem.Header=L("扫描启动程序…","Find game EXE…");_scanExeMenuItem.Visibility=isRtxMc?Visibility.Collapsed:Visibility.Visible;_scanExeMenuItem.IsEnabled=canManage&&!isRtxMc;}
            if(_editGameMenuItem!=null){_editGameMenuItem.Header=L("编辑信息…","Edit details…");_editGameMenuItem.IsEnabled=canManage;}
            if(_removeSelectedGameMenuItem!=null){_removeSelectedGameMenuItem.Header=L("从列表隐藏","Hide from list");_removeSelectedGameMenuItem.IsEnabled=canManage;}
            RefreshHiddenGamesButton();
        }
        void LaunchSelectedGameViaSteam()
        {
            if (_selectedGame == null) return;
            try
            {
                var appId = _selectedGame.Id.StartsWith("steam:", StringComparison.OrdinalIgnoreCase)
                    ? _selectedGame.Id.Substring("steam:".Length).Trim()
                    : null;
                if (!string.IsNullOrEmpty(appId))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("steam://rungameid/" + appId) { UseShellExecute = true });
                    if (_statusText != null)
                        SetStatus("已请求 Steam 启动：" + _selectedGame.DisplayName, "Requested Steam to launch: " + _selectedGame.DisplayName);
                }
            }
            catch (Exception ex)
            {
                DialogTheme.Show(_window, L("无法通过 Steam 启动：" + ex.Message, "Failed to launch via Steam: " + ex.Message), L("启动失败", "Launch Failed"));
            }
        }

        void RestoreHiddenPath(string path)
        {
            var dirKey = (!string.IsNullOrEmpty(path) && Directory.Exists(path)) ? PathKey(path) : null;
            var dirPrefix = string.IsNullOrEmpty(dirKey) ? null : (dirKey.TrimEnd('\\', '/') + "\\");
            var matched = _hiddenGames.Where(p =>
            {
                if (SamePath(p.Value, path)) return true;
                if (dirPrefix == null || string.IsNullOrEmpty(p.Value)) return false;
                var pk = PathKey(p.Value);
                return pk != null && pk.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase);
            }).Select(p => p.Key).ToArray();
            foreach (var key in matched)
            {
                _hiddenGames.Remove(key);
                _hiddenGameNames.Remove(key);
            }
            if (matched.Length > 0) RefreshHiddenGamesButton();
        }

        static string InferHiddenSource(string id)
        {
            if (string.IsNullOrEmpty(id)) return "Manual";
            if (id.StartsWith("steam:", StringComparison.OrdinalIgnoreCase)) return "Steam";
            if (id.StartsWith("epic:", StringComparison.OrdinalIgnoreCase)) return "Epic";
            if (id.StartsWith("gog:", StringComparison.OrdinalIgnoreCase)) return "GOG";
            if (id.StartsWith("xbox:", StringComparison.OrdinalIgnoreCase)) return "XBOX";
            if (id.StartsWith("rtxremix:", StringComparison.OrdinalIgnoreCase)) return "RTX Remix";
            return "Manual";
        }

        string HiddenGameDisplayName(string key, string location)
        {
            string saved;
            if (!string.IsNullOrEmpty(key) && _hiddenGameNames.TryGetValue(key, out saved) && !string.IsNullOrWhiteSpace(saved))
                return saved.Trim();
            if (!string.IsNullOrEmpty(key) && key.StartsWith("xbox:", StringComparison.OrdinalIgnoreCase))
            {
                var locNorm = (location ?? "").Replace('/', '\\');
                var marker = @"\XboxGames\";
                var locIdx = locNorm.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (locIdx >= 0)
                {
                    var rest = locNorm.Substring(locIdx + marker.Length).TrimStart('\\');
                    var slash = rest.IndexOf('\\');
                    var folder = slash >= 0 ? rest.Substring(0, slash) : rest;
                    if (!string.IsNullOrWhiteSpace(folder)) return folder;
                }
                var raw = key.Substring(5).Trim().Replace('/', '\\');
                var keyIdx = raw.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (keyIdx >= 0)
                {
                    var rest = raw.Substring(keyIdx + marker.Length).TrimStart('\\');
                    var slash = rest.IndexOf('\\');
                    var folder = slash >= 0 ? rest.Substring(0, slash) : rest;
                    if (!string.IsNullOrWhiteSpace(folder)) return folder;
                }
                var leaf = Path.GetFileName(raw.TrimEnd('\\'));
                if (!string.IsNullOrWhiteSpace(leaf)) return leaf;
            }
            var norm = (location ?? "").TrimEnd('\\', '/');
            if (!string.IsNullOrEmpty(norm))
            {
                try
                {
                    if (Directory.Exists(norm))
                    {
                        var dirName = Path.GetFileName(norm);
                        return !string.IsNullOrWhiteSpace(dirName) ? dirName : norm;
                    }
                    var parent = Path.GetDirectoryName(norm);
                    var parentName = string.IsNullOrEmpty(parent) ? null : Path.GetFileName(parent.TrimEnd('\\', '/'));
                    if (!string.IsNullOrWhiteSpace(parentName) &&
                        !new[] { "content", "bin", "x64", "x64_dx12", "win64", "wingdk", "binaries", "bin64" }.Contains(parentName.ToLowerInvariant()))
                        return parentName;
                    var stem = Path.GetFileNameWithoutExtension(norm);
                    if (!string.IsNullOrWhiteSpace(stem)) return stem;
                }
                catch { }
                return norm;
            }
            return key ?? "";
        }

        bool IsHiddenListBusy()
        {
            return _writeBusy || (_session != null && _session.IsRunning) || _folderScan != null;
        }

        static bool CanRestoreHiddenLocation(string location)
        {
            if (string.IsNullOrEmpty(location) || GamePaths.IsWindowsAppsPath(location)) return false;
            try { return Directory.Exists(location) || GamePaths.CanUse(location); }
            catch { return false; }
        }

        void RefreshHiddenGamesButton()
        {
            if (_hiddenGamesButton == null) return;
            var count = _hiddenGames.Count(p => !IsOwnedArtifactPath(p.Value));
            if (count == 0)
            {
                _hiddenGamesButton.Visibility = Visibility.Collapsed;
                return;
            }
            _hiddenGamesButton.Visibility = Visibility.Visible;
            _hiddenGamesButton.Content = L("已隐藏游戏 (" + count + ")", "Hidden games (" + count + ")");
            _hiddenGamesButton.IsEnabled = !IsHiddenListBusy();
        }

        bool UnhideGame(string key)
        {
            if (IsHiddenListBusy() || string.IsNullOrEmpty(key) || !_hiddenGames.ContainsKey(key)) return false;
            _hiddenGames.Remove(key);
            _hiddenGameNames.Remove(key);
            SaveSettings();
            RefreshHiddenGamesButton();
            if (_statusText != null)
                SetStatus("已从隐藏列表移除，不再屏蔽；点击“刷新”可重新扫描。", "Removed from hidden list; click Refresh to scan it again.");
            return true;
        }

        GameInfo TryRestoreHiddenEntry(string key)
        {
            if (IsHiddenListBusy() || string.IsNullOrEmpty(key)) return null;
            string location;
            if (!_hiddenGames.TryGetValue(key, out location)) return null;
            if (string.IsNullOrEmpty(location) || GamePaths.IsWindowsAppsPath(location)) return null;

            bool isDir = false;
            bool isFile = false;
            try
            {
                isDir = Directory.Exists(location);
                isFile = !isDir && GamePaths.CanUse(location);
            }
            catch { return null; }
            if (!isDir && !isFile) return null;

            string normExe = null;
            if (!isDir)
            {
                normExe = GamePaths.Normalize(location);
                if (string.IsNullOrEmpty(normExe)) return null;
            }

            var name = HiddenGameDisplayName(key, location);
            var source = InferHiddenSource(key);
            _hiddenGames.Remove(key);
            _hiddenGameNames.Remove(key);

            var restored = new GameInfo
            {
                Id = key,
                Name = name,
                Source = source
            };
            if (isDir)
            {
                restored.Root = PathKey(location);
                restored.Exe = null;
                restored.ExeOverride = false;
            }
            else
            {
                restored.Exe = normExe;
                try { restored.Root = Path.GetDirectoryName(normExe); } catch { }
                restored.ExeOverride = string.Equals(source, "Manual", StringComparison.OrdinalIgnoreCase);
            }
            if (string.Equals(source, "RTX Remix", StringComparison.OrdinalIgnoreCase) && PeProbe.IsRtxRemixMinecraftExe(restored.Exe))
                restored.TargetKind = "rtx-remix-mc";
            try { restored.Installed = !string.IsNullOrEmpty(restored.Exe) && IsDirectoryInstalled(Path.GetDirectoryName(restored.Exe)); }
            catch { restored.Installed = false; }

            var existing = _allGames.Find(g => SameLibraryGame(g, restored));
            var target = existing ?? restored;
            if (existing == null) _allGames.Add(restored);
            return target;
        }

        GameInfo RestoreHiddenGame(string key)
        {
            var target = TryRestoreHiddenEntry(key);
            if (target == null) return null;

            SaveSettings();
            SaveLibraryCache();
            RefreshHiddenGamesButton();
            RefreshGameListView();
            SelectGame(target);
            RecheckPackageComparison(target);
            if (_statusText != null)
                SetStatus("已恢复游戏：" + target.DisplayName, "Restored game: " + target.DisplayName);
            return target;
        }

        void ShowHiddenGamesDialog()
        {
            if (IsHiddenListBusy()) return;
            var dialog = CreateHiddenGamesDialog();
            dialog.ShowDialog();
            RefreshHiddenGamesButton();
        }

        Window CreateHiddenGamesDialog()
        {
            var dialog = DialogTheme.Create(_window, L("已隐藏游戏", "Hidden games"), 680);
            var panel = new StackPanel { Margin = new Thickness(22) };
            panel.Children.Add(new TextBlock
            {
                Text = L(
                    "已隐藏的游戏不会被“刷新游戏库”自动重新扫入。可对每项单独操作：“恢复”会立即放回游戏列表；“移除”仅解除屏蔽，下次刷新游戏库可重新扫描。",
                    "Hidden games are skipped by library scans. Act on each item individually: Restore puts it back in the list immediately; Remove clears the block so the next library refresh can scan it again."),
                TextWrapping = TextWrapping.Wrap,
                Foreground = LauncherTheme.Brush("ThemeMuted"),
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 14)
            });

            var listPanel = new StackPanel();
            var scroll = new ScrollViewer
            {
                Content = listPanel,
                MaxHeight = 360,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 0, 0, 14)
            };
            panel.Children.Add(scroll);

            Action populate = null;
            populate = () =>
            {
                listPanel.Children.Clear();
                var entries = _hiddenGames
                    .Where(p => !IsOwnedArtifactPath(p.Value))
                    .Select(p => new { Key = p.Key, Location = p.Value ?? "", Name = HiddenGameDisplayName(p.Key, p.Value), Source = InferHiddenSource(p.Key) })
                    .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (entries.Count == 0)
                {
                    listPanel.Children.Add(new TextBlock
                    {
                        Text = L("当前没有已隐藏的游戏。", "No hidden games."),
                        Foreground = LauncherTheme.Brush("ThemeMuted"),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 28, 0, 28)
                    });
                    return;
                }

                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    var key = entry.Key;
                    var loc = entry.Location;
                    bool isWinApps = !string.IsNullOrEmpty(loc) && GamePaths.IsWindowsAppsPath(loc);
                    bool exists = CanRestoreHiddenLocation(loc);

                    var card = new Border
                    {
                        Background = LauncherTheme.Brush("ThemeSubtle"),
                        BorderBrush = LauncherTheme.Brush("ThemeBorder"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(12, 10, 12, 10),
                        Margin = new Thickness(0, 0, 0, i == entries.Count - 1 ? 0 : 8)
                    };
                    var dock = new DockPanel { LastChildFill = true };

                    var actions = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(12, 0, 0, 0)
                    };
                    DockPanel.SetDock(actions, Dock.Right);

                    var removeBtn = new Button
                    {
                        Content = L("移除", "Remove"),
                        MinWidth = 68,
                        Height = 28,
                        Padding = new Thickness(10, 0, 10, 0),
                        ToolTip = L("解除隐藏屏蔽，下次刷新游戏库可重新扫描", "Clear hidden block so the next library refresh can scan it again")
                    };
                    removeBtn.Click += delegate
                    {
                        UnhideGame(key);
                        populate();
                    };

                    var restoreBtn = new Button
                    {
                        Content = L("恢复", "Restore"),
                        MinWidth = 68,
                        Height = 28,
                        Padding = new Thickness(10, 0, 10, 0),
                        Margin = new Thickness(8, 0, 0, 0),
                        IsEnabled = exists,
                        ToolTip = exists
                            ? L("立即恢复到游戏列表", "Restore to the game list immediately")
                            : isWinApps
                                ? L("WindowsApps 受保护路径不可恢复；请点“移除”解除屏蔽", "Protected WindowsApps paths cannot be restored; click Remove to clear the block")
                                : L("原路径已不存在；请点“移除”解除屏蔽后刷新游戏库", "Original path no longer exists; click Remove to unblock and refresh the library")
                    };
                    restoreBtn.Click += delegate
                    {
                        RestoreHiddenGame(key);
                        populate();
                    };

                    actions.Children.Add(removeBtn);
                    actions.Children.Add(restoreBtn);
                    dock.Children.Add(actions);

                    var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    var titleRow = new Grid();
                    titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var nameText = new TextBlock
                    {
                        Text = entry.Name,
                        ToolTip = entry.Name,
                        Foreground = LauncherTheme.Brush("ThemeInk"),
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 13,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(nameText, 0);
                    titleRow.Children.Add(nameText);
                    var sourceBadge = new Border
                    {
                        Background = LauncherTheme.Brush("ThemeCardBg"),
                        BorderBrush = LauncherTheme.Brush("ThemeBorder"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(6, 1, 6, 1),
                        Margin = new Thickness(8, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = entry.Source,
                            FontSize = 10.5,
                            Foreground = LauncherTheme.Brush("ThemeMuted")
                        }
                    };
                    Grid.SetColumn(sourceBadge, 1);
                    titleRow.Children.Add(sourceBadge);
                    info.Children.Add(titleRow);
                    info.Children.Add(new TextBlock
                    {
                        Text = loc,
                        Foreground = LauncherTheme.Brush("ThemeMuted"),
                        FontSize = 11.5,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 4, 0, 0)
                    });
                    dock.Children.Add(info);

                    card.Child = dock;
                    listPanel.Children.Add(card);
                }
            };
            populate();

            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            footer.Children.Add(new Button
            {
                Content = L("关闭", "Close"),
                MinWidth = 84,
                Height = 30,
                IsCancel = true
            });
            panel.Children.Add(footer);
            DialogTheme.SetContent(dialog, panel);
            return dialog;
        }
        void AddFolder()
        {
            try {
                var root=FolderPicker.Pick(_window,L("选择游戏文件夹（可暂时没有 EXE）","Select game folder (an EXE is not required yet)"),_selectedGame==null?null:_selectedGame.RootDirectory);
                if(!string.IsNullOrEmpty(root))AddFolderFromPath(root);
            } catch(Exception ex){DialogTheme.Show(_window,ex.Message,_window.Title);}
        }
        bool RejectWindowsApps(string path)
        {
            if (!GamePaths.IsWindowsAppsPath(path)) return false;
            DialogTheme.Show(_window, L("请从 XboxGames 游戏目录中选择，不要选择 WindowsApps。", "Select the game in XboxGames, not WindowsApps."), _window.Title);
            return true;
        }
        enum UeRedirectDecision
        {
            Switch,
            KeepOriginal,
            Cancel
        }

        sealed class UeRedirectDialogState
        {
            public UeRedirectDecision Decision = UeRedirectDecision.Cancel;
            public string SelectedExe;
        }

        Window CreateUeRedirectDialog(UeShippingRedirect redirect, bool isFolder, out UeRedirectDialogState state)
        {
            var dialogState = new UeRedirectDialogState
            {
                Decision = UeRedirectDecision.Cancel,
                SelectedExe = redirect != null ? redirect.RecommendedExe : null
            };
            state = dialogState;

            var title = isFolder
                ? L("检测到虚幻引擎游戏主程序", "Unreal Engine main executable detected")
                : L("检测到虚幻引擎启动壳（BootstrapPackagedGame）", "Unreal Engine bootstrapper detected");
            var dialog = DialogTheme.Create(_window, title, 640);
            var panel = new StackPanel { Margin = new Thickness(22) };

            panel.Children.Add(new TextBlock
            {
                Text = isFolder
                    ? L("在所选文件夹中检测到虚幻引擎（Unreal Engine）游戏主程序（*-Shipping.exe）。直接绑定主程序可确保 OptiScaler / DLSSNR 安装到正确的渲染进程目录。\n\n你可以直接绑定检测到的主程序（推荐），也可以仅添加文件夹。",
                        "An Unreal Engine main executable (*-Shipping.exe) was detected in this folder. Binding it now ensures OptiScaler / DLSSNR installs to the real game binary directory.\n\nYou can bind the detected main executable (recommended), or keep a folder-only entry.")
                    : L("你选择的 EXE 看起来是虚幻引擎（Unreal Engine）外层启动壳。将 OptiScaler / DLSSNR 安装到启动壳所在目录通常不会生效，真正渲染游戏的主程序通常位于 Binaries\\Win64 目录下。\n\n你可以切换到检测到的主程序（推荐），也可以保留原选择。",
                        "The selected EXE appears to be an Unreal Engine top-level bootstrapper stub. Installing OptiScaler / DLSSNR next to the bootstrapper usually has no effect because the real game renderer runs from Binaries\\Win64.\n\nYou can switch to the detected main executable (recommended), or keep your original selection."),
                TextWrapping = TextWrapping.Wrap,
                Foreground = LauncherTheme.Brush("ThemeInk"),
                Margin = new Thickness(0, 0, 0, 14)
            });

            panel.Children.Add(new TextBlock
            {
                Text = isFolder ? L("所选文件夹", "Selected folder") : L("当前选择的 EXE", "Selected EXE"),
                Foreground = LauncherTheme.Brush("ThemeMuted"),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 0, 5)
            });
            var origBox = new Border
            {
                Background = LauncherTheme.Brush("ThemeSubtle"),
                BorderBrush = LauncherTheme.Brush("ThemeBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 12)
            };
            origBox.Child = new TextBlock
            {
                Text = redirect != null ? (redirect.OriginalPath ?? "") : "",
                Foreground = LauncherTheme.Brush("ThemeInk"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(origBox);

            panel.Children.Add(new TextBlock
            {
                Text = L("检测到的主程序（推荐）", "Detected main executable (recommended)"),
                Foreground = LauncherTheme.Brush("ThemeMuted"),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 0, 5)
            });

            ComboBox candidateCombo = null;
            if (redirect != null && redirect.Candidates != null && redirect.Candidates.Length > 1)
            {
                candidateCombo = new ComboBox { Margin = new Thickness(0, 0, 0, 16) };
                for (int i = 0; i < redirect.Candidates.Length; i++)
                {
                    var cand = redirect.Candidates[i];
                    var display = cand;
                    if (!string.IsNullOrEmpty(redirect.GameRoot) &&
                        cand.StartsWith(redirect.GameRoot.TrimEnd('\\', '/') + "\\", StringComparison.OrdinalIgnoreCase))
                    {
                        display = cand.Substring(redirect.GameRoot.TrimEnd('\\', '/').Length + 1);
                    }
                    candidateCombo.Items.Add(new ComboBoxItem { Content = display, Tag = cand, ToolTip = cand });
                }
                candidateCombo.SelectedIndex = 0;
                candidateCombo.SelectionChanged += delegate
                {
                    var item = candidateCombo.SelectedItem as ComboBoxItem;
                    if (item != null && item.Tag is string) dialogState.SelectedExe = (string)item.Tag;
                };
                panel.Children.Add(candidateCombo);
            }
            else
            {
                var targetBox = new Border
                {
                    Background = LauncherTheme.Brush("ThemeSubtle"),
                    BorderBrush = LauncherTheme.Brush("ThemeBorder"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 16)
                };
                targetBox.Child = new TextBlock
                {
                    Text = redirect != null ? (redirect.RecommendedExe ?? "") : "",
                    Foreground = LauncherTheme.Brush("ThemeInk"),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap
                };
                panel.Children.Add(targetBox);
            }

            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            var cancelBtn = new Button { Content = L("取消", "Cancel"), MinWidth = 84, Margin = new Thickness(4), IsCancel = true };
            cancelBtn.Click += delegate { dialogState.Decision = UeRedirectDecision.Cancel; dialog.DialogResult = false; };
            var keepBtn = new Button
            {
                Content = isFolder ? L("仅添加文件夹", "Keep folder only") : L("保留原选择", "Keep original"),
                MinWidth = 112,
                Margin = new Thickness(4)
            };
            keepBtn.Click += delegate { dialogState.Decision = UeRedirectDecision.KeepOriginal; dialog.DialogResult = true; };
            var switchBtn = new Button
            {
                Content = isFolder ? L("绑定主程序（推荐）", "Bind main EXE") : L("切换到主程序（推荐）", "Switch to main EXE"),
                MinWidth = 136,
                Margin = new Thickness(4)
            };
            DialogTheme.Primary(dialog, switchBtn);
            switchBtn.Click += delegate
            {
                if (candidateCombo != null)
                {
                    var item = candidateCombo.SelectedItem as ComboBoxItem;
                    if (item != null && item.Tag is string) dialogState.SelectedExe = (string)item.Tag;
                }
                dialogState.Decision = UeRedirectDecision.Switch;
                dialog.DialogResult = true;
            };

            buttons.Children.Add(cancelBtn);
            buttons.Children.Add(keepBtn);
            buttons.Children.Add(switchBtn);
            panel.Children.Add(buttons);
            DialogTheme.SetContent(dialog, panel);
            return dialog;
        }

        Window BuildUeRedirectDialogForSmoke(UeShippingRedirect redirect, bool isFolder)
        {
            UeRedirectDialogState unusedState;
            return CreateUeRedirectDialog(redirect, isFolder, out unusedState);
        }

        UeRedirectDecision PromptUeRedirect(UeShippingRedirect redirect, bool isFolder, out string selectedExe)
        {
            selectedExe = redirect != null ? redirect.RecommendedExe : null;
            if (redirect == null || string.IsNullOrEmpty(redirect.RecommendedExe)) return UeRedirectDecision.KeepOriginal;
            if (_window == null || !_window.IsVisible) return UeRedirectDecision.KeepOriginal;

            UeRedirectDialogState state;
            var dialog = CreateUeRedirectDialog(redirect, isFolder, out state);
            dialog.ShowDialog();
            selectedExe = state.SelectedExe;
            return state.Decision;
        }

        void AddFolderFromPath(string path)
        {
            if(_writeBusy || RejectWindowsApps(path) || !Directory.Exists(path))return;
            var root=Path.GetFullPath(path).TrimEnd('\\','/');
            if(root.EndsWith(":"))root+="\\";
            if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0){DialogTheme.Show(_window,L("请选择实际文件夹，不使用目录链接。","Select the actual folder rather than a directory link."),_window.Title);return;}
            var detectedSdk = PeProbe.ResolveRtxRemixSdkDir(root);
            if(!string.IsNullOrEmpty(detectedSdk)){AddRtxRemixSdkEntry(detectedSdk);return;}
            var rootLeaf = Path.GetFileName(root.TrimEnd('\\', '/'));
            var folderDisplayName = rootLeaf;
            if (GamePaths.IsGenericSubdirName(rootLeaf))
            {
                var inferred = GamePaths.InferGameRootFromDir(root);
                if (!string.IsNullOrEmpty(inferred))
                {
                    var inferredLeaf = Path.GetFileName(inferred.TrimEnd('\\', '/'));
                    if (!string.IsNullOrEmpty(inferredLeaf)) folderDisplayName = inferredLeaf;
                }
            }
            if (string.IsNullOrEmpty(folderDisplayName)) folderDisplayName = root;
            var game=_allGames.Find(g=>SamePath(g.RootDirectory,root));
            if(game==null || !game.HasExecutable)
            {
                var ueRedirect = UeBootstrapper.DetectForFolder(root);
                if (ueRedirect != null)
                {
                    string chosenExe;
                    var decision = PromptUeRedirect(ueRedirect, true, out chosenExe);
                    if (decision == UeRedirectDecision.Cancel) return;
                    if (decision == UeRedirectDecision.Switch && !string.IsNullOrEmpty(chosenExe))
                    {
                        var normExe = GamePaths.Normalize(chosenExe);
                        if (!string.IsNullOrEmpty(normExe) && GamePaths.CanUse(normExe))
                        {
                            RestoreHiddenPath(root);
                            RestoreHiddenPath(normExe);
                            if (game == null)
                            {
                                game = _allGames.Find(g => SamePath(g.Exe, normExe));
                            }
                            if (game == null)
                            {
                                game = new GameInfo
                                {
                                    Id = "manual:" + Guid.NewGuid().ToString("N"),
                                    Name = folderDisplayName,
                                    Root = root,
                                    Source = "Manual"
                                };
                                _allGames.Add(game);
                            }
                            else if (string.IsNullOrEmpty(game.Root))
                            {
                                game.Root = root;
                            }
                            game.Exe = normExe;
                            game.ExeOverride = true;
                            game.Installed = IsDirectoryInstalled(Path.GetDirectoryName(normExe));
                            if (!string.IsNullOrEmpty(game.Id)) { _hiddenGames.Remove(game.Id); _hiddenGameNames.Remove(game.Id); RefreshHiddenGamesButton(); }
                            SaveSettings();
                            SaveLibraryCache();
                            RecheckPackageComparison(game);
                            RefreshGameListView();
                            SelectGame(game);
                            return;
                        }
                    }
                }
            }
            RestoreHiddenPath(root);
            if(game==null){game=new GameInfo{Id="manual:"+Guid.NewGuid().ToString("N"),Name=folderDisplayName,Root=root,Source="Manual"};_allGames.Add(game);}
            SaveSettings();SaveLibraryCache();RefreshGameListView();SelectGame(game);
        }
        void AddRtxRemixMinecraftInstance()
        {
            try
            {
                string startDir = null;
                var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var roamingApp = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var cand1 = string.IsNullOrEmpty(localApp) ? null : Path.Combine(localApp, @"RtxRemixMinecraft\PrismLauncher\instances");
                var cand2 = string.IsNullOrEmpty(roamingApp) ? null : Path.Combine(roamingApp, @"PrismLauncher\instances");
                if (!string.IsNullOrEmpty(cand1) && Directory.Exists(cand1)) startDir = cand1;
                else if (!string.IsNullOrEmpty(cand2) && Directory.Exists(cand2)) startDir = cand2;

                var picked = FolderPicker.Pick(
                    _window,
                    L("选择 RTX Remix Minecraft 实例目录（或 .minecraft / remix-sdk 文件夹）",
                      "Select RTX Remix Minecraft instance folder (or .minecraft / remix-sdk folder)"),
                    startDir);
                if (string.IsNullOrEmpty(picked)) return;
                if (RejectWindowsApps(picked)) return;
                var sdkDir = PeProbe.ResolveRtxRemixSdkDir(picked);
                if (string.IsNullOrEmpty(sdkDir))
                {
                    DialogTheme.Show(
                        _window,
                        L("在所选目录中未检测到 RTX Remix for Minecraft 运行目录（需包含 remix-sdk\\remixbridge.dll 与 d3d9.dll / rtxio.dll）。\n\n请选择 PrismLauncher 实例文件夹、.minecraft 文件夹，或直接选择其中的 remix-sdk 文件夹。",
                          "No RTX Remix for Minecraft SDK directory (remix-sdk\\remixbridge.dll + d3d9.dll / rtxio.dll) was found in the selected folder.\n\nSelect the PrismLauncher instance folder, .minecraft folder, or the remix-sdk folder directly."),
                        _window.Title,
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }
                AddRtxRemixSdkEntry(sdkDir);
            }
            catch (Exception ex) { DialogTheme.Show(_window, ex.Message, _window.Title); }
        }
        void AddRtxRemixSdkEntry(string sdkDir)
        {
            if (_writeBusy || string.IsNullOrEmpty(sdkDir) || !Directory.Exists(sdkDir)) return;
            var sdkFull = Path.GetFullPath(sdkDir).TrimEnd('\\', '/');
            if ((File.GetAttributes(sdkFull) & FileAttributes.ReparsePoint) != 0)
            {
                DialogTheme.Show(_window, L("请选择实际文件夹，不使用目录链接。", "Select the actual folder rather than a directory link."), _window.Title);
                return;
            }
            var anchor = Path.Combine(sdkFull, "remixbridge.dll");
            var instDir = PeProbe.TryFindPrismInstanceDir(sdkFull);
            var rootDir = !string.IsNullOrEmpty(instDir) ? instDir : sdkFull;
            var displayName = PeProbe.TryReadPrismInstanceName(sdkFull);
            if (string.IsNullOrEmpty(displayName))
            {
                var baseName = Path.GetFileName(rootDir.TrimEnd('\\', '/'));
                displayName = (!string.IsNullOrEmpty(baseName) && !string.Equals(baseName, "remix-sdk", StringComparison.OrdinalIgnoreCase))
                    ? baseName
                    : "RTX Remix for Minecraft";
            }
            RestoreHiddenPath(sdkFull);
            RestoreHiddenPath(anchor);
            RestoreHiddenPath(rootDir);

            var game = _allGames.Find(g => SamePath(g.Exe, anchor) || (g.IsRtxRemixMinecraft && SamePath(g.RootDirectory, rootDir)));
            if (game == null)
            {
                string idHash;
                using (var sha = SHA256.Create())
                    idHash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(sdkFull.ToLowerInvariant()))).Replace("-", "").ToLowerInvariant().Substring(0, 12);
                game = new GameInfo
                {
                    Id = "rtxremix:manual-" + idHash,
                    Name = displayName,
                    Exe = anchor,
                    Root = rootDir,
                    Source = "RTX Remix",
                    TargetKind = "rtx-remix-mc"
                };
                _allGames.Add(game);
            }
            else
            {
                game.Exe = anchor;
                if (string.IsNullOrEmpty(game.Root)) game.Root = rootDir;
                if (string.IsNullOrEmpty(game.Name)) game.Name = displayName;
                game.TargetKind = "rtx-remix-mc";
                if (!string.IsNullOrEmpty(game.Id)) { _hiddenGames.Remove(game.Id); _hiddenGameNames.Remove(game.Id); RefreshHiddenGamesButton(); }
            }
            game.ExeOverride = true;
            game.Installed = IsDirectoryInstalled(sdkFull);
            SaveSettings();
            SaveLibraryCache();
            RecheckPackageComparison(game);
            RefreshGameListView();
            SelectGame(game);
        }
        void BindExecutable(GameInfo game,string path,bool promptUeRedirect=true)
        {
            if (RejectWindowsApps(path)) return;
            var normal=GamePaths.Normalize(path);
            if(game==null||string.IsNullOrEmpty(normal)||!GamePaths.CanUse(normal))return;
            string ueRoot=null;
            if(promptUeRedirect)
            {
                var ueRedirect=UeBootstrapper.DetectForExe(normal);
                if(ueRedirect!=null)
                {
                    string chosenExe;
                    var decision=PromptUeRedirect(ueRedirect,false,out chosenExe);
                    if(decision==UeRedirectDecision.Cancel)return;
                    if(decision==UeRedirectDecision.Switch&&!string.IsNullOrEmpty(chosenExe))
                    {
                        var switched=GamePaths.Normalize(chosenExe);
                        if(!string.IsNullOrEmpty(switched)&&GamePaths.CanUse(switched))
                        {
                            normal=switched;
                            ueRoot=ueRedirect.GameRoot;
                        }
                    }
                }
            }
            if(string.IsNullOrEmpty(game.Root))game.Root=!string.IsNullOrEmpty(ueRoot)?ueRoot:Path.GetDirectoryName(normal);
            game.Exe=normal;game.ExeOverride=true;
            var normalDir=Path.GetDirectoryName(normal);
            game.Installed=File.Exists(Path.Combine(normalDir,"amd-presr-install.txt"))||!string.IsNullOrEmpty(PeProbe.DetectInstalledMode(normalDir));
            RestoreHiddenPath(normal);
            if(!string.IsNullOrEmpty(game.Id)){_hiddenGames.Remove(game.Id);_hiddenGameNames.Remove(game.Id);RefreshHiddenGamesButton();}
            // Keep the existing ID, including legacy custom IDs, and every display override.
            SaveSettings();SaveLibraryCache();RefreshGameListView();SelectGame(game);
        }
        static BitmapImage ReadCover(string path)
        {
            if(new FileInfo(path).Length>32*1024*1024)throw new IOException("Select an image smaller than 32 MiB.");
            var absolute=new Uri(Path.GetFullPath(path),UriKind.Absolute);
            int width,height;
            using(var input=File.OpenRead(path)){
                var frame=BitmapFrame.Create(input,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
                width=frame.PixelWidth;height=frame.PixelHeight;
                if(width<1||height<1||width>32768||height>32768||(long)width*height>100000000)throw new IOException("Image dimensions are too large.");
            }
            var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
            if(width>=height)image.DecodePixelWidth=Math.Min(width,1024);else image.DecodePixelHeight=Math.Min(height,1024);
            image.CreateOptions=BitmapCreateOptions.IgnoreImageCache;
            image.UriSource=absolute;image.EndInit();image.Freeze();return image;
        }
        void EditSelectedGame()
        {
            if(_selectedGame==null||_writeBusy||_folderScan!=null)return;
            var game=_selectedGame;
            var dialog=CreateGameDetailsDialog(game);
            if(dialog.ShowDialog()==true){RefreshGameListView();SelectGame(game);}
        }
        Window CreateGameDetailsDialog(GameInfo game)
        {
            var dialog=DialogTheme.Create(_window,L("编辑游戏信息","Edit game details"),560);
            var panel=new StackPanel{Margin=new Thickness(22)};
            panel.Children.Add(new TextBlock{Text=L("显示名称","Display name"),Margin=new Thickness(0,0,0,7)});
            var name=new TextBox{Text=game.DisplayName,MaxLength=100};panel.Children.Add(name);
            var resetName=new Button{Content=L("恢复默认名称","Reset name"),HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,16)};
            resetName.Click+=delegate{name.Text=game.Name??"";};panel.Children.Add(resetName);
            var preview=new Image{Height=190,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left};panel.Children.Add(preview);
            string picked=null;bool resetCover=false;
            try{if(!string.IsNullOrEmpty(game.DisplayCover))preview.Source=ReadCover(game.DisplayCover);}catch{}
            var choose=new Button{Content=L("选择封面图片…","Choose cover image…"),Margin=new Thickness(0,10,8,12)};
            choose.Click+=delegate{
                var picker=new Microsoft.Win32.OpenFileDialog{Title=L("选择封面","Choose cover"),Filter="Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",CheckFileExists=true};
                if(picker.ShowDialog(dialog)==true)try{preview.Source=ReadCover(picker.FileName);picked=picker.FileName;resetCover=false;}catch(Exception ex){DialogTheme.Show(dialog,ex.Message,dialog.Title);}
            };
            var reset=new Button{Content=L("恢复默认图片","Reset image"),Margin=new Thickness(0,10,0,12)};
            reset.Click+=delegate{picked=null;resetCover=true;preview.Source=null;try{if(!string.IsNullOrEmpty(game.Cover))preview.Source=ReadCover(game.Cover);}catch{}};
            var images=new WrapPanel();images.Children.Add(choose);images.Children.Add(reset);panel.Children.Add(images);
            panel.Children.Add(new TextBlock{Text=EntryLocation(game),TextWrapping=TextWrapping.Wrap,Foreground=LauncherTheme.Brush("ThemeMuted"),Margin=new Thickness(0,0,0,16)});
            var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            buttons.Children.Add(new Button{Content=L("取消","Cancel"),IsCancel=true,Margin=new Thickness(4)});
            var save=new Button{Content=L("保存","Save"),Margin=new Thickness(4)};DialogTheme.Primary(dialog,save);
            save.Click+=delegate{
                if(string.IsNullOrWhiteSpace(name.Text))return;
                try{
                    string cover=resetCover?null:game.CustomCover;
                    if(picked!=null){
                        string key;using(var sha=SHA256.Create())key=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(game.Id))).Replace("-","").ToLowerInvariant();
                        var dir=Path.Combine(_settingsDir,"user-assets",key);Directory.CreateDirectory(dir);
                        var output=Path.Combine(dir,Guid.NewGuid().ToString("N")+".png");
                        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(ReadCover(picked)));
                        using(var stream=new FileStream(output,FileMode.CreateNew,FileAccess.Write))encoder.Save(stream);
                        cover=output;
                    }
                    game.CustomName=string.Equals(name.Text.Trim(),game.Name,StringComparison.Ordinal)?null:name.Text.Trim();game.CustomCover=cover;
                    SaveLibraryCache();dialog.DialogResult=true;
                }catch(Exception ex){DialogTheme.Show(dialog,ex.Message,dialog.Title);}
            };
            buttons.Children.Add(save);panel.Children.Add(buttons);DialogTheme.SetContent(dialog,panel);
            return dialog;
        }

        async void ScanExecutables()
        {
            if(_folderScan!=null){_folderScan.Cancel();return;}
            if(_selectedGame==null||_writeBusy||(_session!=null&&_session.IsRunning))return;
            var game=_selectedGame;var root=game.RootDirectory;
            if(string.IsNullOrEmpty(root)||!Directory.Exists(root)){
                root=FolderPicker.Pick(_window,L("选择要扫描的游戏文件夹","Select game folder to scan"),root);
                if(string.IsNullOrEmpty(root))return;game.Root=root;SaveLibraryCache();
            }
            var cancellation=new CancellationTokenSource();_folderScan=cancellation;
            SetBusy(true,"scan");RefreshLibraryActions();if(_progress!=null)_progress.IsIndeterminate=true;
            try{
                var result=await FolderGameScanner.ScanAsync(root,cancellation.Token,(dirs,exes)=>_window.Dispatcher.BeginInvoke(new Action(()=>{
                    if(ReferenceEquals(_folderScan,cancellation)&&_statusText!=null)_statusText.Text=L("扫描中：","Scanning: ")+dirs+L(" 个目录，"," folders, ")+exes+L(" 个程序"," executables");
                })));
                if(cancellation.IsCancellationRequested||!ReferenceEquals(_selectedGame,game))return;
                _folderScan=null;SetBusy(false,"");if(_progress!=null)_progress.IsIndeterminate=false;UpdatePrimaryButtonState();
                ChooseExecutable(game,result);
            }catch(Exception ex){if(!cancellation.IsCancellationRequested)DialogTheme.Show(_window,ex.Message,_window.Title);}
            finally{
                if(ReferenceEquals(_folderScan,cancellation)){_folderScan=null;SetBusy(false,"");if(_progress!=null)_progress.IsIndeterminate=false;UpdatePrimaryButtonState();}
                cancellation.Dispose();
            }
        }
        void ChooseExecutable(GameInfo game,FolderScanResult result)
        {
            var dialog=CreateExecutableDialog(result);
            if(dialog.ShowDialog()==true){var selected=(ExeCandidate)dialog.Tag;BindExecutable(game,selected.Path);}
        }
        Window CreateExecutableDialog(FolderScanResult result)
        {
            var dialog=DialogTheme.Create(_window,L("选择游戏启动程序","Choose game executable"),800);
            var panel=new StackPanel{Margin=new Thickness(22)};
            panel.Children.Add(new TextBlock{Text=(result.Partial?L("扫描已到限制，以下为部分结果。可缩小目录或再次扫描。\n","Scan reached a limit; these are partial results. Narrow the folder or scan again.\n"):"")+L("图形 API 是识别线索，不保证它是主程序或代理一定可用。请选择后确认。","Graphics API evidence is a clue, not proof of the rendering process or a working proxy. Review and confirm your choice."),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)});
            var all=new CheckBox{Content=new TextBlock{Text=L("显示全部 EXE（包括未识别 API 和辅助程序）","Show all EXEs (including unknown APIs and helper programs)"),TextWrapping=TextWrapping.Wrap}};panel.Children.Add(all);
            var list=new ListBox{Height=310,Margin=new Thickness(0,10,0,12)};ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);panel.Children.Add(list);
            var use=new Button{Content=L("使用此程序","Use this program"),IsEnabled=false,Margin=new Thickness(4)};DialogTheme.Primary(dialog,use);
            var artwork = new LocalArtwork.Scope(_window.Dispatcher);
            dialog.Closed += delegate { artwork.Replace(null); };
            Action populate=()=>{
                artwork.Replace(null);
                var requests = new List<LocalArtwork.Request>();
                list.Items.Clear();
                foreach(var item in result.Candidates){
                    if(all.IsChecked!=true&&(item.Apis.Length==0||item.Auxiliary||item.Architecture!="x64"))continue;
                    var row=new StackPanel();
                    row.Children.Add(new TextBlock{Text=item.FileName+"  ·  "+item.Architecture+"  ·  "+(item.Apis.Length==0?L("API 未识别","API unknown"):string.Join(" / ",item.Apis)),FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
                    row.Children.Add(new TextBlock{Text=item.RelativePath,TextWrapping=TextWrapping.Wrap,Foreground=LauncherTheme.Brush("ThemeMuted"),Margin=new Thickness(0,5,0,0)});
                    row.Children.Add(new TextBlock{Text=item.Auxiliary?L("辅助程序，通常不作为游戏入口","Helper program; usually not the game entry"):item.Evidence=="direct"?L("直接导入图形 API","Direct graphics API import"):item.Evidence=="delay"?L("延迟导入图形 API","Delayed graphics API import"):item.Evidence=="dependency"?L("本地依赖中发现图形 API","Graphics API found in a local dependency"):L("可能动态加载 API，请根据位置判断","May load APIs dynamically; review its location"),Foreground=LauncherTheme.Brush("ThemeMuted"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,0)});
                    var layout=new DockPanel();
                    var image=new Image{Width=28,Height=28,Margin=new Thickness(0,0,12,0),VerticalAlignment=VerticalAlignment.Top};DockPanel.SetDock(image,Dock.Left);layout.Children.Add(image);
                    requests.Add(new LocalArtwork.Request { Path=item.Path, Pixels=ArtworkPixels(28), Icon=true, Complete=icon=>image.Source=icon });
                    layout.Children.Add(row);
                    list.Items.Add(new ListBoxItem{Content=layout,Tag=item,ToolTip=item.Path});
                }
                artwork.Replace(requests);
                use.IsEnabled=false;
            };
            all.Checked+=(s,e)=>populate();all.Unchecked+=(s,e)=>populate();populate();
            if(list.Items.Count==0)all.IsChecked=true;
            if(result.Candidates.Length==0)panel.Children.Add(new TextBlock{Text=L("没有找到 EXE。文件夹条目会保留，可更换目录或稍后重试。","No EXE found. The folder entry is retained; choose another folder or try later."),TextWrapping=TextWrapping.Wrap});
            list.SelectionChanged+=(s,e)=>{var selected=list.SelectedItem as ListBoxItem;var exe=selected==null?null:selected.Tag as ExeCandidate;use.IsEnabled=exe!=null&&exe.Architecture=="x64";};
            var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            var locate=new Button{Content=L("打开所选位置","Open selected location"),Margin=new Thickness(4)};
            locate.Click+=delegate{var selected=list.SelectedItem as ListBoxItem;if(selected!=null)System.Diagnostics.Process.Start("explorer.exe","/select,\""+((ExeCandidate)selected.Tag).Path+"\"");};
            buttons.Children.Add(locate);buttons.Children.Add(new Button{Content=L("取消","Cancel"),IsCancel=true,Margin=new Thickness(4)});buttons.Children.Add(use);
            use.Click+=delegate{dialog.Tag=((ListBoxItem)list.SelectedItem).Tag;dialog.DialogResult=true;};
            panel.Children.Add(buttons);DialogTheme.SetContent(dialog,panel);
            return dialog;
        }
    }

    static class FolderPicker
    {
        [ComImport,Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]class FileOpenDialog{}
        [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem {void BindToHandler(IntPtr p,ref Guid b,ref Guid i,out IntPtr o);void GetParent(out IShellItem p);void GetDisplayName(uint type,out IntPtr name);void GetAttributes(uint mask,out uint attrs);void Compare(IShellItem other,uint hint,out int order);}
        [ComImport,Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog {
            [PreserveSig]int Show(IntPtr owner);void SetFileTypes(uint count,IntPtr types);void SetFileTypeIndex(uint index);void GetFileTypeIndex(out uint index);void Advise(IntPtr events,out uint cookie);void Unadvise(uint cookie);void SetOptions(uint options);void GetOptions(out uint options);void SetDefaultFolder(IShellItem folder);void SetFolder(IShellItem folder);void GetFolder(out IShellItem folder);void GetCurrentSelection(out IShellItem item);void SetFileName([MarshalAs(UnmanagedType.LPWStr)]string name);void GetFileName(out IntPtr name);void SetTitle([MarshalAs(UnmanagedType.LPWStr)]string title);void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)]string label);void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)]string label);void GetResult(out IShellItem item);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]static extern void SHCreateItemFromParsingName(string path,IntPtr bind,ref Guid iid,out IShellItem item);
        public static string Pick(Window owner,string title,string initial)
        {
            var dialog=(IFileDialog)new FileOpenDialog();IShellItem folder=null,result=null;
            try{
                dialog.SetOptions(0x20|0x40|0x800);dialog.SetTitle(title);
                if(!string.IsNullOrEmpty(initial)&&Directory.Exists(initial)){var iid=typeof(IShellItem).GUID;SHCreateItemFromParsingName(initial,IntPtr.Zero,ref iid,out folder);dialog.SetFolder(folder);}
                var hr=dialog.Show(new WindowInteropHelper(owner).Handle);if(hr==unchecked((int)0x800704c7))return null;if(hr!=0)Marshal.ThrowExceptionForHR(hr);
                dialog.GetResult(out result);IntPtr name;result.GetDisplayName(0x80058000,out name);
                try{return Marshal.PtrToStringUni(name);}finally{Marshal.FreeCoTaskMem(name);}
            }finally{if(result!=null)Marshal.ReleaseComObject(result);if(folder!=null)Marshal.ReleaseComObject(folder);Marshal.ReleaseComObject(dialog);}
        }
    }
}

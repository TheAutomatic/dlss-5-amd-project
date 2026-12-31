// STA smoke test for the WPF launcher (C# 5, compiled with the .NET Framework csc in CI).
// Loads RedOtter.exe, creates the main window with a throw-away settings folder and a fake
// library, then cycles light/dark x zh/en x the four install modes, the settings overlay and the
// 1020x660 minimum size. Fails (exit code 1) on any dispatcher exception or clipped key control, and
// writes PNG previews of every state into the output folder.
//
// Usage: launcher-smoke.exe <RedOtter.exe> <settingsDir> <outDir>
using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

static class LauncherSmoke
{
    static readonly List<string> Failures = new List<string>();
    static Window _window;
    static object _controller;
    static string _out;

    static T FindDialogChild<T>(DependencyObject root, Predicate<T> matches) where T : FrameworkElement
    {
        var item = root as T;
        if (item != null && matches(item)) return item;
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            var element = child as DependencyObject;
            if (element == null) continue;
            var found = FindDialogChild(element, matches);
            if (found != null) return found;
        }
        return null;
    }

    static bool PickPresetCard(Window dialog, string id)
    {
        var card = FindDialogChild<Border>(dialog, b => object.Equals(b.Tag, id));
        if (card == null) return false;
        card.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        return true;
    }

    static int CountDialogText(DependencyObject root, string exactText)
    {
        var count = 0;
        var tb = root as TextBlock;
        if (tb != null && (tb.Text == exactText || tb.Text == "⚠ " + exactText)) count++;
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            var element = child as DependencyObject;
            if (element != null) count += CountDialogText(element, exactText);
        }
        return count;
    }

    static string PanelLabelText(object content)
    {
        var panel = content as StackPanel;
        if (panel == null) return Convert.ToString(content);
        foreach (var child in panel.Children)
        {
            var tb = child as TextBlock;
            if (tb != null) return tb.Text;
        }
        return "";
    }

    static void PreviewFilterPresets(Window dialog, string theme, string lang)
    {
        Check(SelectPresetCategory(dialog, "universal"), "universal category is present and selectable");
        var selector = FindDialogChild<ComboBox>(dialog, c => c.Items.Cast<object>().OfType<ComboBoxItem>()
            .Any(item => object.Equals(item.Tag, "universal")));
        var generalItem = selector != null ? selector.SelectedItem as ComboBoxItem : null;
        Check(generalItem != null && generalItem.Content is string &&
            ((string)generalItem.Content).Contains("✦ ") &&
            ((string)generalItem.Content).Contains(lang == "zh" ? "通用 (3)" : "General (3)"),
            "universal category dropdown item displays sparkle star and count: " + theme + "-" + lang);
        if (generalItem == null) return;
        var firstCard = FindDialogChild<Border>(dialog, b => object.Equals(b.Tag, "al-feibi-filter-native-dual-realistic"));
        var cardParent = firstCard != null ? VisualTreeHelper.GetParent(firstCard) as StackPanel : null;
        Check(cardParent != null && cardParent.Children.Count > 0 && ReferenceEquals(cardParent.Children[0], firstCard),
            "universal parameters card is pinned first in list: " + theme + "-" + lang);
        var cardBorder = firstCard != null ? firstCard.BorderBrush as SolidColorBrush : null;
        Check(cardBorder != null && cardBorder.Color.A > 0, "universal parameters card displays restrained gold border: " + theme + "-" + lang);
        Check(PickPresetCard(dialog, "al-feibi-filter-native-dual-realistic"), "universal parameters card is present");
        var tier = FindDialogChild<ComboBox>(dialog, c => c.Name == "UniversalPresetTier");
        var effect = FindDialogChild<ComboBox>(dialog, c => c.Name == "UniversalPresetEffect");
        var notice = FindDialogChild<TextBlock>(dialog, c => c.Name == "UniversalPresetNotice");
        var export = FindDialogChild<Button>(dialog, c => c.Name == "PresetLibraryExport");
        var apply = FindDialogChild<Button>(dialog, c => c.Name == "PresetLibraryApply");
        Check(tier != null && effect != null && notice != null && export != null && apply != null, "universal chooser actions and disclaimer are present");
        if (tier == null || effect == null || notice == null || export == null || apply == null) return;
        var tierLabel = lang == "zh" ? "性能档位" : "Performance tier";
        var effectFirstItem = effect.SelectedItem as ComboBoxItem;
        Check(FindDialogChild<TextBlock>(dialog, c => c.Text == tierLabel) != null &&
            System.Windows.Automation.AutomationProperties.GetName(tier) == tierLabel &&
            object.Equals(tier.SelectedItem, lang == "zh" ? "请选择性能档位" : "Choose a performance tier") &&
            effectFirstItem != null && object.Equals(effectFirstItem.Content, lang == "zh" ? "请先选择性能档位" : "Choose a performance tier first"),
            "performance tier label and prompts are localized");
        var expectedNotice = lang == "zh"
            ? "预设参数为热心社区作者提供，仅作快速上手参考，因各游戏画面差异较大，不代表画质水准"
            : "Community-contributed presets are for quick-start reference only. Visual results vary across games and do not represent final image quality.";
        Check(notice.Text == expectedNotice, "universal parameters disclaimer is localized");
        Check(CountDialogText(dialog, expectedNotice) == 1, "universal disclaimer is not duplicated before selection: " + theme + "-" + lang);
        Check(!export.IsEnabled && !apply.IsEnabled && !effect.IsEnabled, "universal actions and effects disabled before choosing a tier");
        Pump(150);
        ShotWindow(dialog, "win-preset-universal-" + theme + "-" + lang);

        var tierNames = lang == "zh"
            ? new[] { "原生（最高画质）", "质量（高画质）", "平衡（画质与帧数均衡）", "性能（更高帧数）", "超级性能（最高帧数）" }
            : new[] { "Native (Highest quality)", "Quality (High quality)", "Balanced (Quality & FPS balanced)", "Performance (Higher FPS)", "Ultra Performance (Highest FPS)" };
        Check(tier.Items.Count == 6, "universal chooser has five performance tiers");
        if (tier.Items.Count != 6) return;
        for (var i = 0; i < tierNames.Length; i++)
            Check(object.Equals(tier.Items[i + 1], tierNames[i]), "correct tier order: " + tierNames[i]);
        tier.SelectedIndex = 3;
        Check(effect.Items.Count == 7 && effect.SelectedIndex == 0 && !export.IsEnabled && !apply.IsEnabled, "Balanced offers six effects plus placeholder and needs a selection");
        Pump(150);
        ShotWindow(dialog, "win-preset-universal-balanced-" + theme + "-" + lang);
        effect.SelectedIndex = 1;
        Check(export.IsEnabled, "export enabled after selecting a valid pair");
        Check(CountDialogText(dialog, expectedNotice) == 1, "universal disclaimer is not duplicated after selecting effect: " + theme + "-" + lang);
        tier.SelectedIndex = 4;
        Check(effect.Items.Count == 3 && effect.SelectedIndex == 0 && !export.IsEnabled && !apply.IsEnabled, "Performance offers two effects plus placeholder and resets prior selection");
        Pump(150);
        ShotWindow(dialog, "win-preset-universal-performance-" + theme + "-" + lang);

        // The full category selector must expose every category, regardless of locale/order.
        Check(SelectPresetCategory(dialog, "wuwa"), "Wuthering Waves category is present and selectable");
        Check(PickPresetCard(dialog, "al-feibi-wuwa-hyperreal"), "built-in Wuthering Waves daily preset is present");
        Pump(150);
        ShotWindow(dialog, "win-preset-wuwa-daily-" + theme + "-" + lang);
    }

    static bool SelectPresetCategory(Window dialog, string category)
    {
        var selector = FindDialogChild<ComboBox>(dialog, c => c.Items.Cast<object>().OfType<ComboBoxItem>()
            .Any(item => object.Equals(item.Tag, category)));
        if (selector == null) return false;
        selector.SelectedItem = selector.Items.Cast<object>().OfType<ComboBoxItem>()
            .First(item => object.Equals(item.Tag, category));
        return object.Equals(((ComboBoxItem)selector.SelectedItem).Tag, category);
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length < 3) { Console.Error.WriteLine("usage: launcher-smoke <exe> <settingsDir> <outDir>"); return 2; }
        _out = args[2];
        Directory.CreateDirectory(_out);
        var app = new Application();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e) {
            Fail("dispatcher exception: " + e.Exception);
            e.Handled = true;
        };
        try
        {
            var asm = Assembly.LoadFrom(Path.GetFullPath(args[0]));
            var paletteType = asm.GetType("OptScalerNR.Launcher.LauncherTheme", true);
            var normalize = paletteType.GetMethod("Normalize");
            foreach (var value in new[] { null, "", "unknown" })
                Check((string)normalize.Invoke(null, new object[] { value }) == "auto", "unknown appearance falls back to auto");
            foreach (var appearance in new[] { "auto", "light", "dark", "classic", "midnight" })
                Check((string)normalize.Invoke(null, new object[] { appearance }) == appearance, "appearance accepted: " + appearance);
            foreach (var appearance in new[] { "light", "dark", "classic", "midnight" }) {
                paletteType.GetMethod("Apply").Invoke(null, new object[] { appearance });
                foreach (var pair in new[] { new[] { "ThemeInk", "ThemeCardBg" }, new[] { "ThemeMuted", "ThemeCardBg" },
                    new[] { "ThemeHeroInk", "ThemeHeroBg" }, new[] { "ThemeHeroMuted", "ThemeHeroBg" },
                    new[] { "ThemeHeroInk", "ThemeHeroHover" }, new[] { "ThemeDanger", "ThemeDangerBg" } }) {
                    var a = (Color)paletteType.GetMethod("ColorOf").Invoke(null, new object[] { pair[0] });
                    var b = (Color)paletteType.GetMethod("ColorOf").Invoke(null, new object[] { pair[1] });
                    double x = Luminance(a), y = Luminance(b);
                    Check((Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05) >= 4.5, appearance + " contrast: " + pair[0]);
                }
            }
            var type = asm.GetType("OptScalerNR.Launcher.MainController", true);
            CheckPreferences(type, args[1]);
            CheckOpenRrFullSpoofOverrides(asm, args[1]);
            var classify = type.GetMethod("ClassifyGpu", BindingFlags.Static | BindingFlags.NonPublic);
            foreach (var sample in new[] {
                new[] { "AMD Radeon RX 9070 XT", "Rdna4" }, new[] { "AMD Radeon RX 7900 XTX", "Rdna3" },
                new[] { "AMD Radeon RX 6800", "Rdna2" }, new[] { "AMD Radeon 780M Graphics", "Rdna3" },
                new[] { "AMD Radeon(TM) 8060S Graphics", "Rdna3" }, new[] { "AMD Radeon RX 580", "OtherAmd" },
                new[] { "NVIDIA GeForce RTX 4090", "NonAmd" }, new[] { "Intel Arc B580", "NonAmd" },
                new[] { "Microsoft Basic Display Adapter", "Unknown" },
                new[] { "", "Unknown" }, new[] { (string)null, "Unknown" } })
                Check(classify.Invoke(null, new object[] { sample[0] }).ToString() == sample[1], "GPU family: " + sample[0]);
            var create = type.GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null,
                new[] { typeof(string[]), typeof(string) }, null);
            _window = (Window)create.Invoke(null, new object[] { new string[0], Path.GetFullPath(args[1]) });
            _controller = _window.Tag;
            _window.Width = 1240; _window.Height = 800;
            _window.WindowStartupLocation = WindowStartupLocation.Manual;
            _window.Left = 0; _window.Top = 0;
            _window.ShowActivated = false;
            app.MainWindow = _window;
            _window.Show();
            Pump(3500);
            WaitForInspection();

            var list = (ListBox)Find("GameList");
            CheckOpenRrFullSpoofController(asm);
            if (args.Length > 3 && args[3] == "community-links") {
                Invoke("SetTheme", "light");
                Invoke("SetLanguage", "zh");
                ((Button)Find("SettingsTab")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump(150);
                Shot("community-links-light-zh", false);
                return FinishSmoke();
            }
            if (args.Length > 3 && args[3] == "openrr-spoof") {
                return FinishSmoke();
            }
            if (args.Length > 3 && args[3] == "community-presets") {
                CheckCommunityPresets(asm);
                return FinishSmoke();
            }
            if (args.Length > 3 && args[3] == "proxy-modes") {
                CheckProxyModes(args[1]);
                return FinishSmoke();
            }
            if (args.Length > 3 && args[3] == "ue-bootstrap") {
                CheckUeBootstrapperAndTriage(args[1]);
                return FinishSmoke();
            }
            if (args.Length > 3 && args[3] == "updates-center") {
                CheckUpdatesCenter();
                return FinishSmoke();
            }
            Check(_window.FindName("ShowAdvancedOptions") == null, "Settings advanced toggle removed");
            Check(_window.Icon != null, "embedded window icon loaded");
            Check(((Image)Find("AppTitleIcon")).Source != null, "embedded title-bar icon loaded");
            Check(((Image)Find("SettingsBrandIcon")).Source != null, "embedded settings brand icon loaded");
            foreach (var name in new[] { "AdvancedProxySection", "AdvancedInstallSection", "AdvancedProfilesSection", "AdvancedLogSection" })
                Check(((FrameworkElement)Find(name)).IsVisible, "section visible by default: " + name);
            Check(((StackPanel)Find("ProfilesCardBody")).IsVisible, "OptiScaler config always expanded");
            Check(((Border)Find("StyleShareBar")).IsVisible && ((ComboBox)Find("AsiProfileCombo")).IsVisible, "look sharing and dlssnr profiles always visible");
            Check(((StackPanel)Find("InstallLogCardBody")).Visibility == Visibility.Collapsed, "log default collapsed");
            foreach (var removed in new[] { "ProfilesExpandButton", "ProfilesSummary", "ProfilesChevron" })
                Check(_window.FindName(removed) == null, "OptiScaler collapse control removed: " + removed);
            Check(!string.IsNullOrEmpty(((TextBlock)Find("LogPreviewHeading")).Text), "collapsed log state shown");
            var settingsPath = Path.Combine(args[1], "settings.json");
            var settings = File.ReadAllText(settingsPath);
            foreach (var oldValue in new[] { "false", "true" }) {
                File.WriteAllText(settingsPath, settings.TrimEnd().TrimEnd('}') + ",\"ShowAdvancedOptions\":" + oldValue + ",\"OptiScalerConfigExpanded\":" + oldValue + "}");
                Call("LoadSettings");
                Check(((StackPanel)Find("ProfilesCardBody")).IsVisible && ((StackPanel)Find("AdvancedProxySection")).IsVisible,
                    "legacy advanced and profile collapse keys ignored: " + oldValue);
            }
            Call("SaveSettings");
            Check(!File.ReadAllText(settingsPath).Contains("ShowAdvancedOptions"), "legacy advanced key no longer saved");
            Check(!File.ReadAllText(settingsPath).Contains("OptiScalerConfigExpanded"), "obsolete profile collapse key no longer saved");
            Check(list.Items.Count >= 2, "fake library loaded (" + list.Items.Count + " items)");
            SelectGame(list, false);
            var decisionsForGpu = Member(_controller, "_decisions");
            SetMember(decisionsForGpu, "DlssnrGpu", "rdna4");
            Call("SelectGame", Member(_controller, "_selectedGame"));
            WaitForInspection();
            Check(object.Equals(Member(decisionsForGpu, "DlssnrGpu"), "rdna4"), "same game retains explicit GPU layout");
            Check(SelectGame(list, true) && Member(decisionsForGpu, "DlssnrGpu") == null, "switching game clears explicit GPU layout");
            SelectGame(list, false);
            CheckProfileStores(args[1]);
            ((TextBox)Find("LogView")).Clear();
            Check(((TextBlock)Find("LogPreviewHeading")).Text.Contains("暂无") || ((TextBlock)Find("LogPreviewHeading")).Text == "No log entries", "empty log summarized");
            Call("AppendLog", "Smoke install result"); Pump(150);
            Check(((TextBlock)Find("LogPreviewHeading")).Text.Contains("1"), "log summary updates while collapsed");

            var backendChecked = ((CheckBox)Find("MochiCheck")).IsChecked;
            var backendReason = ((TextBlock)Find("MochiReason")).Text;
            foreach (var appearance in new[] { "classic", "midnight", "light", "dark" }) {
                Invoke("SetTheme", appearance);
                Check(((Border)Find("MochiCard")).BorderThickness == new Thickness(appearance == "classic" ? 0 : 1), "card border follows appearance: " + appearance);
                Check(((Border)Find("MochiBadge")).BorderThickness == new Thickness(0), "status is borderless: " + appearance);
                var pending = (Border)Find("PendingActionsCard");
                Check(pending.BorderThickness == new Thickness(appearance == "classic" ? 0 : 1), "pending card uses standard border: " + appearance);
                Check(((SolidColorBrush)pending.Background).Color == ((SolidColorBrush)_window.FindResource("ThemeCardBg")).Color, "pending card uses normal surface: " + appearance);
                Check(((SolidColorBrush)((TextBlock)Find("ModelImportText")).Foreground).Color == ((SolidColorBrush)_window.FindResource("ThemeInk")).Color, "pending title uses normal ink: " + appearance);
                Check(((SolidColorBrush)((TextBlock)Find("OpenRrUnsupportedText")).Foreground).Color == ((SolidColorBrush)_window.FindResource("ThemeMuted")).Color, "game-trait lock uses muted ink: " + appearance);
                Check(((SolidColorBrush)((Border)Find("OpenRrUnsupportedBar")).Background).Color.A == 0, "game-trait lock is unfilled: " + appearance);
                Check(((CheckBox)Find("MochiCheck")).IsChecked == backendChecked, "appearance preserves backend selection: " + appearance);
                Check(((TextBlock)Find("MochiReason")).Text == backendReason, "appearance preserves backend status: " + appearance);
            }

            foreach (var theme in new[] { "light", "dark" })
            {
                Invoke("SetTheme", theme);
                foreach (var lang in new[] { "zh", "en" })
                {
                    Invoke("SetLanguage", lang);
                    SelectGame(list, false);
                    CheckMochizukiImportCopy(lang);
                    foreach (var mode in new[] { "ModeOptiScalerRadio", "ModeStandaloneRadio", "ModeReShadeRadio" })
                    {
                        ((RadioButton)Find(mode)).IsChecked = true;
                        Pump(400);
                        AssertLayout(theme + "-" + lang + "-" + mode);
                        if (mode == "ModeStandaloneRadio") Check(((FrameworkElement)Find("StandaloneModeCard")).IsVisible, "standalone settings remain visible");
                        if (mode == "ModeReShadeRadio") Check(((FrameworkElement)Find("ReShadeModeCard")).IsVisible, "ReShade settings remain visible");
                        Check(((FrameworkElement)Find("OptiScalerInstallExtras")).IsVisible == (mode == "ModeOptiScalerRadio"), "OptiScaler extras remain mode-specific: " + mode);
                        Shot(theme + "-" + lang + "-" + mode.Replace("Mode", "").Replace("Radio", "").ToLowerInvariant());
                    }
                    ((RadioButton)Find("ModeOptiScalerRadio")).IsChecked = true;
                    if (SelectGame(list, true))
                    {
                        Pump(600);
                        Check(((FrameworkElement)Find("RtxRemixMcModeCard")).IsVisible, theme + "-" + lang + ": RTX Remix MC card visible");
                        Check(!((FrameworkElement)Find("ModeCardsGrid")).IsVisible, theme + "-" + lang + ": mode cards hidden for RTX Remix MC");
                        Check(((FrameworkElement)Find("CameraFiltersCard")).IsVisible && ((CheckBox)Find("CameraFiltersToggle")).IsEnabled, theme + "-" + lang + ": CameraFilters enabled in RTX Remix MC");
                        AssertLayout(theme + "-" + lang + "-rtxmc");
                        Shot(theme + "-" + lang + "-rtxremixmc");
                    }
                    else Fail("no RTX Remix MC entry in the fake library");
                    CheckEnglish(lang);
                }
                // Settings overlay + Esc close.
                SelectGame(list, false);
                ((Button)Find("SettingsTab")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Pump(300);
                Check(((FrameworkElement)Find("SettingsPage")).IsVisible, theme + ": settings overlay opens");
                Shot(theme + "-en-settings");
                ((Button)Find("SettingsCloseButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Pump(200);
                Check(!((FrameworkElement)Find("SettingsPage")).IsVisible, theme + ": settings overlay closes");
            }

            foreach (var theme in new[] { "classic", "midnight" }) {
                Invoke("SetTheme", theme);
                Invoke("SetLanguage", "zh");
                SelectGame(list, false);
                ((RadioButton)Find("ModeOptiScalerRadio")).IsChecked = true;
                Pump(400);
                var reasonBeforeRefresh = ((TextBlock)Find("MochiReason")).Text;
                _controller.GetType().GetMethod("RefreshInspectionText", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(_controller, null);
                Console.WriteLine("BACKEND " + theme + ": selected=" + ((CheckBox)Find("MochiCheck")).IsChecked + ", before=" + reasonBeforeRefresh + ", refreshed=" + ((TextBlock)Find("MochiReason")).Text);
                Pump(300);
                AssertLayout(theme + "-zh-optiscaler");
                Shot(theme + "-zh-optiscaler");
                ((Button)Find("SettingsTab")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Pump(300);
                Shot(theme + "-zh-settings");
                ((Button)Find("SettingsCloseButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                var toggle = (Button)Find("ThemeToggle");
                toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Pump(200);
                Check(toggle.ContextMenu.IsOpen && toggle.ContextMenu.Items.Count == 5, "appearance menu opens");
                foreach (MenuItem item in toggle.ContextMenu.Items)
                    Check(item.IsChecked == ((string)item.Tag == theme), "appearance menu selection: " + item.Tag);
                toggle.ContextMenu.IsOpen = false;
                Invoke("SetLanguage", "en");
                Shot(theme + "-en-optiscaler");
                ((Button)Find("SettingsTab")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Pump(200);
                Shot(theme + "-en-settings");
                ((Button)Find("SettingsCloseButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }

            // Minimum window size: every key control must stay inside the window.
            foreach (var theme in new[] { "light", "dark" })
            {
                Invoke("SetTheme", theme);
                foreach (var lang in new[] { "zh", "en" })
                {
                    Invoke("SetLanguage", lang);
                    _window.Width = _window.MinWidth; _window.Height = _window.MinHeight;
                    Pump(600);
                    Check(Math.Abs(_window.ActualWidth - 1020) < 1 && Math.Abs(_window.ActualHeight - 660) < 1,
                        "min size is 1020x660 (got " + _window.ActualWidth + "x" + _window.ActualHeight + ")");
                    AssertLayout("min-" + theme + "-" + lang);
                    Shot("min-" + theme + "-" + lang);
                }
            }
            // Preview images used by the PR description.
            _window.Width = 1240; _window.Height = 800;
            Invoke("SetLanguage", "zh");
            SelectGame(list, false);
            foreach (var theme in new[] { "light", "dark" }) { Invoke("SetTheme", theme); Pump(500); Preview("preview-" + theme + "-zh"); }
            Invoke("SetLanguage", "en");
            foreach (var theme in new[] { "light", "dark" }) { Invoke("SetTheme", theme); Pump(500); Preview("preview-" + theme + "-en"); }

            // Preset Library dialog & main-card previews (light/dark x zh/en).
            foreach (var theme in new[] { "light", "dark" })
            {
                Invoke("SetTheme", theme);
                foreach (var lang in new[] { "zh", "en" })
                {
                    Invoke("SetLanguage", lang);
                    Pump(250);
                    var presetDialog = (Window)Call("BuildPresetLibraryDialog");
                    Check(presetDialog != null, "BuildPresetLibraryDialog produced a window: " + theme + "-" + lang);
                    if (presetDialog != null)
                    {
                        presetDialog.WindowStartupLocation = WindowStartupLocation.Manual;
                        presetDialog.Left = -3000; presetDialog.Top = -3000;
                        presetDialog.Show();
                        Pump(300);
                        ShotWindow(presetDialog, "win-preset-lib-" + theme + "-" + lang);
                        PreviewFilterPresets(presetDialog, theme, lang);
                        presetDialog.Close();
                        Pump(100);
                    }
                }
            }
            // Cutscene lives in the separately hot-updated overlay, not the
            // built-in offline catalog. Exercise the actual checked-in overlay.
            var overlayPath = Environment.GetEnvironmentVariable("REDOTTER_SMOKE_PRESET_OVERLAY");
            Check(!string.IsNullOrEmpty(overlayPath) && File.Exists(overlayPath), "checked-in preset overlay fixture available");
            if (!string.IsNullOrEmpty(overlayPath) && File.Exists(overlayPath)) {
                var presetsType = asm.GetType("OptScalerNR.Launcher.BuiltInAsiPresets", true);
                try {
                    Check((bool)presetsType.GetMethod("LoadOverlay").Invoke(null, new object[] { overlayPath }), "load checked-in preset overlay");
                    foreach (var lang in new[] { "zh", "en" }) {
                        Invoke("SetLanguage", lang);
                        var overlayDialog = (Window)Call("BuildPresetLibraryDialog");
                        overlayDialog.WindowStartupLocation = WindowStartupLocation.Manual;
                        overlayDialog.Left = -3000; overlayDialog.Top = -3000;
                        overlayDialog.Show(); Pump(300);
                        Check(SelectPresetCategory(overlayDialog, "wuwa"), "overlay Wuthering Waves category selectable: " + lang);
                        Check(PickPresetCard(overlayDialog, "al-feibi-wuwa-cutscene"), "Wuthering Waves cutscene preset is present: " + lang);
                        Pump(150);
                        ShotWindow(overlayDialog, "win-preset-wuwa-cutscene-light-" + lang);
                        overlayDialog.Close(); Pump(100);
                    }
                } finally {
                    presetsType.GetMethod("ResetOverlay").Invoke(null, null);
                }
            }
            var shareBar = Find("StyleShareBar") as FrameworkElement;
            if (shareBar != null) shareBar.BringIntoView();
            Invoke("SetTheme", "dark");
            foreach (var lang in new[] { "zh", "en" })
            {
                Invoke("SetLanguage", lang);
                if (shareBar != null) shareBar.BringIntoView();
                Pump(300);
                Shot("win-presets-card-dark-" + lang, false);
            }
            Invoke("SetTheme", "light");
            Invoke("SetLanguage", "zh");
            ((RadioButton)Find("ModeOptiScalerRadio")).IsChecked = true;
            ((CheckBox)Find("MochiCheck")).IsChecked = true;
            _controller.GetType().GetMethod("RefreshInspectionText", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(_controller, null);
            Preview("restored-light-zh");
            CheckProfileRows("zh");
            double previousY = -1;
            foreach (var name in new[] { "AdvancedProxySection", "AdvancedInstallSection", "AdvancedProfilesSection", "AdvancedLogSection" }) {
                var card = (FrameworkElement)Find(name);
                var y = card.TranslatePoint(new Point(), (UIElement)((ScrollViewer)Find("DetailsScroll")).Content).Y;
                Check(y > previousY, "main-page card order: " + name);
                previousY = y;
            }
            Invoke("SetTheme", "dark"); Preview("restored-dark-zh");
            Invoke("SetTheme", "light");
            _window.Width = 1020; Pump(300); Preview("restored-narrow-light-zh");
            _window.Width = 1240; Pump(300);
            string selectedProxy = (string)Member(_controller, "CurrentSelectedProxy");
            var recommendations = Member(_controller, "_recommendations");
            var matchProxy = recommendations.GetType().GetMethod("Match");
            var gameType = matchProxy.GetParameters()[0].ParameterType;
            var silverPalaceGame = Activator.CreateInstance(gameType);
            gameType.GetField("Name").SetValue(silverPalaceGame, "白银之城");
            var silverPalaceProxy = matchProxy.Invoke(recommendations, new[] { silverPalaceGame });
            Check(silverPalaceProxy != null && (string)Member(silverPalaceProxy, "Preferred") == "winmm.dll" &&
                (bool)Member(silverPalaceProxy, "IsOverride"), "Silver Palace has a built-in winmm.dll recommendation by title");
            gameType.GetField("Name").SetValue(silverPalaceGame, "Game");
            gameType.GetField("Exe").SetValue(silverPalaceGame, @"D:\SilverPalace\Game.exe");
            silverPalaceProxy = matchProxy.Invoke(recommendations, new[] { silverPalaceGame });
            Check(silverPalaceProxy != null && (string)Member(silverPalaceProxy, "Id") == "silver-palace",
                "Silver Palace proxy recommendation also matches the game folder");
            Invoke("SelectProxy", "winmm.dll");
            Invoke("UpdateProxyRecommendation", null);
            Check((string)Member(_controller, "CurrentSelectedProxy") == selectedProxy, "proxy automatically returns to Wiki recommendation");
            ((RadioButton)Find("PillVersion")).IsChecked = true;
            Invoke("UpdateProxyRecommendation", null);
            Check((string)Member(_controller, "CurrentSelectedProxy") == "version.dll", "saved manual proxy takes precedence");
            ((Button)Find("UseRecommendationButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check((string)Member(_controller, "CurrentSelectedProxy") == selectedProxy, "Use suggestion restores Wiki recommendation");
            Check(((StackPanel)Find("InstallLogCardBody")).Visibility == Visibility.Collapsed, "always-expanded profiles leave log collapsed");
            ((Button)Find("InstallLogExpandButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump(300);
            Check(!File.ReadAllText(settingsPath).Contains("OptiScalerConfigExpanded") && File.ReadAllText(settingsPath).Contains("\"InstallLogExpanded\":true"), "only log expansion persisted");
            Call("LoadSettings");
            Check(((StackPanel)Find("ProfilesCardBody")).IsVisible && ((StackPanel)Find("InstallLogCardBody")).IsVisible, "card expansion restored from settings");
            foreach (var name in new[] { "AdvancedProxySection", "AdvancedInstallSection", "AdvancedProfilesSection", "AdvancedLogSection" })
                Check(((FrameworkElement)Find(name)).IsVisible, "expanded section visible: " + name);
            Check((string)Member(_controller, "CurrentSelectedProxy") == selectedProxy, "card expansion preserves proxy selection");
            Check(((StackPanel)Find("ProxyDetails")).Visibility == Visibility.Visible, "proxy selector always expanded");
            Preview("restored-expanded-light-zh");
            CheckProfileRows("zh");
            Check(!((Button)Find("ProxyChangeButton")).IsVisible, "proxy collapse action removed");
            Preview("advanced-proxy-light-zh");
            ((Button)Find("ProfileMoreButton")).BringIntoView(); Pump(300);
            ((Button)Find("ProfileMoreButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump(300);
            Check(((Popup)Find("ProfileMorePopup")).IsOpen, "profile overflow opens");
            Shot("advanced-profiles-menu-light-zh");
            var menuRoot = (FrameworkElement)((Popup)Find("ProfileMorePopup")).Child;
            var menuBitmap = new RenderTargetBitmap((int)Math.Ceiling(menuRoot.ActualWidth), (int)Math.Ceiling(menuRoot.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            menuBitmap.Render(menuRoot);
            var menuEncoder = new PngBitmapEncoder();
            menuEncoder.Frames.Add(BitmapFrame.Create(menuBitmap));
            using (var fs = File.Create(Path.Combine(_out, "profile-overflow-light-zh.png"))) menuEncoder.Save(fs);
            ((Popup)Find("ProfileMorePopup")).IsOpen = false;
            _window.Width = 1020; Pump(200);
            foreach (var lang in new[] { "zh", "en" }) {
                Invoke("SetLanguage", lang);
                ((FrameworkElement)Find("AdvancedProfilesSection")).BringIntoView(); Pump(200);
                foreach (var pair in new[] { new[] { "ProfileMoreButton", "ProfileMorePopup" }, new[] { "AsiProfileMoreButton", "AsiProfileMorePopup" }, new[] { "CfProfileMoreButton", "CfProfileMorePopup" } }) {
                    ((Button)Find(pair[0])).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump(200);
                    var popup = (Popup)Find(pair[1]);
                    var popupRoot = (FrameworkElement)popup.Child;
                    var root = (FrameworkElement)_window.Content;
                    var left = root.PointFromScreen(popupRoot.PointToScreen(new Point()));
                    var right = root.PointFromScreen(popupRoot.PointToScreen(new Point(popupRoot.ActualWidth, popupRoot.ActualHeight)));
                    var bounds = new Rect(left, right);
                    Check(bounds.Left >= 0 && bounds.Right <= root.ActualWidth + 1, "overflow fits narrow window: " + lang + pair[1] + " bounds=" + bounds + " window=" + root.ActualWidth + "x" + root.ActualHeight);
                    Check(bounds.Top >= 0 && bounds.Bottom <= root.ActualHeight + 1, "overflow fits narrow window vertically: " + lang + pair[1] + " bounds=" + bounds + " window=" + root.ActualWidth + "x" + root.ActualHeight);
                    var windowBitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    windowBitmap.Render(root);
                    var popupBitmap = new RenderTargetBitmap((int)Math.Ceiling(popupRoot.ActualWidth), (int)Math.Ceiling(popupRoot.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    popupBitmap.Render(popupRoot);
                    var visual = new DrawingVisual();
                    using (var drawing = visual.RenderOpen()) {
                        drawing.DrawImage(windowBitmap, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                        drawing.DrawImage(popupBitmap, bounds);
                    }
                    var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(visual);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var fs = File.Create(Path.Combine(_out, "narrow-" + pair[1] + "-" + lang + ".png"))) encoder.Save(fs);
                    popup.IsOpen = false;
                }
                var styleButton = (Button)Find("StyleInButton");
                styleButton.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Check(styleButton.ActualWidth >= styleButton.DesiredSize.Width - 1, "shared look label fits: " + lang);
                Preview("restored-expanded-narrow-light-" + lang);
                CheckProfileRows(lang);
            }
            Invoke("SetLanguage", "zh"); _window.Width = 1240; Pump(200);
            ((Button)Find("InstallLogExpandButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(!File.ReadAllText(settingsPath).Contains("OptiScalerConfigExpanded") && File.ReadAllText(settingsPath).Contains("\"InstallLogExpanded\":false"), "only log collapse persisted");
            Call("LoadSettings");
            Check(((StackPanel)Find("ProfilesCardBody")).IsVisible && ((StackPanel)Find("InstallLogCardBody")).Visibility == Visibility.Collapsed, "log collapse restored without hiding profiles");
            Invoke("SelectProxy", "");
            Check(((Button)Find("ProxyRequiredButton")).IsVisible, "missing proxy action remains visible");
            ((Button)Find("ProxyRequiredButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(((StackPanel)Find("ProxyDetails")).IsVisible, "missing proxy action reveals selector");
            Invoke("SelectProxy", selectedProxy);
            Check(!((Button)Find("LangZh")).IsVisible && !((Button)Find("LangEn")).IsVisible, "language buttons removed from title bar");
            Check(((ComboBox)Find("LangCombo")).Items.Count == 2, "language selector retained in Settings");
            Check(((TextBlock)Find("MochiHint")).Visibility == Visibility.Collapsed, "duplicate backend hints hidden");
            Check(((Border)Find("BeforeInstallChecklist")).IsVisible, "prerequisite checklist visible");
            Check(!((Border)Find("BeforeInstallChecklist")).IsAncestorOf((Border)Find("OpenRrUnsupportedBar")), "game-trait lock is outside pending actions");
            Check(((Border)Find("BackendSection")).IsAncestorOf((Border)Find("OpenRrUnsupportedBar")), "game-trait lock is in quality plugins");
            Check(((System.Windows.Documents.Hyperlink)Find("WikiDetailsLink")).NavigateUri.Scheme == "https", "Wiki details use a navigable URL");
            Call("SetStatus", "库已刷新", "Library refreshed");
            Invoke("SetLanguage", "en");
            Check(((TextBlock)Find("StatusText")).Text == "Library refreshed", "specific status localizes");
            Call("SetStatus", "success", "success");
            Call("RefreshStatusLanguage");
            Pump(50);
            Check(((TextBlock)Find("StatusText")).Text == "", "generic success hidden");
            Check(!((FrameworkElement)Find("StatusLed")).IsVisible, "no lone status dot without text");
            Call("SetStatus", "库已刷新", "Library refreshed");
            Pump(50);
            Check(((FrameworkElement)Find("StatusLed")).IsVisible, "specific status retains dot");
            Call("SetStatus", "", "");
            Check(!((FrameworkElement)Find("ModeStandaloneTag")).IsVisible && !((FrameworkElement)Find("ModeReShadeTag")).IsVisible, "redundant mode badges removed");
            foreach (var name in new[] { "MochiHotkeysButton", "MochiShareCodeButton", "CfFeedbackButton", "CfPresetButton", "UnlockOpenRrBtn" }) {
                var button = (Button)Find(name);
                Check(button.BorderThickness == new Thickness(0) && ((SolidColorBrush)button.Background).Color.A == 0, "secondary action is borderless: " + name);
            }
            Check(((Button)Find("ModelImportButton")).BorderThickness == new Thickness(1), "pending model action uses rounded secondary button");

            var selectedGame = Member(_controller, "_selectedGame");
            var cacheDir = Member(_controller, "_nativeDlssdCacheDir");
            var cacheValue = Member(_controller, "_nativeDlssdCacheVal");
            SetMember(_controller, "_nativeDlssdCacheDir", Path.GetDirectoryName((string)Member(selectedGame, "Exe")));
            SetMember(_controller, "_nativeDlssdCacheVal", true);
            Call("ApplyModeVisibility");
            foreach (var lang in new[] { "zh", "en" }) {
                Invoke("SetLanguage", lang);
                foreach (var gpu in new[] { new[] { "AMD Radeon RX 9070 XT", "9070xt" }, new[] { "AMD Radeon RX 6800", "6800" }, new[] { "", "unknown" }, new[] { "AMD Radeon RX 7900 XTX", "7900xtx" } }) {
                    Invoke("SetDetectedAdapter", gpu[0]);
                    var mochiHint = (TextBlock)Find("MochiDescription");
                    var openRrHint = (TextBlock)Find("OpenRrDescription");
                    Check((mochiHint.Visibility == Visibility.Collapsed) == (gpu[1] == "9070xt" || gpu[1] == "7900xtx"), "Mochizuki applicability: " + gpu[1]);
                    Check((openRrHint.Visibility == Visibility.Collapsed) == (gpu[1] == "9070xt"), "OpenRR applicability: " + gpu[1]);
                    var expectedColor = (SolidColorBrush)_window.FindResource(gpu[1] == "6800" ? "ThemeWarning" : "ThemeMuted");
                    if (openRrHint.Visibility == Visibility.Visible) Check(((SolidColorBrush)openRrHint.Foreground).Color == expectedColor.Color, "GPU hint severity: " + gpu[1]);
                    ((ScrollViewer)Find("DetailsScroll")).ScrollToTop(); Pump(250);
                    AssertLayout("gpu-light-" + lang + "-" + gpu[1]);
                    Shot("gpu-light-" + lang + "-" + gpu[1]);
                }
                ((Button)Find("InstallLogExpandButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                ((StackPanel)Find("ProxyDetails")).Visibility = Visibility.Visible;
                Preview("density-advanced-light-" + lang);
                ((Button)Find("InstallLogExpandButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }

            var inspection = Member(_controller, "_lastInspectResult");
            var savedPackageRoot = Member(inspection, "PackageRoot");
            SetMember(inspection, "PackageRoot", Path.GetDirectoryName(args[0]));
            var backend = ((Array)Member(inspection, "Backends")).GetValue(0);
            var savedMissing = Member(backend, "MissingPackageFiles");
            var savedHints = Member(backend, "Hints");
            SetMember(backend, "MissingPackageFiles", new[] { "runtime.dll", "runtime.dll" });
            SetMember(backend, "Hints", new string[0]);
            Call("RefreshModelImportBar");
            Check(((StackPanel)Find("MissingPackageItems")).Children.Count == 1, "duplicate missing components deduplicated");
            Check(((TextBlock)((DockPanel)((StackPanel)Find("MissingPackageItems")).Children[0]).Children[1]).Text.Contains("runtime.dll"), "component checklist identifies missing file");
            var packageRow = (DockPanel)((StackPanel)Find("MissingPackageItems")).Children[0];
            Check(!((TextBlock)packageRow.Children[1]).Text.Contains("⚠") && ((SolidColorBrush)((TextBlock)packageRow.Children[1]).Foreground).Color == ((SolidColorBrush)_window.FindResource("ThemeInk")).Color, "package title is calm normal ink");
            Check(((Button)packageRow.Children[0]).BorderThickness == new Thickness(1), "package action is a proper secondary button");
            ((Button)Find("PrimaryButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check((bool)Member(_controller, "_pendingActionsWarned") && Member(_controller, "_session") == null && !(bool)Member(_controller, "_writeBusy"), "missing component click warns without starting install");
            Check(((Border)Find("PendingActionsCard")).HasAnimatedProperties, "warning pulses after blocked click");
            Call("RefreshModelImportBar");
            Check((bool)Member(_controller, "_pendingActionsWarned"), "warning survives inspection presentation refresh");
            SetMember(backend, "MissingPackageFiles", new string[0]);
            Call("RefreshModelImportBar");
            Check(((Border)Find("BeforeInstallChecklist")).Visibility == Visibility.Collapsed, "no prerequisites means no checklist");
            Check(!((TextBlock)Find("ModelImportRequirement")).IsVisible, "model filename detail hides with resolved item");
            Check(!(bool)Member(_controller, "_pendingActionsWarned") && !((Border)Find("PendingActionsCard")).HasAnimatedProperties, "resolution clears warning and animation");
            SetMember(_controller, "_nativeDlssdCacheVal", false);
            Call("RefreshModelImportBar");
            Check(((Border)Find("BeforeInstallChecklist")).Visibility == Visibility.Collapsed && ((Border)Find("OpenRrUnsupportedBar")).Visibility == Visibility.Visible, "lock-only state has a neutral plugin row but no pending block");
            SetMember(_controller, "_nativeDlssdCacheVal", true);
            SetMember(backend, "Hints", new[] { "mochi-unsupported-source" });
            Call("RefreshModelImportBar");
            Check(((TextBlock)Find("ModelImportText")).Text.Contains("unsupported"), "unsupported model source has actionable checklist item");
            CheckMochizukiImportCopy("en");
            Check(((TextBlock)Find("ModelImportRequirement")).IsVisible, "unsupported model source retains filename/version guidance");
            SetMember(backend, "MissingPackageFiles", savedMissing);
            SetMember(backend, "Hints", savedHints);
            SetMember(inspection, "PackageRoot", savedPackageRoot);
            SetMember(_controller, "_nativeDlssdCacheDir", cacheDir);
            SetMember(_controller, "_nativeDlssdCacheVal", cacheValue);
            Call("ApplyModeVisibility");
            Call("RefreshModelImportBar");
            Invoke("SetDetectedAdapter", "");
            SelectGame(list, false);
            Invoke("SetLanguage", "zh");
            foreach (var theme in new[] { "light", "dark", "classic", "midnight", "auto" }) {
                Invoke("SetTheme", theme);
                ((ScrollViewer)Find("DetailsScroll")).ScrollToTop();
                ((Button)Find("PrimaryButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check((bool)Member(_controller, "_pendingActionsWarned") && Member(_controller, "_session") == null, "missing package/model click blocked: " + theme);
                Pump(1700);
                var card = (Border)Find("PendingActionsCard");
                Check(Math.Abs(card.Opacity - 1) < 0.001, "pulse finishes at steady opacity: " + theme);
                Check(((SolidColorBrush)card.Background).Color == ((SolidColorBrush)_window.FindResource("ThemeDangerBg")).Color && ((SolidColorBrush)card.BorderBrush).Color == ((SolidColorBrush)_window.FindResource("ThemeDanger")).Color, "warning uses danger colors: " + theme);
                Check(((SolidColorBrush)((TextBlock)Find("ModelImportText")).Foreground).Color == ((SolidColorBrush)_window.FindResource("ThemeDanger")).Color, "model item uses danger ink: " + theme);
                Check(((SolidColorBrush)((TextBlock)Find("ModelImportRequirement")).Foreground).Color == ((SolidColorBrush)_window.FindResource("ThemeDanger")).Color, "warned model requirement uses danger ink: " + theme);
                double requirementInk = Luminance(((SolidColorBrush)((TextBlock)Find("ModelImportRequirement")).Foreground).Color);
                double warningSurface = Luminance(((SolidColorBrush)card.Background).Color);
                Check((Math.Max(requirementInk, warningSurface) + 0.05) / (Math.Min(requirementInk, warningSurface) + 0.05) >= 4.5, "warned model requirement contrast: " + theme);
                Check(((SolidColorBrush)((TextBlock)Find("OpenRrUnsupportedText")).Foreground).Color == ((SolidColorBrush)_window.FindResource("ThemeMuted")).Color, "game-trait lock stays neutral when warned: " + theme);
                var bounds = card.TransformToAncestor((ScrollViewer)Find("DetailsScroll")).TransformBounds(new Rect(card.RenderSize));
                Check(bounds.Bottom <= ((ScrollViewer)Find("DetailsScroll")).ActualHeight + 1, "pending warning scrolled into view: " + theme);
                Check((string)((Button)Find("QuickLogButton")).Content == "安装日志" && ((TextBlock)Find("LogHeading")).Text == "安装日志", "install log labels in Chinese");
                Check((string)((Button)Find("PackLogButton")).Content == "反馈问题日志" && ((System.Windows.Documents.Run)Find("AuthorCaption")).Text == " · 作者：", "bug report log and author labels in Chinese");
                Shot("warned-" + theme + "-zh-optiscaler");
                if (theme == "light") {
                    Invoke("SetLanguage", "en");
                    Check((string)((Button)Find("QuickLogButton")).Content == "Install log" && ((TextBlock)Find("LogHeading")).Text == "Install log", "install log labels in English");
                    Check((string)((Button)Find("PackLogButton")).Content == "Bug report logs" && ((System.Windows.Documents.Run)Find("AuthorCaption")).Text == " · Author: ", "bug report log and author labels in English");
                    Shot("warned-light-en-optiscaler");
                    Invoke("SetLanguage", "zh");
                }
                ((RadioButton)Find("ModeStandaloneRadio")).IsChecked = true;
                Check(!(bool)Member(_controller, "_pendingActionsWarned"), "mode change clears warning: " + theme);
                Check(((SolidColorBrush)card.Background).Color == ((SolidColorBrush)_window.FindResource("ThemeCardBg")).Color, "mode change restores calm card: " + theme);
                ((RadioButton)Find("ModeOptiScalerRadio")).IsChecked = true;
            }
            ((Button)Find("PrimaryButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SelectGame(list, true);
            Check(!(bool)Member(_controller, "_pendingActionsWarned"), "game change clears warning");
            CheckProxyModes(args[1]);
            CheckGameBitness(args[1]);
            CheckHardwareSelection();
            CheckCommunityLinks();
            CheckWwmSpoofAndOverrides(asm, args[1]);
            CheckCommunityPresets(asm);
            CheckUeBootstrapperAndTriage(args[1]);
            CheckUpdatesCenter();
        }
        catch (Exception ex)
        {
            Fail("exception: " + ex);
        }
        return FinishSmoke();
    }

    static byte[] BuildSmokeZip(string[] names, byte[][] contents)
    {
        using (var ms = new MemoryStream())
        {
            using (var za = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                for (var i = 0; i < names.Length; i++)
                {
                    var entry = za.CreateEntry(names[i]);
                    using (var s = entry.Open())
                    {
                        s.Write(contents[i], 0, contents[i].Length);
                    }
                }
            }
            return ms.ToArray();
        }
    }

    static void CheckUpdatesCenter()
    {
        var asm = _controller.GetType().Assembly;
        var updType = asm.GetType("OptScalerNR.Launcher.LauncherUpdateManager");
        Check(updType != null, "LauncherUpdateManager type exists");
        if (updType == null) return;

        var cmpMethod = updType.GetMethod("CompareVersions", BindingFlags.Static | BindingFlags.Public);
        Check(((int?)cmpMethod.Invoke(null, new object[] { "2.1.1-alpha10", "2.1.1-alpha2" })) > 0, "natural prerelease numeric comparison");
        Check(((int?)cmpMethod.Invoke(null, new object[] { "2.1.1", "2.1.1-alpha5" })) > 0, "stable beats prerelease");
        Check(((int?)cmpMethod.Invoke(null, new object[] { "2.1.1-rc1", "2.1.1-beta9" })) > 0, "rc beats beta");

        var mirrorMethod = updType.GetMethod("SanitizeMirror", BindingFlags.Static | BindingFlags.Public);
        Check((string)mirrorMethod.Invoke(null, new object[] { "https://gh-proxy.com" }) == "https://gh-proxy.com/", "valid https mirror normalized");
        bool blockedHttp = false;
        try { mirrorMethod.Invoke(null, new object[] { "http://127.0.0.1/" }); }
        catch (TargetInvocationException) { blockedHttp = true; }
        Check(blockedHttp, "mirror sanitizer rejects http loopback");

        var compCmp = updType.GetMethod("CompareComponentVersions", BindingFlags.Static | BindingFlags.Public);
        Check(((int?)compCmp.Invoke(null, new object[] { "0.1.0m10", "0.1.0m8" })) > 0, "component natural order 0.1.0m10 > 0.1.0m8");
        Check(((int?)compCmp.Invoke(null, new object[] { "0.1.7.1plus10", "0.1.7.1plus6" })) > 0, "component natural order 0.1.7.1plus10 > 0.1.7.1plus6");
        Check(((int?)compCmp.Invoke(null, new object[] { "0.1.0plus10", "0.1.0plus1" })) > 0, "component natural order 0.1.0plus10 > 0.1.0plus1");

        var proxyMethod = updType.GetMethod("SanitizeProxy", BindingFlags.Static | BindingFlags.Public);
        Check(proxyMethod.Invoke(null, new object[] { "socks5", "127.0.0.1", 7890 }) != null, "valid socks5 loopback proxy accepted");
        bool blockedProxy = false;
        try { proxyMethod.Invoke(null, new object[] { "ftp", "127.0.0.1", 21 }); }
        catch (TargetInvocationException) { blockedProxy = true; }
        Check(blockedProxy, "proxy sanitizer rejects unsupported scheme");

        var schemaMethod = updType.GetMethod("IsLayoutSchemaSupported", BindingFlags.Static | BindingFlags.Public);
        Check((bool)schemaMethod.Invoke(null, new object[] { "dlssnr", 1 }), "layoutSchema 1 supported for dlssnr");
        Check((bool)schemaMethod.Invoke(null, new object[] { "dlssnr", 2 }), "layoutSchema 2 supported for dlssnr");
        Check((bool)schemaMethod.Invoke(null, new object[] { "dlssnr", 3 }), "layoutSchema 3 supported for dlssnr");
        Check(!(bool)schemaMethod.Invoke(null, new object[] { "dlssnr", 4 }), "unsupported layoutSchema 4 rejected for dlssnr");
        Check((bool)schemaMethod.Invoke(null, new object[] { "openrr", 0 }), "missing layoutSchema defaults to 1");
        Check((bool)schemaMethod.Invoke(null, new object[] { "openrr", 1 }), "layoutSchema 1 supported for openrr");
        Check((bool)schemaMethod.Invoke(null, new object[] { "openrr", 2 }), "layoutSchema 2 supported for openrr");
        Check(!(bool)schemaMethod.Invoke(null, new object[] { "openrr", 3 }), "unsupported layoutSchema 3 rejected for openrr");
        Check((bool)schemaMethod.Invoke(null, new object[] { "opensr", 1 }), "layoutSchema 1 supported for opensr");
        Check((bool)schemaMethod.Invoke(null, new object[] { "opensr", 2 }), "layoutSchema 2 supported for opensr");
        Check((bool)schemaMethod.Invoke(null, new object[] { "cameraFilters", 1 }), "layoutSchema 1 supported for cameraFilters");
        Check((bool)schemaMethod.Invoke(null, new object[] { "cameraFilters", 2 }), "layoutSchema 2 supported for cameraFilters");
        Check((bool)schemaMethod.Invoke(null, new object[] { "rtxRemixMc", 1 }), "layoutSchema 1 supported for rtxRemixMc");
        Check((bool)schemaMethod.Invoke(null, new object[] { "rtxRemixMc", 2 }), "layoutSchema 2 supported for rtxRemixMc");
        Check(!(bool)schemaMethod.Invoke(null, new object[] { "opensr", 3 }), "unsupported layoutSchema 3 rejected for opensr");
        Check(!(bool)schemaMethod.Invoke(null, new object[] { "cameraFilters", 3 }), "unsupported layoutSchema 3 rejected for cameraFilters");
        Check(!(bool)schemaMethod.Invoke(null, new object[] { "rtxRemixMc", 3 }), "unsupported layoutSchema 3 rejected for rtxRemixMc");
        CheckRtxRemixMcVersionDetection(asm);

        var iniProfilesType = asm.GetType("OptScalerNR.Launcher.IniProfiles", true);
        var detectIniKind = iniProfilesType.GetMethod("DetectIniKind", BindingFlags.Static | BindingFlags.Public);
        Check((string)detectIniKind.Invoke(null, new object[] { "[AntiLatency]\nEnabled=1\n" }) == "dlssnr", "IniProfiles recognizes [AntiLatency] as dlssnr");
        Check((string)detectIniKind.Invoke(null, new object[] { "[OtterRR]\nEnabled=true\n" }) == "openrr", "IniProfiles recognizes [OtterRR] as openrr");
        Check((string)detectIniKind.Invoke(null, new object[] { "[OpenRR]\nEnabled=true\n" }) == "openrr", "IniProfiles recognizes legacy [OpenRR] as openrr");
        Check((string)detectIniKind.Invoke(null, new object[] { "[CameraFilters]\nEnable=1\n" }) == "camerafilters", "IniProfiles recognizes [CameraFilters] as camerafilters");

        // Verify OptiScaler.ini profile application repairs dangling TTFFontPath (to local game font or auto)
        // while preserving any existing font file on disk.
        var iniDocType = iniProfilesType.GetNestedType("Document", BindingFlags.NonPublic);
        var iniDocRead = iniDocType.GetMethod("Read", BindingFlags.Static | BindingFlags.Public);
        var iniDocWithPlugins = iniDocType.GetMethod("WithPlugins", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(bool), typeof(string) }, null);
        var tmpFontGame = Path.Combine(Path.GetTempPath(), "redotter-font-smoke-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmpFontGame);
            var danglingIni = "[Plugins]\r\nLoadAsiPlugins=false\r\n[Menu]\r\nUseHQFont=true\r\nTTFFontPath=Z:\\missing\\openrr-amd\\lang\\fonts\\NotoSansCJKsc-Regular.ttf\r\n";
            var doc1 = iniDocRead.Invoke(null, new object[] { System.Text.Encoding.UTF8.GetBytes(danglingIni) });
            var outReset = System.Text.Encoding.UTF8.GetString((byte[])iniDocWithPlugins.Invoke(doc1, new object[] { true, tmpFontGame }));
            Check(outReset.IndexOf("TTFFontPath=auto", StringComparison.OrdinalIgnoreCase) >= 0, "IniProfiles resets dangling TTFFontPath to auto when no local font exists");

            var srFontDir = Path.Combine(tmpFontGame, @"opensr-amd\lang\fonts");
            Directory.CreateDirectory(srFontDir);
            var srFontFile = Path.Combine(srFontDir, "NotoSansCJKsc-Regular.ttf");
            File.WriteAllText(srFontFile, "font");
            var outRepaired = System.Text.Encoding.UTF8.GetString((byte[])iniDocWithPlugins.Invoke(doc1, new object[] { true, tmpFontGame }));
            Check(outRepaired.IndexOf("TTFFontPath=" + Path.GetFullPath(srFontFile), StringComparison.OrdinalIgnoreCase) >= 0, "IniProfiles redirects dangling TTFFontPath to existing local game font");

            var customFont = Path.Combine(tmpFontGame, "custom.ttf");
            File.WriteAllText(customFont, "custom");
            var customIni = "[Menu]\r\nTTFFontPath=" + customFont + "\r\n";
            var doc2 = iniDocRead.Invoke(null, new object[] { System.Text.Encoding.UTF8.GetBytes(customIni) });
            var outKept = System.Text.Encoding.UTF8.GetString((byte[])iniDocWithPlugins.Invoke(doc2, new object[] { true, tmpFontGame }));
            Check(outKept.IndexOf("TTFFontPath=" + customFont, StringComparison.OrdinalIgnoreCase) >= 0, "IniProfiles preserves existing custom TTFFontPath");
        }
        finally { try { if (Directory.Exists(tmpFontGame)) Directory.Delete(tmpFontGame, true); } catch { } }

        var canonMethod = updType.GetMethod("CanonicalReleaseUrl", BindingFlags.Static | BindingFlags.Public);
        Check((string)canonMethod.Invoke(null, new object[] { "v2.2.0" }) == "https://github.com/TheAutomatic/dlss-5-amd-project/releases/tag/v2.2.0", "canonical release URL synthesized");

        // Verify DLSSNR-AMD Windows zip staging normalizes upstream paths, preserves compat.json gate, and overlays 32-bit files.
        var shaMethod = updType.GetMethod("Sha256Hex", BindingFlags.Static | BindingFlags.Public);
        var withFallback = updType.GetMethod("ApplyDlssnrWithFallback", BindingFlags.Static | BindingFlags.NonPublic);
        var fallbackCalls = 0;
        Func<bool> fallback = delegate { fallbackCalls++; return true; };
        Func<Action, bool> badArchive = delegate { throw new InvalidDataException(); };
        Check((bool)withFallback.Invoke(null, new object[] { true, null, badArchive, fallback }) && fallbackCalls == 1,
            "DLSSNR retries with the full archive after a pre-activation staging failure");
        var activationError = new IOException("Activation failed.");
        Func<Action, bool> badActivation = delegate(Action begin) { begin(); throw activationError; };
        bool threwActivationError = false;
        try { withFallback.Invoke(null, new object[] { true, null, badActivation, fallback }); }
        catch (TargetInvocationException ex) { threwActivationError = ex.InnerException == activationError; }
        Check(threwActivationError && fallbackCalls == 1, "DLSSNR reports activation failure without downloading the full archive");
        var stageDlssnrMethod = updType.GetMethod("StageDlssnrZips", BindingFlags.Instance | BindingFlags.Public, null,
            new[] { typeof(byte[]), typeof(byte[]), typeof(string), typeof(string), typeof(string), typeof(string) }, null);
        var stageDlssnrWithSrcMethod = updType.GetMethod("StageDlssnrZips", BindingFlags.Instance | BindingFlags.Public, null,
            new[] { typeof(byte[]), typeof(byte[]), typeof(string), typeof(string), typeof(string), typeof(string), typeof(string) }, null);
        var resolveDlssnrMethod = updType.GetMethod("ResolveActiveDlssnr", BindingFlags.Instance | BindingFlags.Public);
        var resolveDlssnrFileMethod = updType.GetMethod("ResolveActiveDlssnrFile", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null);
        var resolveBinMethod = updType.GetMethod("ResolveActiveBinaryPath", BindingFlags.Instance | BindingFlags.Public);
        var tmpUpdRoot = Path.Combine(Path.GetTempPath(), "osnr-smoke-dlssnr-" + Guid.NewGuid().ToString("N"));
        object smokeUpdMgr = null;
        try
        {
            Directory.CreateDirectory(tmpUpdRoot);
            smokeUpdMgr = Activator.CreateInstance(updType, new object[] { tmpUpdRoot, "2.2.0-alpha2" });
            var pe64 = new byte[4096];
            pe64[0] = 0x4D; pe64[1] = 0x5A;
            pe64[0x3C] = 0x80;
            pe64[0x80] = 0x50; pe64[0x81] = 0x45;
            pe64[0x84] = 0x64; pe64[0x85] = 0x86;
            pe64[0x94] = 0x02; pe64[0x95] = 0x00;
            pe64[0x96] = 0x22; pe64[0x97] = 0x20;
            pe64[0x98] = 0x0B; pe64[0x99] = 0x02;
            var swapLauncher = updType.GetMethod("ApplyLauncherUpdateZip", BindingFlags.Static | BindingFlags.NonPublic);
            var currentExe = Path.Combine(tmpUpdRoot, "RedOtter.exe");
            File.WriteAllText(currentExe, "old launcher");
            var stagedExe = (byte[])pe64.Clone();
            stagedExe[0x97] = 0;
            var launcherZip = BuildSmokeZip(new[] { "OptiScalerNRLauncher.exe" }, new[] { stagedExe });
            bool sawStagedLauncher = false, ranBeforeSwap = false, cancelledLauncher = false;
            Action cancelBeforeSwap = delegate
            {
                var stages = Directory.GetDirectories(tmpUpdRoot, ".update-stage-*");
                sawStagedLauncher = stages.Length == 1 && File.Exists(Path.Combine(stages[0], "OptiScalerNRLauncher.exe"));
                throw new OperationCanceledException();
            };
            try { swapLauncher.Invoke(null, new object[] { launcherZip, tmpUpdRoot, currentExe, new Action(delegate { ranBeforeSwap = true; }), false, cancelBeforeSwap }); }
            catch (TargetInvocationException ex) { cancelledLauncher = ex.InnerException is OperationCanceledException; }
            Check(sawStagedLauncher && cancelledLauncher && !ranBeforeSwap && File.ReadAllText(currentExe) == "old launcher" &&
                  Directory.GetDirectories(tmpUpdRoot, ".update-stage-*").Length == 0,
                "Launcher self-update can cancel after extraction and before swapping files");
            // Verify RedOtter.exe can apply an update zip containing the legacy OptiScalerNRLauncher.exe entry in-place
            swapLauncher.Invoke(null, new object[] { launcherZip, tmpUpdRoot, currentExe, null, false, null });
            Check(File.ReadAllBytes(currentExe).Length == stagedExe.Length &&
                  File.Exists(currentExe + ".old") && File.ReadAllText(currentExe + ".old") == "old launcher",
                "RedOtter.exe applies legacy-named OptiScalerNRLauncher.exe update zip entry in-place");
            // Verify RedOtter.exe also accepts an update zip containing RedOtter.exe directly
            var launcherZipNew = BuildSmokeZip(new[] { "RedOtter.exe" }, new[] { stagedExe });
            swapLauncher.Invoke(null, new object[] { launcherZipNew, tmpUpdRoot, currentExe, null, false, null });
            Check(File.ReadAllBytes(currentExe).Length == stagedExe.Length,
                "RedOtter.exe accepts RedOtter.exe entry in launcher update zip");

            // Verify rollback/backup/SHA guards on legacy EXE cleanup & non-downgrade target preservation
            var cleanupArtifacts = updType.GetMethod("CleanupLauncherUpdateArtifacts", BindingFlags.Static | BindingFlags.NonPublic);
            var shouldOverwriteTarget = updType.GetMethod("ShouldOverwriteTargetExe", BindingFlags.Static | BindingFlags.NonPublic);
            var migTestDir = Path.Combine(tmpUpdRoot, "mig-guard");
            Directory.CreateDirectory(migTestDir);
            var migTarget = Path.Combine(migTestDir, "RedOtter.exe");
            var migLegacy = Path.Combine(migTestDir, "OptiScalerNRLauncher.exe");
            File.WriteAllBytes(migTarget, stagedExe);
            File.WriteAllText(migLegacy, "rolled back old exe");
            var actualLegacySha = (string)shaMethod.Invoke(null, new object[] { File.ReadAllBytes(migLegacy) });
            var mismatchSha = (string)shaMethod.Invoke(null, new object[] { System.Text.Encoding.UTF8.GetBytes("different-new-exe") });
            cleanupArtifacts.Invoke(null, new object[] { migTarget, migLegacy, 0, mismatchSha, false });
            Check(File.Exists(migLegacy), "CleanupLauncherUpdateArtifacts preserves legacy exe when SHA mismatches (rollback guard)");

            var bakGuardDir = Path.Combine(migTestDir, ".update-backup-smoke");
            Directory.CreateDirectory(bakGuardDir);
            cleanupArtifacts.Invoke(null, new object[] { migTarget, migLegacy, 0, actualLegacySha, false });
            Check(File.Exists(migLegacy), "CleanupLauncherUpdateArtifacts preserves legacy exe while .update-backup-* exists");
            Directory.Delete(bakGuardDir);
            cleanupArtifacts.Invoke(null, new object[] { migTarget, migLegacy, 0, actualLegacySha, false });
            Check(!File.Exists(migLegacy), "CleanupLauncherUpdateArtifacts removes legacy exe when SHA matches and no backup exists");

            File.Copy(asm.Location, migLegacy, true);
            File.Delete(migTarget);
            var owMissing = new object[] { migLegacy, migTarget, null };
            Check((bool)shouldOverwriteTarget.Invoke(null, owMissing) && !string.IsNullOrEmpty((string)owMissing[2]),
                "ShouldOverwriteTargetExe returns true when RedOtter.exe is missing");
            File.WriteAllText(migTarget, "corrupt");
            var owCorrupt = new object[] { migLegacy, migTarget, null };
            Check((bool)shouldOverwriteTarget.Invoke(null, owCorrupt),
                "ShouldOverwriteTargetExe returns true when existing target is corrupt");
            File.WriteAllBytes(migTarget, stagedExe);
            var owValidDiffSha = new object[] { migLegacy, migTarget, null };
            Check(!(bool)shouldOverwriteTarget.Invoke(null, owValidDiffSha),
                "ShouldOverwriteTargetExe preserves existing valid RedOtter.exe unless migrating binary is strictly newer");
            File.Copy(migLegacy, migTarget, true);
            var owSameSha = new object[] { migLegacy, migTarget, null };
            Check(!(bool)shouldOverwriteTarget.Invoke(null, owSameSha),
                "ShouldOverwriteTargetExe skips rewrite when SHA matches");
            var compatOk = System.Text.Encoding.UTF8.GetBytes("{\"component\":\"dlssnr\",\"layoutSchema\":1,\"minLauncherVersion\":\"2.2.0-alpha2\"}");
            var compatBad = System.Text.Encoding.UTF8.GetBytes("{\"component\":\"dlssnr\",\"layoutSchema\":4}");
            var compatV2 = System.Text.Encoding.UTF8.GetBytes("{\"component\":\"dlssnr\",\"layoutSchema\":2,\"minLauncherVersion\":\"2.3.1-alpha1\"}");
            var compatV3 = System.Text.Encoding.UTF8.GetBytes("{\"component\":\"dlssnr\",\"layoutSchema\":3,\"minLauncherVersion\":\"2.3.8-alpha1\"}");
            var dummySpv = new byte[] { 0x03, 0x02, 0x23, 0x07 };
            var dummyDll = new byte[] { 0x4D, 0x5A, 0x00, 0x00 };
            var zip64 = BuildSmokeZip(
                new[] { "optiscaler/asi/dlssnr-amd.asi", "optiscaler/asi/nr_present_probe.exe", "dlssnr-amd/shaders/t.spv", "dlssnr-amd/aco/d3d12_outer.nra", "compat.json" },
                new[] { pe64, dummyDll, dummySpv, dummySpv, compatOk });
            var zip32 = BuildSmokeZip(
                new[] { "reshade/dlssnr_amd.addon32", "dxvk/d3d9.dll", "vulkan/vulkan-1.dll", "compat.json" },
                new[] { dummyDll, dummyDll, dummyDll, compatOk });
            var sha64 = (string)shaMethod.Invoke(null, new object[] { zip64 });
            var staged = (bool)stageDlssnrMethod.Invoke(smokeUpdMgr, new object[] { zip64, zip32, "0.9.0m1", sha64, "2026-12-04", "" });
            Check(staged, "StageDlssnrZips normalizes upstream Windows archives");
            var ptr = resolveDlssnrMethod.Invoke(smokeUpdMgr, null);
            Check(ptr != null && (string)Member(ptr, "Version") == "0.9.0m1", "ResolveActiveDlssnr activates staged 0.9.0m1 override");
            var activeBin = (string)resolveBinMethod.Invoke(smokeUpdMgr, new object[] { "dlssnr" });
            Check(activeBin != null && activeBin.EndsWith(Path.Combine("OptiScaler", "plugins", "dlssnr-amd.asi"), StringComparison.OrdinalIgnoreCase),
                "ResolveActiveBinaryPath returns normalized dlssnr-amd.asi");
            var activeProbe = (string)resolveDlssnrFileMethod.Invoke(smokeUpdMgr, new object[] { "dlssnr-amd/nr_present_probe.exe" });
            Check(activeProbe != null && activeProbe.EndsWith(Path.Combine("dlssnr-amd", "nr_present_probe.exe"), StringComparison.OrdinalIgnoreCase) && File.Exists(activeProbe),
                "ResolveActiveDlssnrFile returns staged file path");
            Check(resolveDlssnrFileMethod.Invoke(smokeUpdMgr, new object[] { "../evil.dll" }) == null &&
                  resolveDlssnrFileMethod.Invoke(smokeUpdMgr, new object[] { "..\\..\\evil.dll" }) == null,
                "ResolveActiveDlssnrFile blocks path traversal");
            var activeProbePrefixed = (string)resolveDlssnrFileMethod.Invoke(smokeUpdMgr, new object[] { "components/dlssnr/dlssnr-amd/nr_present_probe.exe" });
            Check(activeProbePrefixed != null && string.Equals(activeProbePrefixed, activeProbe, StringComparison.OrdinalIgnoreCase),
                "ResolveActiveDlssnrFile strips optional components/dlssnr/ prefix");
            var stagedDir = Path.Combine(tmpUpdRoot, "updates", "dlssnr", (string)Member(ptr, "Dir"));
            Check(File.Exists(Path.Combine(stagedDir, "dlssnr-amd", "nr_present_probe.exe")), "StageDlssnrZips maps nr_present_probe.exe");
            Check(File.Exists(Path.Combine(stagedDir, "reshade", "dlssnr_amd.addon32")), "StageDlssnrZips overlays 32-bit ReShade addon");
            Check(File.Exists(Path.Combine(stagedDir, "dxvk", "x86", "d3d9.dll")), "StageDlssnrZips maps 32-bit dxvk d3d9.dll to x86");
            Check(File.Exists(Path.Combine(stagedDir, "vulkan", "x86", "vulkan-1.dll")), "StageDlssnrZips maps 32-bit vulkan-1.dll to x86");

            var badZip = BuildSmokeZip(
                new[] { "optiscaler/asi/dlssnr-amd.asi", "dlssnr-amd/shaders/t.spv", "dlssnr-amd/aco/d3d12_outer.nra", "compat.json" },
                new[] { pe64, dummySpv, dummySpv, compatBad });
            var badSha = (string)shaMethod.Invoke(null, new object[] { badZip });
            var rejectedBadSchema = false;
            try
            {
                stageDlssnrMethod.Invoke(smokeUpdMgr, new object[] { badZip, null, "0.2.0", badSha, "2026-12-04", "" });
            }
            catch (TargetInvocationException tex)
            {
                rejectedBadSchema = tex.InnerException is InvalidDataException;
            }
            Check(rejectedBadSchema, "StageDlssnrZips rejects unsupported compat.json layoutSchema 4");

            // Verify long-path DLSSNR staging/activation/cleanup (>265 chars total path).
            var toLongMethod = updType.GetMethod("ToLongPath", BindingFlags.Static | BindingFlags.NonPublic);
            var deepSafeDelMethod = updType.GetMethod("SafeDeleteDirectory", BindingFlags.Static | BindingFlags.Public);
            var deepBase = Path.Combine(tmpUpdRoot, "lp-test");
            var deepRoot = Path.Combine(deepBase, new string('a', 45), new string('b', 45), new string('c', 45));
            var deepSpvRel = "dlssnr-amd/aco/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED-performance/shaders/temporal/temporal_post_fp32h16_grade.spv";
            object deepUpdMgr = null;
            try
            {
                deepUpdMgr = Activator.CreateInstance(updType, new object[] { deepRoot, "2.4.4" });
                var deepZip = BuildSmokeZip(
                    new[] { "optiscaler/asi/dlssnr-amd.asi", "dlssnr-amd/shaders/t.spv", "dlssnr-amd/aco/d3d12_outer.nra", deepSpvRel, "compat.json" },
                    new[] { pe64, dummySpv, dummySpv, dummySpv, compatOk });
                var deepSha = (string)shaMethod.Invoke(null, new object[] { deepZip });
                var deepStaged = (bool)stageDlssnrMethod.Invoke(deepUpdMgr, new object[] { deepZip, null, "0.9.9m1", deepSha, "2026-12-29", "" });
                Check(deepStaged, "StageDlssnrZips stages archive under deeply nested root (>265 char file path)");
                var deepPtr = resolveDlssnrMethod.Invoke(deepUpdMgr, null);
                Check(deepPtr != null, "ResolveActiveDlssnr returns staged >265 char override");
                if (deepPtr != null)
                {
                    var deepFile = Path.Combine(deepRoot, "updates", "dlssnr", (string)Member(deepPtr, "Dir"), deepSpvRel.Replace('/', Path.DirectorySeparatorChar));
                    var deepIoFile = toLongMethod != null ? (string)toLongMethod.Invoke(null, new object[] { deepFile }) : deepFile;
                    Check(deepFile.Length > 265 && File.Exists(deepIoFile), "StageDlssnrZips writes >265 char entry and reads it via ToLongPath");
                }
            }
            finally
            {
                if (deepUpdMgr is IDisposable) ((IDisposable)deepUpdMgr).Dispose();
                if (deepSafeDelMethod != null) { var args = new object[] { deepBase, null }; deepSafeDelMethod.Invoke(null, args); }
            }

            // Verify schema 3 validation, forbidden *_RDNA4.bin rejection, CJK lang copy from components/dlssnr/, and legacy root model migration.
            var dummyTxt = System.Text.Encoding.UTF8.GetBytes("9999 rdna4\n");
            var dummyHash = System.Text.Encoding.UTF8.GetBytes("0000000000000000000000000000000000000000000000000000000000000000  x.bin\n");
            var schema3Zip = BuildSmokeZip(
                new[] {
                    "optiscaler/asi/dlssnr-amd.asi", "optiscaler/asi/nr_present_probe.exe",
                    "dlssnr-amd/shaders/t.spv", "dlssnr-amd/aco/rdna4/d3d12_outer.nra", "dlssnr-amd/aco/rdna3/d3d12_outer.nra",
                    "model-tools/gpu-ids.txt",
                    "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta", "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.bin.sha256",
                    "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.delta", "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.bin.sha256",
                    "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta", "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256",
                    "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.delta", "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256",
                    "compat.json"
                },
                new[] {
                    pe64, dummyDll, dummySpv, dummySpv, dummySpv, dummyTxt,
                    dummySpv, dummyHash, dummySpv, dummyHash, dummySpv, dummyHash, dummySpv, dummyHash,
                    compatV3
                });
            var schema3Sha = (string)shaMethod.Invoke(null, new object[] { schema3Zip });
            var v237Mgr = Activator.CreateInstance(updType, new object[] { tmpUpdRoot, "2.3.7" });
            var rejectedV237 = false;
            try { stageDlssnrMethod.Invoke(v237Mgr, new object[] { schema3Zip, null, "0.1.2-alpha1", schema3Sha, "2026-12-26", "" }); }
            catch (TargetInvocationException tex) { rejectedV237 = tex.InnerException is InvalidDataException; }
            Check(rejectedV237, "StageDlssnrZips on 2.3.7 rejects schema 3 minLauncherVersion 2.3.8-alpha1");

            var v238Root = Path.Combine(tmpUpdRoot, "v238-host");
            var pkgSchemeA = Path.Combine(tmpUpdRoot, "pkg-scheme-a");
            Directory.CreateDirectory(Path.Combine(pkgSchemeA, "components", "dlssnr", "dlssnr-amd", "lang"));
            File.WriteAllText(Path.Combine(pkgSchemeA, "components", "dlssnr", "dlssnr-amd", "lang", "zh-CN.txt"), "zh");
            var v238Mgr = Activator.CreateInstance(updType, new object[] { v238Root, "2.3.8-alpha1" });
            var stagedV3 = (bool)stageDlssnrMethod.Invoke(v238Mgr, new object[] { schema3Zip, null, "0.9.3m1", schema3Sha, "2026-12-26", pkgSchemeA });
            Check(stagedV3, "StageDlssnrZips accepts valid layoutSchema 3 on 2.3.8-alpha1");
            var ptrV3 = resolveDlssnrMethod.Invoke(v238Mgr, null);
            Check(ptrV3 != null, "ResolveActiveDlssnr resolves staged layoutSchema 3 override");
            var stagedV3Dir = Path.Combine(v238Root, "updates", "dlssnr", (string)Member(ptrV3, "Dir"));
            Check(File.Exists(Path.Combine(stagedV3Dir, "dlssnr-amd", "lang", "zh-CN.txt")), "StageDlssnrZips preserves CJK lang from components/dlssnr/dlssnr-amd/lang");

            var missingGpuZip = BuildSmokeZip(
                new[] {
                    "optiscaler/asi/dlssnr-amd.asi", "dlssnr-amd/shaders/t.spv",
                    "dlssnr-amd/aco/rdna4/d3d12_outer.nra", "dlssnr-amd/aco/rdna3/d3d12_outer.nra",
                    "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta", "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.bin.sha256",
                    "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.delta", "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.bin.sha256",
                    "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta", "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256",
                    "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.delta", "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256",
                    "compat.json"
                },
                new[] { pe64, dummySpv, dummySpv, dummySpv, dummySpv, dummyHash, dummySpv, dummyHash, dummySpv, dummyHash, dummySpv, dummyHash, compatV3 });
            var rejectedMissingGpu = false;
            try { stageDlssnrMethod.Invoke(v238Mgr, new object[] { missingGpuZip, null, "0.1.2-alpha2", (string)shaMethod.Invoke(null, new object[] { missingGpuZip }), "2026-12-26", "" }); }
            catch (TargetInvocationException tex) { rejectedMissingGpu = tex.InnerException is InvalidDataException; }
            Check(rejectedMissingGpu, "StageDlssnrZips rejects schema 3 missing model-tools/gpu-ids.txt");

            var retiredInt4Zip = BuildSmokeZip(
                new[] {
                    "optiscaler/asi/dlssnr-amd.asi", "dlssnr-amd/shaders/t.spv",
                    "dlssnr-amd/aco/rdna4/d3d12_outer.nra", "dlssnr-amd/aco/rdna4/int4/x.bin", "dlssnr-amd/aco/rdna3/d3d12_outer.nra",
                    "model-tools/gpu-ids.txt",
                    "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta", "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.bin.sha256",
                    "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.delta", "CC_SMALL_FP8_OPTIMIZED/rdna3/CC_SMALL_FP8_OPTIMIZED.bin.sha256",
                    "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta", "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256",
                    "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.delta", "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256",
                    "compat.json"
                },
                new[] { pe64, dummySpv, dummySpv, dummySpv, dummySpv, dummyTxt, dummySpv, dummyHash, dummySpv, dummyHash, dummySpv, dummyHash, dummySpv, dummyHash, compatV3 });
            var rejectedRetiredInt4 = false;
            try { stageDlssnrMethod.Invoke(v238Mgr, new object[] { retiredInt4Zip, null, "0.1.2-alpha3", (string)shaMethod.Invoke(null, new object[] { retiredInt4Zip }), "2026-12-26", "" }); }
            catch (TargetInvocationException tex) { rejectedRetiredInt4 = tex.InnerException is InvalidDataException; }
            Check(rejectedRetiredInt4, "StageDlssnrZips rejects schema 3 containing retired aco/rdna4/int4");

            var missingRdna3DeltaZip = BuildSmokeZip(
                new[] {
                    "optiscaler/asi/dlssnr-amd.asi", "dlssnr-amd/shaders/t.spv",
                    "dlssnr-amd/aco/rdna4/d3d12_outer.nra", "dlssnr-amd/aco/rdna3/d3d12_outer.nra",
                    "model-tools/gpu-ids.txt",
                    "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.delta", "CC_SMALL_FP8_OPTIMIZED/CC_SMALL_FP8_OPTIMIZED.bin.sha256",
                    "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.delta", "CC_SILVER_AARDWOLD_OPTIMIZED/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256",
                    "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.delta", "CC_SILVER_AARDWOLD_OPTIMIZED/rdna3/CC_SILVER_AARDWOLD_OPTIMIZED.bin.sha256",
                    "compat.json"
                },
                new[] { pe64, dummySpv, dummySpv, dummySpv, dummyTxt, dummySpv, dummyHash, dummySpv, dummyHash, dummySpv, dummyHash, compatV3 });
            var rejectedMissingRdna3Delta = false;
            try { stageDlssnrMethod.Invoke(v238Mgr, new object[] { missingRdna3DeltaZip, null, "0.1.2-alpha4", (string)shaMethod.Invoke(null, new object[] { missingRdna3DeltaZip }), "2026-12-26", "" }); }
            catch (TargetInvocationException tex) { rejectedMissingRdna3Delta = tex.InnerException is InvalidDataException; }
            Check(rejectedMissingRdna3Delta, "StageDlssnrZips rejects schema 3 missing rdna3 delta");

            var forbiddenRdna4Zip = BuildSmokeZip(
                new[] { "dlssnr-amd/CC_SMALL_FP8_OPTIMIZED_RDNA4.bin" },
                new[] { dummySpv });
            var rejectedForbiddenRdna4 = false;
            try { stageDlssnrMethod.Invoke(v238Mgr, new object[] { forbiddenRdna4Zip, null, "0.1.2-alpha5", (string)shaMethod.Invoke(null, new object[] { forbiddenRdna4Zip }), "2026-12-26", "" }); }
            catch (TargetInvocationException tex) { rejectedForbiddenRdna4 = tex.InnerException is InvalidDataException; }
            Check(rejectedForbiddenRdna4, "ForbiddenFileRegex rejects CC_SMALL_FP8_OPTIMIZED_RDNA4.bin");

            var migrateModelsMethod = updType.GetMethod("MigrateLegacyRootModels", BindingFlags.Static | BindingFlags.Public);
            var legRoot = Path.Combine(tmpUpdRoot, "legacy-mig-pkg");
            Directory.CreateDirectory(Path.Combine(legRoot, "dlssnr-amd"));
            Directory.CreateDirectory(Path.Combine(legRoot, "components", "dlssnr", "dlssnr-amd"));
            File.WriteAllText(Path.Combine(legRoot, "dlssnr-amd", "CC_SMALL_FP8.bin"), "legacy-small");
            File.WriteAllText(Path.Combine(legRoot, "dlssnr-amd", "CC_SILVER_AARDWOLD.bin"), "legacy-silver");
            File.WriteAllText(Path.Combine(legRoot, "components", "dlssnr", "dlssnr-amd", "CC_SILVER_AARDWOLD.bin"), "existing-silver");
            var movedCount = (int)migrateModelsMethod.Invoke(null, new object[] { legRoot });
            Check(movedCount == 1 &&
                  File.ReadAllText(Path.Combine(legRoot, "components", "dlssnr", "dlssnr-amd", "CC_SMALL_FP8.bin")) == "legacy-small" &&
                  !File.Exists(Path.Combine(legRoot, "dlssnr-amd", "CC_SMALL_FP8.bin")) &&
                  File.ReadAllText(Path.Combine(legRoot, "components", "dlssnr", "dlssnr-amd", "CC_SILVER_AARDWOLD.bin")) == "existing-silver" &&
                  File.Exists(Path.Combine(legRoot, "dlssnr-amd", "CC_SILVER_AARDWOLD.bin")),
                "MigrateLegacyRootModels moves missing models into components/dlssnr/dlssnr-amd/ without overwriting existing files");

            // Verify layoutSchema 2 staging: 2.3.0-alpha1 rejects minLauncherVersion 2.3.1-alpha1;
            // 2.3.1-alpha1 rejects mixed schema-1+2 or incomplete schema-2 zips, and cleanly activates schema-2 over prior schema-1.
            var zip64V2 = BuildSmokeZip(
                new[] { "optiscaler/asi/dlssnr-amd.asi", "optiscaler/asi/nr_present_probe.exe", "dlssnr-amd/shaders/t.spv", "dlssnr-amd/aco/rdna4/d3d12_outer.nra", "dlssnr-amd/aco/rdna3/d3d12_outer.nra", "compat.json" },
                new[] { pe64, dummyDll, dummySpv, dummySpv, dummySpv, compatV2 });
            var sha64V2 = (string)shaMethod.Invoke(null, new object[] { zip64V2 });
            object oldMgr = null;
            object v2Mgr = null;
            try
            {
                oldMgr = Activator.CreateInstance(updType, new object[] { tmpUpdRoot, "2.3.0-alpha1" });
                var rejectedOldLauncher = false;
                try
                {
                    stageDlssnrMethod.Invoke(oldMgr, new object[] { zip64V2, null, "0.1.1m1", sha64V2, "2026-12-08", "" });
                }
                catch (TargetInvocationException tex)
                {
                    rejectedOldLauncher = tex.InnerException is InvalidDataException;
                }
                Check(rejectedOldLauncher, "StageDlssnrZips on 2.3.0-alpha1 rejects minLauncherVersion 2.3.1-alpha1");

                v2Mgr = Activator.CreateInstance(updType, new object[] { tmpUpdRoot, "2.3.1-alpha1" });

                var mixedZip = BuildSmokeZip(
                    new[] { "optiscaler/asi/dlssnr-amd.asi", "dlssnr-amd/shaders/t.spv", "dlssnr-amd/aco/rdna4/d3d12_outer.nra", "dlssnr-amd/aco/rdna3/d3d12_outer.nra", "dlssnr-amd/aco/d3d12_outer.nra", "compat.json" },
                    new[] { pe64, dummySpv, dummySpv, dummySpv, dummySpv, compatV2 });
                var mixedSha = (string)shaMethod.Invoke(null, new object[] { mixedZip });
                var rejectedMixed = false;
                try
                {
                    stageDlssnrMethod.Invoke(v2Mgr, new object[] { mixedZip, null, "0.1.1m1", mixedSha, "2026-12-08", "" });
                }
                catch (TargetInvocationException tex)
                {
                    rejectedMixed = tex.InnerException is InvalidDataException;
                }
                Check(rejectedMixed, "StageDlssnrZips rejects mixed schema-1+2 zip");

                var incompleteV2Zip = BuildSmokeZip(
                    new[] { "optiscaler/asi/dlssnr-amd.asi", "dlssnr-amd/shaders/t.spv", "dlssnr-amd/aco/rdna3/d3d12_outer.nra", "compat.json" },
                    new[] { pe64, dummySpv, dummySpv, compatV2 });
                var incompleteV2Sha = (string)shaMethod.Invoke(null, new object[] { incompleteV2Zip });
                var rejectedIncompleteV2 = false;
                try
                {
                    stageDlssnrMethod.Invoke(v2Mgr, new object[] { incompleteV2Zip, null, "0.1.1m1", incompleteV2Sha, "2026-12-08", "" });
                }
                catch (TargetInvocationException tex)
                {
                    rejectedIncompleteV2 = tex.InnerException is InvalidDataException;
                }
                Check(rejectedIncompleteV2, "StageDlssnrZips rejects layoutSchema 2 zip missing aco/rdna4/d3d12_outer.nra");

                var stagedV2 = (bool)stageDlssnrMethod.Invoke(v2Mgr, new object[] { zip64V2, null, "0.9.1m1", sha64V2, "2026-12-08", "" });
                Check(stagedV2, "StageDlssnrZips stages layoutSchema 2 on 2.3.1-alpha1");
                var ptrV2 = resolveDlssnrMethod.Invoke(v2Mgr, null);
                Check(ptrV2 != null && (string)Member(ptrV2, "Version") == "0.9.1m1", "ResolveActiveDlssnr activates staged 0.9.1m1 schema-2 override");
                var stagedV2Dir = Path.Combine(tmpUpdRoot, "updates", "dlssnr", (string)Member(ptrV2, "Dir"));
                Check(File.Exists(Path.Combine(stagedV2Dir, "dlssnr-amd", "aco", "rdna4", "d3d12_outer.nra")), "StageDlssnrZips schema-2 contains aco/rdna4/d3d12_outer.nra");
                Check(File.Exists(Path.Combine(stagedV2Dir, "dlssnr-amd", "aco", "rdna3", "d3d12_outer.nra")), "StageDlssnrZips schema-2 contains aco/rdna3/d3d12_outer.nra");
                Check(!File.Exists(Path.Combine(stagedV2Dir, "dlssnr-amd", "aco", "d3d12_outer.nra")), "StageDlssnrZips schema-2 activation leaves zero stale aco/d3d12_outer.nra");

                var hasWin32Method = updType.GetMethod("HasBundledWin32Compat", BindingFlags.Static | BindingFlags.Public);
                Check(hasWin32Method != null, "HasBundledWin32Compat exists");
                if (hasWin32Method != null)
                {
                    var pe32 = new byte[4096];
                    pe32[0] = 0x4D; pe32[1] = 0x5A;
                    pe32[0x3C] = 0x80;
                    pe32[0x80] = 0x50; pe32[0x81] = 0x45;
                    pe32[0x84] = 0x4C; pe32[0x85] = 0x01;
                    pe32[0x94] = 0x02; pe32[0x95] = 0x00;
                    pe32[0x96] = 0x22; pe32[0x97] = 0x20;
                    pe32[0x98] = 0x0B; pe32[0x99] = 0x01;
                    var bundledZip64 = BuildSmokeZip(
                        new[]
                        {
                            "optiscaler/asi/dlssnr-amd.asi",
                            "optiscaler/asi/nr_present_probe.exe",
                            "dlssnr-amd/shaders/t.spv",
                            "dlssnr-amd/aco/rdna4/d3d12_outer.nra",
                            "dlssnr-amd/aco/rdna3/d3d12_outer.nra",
                            "compat.json",
                            "reshade/ReShade32.dll",
                            "reshade/dlssnr_amd.addon32",
                            "reshade/vk-override/implicit_layer/ReShade32.json",
                            "dxvk/x86/d3d9.dll",
                            "dxvk/x86/dxgi.dll",
                            "vulkan/x86/vulkan-1.dll",
                            "vulkan/x86/Vulkan-Loader-LICENSE.txt",
                            "vulkan/x86/Vulkan-Loader-PATCHES.diff",
                        },
                        new[]
                        {
                            pe64, dummyDll, dummySpv, dummySpv, dummySpv, compatV2,
                            pe32, pe32, dummySpv, pe32, pe32, pe32, dummySpv, dummySpv,
                        });
                    var partialBundled = BuildSmokeZip(
                        new[] { "optiscaler/asi/dlssnr-amd.asi", "reshade/ReShade32.dll", "reshade/dlssnr_amd.addon32" },
                        new[] { pe64, pe32, pe32 });
                    var corruptPeBundled = BuildSmokeZip(
                        new[]
                        {
                            "optiscaler/asi/dlssnr-amd.asi",
                            "reshade/ReShade32.dll",
                            "reshade/dlssnr_amd.addon32",
                            "reshade/vk-override/implicit_layer/ReShade32.json",
                            "dxvk/x86/d3d9.dll",
                            "dxvk/x86/dxgi.dll",
                            "vulkan/x86/vulkan-1.dll",
                            "vulkan/x86/Vulkan-Loader-LICENSE.txt",
                            "vulkan/x86/Vulkan-Loader-PATCHES.diff",
                        },
                        new[] { pe64, pe32, pe64, dummySpv, pe32, pe32, pe32, dummySpv, dummySpv });
                    Check(!(bool)hasWin32Method.Invoke(null, new object[] { zip64V2 }), "HasBundledWin32Compat returns false for 64-only zip");
                    Check(!(bool)hasWin32Method.Invoke(null, new object[] { partialBundled }), "HasBundledWin32Compat returns false for partial zip");
                    Check(!(bool)hasWin32Method.Invoke(null, new object[] { corruptPeBundled }), "HasBundledWin32Compat returns false when 32-bit slot holds PE64");
                    Check((bool)hasWin32Method.Invoke(null, new object[] { bundledZip64 }), "HasBundledWin32Compat returns true for complete bundled zip");
                    var largePe32 = new byte[9 * 1024 * 1024];
                    Buffer.BlockCopy(pe32, 0, largePe32, 0, pe32.Length);
                    var largeBundledZip64 = BuildSmokeZip(
                        new[]
                        {
                            "optiscaler/asi/dlssnr-amd.asi",
                            "optiscaler/asi/nr_present_probe.exe",
                            "dlssnr-amd/shaders/t.spv",
                            "dlssnr-amd/aco/rdna4/d3d12_outer.nra",
                            "dlssnr-amd/aco/rdna3/d3d12_outer.nra",
                            "compat.json",
                            "reshade/ReShade32.dll",
                            "reshade/dlssnr_amd.addon32",
                            "reshade/vk-override/implicit_layer/ReShade32.json",
                            "dxvk/x86/d3d9.dll",
                            "dxvk/x86/dxgi.dll",
                            "vulkan/x86/vulkan-1.dll",
                            "vulkan/x86/Vulkan-Loader-LICENSE.txt",
                            "vulkan/x86/Vulkan-Loader-PATCHES.diff",
                        },
                        new[]
                        {
                            pe64, dummyDll, dummySpv, dummySpv, dummySpv, compatV2,
                            pe32, largePe32, dummySpv, pe32, pe32, pe32, dummySpv, dummySpv,
                        });
                    Check((bool)hasWin32Method.Invoke(null, new object[] { largeBundledZip64 }), "HasBundledWin32Compat accepts >8 MiB PE32 addon32");

                    var bundledSha = (string)shaMethod.Invoke(null, new object[] { bundledZip64 });
                    Check((bool)stageDlssnrMethod.Invoke(v2Mgr, new object[] { bundledZip64, null, "0.9.2m1", bundledSha, "2026-12-22", "" }),
                        "StageDlssnrZips activates bundled 64+32 zip with zip32=null");
                    var bundledPtr = resolveDlssnrMethod.Invoke(v2Mgr, null);
                    var bundledDir = Path.Combine(tmpUpdRoot, "updates", "dlssnr", (string)Member(bundledPtr, "Dir"));
                    Check(File.Exists(Path.Combine(bundledDir, "OptiScaler", "plugins", "dlssnr-amd.asi")) &&
                          File.Exists(Path.Combine(bundledDir, "reshade", "ReShade32.dll")) &&
                          File.Exists(Path.Combine(bundledDir, "reshade", "dlssnr_amd.addon32")) &&
                          File.Exists(Path.Combine(bundledDir, "dxvk", "x86", "d3d9.dll")) &&
                          File.Exists(Path.Combine(bundledDir, "vulkan", "x86", "vulkan-1.dll")),
                        "StageDlssnrZips bundled zip preserves all 64-bit and 32-bit files");
                }
            }
            finally
            {
                if (oldMgr is IDisposable) ((IDisposable)oldMgr).Dispose();
                if (v2Mgr is IDisposable) ((IDisposable)v2Mgr).Dispose();
            }

            // Verify on-disk bundled-versions.json overrides compile-time BundledVersions (e.g. self-updated old package).
            var bvType = asm.GetType("OptScalerNR.Launcher.BundledVersions", true);
            var compiledDlssnr = (string)bvType.GetField("Dlssnr", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
            var compiledCf = (string)bvType.GetField("CameraFilters", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
            var setPkgMethod = updType.GetMethod("SetPackageRoot", BindingFlags.Instance | BindingFlags.Public);
            var getBundledMethod = updType.GetMethod("GetBundledVersion", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null);
            var getSnapMethod = updType.GetMethod("GetSnapshot", BindingFlags.Instance | BindingFlags.Public);
            var stageCfMethod = updType.GetMethod("StageCameraFiltersZip", BindingFlags.Instance | BindingFlags.Public, null,
                new[] { typeof(byte[]), typeof(string), typeof(string), typeof(string) }, null);
            var stageCfWithSrcMethod = updType.GetMethod("StageCameraFiltersZip", BindingFlags.Instance | BindingFlags.Public, null,
                new[] { typeof(byte[]), typeof(string), typeof(string), typeof(string), typeof(string) }, null);
            var resolveCfMethod = updType.GetMethod("ResolveActiveCameraFilters", BindingFlags.Instance | BindingFlags.Public);
            var tmpBvRoot = Path.Combine(Path.GetTempPath(), "osnr-smoke-bv-" + Guid.NewGuid().ToString("N"));
            object bvMgr = null;
            try
            {
                var bvCfg = Path.Combine(tmpBvRoot, "cfg");
                var bvUpdates = Path.Combine(bvCfg, "updates");
                var pkgOld = Path.Combine(tmpBvRoot, "pkg-old");
                var pkgEmpty = Path.Combine(tmpBvRoot, "pkg-empty");
                Directory.CreateDirectory(bvUpdates);
                Directory.CreateDirectory(pkgOld);
                Directory.CreateDirectory(pkgEmpty);
                File.WriteAllText(Path.Combine(pkgOld, "bundled-versions.json"),
                    "{\"dlssnr\":\"0.1.0m8\",\"openrr\":\"0.1.7.1plus6\",\"opensr\":\"0.1.0plus1\",\"cameraFilters\":\"1.1.2m1\",\"rtxRemixMc\":\"0.1.1-amd.3\"}");
                File.WriteAllText(Path.Combine(bvUpdates, "updates-state.json"),
                    "{\"directMetadata\":true,\"checkedAt\":1796348000,\"lastStatus\":\"ok\",\"manifest\":{\"schema\":1," +
                    "\"dlssnr\":{\"version\":\"" + compiledDlssnr + "\",\"layoutSchema\":1,\"minLauncherVersion\":\"2.2.0-alpha2\"}," +
                    "\"cameraFilters\":{\"version\":\"" + compiledCf + "\",\"layoutSchema\":1,\"minLauncherVersion\":\"2.2.0-alpha\"}}}");
                bvMgr = Activator.CreateInstance(updType, new object[] { bvCfg, "2.2.0-alpha3" });
                setPkgMethod.Invoke(bvMgr, new object[] { pkgOld });
                Check((string)getBundledMethod.Invoke(bvMgr, new object[] { "dlssnr" }) == "0.1.0m8", "GetBundledVersion reads disk bundled-versions.json for dlssnr");
                Check((string)getBundledMethod.Invoke(bvMgr, new object[] { "cameraFilters" }) == "1.1.2m1", "GetBundledVersion reads disk bundled-versions.json for cameraFilters");

                var snapBefore = getSnapMethod.Invoke(bvMgr, new object[] { true, pkgOld, null });
                Check((string)Member(snapBefore, "DlssnrBundledVersion") == "0.1.0m8", "GetSnapshot reports disk dlssnr bundled version");
                Check((string)Member(snapBefore, "DlssnrActiveVersion") == "0.1.0m8", "GetSnapshot reports disk dlssnr active version before override");
                Check((bool)Member(snapBefore, "DlssnrUpdateAvailable"), "GetSnapshot flags dlssnr update available on self-updated old package");
                Check((string)Member(snapBefore, "CameraFiltersBundledVersion") == "1.1.2m1", "GetSnapshot reports disk CameraFilters bundled version");
                Check((bool)Member(snapBefore, "CameraFiltersUpdateAvailable"), "GetSnapshot flags CameraFilters update available on self-updated old package");

                var stagedOldDnr = (bool)stageDlssnrMethod.Invoke(bvMgr, new object[] { zip64, null, compiledDlssnr, sha64, "2026-12-04", pkgOld });
                Check(stagedOldDnr, "StageDlssnrZips stages target matching compile-time bundled version");
                var cfZip = BuildSmokeZip(new[] { "OptiScaler/plugins/CameraFilters.asi" }, new[] { pe64 });
                var cfSha = (string)shaMethod.Invoke(null, new object[] { cfZip });
                var stagedOldCf = (bool)stageCfMethod.Invoke(bvMgr, new object[] { cfZip, compiledCf, cfSha, "2026-12-03" });
                Check(stagedOldCf, "StageCameraFiltersZip stages target matching compile-time bundled version");

                var ovDnr = resolveDlssnrMethod.Invoke(bvMgr, null);
                var ovCf = resolveCfMethod.Invoke(bvMgr, null);
                Check(ovDnr != null && (string)Member(ovDnr, "Version") == compiledDlssnr, "ResolveActiveDlssnr activates hot-update against older disk bundled-versions.json");
                Check(ovCf != null && (string)Member(ovCf, "Version") == compiledCf, "ResolveActiveCameraFilters activates hot-update against older disk bundled-versions.json");

                var snapAfter = getSnapMethod.Invoke(bvMgr, new object[] { true, pkgOld, null });
                Check((bool)Member(snapAfter, "DlssnrHasOverride") && !(bool)Member(snapAfter, "DlssnrUpdateAvailable") && (string)Member(snapAfter, "DlssnrActiveVersion") == compiledDlssnr,
                    "GetSnapshot clears dlssnr update flag after hot-update on old package");
                Check((bool)Member(snapAfter, "CameraFiltersHasOverride") && !(bool)Member(snapAfter, "CameraFiltersUpdateAvailable") && (string)Member(snapAfter, "CameraFiltersActiveVersion") == compiledCf,
                    "GetSnapshot clears CameraFilters update flag after hot-update on old package");

                setPkgMethod.Invoke(bvMgr, new object[] { pkgEmpty });
                Check((string)getBundledMethod.Invoke(bvMgr, new object[] { "dlssnr" }) == compiledDlssnr, "GetBundledVersion falls back to compiled version without bundled-versions.json");
                Check(resolveDlssnrMethod.Invoke(bvMgr, null) == null && resolveCfMethod.Invoke(bvMgr, null) == null,
                    "ResolveActive* suppresses override equal to compiled bundled version when bundled-versions.json is absent");

                var wdType = updType.GetNestedType("DownloadWatchdog", BindingFlags.NonPublic | BindingFlags.Public);
                Check(wdType != null, "DownloadWatchdog nested type exists");
                var wdCtor = wdType.GetConstructor(new[] { typeof(int), typeof(CancellationToken) });
                var wdCheck = wdType.GetMethod("CheckElapsed", BindingFlags.Instance | BindingFlags.Public);
                var required = 420 * 16L * 1024;
                var wdOk = wdCtor.Invoke(new object[] { 0, CancellationToken.None });
                wdCheck.Invoke(wdOk, new object[] { 1000L, required });
                wdCheck.Invoke(wdOk, new object[] { 420000L, 0L });
                wdCheck.Invoke(wdOk, new object[] { 420500L, 0L });
                Check(true, "DownloadWatchdog allows threshold speed after the old total deadline");
                bool rollingThrew = false;
                try { wdCheck.Invoke(wdOk, new object[] { 421000L, 0L }); }
                catch (TargetInvocationException tex) { rollingThrew = tex.InnerException is TimeoutException; }
                Check(rollingThrew, "DownloadWatchdog ages burst bytes out of the trailing window");

                var wdStall = wdCtor.Invoke(new object[] { 0, CancellationToken.None });
                var stalledThrew = false;
                try
                {
                    wdCheck.Invoke(wdStall, new object[] { 419999L, required - 1 });
                    wdCheck.Invoke(wdStall, new object[] { 420000L, 0L });
                }
                catch (TargetInvocationException tex)
                {
                    stalledThrew = tex.InnerException is TimeoutException && tex.InnerException.Message.IndexOf("stalled", StringComparison.OrdinalIgnoreCase) >= 0;
                }
                Check(stalledThrew, "DownloadWatchdog trips low-speed stall breaker (<16 KB/s for 420s)");

                var wdTotal = wdCtor.Invoke(new object[] { 15000, CancellationToken.None });
                var totalThrew = false;
                try
                {
                    wdCheck.Invoke(wdTotal, new object[] { 15000L, 10L * 1024L * 1024L });
                }
                catch (TargetInvocationException tex)
                {
                    totalThrew = tex.InnerException is TimeoutException && tex.InnerException.Message.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0;
                }
                Check(totalThrew, "DownloadWatchdog preserves small JSON total deadline");

                using (var cancel = new CancellationTokenSource())
                {
                    var wdCancelled = wdCtor.Invoke(new object[] { 0, cancel.Token });
                    cancel.Cancel();
                    var cancelledThrew = false;
                    try { wdCheck.Invoke(wdCancelled, new object[] { 1L, 0L }); }
                    catch (TargetInvocationException tex) { cancelledThrew = tex.InnerException is OperationCanceledException; }
                    Check(cancelledThrew, "DownloadWatchdog reports cancellation distinctly from a timeout");
                }

                // Multi-source sanitizers, slim/full fallback selectors, cross-source activation, and custom manifest isolation
                var sanitizeManifestMethod = updType.GetMethod("SanitizeManifestUrl", BindingFlags.Static | BindingFlags.Public);
                var sanitizeSourceMethod = updType.GetMethod("SanitizeComponentSource", BindingFlags.Static | BindingFlags.Public);
                var selectDnrWinMethod = updType.GetMethod("SelectDlssnrWinAssets", BindingFlags.Static | BindingFlags.Public);
                var selectCfWinMethod = updType.GetMethod("SelectCameraFiltersWinAsset", BindingFlags.Static | BindingFlags.Public);
                var setSourcesMethod = updType.GetMethod("SetUpdateSources", BindingFlags.Instance | BindingFlags.Public);

                Check((string)sanitizeManifestMethod.Invoke(null, new object[] { "" }) == "" &&
                      (string)sanitizeManifestMethod.Invoke(null, new object[] { "https://example.org/upd/manifest.json" }) == "https://example.org/upd/manifest.json",
                    "SanitizeManifestUrl accepts blank and valid HTTPS URL");
                foreach (var badMf in new[] { "http://example.org/m.json", "https://127.0.0.1/m.json", "https://example.org/../m.json" })
                {
                    var rejectedMf = false;
                    try { sanitizeManifestMethod.Invoke(null, new object[] { badMf }); }
                    catch (TargetInvocationException tex) { rejectedMf = tex.InnerException is ArgumentException; }
                    Check(rejectedMf, "SanitizeManifestUrl rejects " + badMf);
                }

                Check((string)sanitizeSourceMethod.Invoke(null, new object[] { "dlssnr", "gitlab" }) == "gitlab" &&
                      (string)sanitizeSourceMethod.Invoke(null, new object[] { "dlssnr", "https://gitlab.com/mochizuki0323/DLSSNR-AMD.git" }) == "gitlab" &&
                      (string)sanitizeSourceMethod.Invoke(null, new object[] { "dlssnr", "https://github.com/ForkUser/DLSSNR-AMD/" }) == "https://github.com/ForkUser/DLSSNR-AMD" &&
                      (string)sanitizeSourceMethod.Invoke(null, new object[] { "cameraFilters", "upstream" }) == "upstream" &&
                      (string)sanitizeSourceMethod.Invoke(null, new object[] { "cameraFilters", "https://github.com/D-PhoebeFOX/CameraFilters" }) == "upstream" &&
                      (string)sanitizeSourceMethod.Invoke(null, new object[] { "cameraFilters", "theautomatic" }) == "https://github.com/TheAutomatic/CameraFilters" &&
                      (string)sanitizeSourceMethod.Invoke(null, new object[] { "cameraFilters", "https://github.com/TheAutomatic/CameraFilters" }) == "https://github.com/TheAutomatic/CameraFilters",
                    "SanitizeComponentSource normalizes presets, migrates legacy theautomatic, and accepts custom GitHub/GitLab URLs");

                var candType = asm.GetType("OptScalerNR.Launcher.DirectAssetCandidate", true);
                Func<string, string, string, object> mkCand = delegate(string nm, string u, string h)
                {
                    var obj = Activator.CreateInstance(candType);
                    candType.GetField("Name").SetValue(obj, nm);
                    candType.GetField("Url").SetValue(obj, u);
                    candType.GetField("Sha256").SetValue(obj, h);
                    return obj;
                };
                var slimArr = Array.CreateInstance(candType, 4);
                slimArr.SetValue(mkCand("DLSSNR-AMD-lang-CJK-0.1.0.zip", "https://github.com/a/b/cjk.zip", ""), 0);
                slimArr.SetValue(mkCand("DLSSNR-AMD-Vulkan-Windows-0.1.0-x86_64.zip", "https://github.com/a/b/full64.zip", ""), 1);
                slimArr.SetValue(mkCand("DLSSNR-AMD-Vulkan-Windows-0.1.0-launcher-x86_64.zip", "https://github.com/a/b/slim64.zip", ""), 2);
                slimArr.SetValue(mkCand("DLSSNR-AMD-Vulkan-Windows-0.1.0-i686.zip", "https://github.com/a/b/win32.zip", ""), 3);
                var selSlim = selectDnrWinMethod.Invoke(null, new object[] { slimArr });
                Check(selSlim != null && (bool)Member(selSlim, "IsSlim") &&
                      (string)Member(selSlim, "Url64") == "https://github.com/a/b/slim64.zip" &&
                      (string)Member(selSlim, "Url32") == "https://github.com/a/b/win32.zip",
                    "SelectDlssnrWinAssets prioritizes slim launcher-x86_64 and pairs i686");
                Check((string)Member(Member(selSlim, "Fallback64"), "Url") == "https://github.com/a/b/full64.zip",
                    "SelectDlssnrWinAssets retains the full archive as fallback");

                var roSlimArr = Array.CreateInstance(candType, 5);
                roSlimArr.SetValue(mkCand("DLSSNR-AMD-lang-CJK-0.1.0.zip", "https://github.com/a/b/cjk.zip", ""), 0);
                roSlimArr.SetValue(mkCand("DLSSNR-AMD-Vulkan-Windows-0.1.0m11-launcher-x86_64.zip", "https://github.com/a/b/legacy-slim64.zip", ""), 1);
                roSlimArr.SetValue(mkCand("RedOtter-dlssnr-win64-0.1.0m11.zip", "https://github.com/a/b/ro-slim64.zip", ""), 2);
                roSlimArr.SetValue(mkCand("DLSSNR-AMD-Vulkan-Windows-0.1.0m11-x86_64.zip", "https://github.com/a/b/full64.zip", ""), 3);
                roSlimArr.SetValue(mkCand("DLSSNR-AMD-Vulkan-Windows-0.1.0m11-i686.zip", "https://github.com/a/b/win32.zip", ""), 4);
                var selRoSlim = selectDnrWinMethod.Invoke(null, new object[] { roSlimArr });
                Check(selRoSlim != null && (bool)Member(selRoSlim, "IsSlim") &&
                      (string)Member(selRoSlim, "Url64") == "https://github.com/a/b/ro-slim64.zip" &&
                      (string)Member(Member(selRoSlim, "Fallback64"), "Url") == "https://github.com/a/b/full64.zip" &&
                      (string)Member(selRoSlim, "Url32") == "https://github.com/a/b/win32.zip",
                    "SelectDlssnrWinAssets prefers RedOtter-dlssnr-win64-* over legacy launcher-x86_64 and keeps full fallback");

                var fbArr = Array.CreateInstance(candType, 4);
                fbArr.SetValue(mkCand("DLSSNR-AMD-lang-CJK-0.1.0.zip", "https://gitlab.com/a/b/cjk.zip", ""), 0);
                fbArr.SetValue(mkCand("OptiScaler-NR-Windows-2.2.0-x86_64.zip", "https://github.com/a/b/optiscaler-x86_64.zip", ""), 1);
                fbArr.SetValue(mkCand("DLSSNR-AMD-Vulkan-Linux-0.1.0-x86_64.tar.gz", "https://gitlab.com/a/b/linux.tar.gz", ""), 2);
                fbArr.SetValue(mkCand("DLSSNR-AMD-Vulkan-Windows-0.1.0-x86_64.zip", "https://gitlab.com/a/b/full64.zip", ""), 3);
                var selFb = selectDnrWinMethod.Invoke(null, new object[] { fbArr });
                Check(selFb != null && !(bool)Member(selFb, "IsSlim") &&
                      (string)Member(selFb, "Url64") == "https://gitlab.com/a/b/full64.zip",
                    "SelectDlssnrWinAssets skips OptiScaler archives and falls back to full Windows package");

                var cfArr = Array.CreateInstance(candType, 2);
                cfArr.SetValue(mkCand("CameraFilters-source.zip", "https://github.com/a/b/src.zip", ""), 0);
                cfArr.SetValue(mkCand("CameraFilters-v2.0.2-win64.zip", "https://github.com/a/b/cf64.zip", ""), 1);
                var selCf = selectCfWinMethod.Invoke(null, new object[] { cfArr });
                Check(selCf != null && (string)Member(selCf, "Url") == "https://github.com/a/b/cf64.zip",
                    "SelectCameraFiltersWinAsset prefers win64 CameraFilters zip");

                Check((bool)stageDlssnrWithSrcMethod.Invoke(bvMgr, new object[] { zip64, null, "0.1.0-hotfix", sha64, "2026-12-04", pkgEmpty, "gitlab" }),
                    "StageDlssnrZips with source succeeds");
                var srcPtr = resolveDlssnrMethod.Invoke(bvMgr, null);
                Check(srcPtr != null && (string)Member(srcPtr, "Version") == "0.1.0-hotfix" && (string)Member(srcPtr, "Source") == "gitlab",
                    "ResolveActiveDlssnr preserves cross-source gitlab override even over newer compiled version");

                var pluginsCfZip = BuildSmokeZip(new[] { "plugins/CameraFilters.asi" }, new[] { pe64 });
                var pluginsCfSha = (string)shaMethod.Invoke(null, new object[] { pluginsCfZip });
                Check((bool)stageCfWithSrcMethod.Invoke(bvMgr, new object[] { pluginsCfZip, "2.0.0", pluginsCfSha, "2026-12-04", "upstream" }),
                    "StageCameraFiltersZip normalizes plugins/CameraFilters.asi with source");
                var cfSrcPtr = resolveCfMethod.Invoke(bvMgr, null);
                Check(cfSrcPtr != null && (string)Member(cfSrcPtr, "Version") == "2.0.0" && (string)Member(cfSrcPtr, "Source") == "upstream",
                    "ResolveActiveCameraFilters preserves cross-source upstream override");

                File.WriteAllText(Path.Combine(bvUpdates, "updates-state.json"),
                    "{\"directMetadata\":true,\"checkedAt\":1796350000,\"lastStatus\":\"ok\",\"manifest\":{\"schema\":1," +
                    "\"launcher\":{\"stable\":{\"version\":\"9.9.9\",\"tag\":\"v9.9.9\",\"url\":\"https://community.example.org/r\",\"winUpdateUrl\":\"https://community.example.org/u.zip\",\"winUpdateSha256\":\"" + new string('a', 64) + "\"}}}}");
                var isoMgr = Activator.CreateInstance(updType, new object[] { bvCfg, "2.2.0-alpha3" });
                setSourcesMethod.Invoke(isoMgr, new object[] { "https://community.example.org/manifest.json", "gitlab", "" });
                // Seed manifest directly into isoMgr after SetUpdateSources cleared cached state
                var stateField = updType.GetField("_state", BindingFlags.Instance | BindingFlags.NonPublic);
                var docObj = asm.GetType("OptScalerNR.Launcher.UpdateManifestDocument", true);
                var mf = Activator.CreateInstance(docObj);
                var lObj = Activator.CreateInstance(asm.GetType("OptScalerNR.Launcher.UpdateManifestLauncher", true));
                var relObj = Activator.CreateInstance(asm.GetType("OptScalerNR.Launcher.UpdateManifestRelease", true));
                relObj.GetType().GetField("Version").SetValue(relObj, "9.9.9");
                relObj.GetType().GetField("Tag").SetValue(relObj, "v9.9.9");
                relObj.GetType().GetField("Url").SetValue(relObj, "https://community.example.org/r");
                relObj.GetType().GetField("WinUpdateUrl").SetValue(relObj, "https://community.example.org/u.zip");
                relObj.GetType().GetField("WinUpdateSha256").SetValue(relObj, new string('a', 64));
                lObj.GetType().GetField("Stable").SetValue(lObj, relObj);
                docObj.GetField("Launcher").SetValue(mf, lObj);
                var curState = stateField.GetValue(isoMgr);
                curState.GetType().GetField("Manifest").SetValue(curState, mf);
                curState.GetType().GetField("CheckedAt").SetValue(curState, 1796350000L);
                var isoSnap = getSnapMethod.Invoke(isoMgr, new object[] { true, pkgEmpty, null });
                Check((bool)Member(isoSnap, "LauncherUpdateAvailable") && !(bool)Member(isoSnap, "LauncherCanSelfUpdate") &&
                      (string)Member(isoSnap, "ConfiguredManifestUrl") == "https://community.example.org/manifest.json",
                    "Custom manifest disables LauncherCanSelfUpdate even when WinUpdateUrl is present");
                if (isoMgr is IDisposable) ((IDisposable)isoMgr).Dispose();

                // A pre-release later marked as a full release: /releases/latest returns its tag while the
                // manifest still lists it (with the update archive) under launcher.prerelease.
                var promoCfg = Path.Combine(tmpBvRoot, "promo");
                Directory.CreateDirectory(Path.Combine(promoCfg, "updates"));
                File.WriteAllText(Path.Combine(promoCfg, "updates", "updates-state.json"),
                    "{\"directMetadata\":true,\"checkedAt\":1796350000,\"lastStatus\":\"ok\",\"fallbackStableTag\":\"v2.3.1-alpha6\",\"manifest\":{\"schema\":1," +
                    "\"launcher\":{\"stable\":{\"version\":\"2.1.0\",\"tag\":\"v2.1.0\"},\"prerelease\":{\"version\":\"2.3.1-alpha6\",\"tag\":\"v2.3.1-alpha6\"," +
                    "\"winUpdateUrl\":\"https://github.com/TheAutomatic/dlss-5-amd-project/releases/download/v2.3.1-alpha6/OptiScalerNR-Launcher-Update-Windows.zip\"," +
                    "\"winUpdateSha256\":\"" + new string('a', 64) + "\"}}}}");
                var promoMgr = Activator.CreateInstance(updType, new object[] { promoCfg, "2.3.1-alpha4" });
                foreach (var includePre in new[] { true, false })
                {
                    var promoSnap = getSnapMethod.Invoke(promoMgr, new object[] { includePre, pkgEmpty, null });
                    Check((string)Member(promoSnap, "LauncherLatestVersion") == "2.3.1-alpha6" &&
                          (bool)Member(promoSnap, "LauncherUpdateAvailable") && (bool)Member(promoSnap, "LauncherCanSelfUpdate"),
                        "Pre-release promoted to a full release stays self-updatable (includePrerelease=" + includePre + ")");
                }
                SetMember(stateField.GetValue(promoMgr), "FallbackStableTag", "v2.4.0");
                var unlistedSnap = getSnapMethod.Invoke(promoMgr, new object[] { true, pkgEmpty, null });
                Check((string)Member(unlistedSnap, "LauncherLatestVersion") == "2.4.0" && !(bool)Member(unlistedSnap, "LauncherCanSelfUpdate"),
                    "Full release missing from the manifest falls back to the download page");
                if (promoMgr is IDisposable) ((IDisposable)promoMgr).Dispose();

                // Verify dual-repo (dlss-5-amd-project + RedOtter) and dual-archive transition allowlist
                var isAllowedUrl2 = updType.GetMethod("IsAllowedManifestTargetUrl", BindingFlags.Static | BindingFlags.NonPublic, null, new[] { typeof(string), typeof(string) }, null);
                var extractTagMethod = updType.GetMethod("ExtractLauncherTagFromLocation", BindingFlags.Static | BindingFlags.NonPublic);
                var isLatestRedirMethod = updType.GetMethod("IsAllowedLauncherLatestRedirect", BindingFlags.Static | BindingFlags.NonPublic);
                Check(isAllowedUrl2 != null && extractTagMethod != null && isLatestRedirMethod != null,
                    "Dual-repo allowlist & redirect helpers exist on LauncherUpdateManager");
                Check((bool)isAllowedUrl2.Invoke(null, new object[] { "launcherArchive", "https://github.com/TheAutomatic/dlss-5-amd-project/releases/download/v2.3.5/OptiScalerNR-Launcher-Update-Windows.zip" }) &&
                      (bool)isAllowedUrl2.Invoke(null, new object[] { "launcherArchive", "https://github.com/TheAutomatic/RedOtter/releases/download/v2.4.0/OptiScalerNR-Launcher-Update-Windows.zip" }) &&
                      (bool)isAllowedUrl2.Invoke(null, new object[] { "launcherArchive", "https://github.com/TheAutomatic/RedOtter/releases/download/v2.4.0/RedOtter-Launcher-Update-Windows.zip" }) &&
                      !(bool)isAllowedUrl2.Invoke(null, new object[] { "launcherArchive", "https://github.com/TheAutomatic/OtherRepo/releases/download/v2.4.0/RedOtter-Launcher-Update-Windows.zip" }) &&
                      !(bool)isAllowedUrl2.Invoke(null, new object[] { "launcherArchive", "https://github.com/evil/RedOtter/releases/download/v2.4.0/RedOtter-Launcher-Update-Windows.zip" }) &&
                      !(bool)isAllowedUrl2.Invoke(null, new object[] { "launcherArchive", "https://github.com/TheAutomatic/RedOtter/releases/download/v2.4.0/Other.zip" }),
                    "launcherArchive allowlist accepts both dlss-5-amd-project/RedOtter repos and legacy/new update archive names while rejecting spoofs");
                Check((bool)isAllowedUrl2.Invoke(null, new object[] { "launcherOverrides", "https://raw.githubusercontent.com/TheAutomatic/RedOtter/v2.0/assets/compatibility/launcher-overrides.json" }) &&
                      (bool)isAllowedUrl2.Invoke(null, new object[] { "presetsOverlay", "https://raw.githubusercontent.com/TheAutomatic/RedOtter/v2.0/assets/updates/presets-overlay.json" }) &&
                      (bool)isAllowedUrl2.Invoke(null, new object[] { "launcher", "https://github.com/TheAutomatic/RedOtter/releases/tag/v2.4.0" }) &&
                      !(bool)isAllowedUrl2.Invoke(null, new object[] { "launcherOverrides", "https://raw.githubusercontent.com/evil/RedOtter/v2.0/assets/compatibility/launcher-overrides.json" }),
                    "launcher/launcherOverrides/presetsOverlay allowlist accepts RedOtter repo URLs and rejects third-party forks");
                Check((string)extractTagMethod.Invoke(null, new object[] { "https://github.com/TheAutomatic/dlss-5-amd-project/releases/tag/v2.3.5" }) == "v2.3.5" &&
                      (string)extractTagMethod.Invoke(null, new object[] { "https://github.com/TheAutomatic/RedOtter/releases/tag/v2.4.0" }) == "v2.4.0" &&
                      extractTagMethod.Invoke(null, new object[] { "https://github.com/evil/RedOtter/releases/tag/v2.4.0" }) == null &&
                      (bool)isLatestRedirMethod.Invoke(null, new object[] { "https://github.com/TheAutomatic/RedOtter/releases/latest" }) &&
                      !(bool)isLatestRedirMethod.Invoke(null, new object[] { "https://github.com/evil/RedOtter/releases/latest" }),
                    "HEAD /releases/latest parser supports both dlss-5-amd-project and RedOtter repo paths");

                // Verify bundled signed OptiPatcher.asi uses SIGNATURES.json inputSha256 only when on-disk hash matches signedSha256
                var effOpMethod = updType.GetMethod("ResolveEffectiveOptiPatcherSha256", BindingFlags.Static | BindingFlags.NonPublic);
                Check(effOpMethod != null, "ResolveEffectiveOptiPatcherSha256 exists on LauncherUpdateManager");
                var sigPkgDir = Path.Combine(tmpBvRoot, "op-sig-pkg");
                var sigPluginsDir = Path.Combine(sigPkgDir, "OptiScaler", "plugins");
                Directory.CreateDirectory(sigPluginsDir);
                var sigAsiPath = Path.Combine(sigPluginsDir, "OptiPatcher.asi");
                var signedOpBytes = System.Text.Encoding.ASCII.GetBytes("fake-signed-optipatcher-payload-v1");
                File.WriteAllBytes(sigAsiPath, signedOpBytes);
                var signedOpSha = (string)shaMethod.Invoke(null, new object[] { signedOpBytes });
                var inputOpSha = new string('d', 64);
                var newerOpSha = new string('e', 64);
                File.WriteAllText(Path.Combine(sigPkgDir, "SIGNATURES.json"),
                    "{\"schema\":1,\"binaries\":[{\"file\":\"OptiScaler/plugins/OptiPatcher.asi\"," +
                    "\"inputSha256\":\"" + inputOpSha.ToUpperInvariant() + "\"," +
                    "\"signedSha256\":\"" + signedOpSha.ToUpperInvariant() + "\"}]}");
                Check((string)effOpMethod.Invoke(null, new object[] { sigPkgDir, sigAsiPath, false }) == inputOpSha,
                    "ResolveEffectiveOptiPatcherSha256 returns SIGNATURES.json inputSha256 for matching bundled file");
                Check((string)effOpMethod.Invoke(null, new object[] { sigPkgDir, sigAsiPath, true }) == signedOpSha,
                    "ResolveEffectiveOptiPatcherSha256 ignores SIGNATURES.json for cached overrides");
                var opSigCfg = Path.Combine(tmpBvRoot, "op-sig-cfg");
                Directory.CreateDirectory(Path.Combine(opSigCfg, "updates"));
                File.WriteAllText(Path.Combine(opSigCfg, "updates", "updates-state.json"),
                    "{\"directMetadata\":true,\"checkedAt\":1796350000,\"lastStatus\":\"ok\",\"manifest\":{\"schema\":1," +
                    "\"optipatcher\":{\"version\":\"v0.42-rolling\",\"updated\":\"2026-12-14\"," +
                    "\"url\":\"https://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi\"," +
                    "\"sha256\":\"" + inputOpSha + "\",\"source\":\"github-rolling\"}}}");
                var opSigMgr = Activator.CreateInstance(updType, new object[] { opSigCfg, "2.3.5" });
                var opSnapMatch = getSnapMethod.Invoke(opSigMgr, new object[] { false, sigPkgDir, null });
                Check(!(bool)Member(opSnapMatch, "OptiPatcherUpdateAvailable") &&
                      (string)Member(opSnapMatch, "OptiPatcherLocalSha") == inputOpSha.Substring(0, 12),
                    "GetSnapshot reports signed bundled OptiPatcher.asi up to date when SIGNATURES.json inputSha256 matches manifest");
                var opStateObj = stateField.GetValue(opSigMgr);
                var opMfObj = opStateObj.GetType().GetField("Manifest").GetValue(opStateObj);
                var opItemObj = opMfObj.GetType().GetField("OptiPatcher").GetValue(opMfObj);
                opItemObj.GetType().GetField("Sha256").SetValue(opItemObj, newerOpSha);
                var opSnapNew = getSnapMethod.Invoke(opSigMgr, new object[] { false, sigPkgDir, null });
                Check((bool)Member(opSnapNew, "OptiPatcherUpdateAvailable"),
                    "GetSnapshot reports OptiPatcher update available when manifest SHA-256 differs from SIGNATURES.json inputSha256");
                if (opSigMgr is IDisposable) ((IDisposable)opSigMgr).Dispose();
                var tamperedOpBytes = System.Text.Encoding.ASCII.GetBytes("tampered-optipatcher-payload-v2");
                File.WriteAllBytes(sigAsiPath, tamperedOpBytes);
                var tamperedOpSha = (string)shaMethod.Invoke(null, new object[] { tamperedOpBytes });
                Check(tamperedOpSha != signedOpSha &&
                      (string)effOpMethod.Invoke(null, new object[] { sigPkgDir, sigAsiPath, false }) == tamperedOpSha,
                    "ResolveEffectiveOptiPatcherSha256 rejects stale SIGNATURES.json when on-disk hash mismatches signedSha256");

                // Verify source cache retention across restart & ETag clear on source switch back to Default
                File.WriteAllText(Path.Combine(bvUpdates, "updates-state.json"),
                    "{\"directMetadata\":true,\"checkedAt\":1796350000,\"lastStatus\":\"ok\",\"manifestEtag\":\"W/\\\"official-1\\\"\",\"sourceDlssnr\":\"gitlab\",\"manifest\":{\"schema\":1}}");
                var persistMgr = Activator.CreateInstance(updType, new object[] { bvCfg, "2.2.0-alpha3" });
                setSourcesMethod.Invoke(persistMgr, new object[] { "", "gitlab", "" });
                var pState = stateField.GetValue(persistMgr);
                Check((long)pState.GetType().GetField("CheckedAt").GetValue(pState) == 1796350000L &&
                      (string)pState.GetType().GetField("ManifestEtag").GetValue(pState) == "W/\"official-1\"",
                    "SetUpdateSources preserves cached CheckedAt and ETag across restarts when source matches");
                setSourcesMethod.Invoke(persistMgr, new object[] { "", "", "" });
                Check((long)pState.GetType().GetField("CheckedAt").GetValue(pState) == 0L &&
                      string.IsNullOrEmpty((string)pState.GetType().GetField("ManifestEtag").GetValue(pState)),
                    "SetUpdateSources clears ETag and CheckedAt when switching component source back to Default");
                if (persistMgr is IDisposable) ((IDisposable)persistMgr).Dispose();

                // Verify portable updates migration, stale/orphan sweep, SafeDeleteDirectory, and LocalData isolation
                var migRoot = Path.Combine(tmpBvRoot, "mig");
                var legBase = Path.Combine(migRoot, "legacy");
                var legUpd = Path.Combine(legBase, "updates");
                var newBase = Path.Combine(migRoot, "portable");
                Directory.CreateDirectory(legBase);
                Directory.CreateDirectory(newBase);
                var legMgr = Activator.CreateInstance(updType, new object[] { legBase, "2.2.0-alpha3" });
                var stageOpenRrMethod = updType.GetMethod("StageOpenRrZip", BindingFlags.Instance | BindingFlags.Public);
                var resolveOpenRrMethod = updType.GetMethod("ResolveActiveOpenRr", BindingFlags.Instance | BindingFlags.Public);
                var otterResolveBinMethod = updType.GetMethod("ResolveActiveBinaryPath", BindingFlags.Instance | BindingFlags.Public);
                var otterZip = BuildSmokeZip(new[] { "OptiScaler/plugins/OtterRR.asi", "OtterRR/shaders/s.spv", "OtterRR.ini" }, new[] { pe64, dummySpv, System.Text.Encoding.UTF8.GetBytes("[OtterRR]\nEnabled=true\n") });
                var otterSha = (string)shaMethod.Invoke(null, new object[] { otterZip });
                var otterTestMgr = Activator.CreateInstance(updType, new object[] { Path.Combine(migRoot, "otter-v2"), "2.3.1-alpha1" });
                var cancellableStage = updType.GetMethod("StageOpenRrZip", BindingFlags.Instance | BindingFlags.NonPublic);
                bool stageCancelled = false;
                try
                {
                    cancellableStage.Invoke(otterTestMgr, new object[] { otterZip, "9.9.0-beta1", otterSha, "2026-12-08",
                        new Action(delegate { throw new OperationCanceledException(); }) });
                }
                catch (TargetInvocationException ex) { stageCancelled = ex.InnerException is OperationCanceledException; }
                Check(stageCancelled && resolveOpenRrMethod.Invoke(otterTestMgr, null) == null &&
                      Directory.GetDirectories(Path.Combine(migRoot, "otter-v2"), ".stage-*", SearchOption.AllDirectories).Length == 0,
                    "Cancelled OtterRR staging cleans up without activating the package");
                Check((bool)stageOpenRrMethod.Invoke(otterTestMgr, new object[] { otterZip, "9.9.0-beta1", otterSha, "2026-12-08" }),
                    "StageOpenRrZip accepts OtterRR layoutSchema 2 archive (OtterRR.asi + OtterRR/shaders)");
                var otterPtr = resolveOpenRrMethod.Invoke(otterTestMgr, null);
                var otterBin = (string)otterResolveBinMethod.Invoke(otterTestMgr, new object[] { "openrr" });
                Check(otterPtr != null && !string.IsNullOrEmpty(otterBin) && otterBin.EndsWith("OtterRR.asi", StringComparison.OrdinalIgnoreCase),
                    "ResolveActiveOpenRr and ResolveActiveBinaryPath resolve OtterRR.asi");
                if (otterTestMgr is IDisposable) ((IDisposable)otterTestMgr).Dispose();

                // Verify OpenSR-ACO layoutSchema 2 staging (opensr-amd/compat.json + aco/{gfx1200,gfx1201}/*.osra) and URL allowlist
                var osrUrlCheck = updType.GetMethod("IsAllowedManifestTargetUrl", BindingFlags.Static | BindingFlags.NonPublic, null, new[] { typeof(string), typeof(string), typeof(string) }, null);
                Check((bool)osrUrlCheck.Invoke(null, new object[] { "opensr", "https://github.com/TheAutomatic/OpenSR-ACO/releases/download/v0.1.6-preview/OpenSR-v0.1.6-preview-OptiScaler.zip", "" }),
                    "IsAllowedManifestTargetUrl accepts TheAutomatic/OpenSR-ACO");
                Check((bool)osrUrlCheck.Invoke(null, new object[] { "opensr", "https://github.com/TheAutomatic/OpenSR/releases/download/v0.1.2plus2/OpenSR-v0.1.2plus2-OptiScaler.zip", "" }),
                    "IsAllowedManifestTargetUrl keeps legacy TheAutomatic/OpenSR");

                var stageOpenSrMethod = updType.GetMethod("StageOpenSrZip", BindingFlags.Instance | BindingFlags.Public);
                var osrV2Compat = System.Text.Encoding.UTF8.GetBytes("{\"component\":\"opensr\",\"layoutSchema\":2,\"acoTargets\":[\"gfx1201\",\"gfx1200\"]}");
                var osrV3Compat = System.Text.Encoding.UTF8.GetBytes("{\"component\":\"opensr\",\"layoutSchema\":3}");
                var osrMgr = Activator.CreateInstance(updType, new object[] { Path.Combine(migRoot, "opensr-v2"), "2.3.8-alpha1" });
                var osrV2Zip = BuildSmokeZip(
                    new[] { "OptiScaler/plugins/opensr-amd.asi", "opensr-amd/shaders/s.spv", "opensr-amd/compat.json", "opensr-amd/aco/gfx1200/a.osra", "opensr-amd/aco/gfx1201/b.osra" },
                    new[] { pe64, dummySpv, osrV2Compat, dummySpv, dummySpv });
                Check((bool)stageOpenSrMethod.Invoke(osrMgr, new object[] { osrV2Zip, "9.9.0-preview", (string)shaMethod.Invoke(null, new object[] { osrV2Zip }), "2026-12-27" }),
                    "StageOpenSrZip accepts layoutSchema 2 archive with opensr-amd/compat.json and .osra");

                var osrNoAcoZip = BuildSmokeZip(
                    new[] { "OptiScaler/plugins/opensr-amd.asi", "opensr-amd/shaders/s.spv", "opensr-amd/compat.json", "opensr-amd/aco/gfx1201/b.osra" },
                    new[] { pe64, dummySpv, osrV2Compat, dummySpv });
                bool osrNoAcoRejected = false;
                try { stageOpenSrMethod.Invoke(osrMgr, new object[] { osrNoAcoZip, "9.9.1", (string)shaMethod.Invoke(null, new object[] { osrNoAcoZip }), "2026-12-27" }); }
                catch (TargetInvocationException tex) { osrNoAcoRejected = tex.InnerException is InvalidDataException; }
                Check(osrNoAcoRejected, "StageOpenSrZip rejects layoutSchema 2 archive missing gfx1200 .osra");

                var osrV3Zip = BuildSmokeZip(
                    new[] { "OptiScaler/plugins/opensr-amd.asi", "opensr-amd/shaders/s.spv", "opensr-amd/compat.json" },
                    new[] { pe64, dummySpv, osrV3Compat });
                bool osrV3Rejected = false;
                try { stageOpenSrMethod.Invoke(osrMgr, new object[] { osrV3Zip, "9.9.2", (string)shaMethod.Invoke(null, new object[] { osrV3Zip }), "2026-12-27" }); }
                catch (TargetInvocationException tex) { osrV3Rejected = tex.InnerException is InvalidDataException; }
                Check(osrV3Rejected, "StageOpenSrZip rejects unsupported layoutSchema 3");
                if (osrMgr is IDisposable) ((IDisposable)osrMgr).Dispose();

                // Verify CameraFilters layoutSchema 2 staging (compat.json + CameraFilters/ companion dir normalized next to ASI)
                var cfV2Compat = System.Text.Encoding.UTF8.GetBytes("{\"component\":\"cameraFilters\",\"layoutSchema\":2,\"minLauncherVersion\":\"2.4.1\"}");
                var cfV3Compat = System.Text.Encoding.UTF8.GetBytes("{\"component\":\"cameraFilters\",\"layoutSchema\":3}");
                var cfMgr = Activator.CreateInstance(updType, new object[] { Path.Combine(migRoot, "cf-v2"), "2.4.1" });
                var cfV2Zip = BuildSmokeZip(
                    new[] { "CameraFilters.asi", "compat.json", "CameraFilters/GameHDR.cfpak", "CameraFilters/Native82/catalog.ini" },
                    new[] { pe64, cfV2Compat, dummySpv, dummySpv });
                Check((bool)stageCfMethod.Invoke(cfMgr, new object[] { cfV2Zip, "9.9.0", (string)shaMethod.Invoke(null, new object[] { cfV2Zip }), "2026-12-28" }),
                    "StageCameraFiltersZip accepts layoutSchema 2 archive with compat.json and CameraFilters/ data");
                var cfV2Ptr = resolveCfMethod.Invoke(cfMgr, null);
                var cfV2Bin = (string)updType.GetMethod("ResolveActiveBinaryPath", BindingFlags.Instance | BindingFlags.Public).Invoke(cfMgr, new object[] { "cameraFilters" });
                Check(cfV2Ptr != null && !string.IsNullOrEmpty(cfV2Bin) && File.Exists(Path.Combine(Path.GetDirectoryName(cfV2Bin), "CameraFilters", "GameHDR.cfpak")),
                    "StageCameraFiltersZip normalizes CameraFilters/ data beside OptiScaler/plugins/CameraFilters.asi");

                var cfNoDataZip = BuildSmokeZip(
                    new[] { "CameraFilters.asi", "compat.json" },
                    new[] { pe64, cfV2Compat });
                bool cfNoDataRejected = false;
                try { stageCfMethod.Invoke(cfMgr, new object[] { cfNoDataZip, "9.9.1", (string)shaMethod.Invoke(null, new object[] { cfNoDataZip }), "2026-12-28" }); }
                catch (TargetInvocationException tex) { cfNoDataRejected = tex.InnerException is InvalidDataException; }
                Check(cfNoDataRejected, "StageCameraFiltersZip rejects layoutSchema 2 archive missing CameraFilters/ data");

                var cfV3Zip = BuildSmokeZip(
                    new[] { "CameraFilters.asi", "compat.json", "CameraFilters/GameHDR.cfpak" },
                    new[] { pe64, cfV3Compat, dummySpv });
                bool cfV3Rejected = false;
                try { stageCfMethod.Invoke(cfMgr, new object[] { cfV3Zip, "9.9.2", (string)shaMethod.Invoke(null, new object[] { cfV3Zip }), "2026-12-28" }); }
                catch (TargetInvocationException tex) { cfV3Rejected = tex.InnerException is InvalidDataException; }
                Check(cfV3Rejected, "StageCameraFiltersZip rejects unsupported layoutSchema 3");

                // Nested OptiScaler/plugins/CameraFilters/compat.json with NO companion data must be rejected (compat.json is not companion data)
                var cfNestedNoDataZip = BuildSmokeZip(
                    new[] { "OptiScaler/plugins/CameraFilters.asi", "OptiScaler/plugins/CameraFilters/compat.json" },
                    new[] { pe64, cfV2Compat });
                bool cfNestedNoDataRejected = false;
                try { stageCfMethod.Invoke(cfMgr, new object[] { cfNestedNoDataZip, "9.9.3", (string)shaMethod.Invoke(null, new object[] { cfNestedNoDataZip }), "2026-12-28" }); }
                catch (TargetInvocationException tex) { cfNestedNoDataRejected = tex.InnerException is InvalidDataException; }
                Check(cfNestedNoDataRejected, "StageCameraFiltersZip rejects nested OptiScaler/plugins/CameraFilters/compat.json without companion data");

                // Nested plugins/CameraFilters/compat.json with companion data succeeds
                var cfPluginsCompatZip = BuildSmokeZip(
                    new[] { "plugins/CameraFilters.asi", "plugins/CameraFilters/compat.json", "plugins/CameraFilters/GameHDR.cfpak" },
                    new[] { pe64, cfV2Compat, dummySpv });
                Check((bool)stageCfMethod.Invoke(cfMgr, new object[] { cfPluginsCompatZip, "9.9.4", (string)shaMethod.Invoke(null, new object[] { cfPluginsCompatZip }), "2026-12-28" }),
                    "StageCameraFiltersZip accepts plugins/CameraFilters/compat.json with companion data");

                // Manifest expectedLayoutSchema=2 enforcement: rejects schema-1 mismatch and missing companion data
                var stageCfInternal = updType.GetMethod("StageCameraFiltersZip", BindingFlags.Instance | BindingFlags.NonPublic, null,
                    new[] { typeof(byte[]), typeof(string), typeof(string), typeof(string), typeof(string), typeof(Action), typeof(int) }, null);
                var cfV1Compat = System.Text.Encoding.UTF8.GetBytes("{\"component\":\"cameraFilters\",\"layoutSchema\":1}");
                var cfSchemaMismatchZip = BuildSmokeZip(
                    new[] { "CameraFilters.asi", "compat.json", "CameraFilters/GameHDR.cfpak" },
                    new[] { pe64, cfV1Compat, dummySpv });
                bool cfMismatchRejected = false;
                try { stageCfInternal.Invoke(cfMgr, new object[] { cfSchemaMismatchZip, "9.9.5", (string)shaMethod.Invoke(null, new object[] { cfSchemaMismatchZip }), "2026-12-28", "", null, 2 }); }
                catch (TargetInvocationException tex) { cfMismatchRejected = tex.InnerException is InvalidDataException; }
                Check(cfMismatchRejected, "StageCameraFiltersZip rejects archive layoutSchema 1 when manifest expects layoutSchema 2");

                var cfManifestV2NoDataZip = BuildSmokeZip(
                    new[] { "CameraFilters.asi" },
                    new[] { pe64 });
                bool cfManifestV2NoDataRejected = false;
                try { stageCfInternal.Invoke(cfMgr, new object[] { cfManifestV2NoDataZip, "9.9.6", (string)shaMethod.Invoke(null, new object[] { cfManifestV2NoDataZip }), "2026-12-28", "", null, 2 }); }
                catch (TargetInvocationException tex) { cfManifestV2NoDataRejected = tex.InnerException is InvalidDataException; }
                Check(cfManifestV2NoDataRejected, "StageCameraFiltersZip rejects archive without CameraFilters/ data when manifest expects layoutSchema 2");
                if (cfMgr is IDisposable) ((IDisposable)cfMgr).Dispose();

                var orrZip = BuildSmokeZip(new[] { "OptiScaler/plugins/openrr-amd.asi", "openrr-amd/shaders/s.spv" }, new[] { pe64, dummySpv });
                var orrSha = (string)shaMethod.Invoke(null, new object[] { orrZip });
                Check((bool)stageDlssnrMethod.Invoke(legMgr, new object[] { zip64, null, "0.9.0m99", sha64, "2026-12-04", pkgEmpty }),
                    "legacy manager stages newer dlssnr for migration");
                Check((bool)stageOpenRrMethod.Invoke(legMgr, new object[] { orrZip, "0.1.0", orrSha, "2026-12-01" }),
                    "legacy manager stages obsolete openrr for skip verification");
                Directory.CreateDirectory(Path.Combine(legUpd, ".stage-outer"));
                Directory.CreateDirectory(Path.Combine(legUpd, "dlssnr", ".stage-deadbeef"));
                if (legMgr is IDisposable) ((IDisposable)legMgr).Dispose();

                var newMgr = Activator.CreateInstance(updType, new object[] { newBase, "2.2.0-alpha3", legUpd });
                var migrateMethod = updType.GetMethod("MigrateLegacyUpdates", BindingFlags.Instance | BindingFlags.Public);
                var sweepMethod = updType.GetMethod("SweepStaleUpdates", BindingFlags.Instance | BindingFlags.Public);
                var migCount = (int)migrateMethod.Invoke(newMgr, new object[] { pkgEmpty });
                var migPtr = resolveDlssnrMethod.Invoke(newMgr, null);
                Check(migCount >= 1 && migPtr != null && (string)Member(migPtr, "Version") == "0.9.0m99",
                    "MigrateLegacyUpdates moves newer dlssnr to launcher updates folder");
                Check(!Directory.Exists(legUpd), "MigrateLegacyUpdates deletes legacy updates folder when complete");
                Check(!Directory.Exists(Path.Combine(newBase, "updates", "openrr")),
                    "MigrateLegacyUpdates skips obsolete openrr superseded by bundled version");

                // SweepStaleUpdates removes orphan staging, stale non-active dirs, and superseded components while keeping custom-source active
                Check((bool)stageDlssnrWithSrcMethod.Invoke(newMgr, new object[] { zip64, null, "0.1.0-hotfix", sha64, "2026-12-04", pkgEmpty, "gitlab" }),
                    "stage custom-source dlssnr before SweepStaleUpdates");
                var activeSrcPtr = resolveDlssnrMethod.Invoke(newMgr, null);
                var activeSrcSha12 = (string)Member(activeSrcPtr, "Dir");
                var orphanStage = Path.Combine(newBase, "updates", ".stage-orphan");
                var staleDnrDir = Path.Combine(newBase, "updates", "dlssnr", "111111111111");
                var obsOrrRoot = Path.Combine(newBase, "updates", "openrr");
                Directory.CreateDirectory(orphanStage);
                Directory.CreateDirectory(staleDnrDir);
                Directory.CreateDirectory(Path.Combine(obsOrrRoot, "222222222222"));
                File.WriteAllText(Path.Combine(obsOrrRoot, "active.json"),
                    "{\"dir\":\"222222222222\",\"version\":\"0.1.0\",\"sha256\":\"" + new string('e', 64) + "\"}");
                var swept = (int)sweepMethod.Invoke(newMgr, new object[] { pkgEmpty });
                Check(swept >= 3 && !Directory.Exists(orphanStage) && !Directory.Exists(staleDnrDir) && !Directory.Exists(obsOrrRoot),
                    "SweepStaleUpdates removes orphan, stale, and superseded directories");
                var afterSweepPtr = resolveDlssnrMethod.Invoke(newMgr, null);
                Check(afterSweepPtr != null && (string)Member(afterSweepPtr, "Dir") == activeSrcSha12 &&
                      (string)Member(afterSweepPtr, "Source") == "gitlab",
                    "SweepStaleUpdates preserves active custom-source component");
                if (newMgr is IDisposable) ((IDisposable)newMgr).Dispose();

                var measureMethod = updType.GetMethod("MeasureDirectoryBytes", BindingFlags.Static | BindingFlags.Public);
                var safeDelMethod = updType.GetMethod("SafeDeleteDirectory", BindingFlags.Static | BindingFlags.Public);
                var delTestDir = Path.Combine(migRoot, "del-test");
                var roFile = Path.Combine(delTestDir, "sub", "ro.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(roFile));
                File.WriteAllText(roFile, "readonly-payload");
                File.SetAttributes(roFile, FileAttributes.ReadOnly);
                Check((long)measureMethod.Invoke(null, new object[] { delTestDir }) > 0L, "MeasureDirectoryBytes counts files");
                var delArgs = new object[] { delTestDir, null };
                var delOk = (bool)safeDelMethod.Invoke(null, delArgs);
                Check(delOk && !Directory.Exists(delTestDir), "SafeDeleteDirectory clears ReadOnly and deletes tree");

                var fakeCustomDir = Path.Combine(migRoot, "custom-settings");
                var fakeLocalDir = Path.Combine(migRoot, "fake-local");
                Directory.CreateDirectory(fakeCustomDir);
                Directory.CreateDirectory(Path.Combine(fakeLocalDir, "OptScalerNR"));
                var collectMethod = _controller.GetType().GetMethod("CollectLocalDataTargets", BindingFlags.Static | BindingFlags.NonPublic);
                var customTargets = (Array)collectMethod.Invoke(null, new object[] { true, fakeCustomDir, fakeLocalDir });
                Check(customTargets.Length == 1 &&
                      string.Equals((string)Member(customTargets.GetValue(0), "Path"), fakeCustomDir, StringComparison.OrdinalIgnoreCase),
                    "CollectLocalDataTargets isolates custom settings directory from real LocalAppData");

                // Verify OptiPatcher live rolling JSON parsing, static fallback freshness guard, and idle row force-check
                var parseOpMethod = updType.GetMethod("ParseOptiPatcherRollingReleaseJson", BindingFlags.Static | BindingFlags.Public);
                var isStaleOpMethod = updType.GetMethod("IsOptiPatcherStaticFallbackStale", BindingFlags.Static | BindingFlags.Public);
                var opShaNew = "274a9e8da6cd9a106de6048a0a33c4e5c2015a83af96ab9851ca6b99640fe885";
                var opRollingUrl = "https://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi";
                var validRollingJson = "{\"tag_name\":\"rolling\",\"draft\":false,\"published_at\":\"2026-12-01T00:00:00Z\",\"assets\":[{" +
                    "\"name\":\"OptiPatcher.asi\",\"browser_download_url\":\"" + opRollingUrl + "\"," +
                    "\"digest\":\"sha256:" + opShaNew + "\",\"updated_at\":\"2026-12-05T21:15:35Z\"}]}";
                var parsedOp = parseOpMethod.Invoke(null, new object[] { validRollingJson, "2.1.1-alpha4" });
                Check(parsedOp != null &&
                      (string)Member(parsedOp, "Sha256") == opShaNew &&
                      (string)Member(parsedOp, "Updated") == "2026-12-05" &&
                      (string)Member(parsedOp, "Url") == opRollingUrl &&
                      (string)Member(parsedOp, "Source") == "github-rolling" &&
                      (string)Member(parsedOp, "MinLauncherVersion") == "2.1.1-alpha4",
                    "ParseOptiPatcherRollingReleaseJson extracts asset digest, updated_at, url, and live source");

                var missingDigestJson = "{\"tag_name\":\"rolling\",\"draft\":false,\"assets\":[{\"name\":\"OptiPatcher.asi\",\"browser_download_url\":\"" + opRollingUrl + "\",\"updated_at\":\"2026-12-05T21:15:35Z\"}]}";
                var badDigestJson = "{\"tag_name\":\"rolling\",\"draft\":false,\"assets\":[{\"name\":\"OptiPatcher.asi\",\"browser_download_url\":\"" + opRollingUrl + "\",\"digest\":\"sha256:not-a-valid-sha\"}]}";
                var badHostJson = "{\"tag_name\":\"rolling\",\"draft\":false,\"assets\":[{\"name\":\"OptiPatcher.asi\",\"browser_download_url\":\"https://evil.example.com/OptiPatcher.asi\",\"digest\":\"sha256:" + opShaNew + "\"}]}";
                var draftJson = "{\"tag_name\":\"rolling\",\"draft\":true,\"assets\":[{\"name\":\"OptiPatcher.asi\",\"browser_download_url\":\"" + opRollingUrl + "\",\"digest\":\"sha256:" + opShaNew + "\"}]}";
                Check(parseOpMethod.Invoke(null, new object[] { missingDigestJson, "" }) == null &&
                      parseOpMethod.Invoke(null, new object[] { badDigestJson, "" }) == null &&
                      parseOpMethod.Invoke(null, new object[] { badHostJson, "" }) == null &&
                      parseOpMethod.Invoke(null, new object[] { draftJson, "" }) == null,
                    "ParseOptiPatcherRollingReleaseJson fails closed on missing/malformed digest, bad host, or draft");

                var opPkg = Path.Combine(tmpBvRoot, "pkg-op-fresh");
                var opBundled = Path.Combine(opPkg, "OptiScaler", "plugins", "OptiPatcher.asi");
                Directory.CreateDirectory(Path.GetDirectoryName(opBundled));
                File.WriteAllBytes(opBundled, pe64);
                File.SetLastWriteTimeUtc(opBundled, new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc));
                var opCfg = Path.Combine(tmpBvRoot, "cfg-op-fresh");
                Directory.CreateDirectory(Path.Combine(opCfg, "updates"));
                var staleSha = new string('b', 64);
                File.WriteAllText(Path.Combine(opCfg, "updates", "updates-state.json"),
                    "{\"directMetadata\":true,\"checkedAt\":1796500000,\"lastStatus\":\"ok\",\"manifest\":{\"schema\":1," +
                    "\"optipatcher\":{\"version\":\"v0.42-rolling\",\"updated\":\"2026-12-04\",\"url\":\"" + opRollingUrl + "\",\"sha256\":\"" + staleSha + "\"}}}");
                var opMgr = Activator.CreateInstance(updType, new object[] { opCfg, "2.3.1-alpha1" });
                try
                {
                    var snapStaleOp = getSnapMethod.Invoke(opMgr, new object[] { true, opPkg, null });
                    Check(!(bool)Member(snapStaleOp, "OptiPatcherUpdateAvailable"),
                        "Freshness guard suppresses OptiPatcherUpdateAvailable when static manifest updated is strictly older than local file");

                    var binItemType = asm.GetType("OptScalerNR.Launcher.UpdateManifestBinaryItem", true);
                    var sameDayStatic = Activator.CreateInstance(binItemType);
                    binItemType.GetField("Updated").SetValue(sameDayStatic, "2026-12-06");
                    binItemType.GetField("Url").SetValue(sameDayStatic, opRollingUrl);
                    binItemType.GetField("Sha256").SetValue(sameDayStatic, staleSha);
                    Check(!(bool)isStaleOpMethod.Invoke(null, new object[] { sameDayStatic, opBundled, "" }),
                        "Freshness guard allows same-day static manifest update");
                    Check(!(bool)isStaleOpMethod.Invoke(null, new object[] { parsedOp, opBundled, "" }),
                        "Freshness guard does not suppress authoritative live github-rolling digest");

                    var opState = stateField.GetValue(opMgr);
                    var opManifest = opState.GetType().GetField("Manifest").GetValue(opState);
                    opManifest.GetType().GetField("OptiPatcher").SetValue(opManifest, parsedOp);
                    var snapLiveOp = getSnapMethod.Invoke(opMgr, new object[] { true, opPkg, null });
                    Check((bool)Member(snapLiveOp, "OptiPatcherUpdateAvailable") &&
                          (string)Member(snapLiveOp, "OptiPatcherRemoteUpdated") == "2026-12-05",
                        "Live github-rolling OptiPatcher digest flags OptiPatcherUpdateAvailable when local SHA differs");

                    var shouldForceMethod = _controller.GetType().GetMethod("ShouldForceCheckOnRowAction", BindingFlags.Static | BindingFlags.NonPublic);
                    var snapType = asm.GetType("OptScalerNR.Launcher.UpdateStatusSnapshot", true);
                    var idleSnap = Activator.CreateInstance(snapType);
                    snapType.GetField("CheckedAt").SetValue(idleSnap, 1796500000L);
                    snapType.GetField("State").SetValue(idleSnap, "ok");
                    snapType.GetField("OpenRrUpdateAvailable").SetValue(idleSnap, false);
                    snapType.GetField("OptiPatcherUpdateAvailable").SetValue(idleSnap, false);
                    Check((bool)shouldForceMethod.Invoke(null, new object[] { idleSnap, "openrr" }) &&
                          (bool)shouldForceMethod.Invoke(null, new object[] { idleSnap, "optipatcher" }) &&
                          (bool)shouldForceMethod.Invoke(null, new object[] { idleSnap, "all" }),
                        "ShouldForceCheckOnRowAction returns true for idle component rows, optipatcher, and all");

                    snapType.GetField("OpenRrUpdateAvailable").SetValue(idleSnap, true);
                    snapType.GetField("OptiPatcherUpdateAvailable").SetValue(idleSnap, true);
                    Check(!(bool)shouldForceMethod.Invoke(null, new object[] { idleSnap, "openrr" }) &&
                          (bool)shouldForceMethod.Invoke(null, new object[] { idleSnap, "optipatcher" }),
                        "ShouldForceCheckOnRowAction skips redundant check on non-rolling active row while keeping optipatcher live-checked");
                }
                finally
                {
                    if (opMgr is IDisposable) ((IDisposable)opMgr).Dispose();
                }
            }
            finally
            {
                if (bvMgr is IDisposable) ((IDisposable)bvMgr).Dispose();
                try { if (Directory.Exists(tmpBvRoot)) Directory.Delete(tmpBvRoot, true); } catch { }
            }
        }
        finally
        {
            if (smokeUpdMgr is IDisposable) ((IDisposable)smokeUpdMgr).Dispose();
            try { if (Directory.Exists(tmpUpdRoot)) Directory.Delete(tmpUpdRoot, true); } catch { }
        }

        // Verify Updates UI: Refined Option B neutral micro-dot pills + Settings Updates card.
        _window.Width = 1240; _window.Height = 800;
        SelectGame((ListBox)Find("GameList"), false);
        var modeKey = Call("ModeKey") as string;
        var unlockMapField = _controller.GetType().GetField("_openRrForceUnlockedByGame", BindingFlags.Instance | BindingFlags.NonPublic);
        var unlockMap = unlockMapField != null ? unlockMapField.GetValue(_controller) as System.Collections.Generic.Dictionary<string, bool> : null;
        var unlockedForUpdates = false;
        if (unlockMap != null && !string.IsNullOrEmpty(modeKey) && !unlockMap.ContainsKey(modeKey))
        {
            unlockMap[modeKey] = true;
            Call("ApplyModeVisibility");
            Pump(150);
            unlockedForUpdates = true;
        }
        ((ScrollViewer)Find("DetailsScroll")).ScrollToTop();
        Invoke("SetTheme", "dark");
        Invoke("SetLanguage", "zh");
        Call("SeedUpdatesPreviewForSmoke", true, false);
        Pump(300);
        var pill = (Button)Find("UpdateAvailablePill");
        Check(pill.IsVisible && Convert.ToString(pill.Content) == "v9.9.9-alpha1", "topbar UpdateAvailablePill visible with target version");
        var mochiPill = (Button)Find("MochiUpdatePill");
        var openRrPill = (Button)Find("OpenRrUpdatePill");
        var openSrPill = (Button)Find("OpenSrUpdatePill");
        var cfPill = (Button)Find("CameraFiltersUpdatePill");
        Check(mochiPill.IsVisible && Convert.ToString(mochiPill.Content) == "0.9.0m1", "inline MochiUpdatePill visible");
        Check(openRrPill.IsVisible && Convert.ToString(openRrPill.Content) == "9.0.0", "inline OpenRrUpdatePill visible");
        Check(openSrPill.IsVisible && Convert.ToString(openSrPill.Content) == "0.9.0plus1", "inline OpenSrUpdatePill visible");
        Check(cfPill.IsVisible && Convert.ToString(cfPill.Content) == "9.0.0", "inline CameraFiltersUpdatePill visible");
        AssertLayout("updates-topbar-dark-zh");
        Shot("win-topbar-update-dark-zh", false);
        if (unlockedForUpdates && unlockMap != null)
        {
            unlockMap.Remove(modeKey);
            Call("ApplyModeVisibility");
            Pump(100);
        }

        // Clicking the topbar pill opens Settings and scrolls to the Updates card.
        pill.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump(400);
        var settingsPage = (FrameworkElement)Find("SettingsPage");
        Check(settingsPage.IsVisible, "clicking UpdateAvailablePill opens Settings");
        var settingsVerText = ((TextBlock)Find("SettingsVersionText")).Text;
        var updatesCurVerText = ((TextBlock)Find("UpdatesCurrentVer")).Text;
        Check(!string.IsNullOrEmpty(settingsVerText) && settingsVerText != "v—" && settingsVerText == updatesCurVerText,
            "Settings About version (" + settingsVerText + ") matches Updates current version (" + updatesCurVerText + ")");

        var resolveProductVer = _controller.GetType().GetMethod("ResolveProductVersion", BindingFlags.Static | BindingFlags.NonPublic);
        Check(resolveProductVer != null, "MainController.ResolveProductVersion method exists");
        Check((string)resolveProductVer.Invoke(null, new object[] { "2.3.4-alpha2", "2.3.4-alpha2", "" }) == "2.3.4-alpha2",
            "ResolveProductVersion returns matching assembly and adjacent file version");
        Check((string)resolveProductVer.Invoke(null, new object[] { "2.3.4-alpha2", "", "2.3.3" }) == "2.3.4-alpha2",
            "ResolveProductVersion prefers newer assembly version over stale ancestor VERSION file");
        Check((string)resolveProductVer.Invoke(null, new object[] { "2.3.4-alpha2", "2.3.3", "" }) == "2.3.4-alpha2",
            "ResolveProductVersion does not let stale adjacent VERSION downgrade assembly version");
        Check((string)resolveProductVer.Invoke(null, new object[] { "2.3.3", "2.3.4-alpha1", "" }) == "2.3.4-alpha1",
            "ResolveProductVersion picks newer adjacent VERSION over stale assembly version");
        Check((string)resolveProductVer.Invoke(null, new object[] { "2.3.3", "not-a-version", "" }) == "2.3.3",
            "ResolveProductVersion ignores invalid adjacent VERSION text");
        Check((string)resolveProductVer.Invoke(null, new object[] { "", "", "2.3.3" }) == "2.3.3",
            "ResolveProductVersion falls back to ancestor VERSION when assembly and adjacent are empty");
        Check((string)resolveProductVer.Invoke(null, new object[] { "", "v2.3.4-alpha1", "2.3.3" }) == "2.3.4-alpha1",
            "ResolveProductVersion strips leading v and prefers valid adjacent VERSION over ancestor");
        var sv = (ScrollViewer)Find("SettingsScrollViewer");
        var heading = (FrameworkElement)Find("UpdatesSectionHeading");
        if (sv != null && heading != null)
        {
            heading.BringIntoView();
            Pump(250);
        }
        Shot("win-updates-settings-dark-zh", false);

        Invoke("SetTheme", "light");
        Invoke("SetLanguage", "en");
        if (sv != null && heading != null) { heading.BringIntoView(); Pump(250); }
        Shot("win-updates-settings-light-en", false);

        var controllerType = _controller.GetType();
        var snapshotField = controllerType.GetField("_lastUpdateSnapshot", BindingFlags.Instance | BindingFlags.NonPublic);
        var busyTargetField = controllerType.GetField("_updatesBusyTarget", BindingFlags.Instance | BindingFlags.NonPublic);
        var cancellationField = controllerType.GetField("_updateCancellation", BindingFlags.Instance | BindingFlags.NonPublic);
        var savedSnapshot = snapshotField.GetValue(_controller);
        using (var cancellation = new CancellationTokenSource())
        {
            try
            {
                snapshotField.SetValue(_controller, Activator.CreateInstance(savedSnapshot.GetType()));
                busyTargetField.SetValue(_controller, "launcher");
                cancellationField.SetValue(_controller, cancellation);
                Call("RefreshUpdatesUi");
                var launcherCancel = (Button)Find("UpdatesDownloadButton");
                Check(launcherCancel.Visibility == Visibility.Visible && launcherCancel.IsEnabled &&
                      Convert.ToString(launcherCancel.Content) == "Cancel" &&
                      ((TextBlock)Find("UpdatesStatusText")).Text == "Downloading…",
                    "Launcher Cancel and progress survive a snapshot with no eligible update");

                // Exercise two-stage Mochizuki download progress formatting
                var dlRecvField = controllerType.GetField("_updatesDlReceived", BindingFlags.Instance | BindingFlags.NonPublic);
                var dlTotField = controllerType.GetField("_updatesDlTotal", BindingFlags.Instance | BindingFlags.NonPublic);
                var dlStageZhField = controllerType.GetField("_updatesDlStageZh", BindingFlags.Instance | BindingFlags.NonPublic);
                var dlStageEnField = controllerType.GetField("_updatesDlStageEn", BindingFlags.Instance | BindingFlags.NonPublic);
                var fmtMeta = controllerType.GetMethod("FormatDownloadProgressMeta", BindingFlags.Instance | BindingFlags.NonPublic);
                dlStageZhField.SetValue(_controller, "1/2 32 位兼容包");
                dlStageEnField.SetValue(_controller, "1/2 32-bit compat");
                dlRecvField.SetValue(_controller, 0L);
                dlTotField.SetValue(_controller, -1L);
                Check((string)fmtMeta.Invoke(_controller, new object[] { true }) == "正在连接并下载 1/2 32 位兼容包…" &&
                      (string)fmtMeta.Invoke(_controller, new object[] { false }) == "Connecting & downloading 1/2 32-bit compat…",
                    "FormatDownloadProgressMeta formats connecting stage 1/2");
                dlRecvField.SetValue(_controller, 61L * 1024 * 1024);
                dlTotField.SetValue(_controller, 122L * 1024 * 1024);
                Check((string)fmtMeta.Invoke(_controller, new object[] { true }) == "正在下载 1/2 32 位兼容包 · 50% (61.0 / 122.0 MB)…" &&
                      (string)fmtMeta.Invoke(_controller, new object[] { false }) == "Downloading 1/2 32-bit compat · 50% (61.0 / 122.0 MB)…",
                    "FormatDownloadProgressMeta formats active stage 1/2 transfer");
                dlStageZhField.SetValue(_controller, "2/2 64 位主包");
                dlStageEnField.SetValue(_controller, "2/2 64-bit main");
                dlRecvField.SetValue(_controller, 63L * 1024 * 1024);
                dlTotField.SetValue(_controller, 126L * 1024 * 1024);
                Check((string)fmtMeta.Invoke(_controller, new object[] { true }) == "正在下载 2/2 64 位主包 · 50% (63.0 / 126.0 MB)…",
                    "FormatDownloadProgressMeta formats stage 2/2 64-bit main");
                dlStageZhField.SetValue(_controller, "2/2 64 位完整包（兜底）");
                dlStageEnField.SetValue(_controller, "2/2 64-bit full (fallback)");
                dlRecvField.SetValue(_controller, 10L * 1024 * 1024);
                dlTotField.SetValue(_controller, -1L);
                Check((string)fmtMeta.Invoke(_controller, new object[] { true }) == "正在下载 2/2 64 位完整包（兜底） · 10.0 MB…" &&
                      (string)fmtMeta.Invoke(_controller, new object[] { false }) == "Downloading 2/2 64-bit full (fallback) · 10.0 MB…",
                    "FormatDownloadProgressMeta formats unknown-total fallback stage");
                dlStageZhField.SetValue(_controller, "");
                dlStageEnField.SetValue(_controller, "");
                dlRecvField.SetValue(_controller, 0L);
                dlTotField.SetValue(_controller, -1L);
                Check((string)fmtMeta.Invoke(_controller, new object[] { true }) == "正在连接并下载…" &&
                      (string)fmtMeta.Invoke(_controller, new object[] { false }) == "Connecting & downloading…",
                    "FormatDownloadProgressMeta preserves single-package connecting label");
            }
            finally
            {
                snapshotField.SetValue(_controller, savedSnapshot);
                busyTargetField.SetValue(_controller, "");
                cancellationField.SetValue(_controller, null);
                controllerType.GetField("_updatesDlStageZh", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_controller, "");
                controllerType.GetField("_updatesDlStageEn", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_controller, "");
                controllerType.GetField("_updatesDlReceived", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_controller, 0L);
                controllerType.GetField("_updatesDlTotal", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_controller, -1L);
            }
        }

        Invoke("SetTheme", "dark");
        Invoke("SetLanguage", "zh");
        Call("SeedUpdatesPreviewForSmoke", true, true);
        Pump(250);
        var alertsPanel = (FrameworkElement)Find("UpdatesAlertsPanel");
        var mirrorPanel = (FrameworkElement)Find("UpdatesMirrorPanel");
        var proxyHostPanel = (FrameworkElement)Find("UpdatesProxyHostPanel");
        Check(alertsPanel.IsVisible, "alerts disclosure panel visible when expanded");
        Check(mirrorPanel.IsVisible, "mirror/proxy disclosure panel visible when expanded");
        Check(proxyHostPanel.IsVisible, "proxy host/port row visible for SOCKS5");
        if (sv != null && mirrorPanel != null) { mirrorPanel.BringIntoView(); Pump(250); }
        Shot("win-updates-mirror-dark-zh", false);

        Invoke("SetTheme", "light");
        Invoke("SetLanguage", "en");
        if (sv != null && mirrorPanel != null) { mirrorPanel.BringIntoView(); Pump(250); }
        Shot("win-updates-mirror-light-en", false);

        Invoke("SetTheme", "dark");
        Invoke("SetLanguage", "zh");
        var localDataCard = (FrameworkElement)Find("LocalDataCard");
        var storageRow = (FrameworkElement)Find("UpdatesStorageRow");
        var openUpdBtn = (Button)Find("UpdatesStorageOpenButton");
        var clearLocalBtn = (Button)Find("ClearLocalDataButton");
        var storageMeta = (TextBlock)Find("UpdatesStorageMeta");
        var localSummary = (TextBlock)Find("LocalDataSummary");
        if (sv != null && localDataCard != null) { localDataCard.BringIntoView(); Pump(250); }
        Check(storageRow != null && storageRow.IsVisible && storageRow.ActualHeight > 0 &&
              openUpdBtn != null && openUpdBtn.IsVisible && !string.IsNullOrEmpty(storageMeta.Text),
            "UpdatesStorageRow visible and populated in Settings");
        Check(localDataCard != null && localDataCard.IsVisible && localDataCard.ActualHeight > 0 &&
              clearLocalBtn != null && clearLocalBtn.IsVisible && !string.IsNullOrEmpty(localSummary.Text),
            "LocalDataCard visible and populated in Settings");
        Shot("win-localdata-dark-zh", false);

        ((Button)Find("SettingsCloseButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump(150);
    }

    static void CheckUeBootstrapperAndTriage(string settingsDirectory)
    {
        var asm = _controller.GetType().Assembly;
        var ueType = asm.GetType("OptScalerNR.Launcher.UeBootstrapper", true);
        var isInside = ueType.GetMethod("IsInsideUeBinariesDir", BindingFlags.Static | BindingFlags.Public);
        var isBootVi = ueType.GetMethod("IsBootstrapVersionInfo", BindingFlags.Static | BindingFlags.Public);
        var detectExe = ueType.GetMethod("DetectForExe", BindingFlags.Static | BindingFlags.Public);
        var detectFolder = ueType.GetMethod("DetectForFolder", BindingFlags.Static | BindingFlags.Public);

        Check((bool)isInside.Invoke(null, new object[] { @"D:\Games\Proj\Binaries\Win64\Proj-Win64-Shipping.exe" }), "IsInsideUeBinariesDir recognizes Binaries\\Win64");
        Check((bool)isInside.Invoke(null, new object[] { @"D:\Games\Proj\Binaries\WinGDK\Proj-WinGDK-Shipping.exe" }), "IsInsideUeBinariesDir recognizes Binaries\\WinGDK");
        Check((bool)isInside.Invoke(null, new object[] { @"D:\Games\Proj\Binaries\Win32\Proj-Win32-Shipping.exe" }), "IsInsideUeBinariesDir recognizes Binaries\\Win32");
        Check(!(bool)isInside.Invoke(null, new object[] { @"D:\Games\Proj\Proj.exe" }), "IsInsideUeBinariesDir rejects top-level game EXE");

        Check((bool)isBootVi.Invoke(null, new object[] { "BootstrapPackagedGame", "", "" }), "IsBootstrapVersionInfo matches InternalName");
        Check((bool)isBootVi.Invoke(null, new object[] { "", "BootstrapPackagedGame.exe", "" }), "IsBootstrapVersionInfo matches OriginalFilename");
        Check((bool)isBootVi.Invoke(null, new object[] { "", "", "Unreal BootstrapPackagedGame stub" }), "IsBootstrapVersionInfo matches FileDescription");
        Check(!(bool)isBootVi.Invoke(null, new object[] { "Sandfall", "Sandfall-Win64-Shipping.exe", "Sandfall" }), "IsBootstrapVersionInfo rejects real shipping binary");

        var tmpRoot = Path.Combine(settingsDirectory, "ue-bootstrap-smoke-" + Guid.NewGuid().ToString("N"));
        try
        {
            // 1) Standard UE packaged game layout (Steam/Epic): <root>\MyGame.exe + Engine\ + MyGame\Binaries\Win64\MyGame-Win64-Shipping.exe
            var ueSteam = Path.Combine(tmpRoot, "MyUeGame");
            var ueSteamEngBin = Path.Combine(ueSteam, "Engine", "Binaries", "Win64");
            var ueSteamWin64 = Path.Combine(ueSteam, "MyGame", "Binaries", "Win64");
            var ueSteamWinGdk = Path.Combine(ueSteam, "MyGame", "Binaries", "WinGDK");
            Directory.CreateDirectory(ueSteamEngBin);
            Directory.CreateDirectory(ueSteamWin64);
            Directory.CreateDirectory(ueSteamWinGdk);
            var stubExe = Path.Combine(ueSteam, "MyGame.exe");
            var shipWin64 = Path.Combine(ueSteamWin64, "MyGame-Win64-Shipping.exe");
            var shipWinGdk = Path.Combine(ueSteamWinGdk, "MyGame-WinGDK-Shipping.exe");
            var crashShip = Path.Combine(ueSteamWin64, "CrashReportClient-Win64-Shipping.exe");
            var serverShip = Path.Combine(ueSteamWin64, "MyGameDedicatedServer-Win64-Shipping.exe");
            var engCrash = Path.Combine(ueSteamEngBin, "CrashReportClient-Win64-Shipping.exe");
            File.WriteAllBytes(stubExe, new byte[128]);
            File.WriteAllBytes(shipWin64, new byte[4096]);
            File.WriteAllBytes(shipWinGdk, new byte[4096]);
            File.WriteAllBytes(crashShip, new byte[8192]);
            File.WriteAllBytes(serverShip, new byte[8192]);
            File.WriteAllBytes(engCrash, new byte[8192]);

            var redir = detectExe.Invoke(null, new object[] { stubExe });
            Check(redir != null, "DetectForExe detects top-level UE bootstrapper");
            Check(string.Equals((string)Member(redir, "RecommendedExe"), shipWin64, StringComparison.OrdinalIgnoreCase),
                "DetectForExe prefers Win64-Shipping.exe on non-GDK layout and ignores crash/server/Engine EXEs");
            Check(string.Equals((string)Member(redir, "GameRoot"), ueSteam, StringComparison.OrdinalIgnoreCase),
                "DetectForExe records game root directory");
            var cands = (string[])Member(redir, "Candidates");
            Check(cands != null && cands.Length == 2, "DetectForExe returns both Win64 and WinGDK shipping candidates only");
            Check(detectExe.Invoke(null, new object[] { shipWin64 }) == null,
                "DetectForExe does not redirect an EXE already inside Binaries\\Win64");

            var folderRedir = detectFolder.Invoke(null, new object[] { ueSteam });
            Check(folderRedir != null && string.Equals((string)Member(folderRedir, "RecommendedExe"), shipWin64, StringComparison.OrdinalIgnoreCase),
                "DetectForFolder detects UE root folder and picks Win64-Shipping.exe");

            // 2) Xbox/GDK layout with MicrosoftGame.Config + Content\Engine + WinGDK-Shipping.exe
            var ueGdk = Path.Combine(tmpRoot, "XboxUeGame");
            var ueGdkContent = Path.Combine(ueGdk, "Content");
            Directory.CreateDirectory(Path.Combine(ueGdkContent, "Engine"));
            var gdkBin = Path.Combine(ueGdkContent, "Sandfall", "Binaries", "WinGDK");
            var win64Bin = Path.Combine(ueGdkContent, "Sandfall", "Binaries", "Win64");
            Directory.CreateDirectory(gdkBin);
            Directory.CreateDirectory(win64Bin);
            File.WriteAllText(Path.Combine(ueGdkContent, "MicrosoftGame.Config"), "<Game/>");
            var gdkStub = Path.Combine(ueGdk, "gamelaunch.exe");
            var gdkShip = Path.Combine(gdkBin, "Sandfall-WinGDK-Shipping.exe");
            var win64Ship = Path.Combine(win64Bin, "Sandfall-Win64-Shipping.exe");
            File.WriteAllBytes(gdkStub, new byte[64]);
            File.WriteAllBytes(gdkShip, new byte[2048]);
            File.WriteAllBytes(win64Ship, new byte[2048]);
            var gdkRedir = detectExe.Invoke(null, new object[] { gdkStub });
            Check(gdkRedir != null && string.Equals((string)Member(gdkRedir, "RecommendedExe"), gdkShip, StringComparison.OrdinalIgnoreCase),
                "DetectForExe prefers WinGDK-Shipping.exe for Xbox/GDK packages");

            // 3) Non-UE game should never trigger redirect
            var nonUe = Path.Combine(tmpRoot, "PlainGame");
            Directory.CreateDirectory(nonUe);
            var plainExe = Path.Combine(nonUe, "PlainGame.exe");
            File.WriteAllBytes(plainExe, new byte[256]);
            Check(detectExe.Invoke(null, new object[] { plainExe }) == null, "DetectForExe ignores non-UE EXE");
            Check(detectFolder.Invoke(null, new object[] { nonUe }) == null, "DetectForFolder ignores non-UE folder");

            // 4) Non-mandatory UE redirect dialog renders cleanly in zh/en for both EXE and Folder modes
            var buildDlg = _controller.GetType().GetMethod("BuildUeRedirectDialogForSmoke", BindingFlags.Instance | BindingFlags.NonPublic);
            Check(buildDlg != null, "BuildUeRedirectDialogForSmoke exists");
            if (buildDlg != null && redir != null)
            {
                foreach (var lang in new[] { "zh", "en" })
                {
                    Invoke("SetLanguage", lang);
                    foreach (var isFolder in new[] { false, true })
                    {
                        var dlg = (Window)buildDlg.Invoke(_controller, new object[] { isFolder ? folderRedir : redir, isFolder });
                        Check(dlg != null, "UE redirect dialog constructed: " + lang + "-" + (isFolder ? "folder" : "exe"));
                        if (dlg != null)
                        {
                            dlg.WindowStartupLocation = WindowStartupLocation.Manual;
                            dlg.Left = -3000; dlg.Top = -3000;
                            dlg.Show();
                            Pump(200);
                            if (lang == "zh" && !isFolder) ShotWindow(dlg, "win-ue-redirect-zh");
                            dlg.Close();
                            Pump(100);
                        }
                    }
                }
            }

            // 5) RtLogTriage flags CheckQuirks Game Name: BootstrapPackagedGame as Red
            var triageType = asm.GetType("OptScalerNR.Launcher.RtLogTriage", true);
            var analyzeMethod = triageType.GetMethod("AnalyzeDirectory", BindingFlags.Static | BindingFlags.Public);
            var bootLogDir = Path.Combine(tmpRoot, "triage-boot");
            Directory.CreateDirectory(bootLogDir);
            File.WriteAllText(Path.Combine(bootLogDir, "OptiScaler.log"),
                "[12:00:00.000] [info] OptiScaler loaded\r\n[12:00:00.010] [info] CheckQuirks Game Name: BootstrapPackagedGame\r\n");
            var bootReport = analyzeMethod.Invoke(null, new object[] { bootLogDir, stubExe });
            Check(bootReport != null && Convert.ToString(Member(bootReport, "Status")) == "Red",
                "RtLogTriage marks BootstrapPackagedGame OptiScaler.log as Red");
            var bootFindings = (System.Collections.IList)Member(bootReport, "Findings");
            bool sawBootFinding = false;
            if (bootFindings != null)
            {
                foreach (var f in bootFindings)
                {
                    if ((string)Member(f, "Code") == "OPTISCALER_UE_BOOTSTRAPPER")
                    {
                        sawBootFinding = Convert.ToString(Member(f, "Severity")) == "Red" &&
                            !string.IsNullOrEmpty((string)Member(f, "TitleZh")) &&
                            !string.IsNullOrEmpty((string)Member(f, "TitleEn")) &&
                            !string.IsNullOrEmpty((string)Member(f, "DetailZh")) &&
                            !string.IsNullOrEmpty((string)Member(f, "DetailEn")) &&
                            ((string)Member(f, "Evidence")).IndexOf("BootstrapPackagedGame", StringComparison.OrdinalIgnoreCase) >= 0;
                    }
                }
            }
            Check(sawBootFinding, "RtLogTriage emits bilingual Red OPTISCALER_UE_BOOTSTRAPPER finding");

            var cleanLogDir = Path.Combine(tmpRoot, "triage-clean");
            Directory.CreateDirectory(cleanLogDir);
            File.WriteAllText(Path.Combine(cleanLogDir, "OptiScaler.log"),
                "[12:00:00.000] [info] OptiScaler loaded\r\n[12:00:00.010] [info] CheckQuirks Game Name: MyGame-Win64-Shipping\r\n");
            var cleanReport = analyzeMethod.Invoke(null, new object[] { cleanLogDir, shipWin64 });
            var cleanFindings = (System.Collections.IList)Member(cleanReport, "Findings");
            bool cleanFlaggedBoot = false;
            if (cleanFindings != null)
            {
                foreach (var f in cleanFindings)
                    if ((string)Member(f, "Code") == "OPTISCALER_UE_BOOTSTRAPPER") cleanFlaggedBoot = true;
            }
            Check(!cleanFlaggedBoot, "RtLogTriage does not false-flag normal Shipping EXE OptiScaler.log");

            var rrFailDir = Path.Combine(tmpRoot, "triage-otterrr-split");
            Directory.CreateDirectory(rrFailDir);
            File.WriteAllText(Path.Combine(rrFailDir, "OtterRR.log"),
                "OtterRR 2.1.2\r\n" +
                "D3D12 backend off, Vulkan from now on: a network kernel did not build on D3D12: enc_stage_128_128_160_f\r\n" +
                "[OtterRR] Vulkan bridge cannot split command list (disabled by coexistence rule)\r\n");
            var rrFailReport = analyzeMethod.Invoke(null, new object[] { rrFailDir, stubExe });
            Check(rrFailReport != null && Convert.ToString(Member(rrFailReport, "Status")) == "Red",
                "RtLogTriage marks OtterRR split refusal log as Red");
            var rrFailFindings = (System.Collections.IList)Member(rrFailReport, "Findings");
            bool sawRrFallback = false, sawRrSplit = false, sawRrHealthy = false;
            if (rrFailFindings != null)
            {
                foreach (var f in rrFailFindings)
                {
                    var code = (string)Member(f, "Code");
                    if (code == "OPENRR_D3D12_FALLBACK") sawRrFallback = true;
                    else if (code == "OPENRR_SPLIT_FAILED") sawRrSplit = Convert.ToString(Member(f, "Severity")) == "Red";
                    else if (code == "OPENRR_HEALTHY") sawRrHealthy = true;
                }
            }
            Check(sawRrFallback && sawRrSplit && !sawRrHealthy,
                "RtLogTriage emits OPENRR_D3D12_FALLBACK and Red OPENRR_SPLIT_FAILED without OPENRR_HEALTHY");

            var rrWarnDir = Path.Combine(tmpRoot, "triage-otterrr-split-transient");
            Directory.CreateDirectory(rrWarnDir);
            File.WriteAllText(Path.Combine(rrWarnDir, "OtterRR.log"),
                "OtterRR 2.1.2\r\n" +
                "[OtterRR] Vulkan bridge cannot split command list (a query is open in the command list)\r\n");
            var rrWarnReport = analyzeMethod.Invoke(null, new object[] { rrWarnDir, stubExe });
            Check(rrWarnReport != null && Convert.ToString(Member(rrWarnReport, "Status")) == "Yellow",
                "RtLogTriage marks transient OtterRR split failure log as Yellow");
            var rrWarnFindings = (System.Collections.IList)Member(rrWarnReport, "Findings");
            bool sawRrWarnSplit = false, sawRrWarnHealthy = false;
            if (rrWarnFindings != null)
            {
                foreach (var f in rrWarnFindings)
                {
                    var code = (string)Member(f, "Code");
                    if (code == "OPENRR_SPLIT_FAILED") sawRrWarnSplit = Convert.ToString(Member(f, "Severity")) == "Yellow";
                    else if (code == "OPENRR_HEALTHY") sawRrWarnHealthy = true;
                }
            }
            Check(sawRrWarnSplit && !sawRrWarnHealthy,
                "RtLogTriage emits Yellow OPENRR_SPLIT_FAILED for transient split refusal without OPENRR_HEALTHY");
        }
        finally
        {
            try { if (Directory.Exists(tmpRoot)) Directory.Delete(tmpRoot, true); } catch { }
        }
    }

    static void CheckHardwareSelection()
    {
        var ctrlType = _controller.GetType();
        var adapterType = ctrlType.GetNestedType("HardwareAdapter", BindingFlags.NonPublic);
        var selectMethod = ctrlType.GetMethod("SelectBestHardwareAdapter", BindingFlags.Static | BindingFlags.NonPublic);
        var presentMethod = ctrlType.GetMethod("ReadPresentDisplayDriverSubkeys", BindingFlags.Static | BindingFlags.NonPublic);
        var readMethod = ctrlType.GetMethod("ReadPhysicalAdapter", BindingFlags.Static | BindingFlags.NonPublic);
        var listType = typeof(List<>).MakeGenericType(adapterType);

        Func<string, int, int, bool, bool, bool, object> make = (name, rank, index, present, started, primary) => {
            var a = Activator.CreateInstance(adapterType);
            SetMember(a, "Name", name);
            SetMember(a, "Rank", rank);
            SetMember(a, "Index", index);
            SetMember(a, "Present", present);
            SetMember(a, "Started", started);
            SetMember(a, "Primary", primary);
            return a;
        };
        Func<object[], string> pick = items => {
            var list = (System.Collections.IList)Activator.CreateInstance(listType);
            foreach (var item in items) list.Add(item);
            var chosen = selectMethod.Invoke(null, new object[] { list });
            return chosen == null ? null : (string)Member(chosen, "Name");
        };

        // Exact user bug: stale 0000 RX 5700 XT left from old disk vs present 0001 RX 9060 XT.
        Check(pick(new[] {
            make("AMD Radeon RX 5700 XT", 0, 0, false, false, false),
            make("AMD Radeon RX 9060 XT", 0, 1, true, true, true)
        }) == "AMD Radeon RX 9060 XT", "present 9060 XT beats stale 5700 XT");

        // Disabled present GPU must not beat a running present GPU.
        Check(pick(new[] {
            make("AMD Radeon RX 5700 XT", 0, 0, true, false, false),
            make("AMD Radeon RX 9060 XT", 0, 1, true, true, false)
        }) == "AMD Radeon RX 9060 XT", "started present GPU beats disabled present GPU");

        // Present discrete GPU beats primary present iGPU.
        Check(pick(new[] {
            make("AMD Radeon(TM) Graphics", 1, 0, true, true, true),
            make("AMD Radeon RX 9060 XT", 0, 1, true, true, false)
        }) == "AMD Radeon RX 9060 XT", "present discrete GPU beats primary iGPU");

        // Fallback tie-breaker without PnP info prefers newer registry index over 0000.
        Check(pick(new[] {
            make("AMD Radeon RX 5700 XT", 0, 0, true, true, false),
            make("AMD Radeon RX 9060 XT", 0, 1, true, true, false)
        }) == "AMD Radeon RX 9060 XT", "higher registry index wins ties");

        // Exercise live SetupDi / cfgmgr32 / user32 P/Invoke on Windows runner without throwing.
        var presentMap = presentMethod.Invoke(null, null);
        Check(presentMap != null, "SetupDi present display adapter map returned");
        readMethod.Invoke(null, null);

        // Verify GPU family classification covers RDNA 3/3.5/4 non-RX models and avoids false warnings on unknown AMD names.
        var classifyMethod = ctrlType.GetMethod("ClassifyGpu", BindingFlags.Static | BindingFlags.NonPublic);
        Func<string, string> classify = gpuName => Convert.ToString(classifyMethod.Invoke(null, new object[] { gpuName }));
        Check(classify("AMD Radeon(TM) 8060S Graphics") == "Rdna3", "8060S classified as Rdna3");
        Check(classify("AMD Radeon(TM) 8050S Graphics") == "Rdna3", "8050S classified as Rdna3");
        Check(classify("AMD Radeon(TM) 890M Graphics") == "Rdna3", "890M classified as Rdna3");
        Check(classify("AMD Radeon 780M Graphics") == "Rdna3", "780M classified as Rdna3");
        Check(classify("AMD Radeon PRO W7900") == "Rdna3", "PRO W7900 classified as Rdna3");
        Check(classify("AMD Radeon AI PRO R9700") == "Rdna4", "AI PRO R9700 classified as Rdna4");
        Check(classify("AMD Radeon RX 9060 XT") == "Rdna4", "RX 9060 XT classified as Rdna4");
        Check(classify("AMD Radeon 680M") == "Rdna2", "680M classified as Rdna2");
        Check(classify("AMD Radeon RX 5700 XT") == "OtherAmd", "RX 5700 XT classified as OtherAmd");
        Check(classify("AMD Radeon(TM) Graphics") == "Unknown", "generic AMD name stays Unknown");

        var resolveArchMethod = ctrlType.GetMethod("ResolveDlssnrGpuArchFromAdapters", BindingFlags.Static | BindingFlags.NonPublic);
        Check(resolveArchMethod != null, "ResolveDlssnrGpuArchFromAdapters exists");
        var idMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "7550", "rdna4" },
            { "744c", "rdna3" },
            { "1900", "rdna3" }
        };
        Func<Tuple<string, string, string, bool>[], string> resolveArch = adapters =>
            (string)resolveArchMethod.Invoke(null, new object[] { adapters, idMap });
        Check(resolveArch(new[] {
            Tuple.Create("7550", "AMD Radeon RX 9070 XT", @"PCI\VEN_1002&DEV_7550&REV_C0", true),
            Tuple.Create("1900", "AMD Radeon 780M Graphics", @"PCI\VEN_1002&DEV_1900&SUBSYS_B0161F4C&REV_B3", true)
        }) == "rdna4", "discrete RX 9070 XT beats integrated 780M for schema-3 layout");
        Check(resolveArch(new[] {
            Tuple.Create("1900", "AMD Radeon 780M Graphics", @"PCI\VEN_1002&DEV_1900&SUBSYS_B0161F4C&REV_B3", true)
        }) == "rdna3", "standalone 780M resolves to rdna3");
        Check(resolveArch(new[] {
            Tuple.Create("7550", "AMD Radeon RX 9070 XT", @"PCI\VEN_1002&DEV_7550&REV_C0", true),
            Tuple.Create("744c", "AMD Radeon RX 7900 XTX", @"PCI\VEN_1002&DEV_744C&REV_C8", true)
        }) == "", "two active discrete AMD generations remain ambiguous");
        Check(resolveArch(new[] {
            Tuple.Create("744c", "AMD Radeon RX 7900 XTX", @"PCI\VEN_1002&DEV_744C&REV_C8", false),
            Tuple.Create("7550", "AMD Radeon RX 9070 XT", @"PCI\VEN_1002&DEV_7550&REV_C0", true)
        }) == "rdna4", "started RX 9070 XT beats disabled RX 7900 XTX");
    }

    static int FinishSmoke()
    {
        try { if (_window != null) _window.Close(); } catch { }
        Pump(200);
        Console.WriteLine(Failures.Count == 0 ? "SMOKE OK" : ("SMOKE FAILED (" + Failures.Count + ")"));
        foreach (var f in Failures) Console.WriteLine("  - " + f);
        return Failures.Count == 0 ? 0 : 1;
    }

    static void CheckCommunityLinks()
    {
        var names = new[] { "GithubButton", "BilibiliButton", "MochizukiAuthorButton", "OpenRrAsiButton", "OpenSrButton", "CameraFiltersButton", "RtxRemixMcPatchButton", "RedRtButton", "OverclockersButton" };
        var urls = new[] { "https://github.com/TheAutomatic/dlss-5-amd-project", "https://space.bilibili.com/291088", "https://gitlab.com/mochizuki0323/DLSSNR-AMD", "https://github.com/TheAutomatic/OtterRR", "https://github.com/TheAutomatic/OpenSR-ACO", "https://github.com/D-PhoebeFOX/CameraFilters", "https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch", "https://github.com/TheAutomatic/RedRT", "https://github.com/Overclockers" };
        var panel = (Panel)VisualTreeHelper.GetParent((Button)Find(names[0]));
        Check(panel.Children.Count == names.Length && _window.FindName("OpenRrAuthorButton") == null, "community links replace the old OpenRR button");
        for (int i = 0; i < names.Length; i++) {
            var button = (Button)Find(names[i]);
            Check(ReferenceEquals(panel.Children[i], button) && (string)button.ToolTip == urls[i], "community link order and URL: " + names[i]);
            var store = typeof(UIElement).GetProperty("EventHandlersStore", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(button, null);
            var handlers = (Array)store.GetType().GetMethod("GetRoutedEventHandlers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Invoke(store, new object[] { ButtonBase.ClickEvent });
            Check(handlers.Length > 0, "community link click wired: " + names[i]);
        }
        foreach (var language in new[] { "en", "zh" }) {
            Invoke("SetLanguage", language);
            Check((string)((Button)Find("OpenRrAsiButton")).Content == "OtterRR", "OtterRR community label: " + language);
            Check((string)((Button)Find("OpenSrButton")).Content == "OpenSR", "OpenSR community label: " + language);
            Check((string)((Button)Find("CameraFiltersButton")).Content == "CameraFilters", "CameraFilters community label: " + language);
            Check((string)((Button)Find("RtxRemixMcPatchButton")).Content == (language == "zh" ? "RTX Remix MC 补丁" : "RTX Remix MC patch"), "RTX Remix community label: " + language);
            Check((string)((Button)Find("RedRtButton")).Content == "RedRT", "RedRT community label: " + language);
        }
        Invoke("SetTheme", "light");
        ((Button)Find("SettingsTab")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump(150);
        Shot("community-links-light-zh", false);
        ((Button)Find("SettingsCloseButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    static void CheckWwmSpoofAndOverrides(Assembly asm, string settingsRoot)
    {
        using (var stream = asm.GetManifestResourceStream("OptScalerNR.Launcher.launcher-overrides.json"))
        {
            Check(stream != null, "embedded launcher-overrides.json resource present");
            if (stream != null)
            {
                using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8))
                {
                    var raw = reader.ReadToEnd();
                    Check(raw.Contains("\"yysls.exe\"") && raw.Contains("\"wwm.exe\""),
                        "embedded openRrVulkanAutoExes contains yysls.exe and wwm.exe");
                }
            }
        }

        var ctrlType = _controller.GetType();
        var gameType = asm.GetType("OptScalerNR.Launcher.GameInfo", true);
        var isWwm = ctrlType.GetMethod("IsWwmGame", BindingFlags.Static | BindingFlags.NonPublic);
        var findAmdSpoof = ctrlType.GetMethod("FindAmdSpoofingSourcePath", BindingFlags.Static | BindingFlags.NonPublic);
        Check(isWwm != null && findAmdSpoof != null, "WWM helper methods reflected");
        if (isWwm == null || findAmdSpoof == null) return;

        var tempRoot = Path.Combine(Path.GetFullPath(settingsRoot), "wwm-smoke-" + Guid.NewGuid().ToString("N"));
        var cnDir = Path.Combine(tempRoot, "cn");
        var glDir = Path.Combine(tempRoot, "gl");
        var otherDir = Path.Combine(tempRoot, "other");
        var pkgEmpty = Path.Combine(tempRoot, "pkg-empty");
        var pkgWithPlugin = Path.Combine(tempRoot, "pkg-full");
        Directory.CreateDirectory(cnDir);
        Directory.CreateDirectory(glDir);
        Directory.CreateDirectory(otherDir);
        Directory.CreateDirectory(pkgEmpty);
        Directory.CreateDirectory(Path.Combine(pkgWithPlugin, "OptiScaler", "plugins"));
        File.WriteAllBytes(Path.Combine(cnDir, "yysls.exe"), new byte[] { 0x4D, 0x5A });
        File.WriteAllBytes(Path.Combine(glDir, "wwm.exe"), new byte[] { 0x4D, 0x5A });
        File.WriteAllBytes(Path.Combine(otherDir, "Cyberpunk2077.exe"), new byte[] { 0x4D, 0x5A });
        File.WriteAllBytes(Path.Combine(pkgWithPlugin, "OptiScaler", "plugins", "AmdSpoofing.asi"), new byte[] { 0x4D, 0x5A });

        Func<string, string, string, object> makeGame = delegate(string id, string name, string exe) {
            var g = Activator.CreateInstance(gameType);
            gameType.GetField("Id").SetValue(g, id);
            gameType.GetField("Name").SetValue(g, name);
            gameType.GetField("Exe").SetValue(g, exe);
            gameType.GetField("Root").SetValue(g, Path.GetDirectoryName(exe));
            return g;
        };

        var gCn = makeGame("smoke:wwm-cn", "燕云十六声", Path.Combine(cnDir, "yysls.exe"));
        var gGl = makeGame("smoke:wwm-gl", "Where Winds Meet", Path.Combine(glDir, "wwm.exe"));
        var gOther = makeGame("smoke:other", "Cyberpunk 2077", Path.Combine(otherDir, "Cyberpunk2077.exe"));

        Check((bool)isWwm.Invoke(null, new object[] { gCn }), "IsWwmGame matches CN yysls.exe");
        Check((bool)isWwm.Invoke(null, new object[] { gGl }), "IsWwmGame matches Global wwm.exe");
        Check(!(bool)isWwm.Invoke(null, new object[] { gOther }), "IsWwmGame rejects Cyberpunk2077.exe");
        Check((string)findAmdSpoof.Invoke(null, new object[] { pkgEmpty }) == "", "FindAmdSpoofingSourcePath returns empty when missing");
        var foundPath = (string)findAmdSpoof.Invoke(null, new object[] { pkgWithPlugin });
        Check(foundPath.EndsWith(Path.Combine("OptiScaler", "plugins", "AmdSpoofing.asi"), StringComparison.OrdinalIgnoreCase),
            "FindAmdSpoofingSourcePath resolves OptiScaler\\plugins\\AmdSpoofing.asi: " + foundPath);

        var selectedField = ctrlType.GetField("_selectedGame", BindingFlags.Instance | BindingFlags.NonPublic);
        var prevSelected = selectedField.GetValue(_controller);
        var prevLang = (string)Member(_controller, "_language");
        var wwmBtn = (Button)Find("WwmSpoofPluginButton");
        Check(wwmBtn != null, "WwmSpoofPluginButton exists in MainWindow.xaml");
        try {
            // Non-WWM with OptiScaler installed stays hidden.
            Directory.CreateDirectory(Path.Combine(otherDir, "OptiScaler", "plugins"));
            File.WriteAllText(Path.Combine(otherDir, "OptiScaler.ini"), "[Plugins]\r\nLoadAsiPlugins=true\r\n");
            selectedField.SetValue(_controller, gOther);
            Call("RefreshUnlockerPlugin");
            Check(wwmBtn.Visibility == Visibility.Collapsed, "WwmSpoofPluginButton hidden for non-WWM game");

            // CN yysls.exe without OptiScaler stays hidden.
            selectedField.SetValue(_controller, gCn);
            Call("RefreshUnlockerPlugin");
            Check(wwmBtn.Visibility == Visibility.Collapsed, "WwmSpoofPluginButton hidden when OptiScaler not installed");

            // CN yysls.exe with OptiScaler installed and AmdSpoofing.asi absent -> Enable label.
            Directory.CreateDirectory(Path.Combine(cnDir, "OptiScaler", "plugins"));
            File.WriteAllText(Path.Combine(cnDir, "OptiScaler.ini"), "[Plugins]\r\nLoadAsiPlugins=true\r\n");
            Invoke("SetLanguage", "zh");
            Call("RefreshUnlockerPlugin");
            Check(wwmBtn.Visibility == Visibility.Visible, "WwmSpoofPluginButton visible for CN yysls.exe with OptiScaler");
            Check((string)wwmBtn.Content == "启用燕云 DLSS 扩展插件", "WwmSpoofPluginButton ZH enable label: " + wwmBtn.Content);
            Invoke("SetLanguage", "en");
            Call("RefreshUnlockerPlugin");
            Check((string)wwmBtn.Content == "Enable WWM DLSS plugin", "WwmSpoofPluginButton EN enable label: " + wwmBtn.Content);

            // CN yysls.exe with AmdSpoofing.asi present -> Remove label.
            File.WriteAllBytes(Path.Combine(cnDir, "OptiScaler", "plugins", "AmdSpoofing.asi"), new byte[] { 0x4D, 0x5A });
            Invoke("SetLanguage", "zh");
            Call("RefreshUnlockerPlugin");
            Check((string)wwmBtn.Content == "移除燕云 DLSS 扩展插件", "WwmSpoofPluginButton ZH remove label: " + wwmBtn.Content);
            Invoke("SetLanguage", "en");
            Call("RefreshUnlockerPlugin");
            Check((string)wwmBtn.Content == "Remove WWM DLSS plugin", "WwmSpoofPluginButton EN remove label: " + wwmBtn.Content);

            // Global wwm.exe with OptiScaler installed -> visible.
            Directory.CreateDirectory(Path.Combine(glDir, "OptiScaler", "plugins"));
            File.WriteAllText(Path.Combine(glDir, "OptiScaler.ini"), "[Plugins]\r\nLoadAsiPlugins=true\r\n");
            selectedField.SetValue(_controller, gGl);
            Call("RefreshUnlockerPlugin");
            Check(wwmBtn.Visibility == Visibility.Visible, "WwmSpoofPluginButton visible for Global wwm.exe with OptiScaler");
        } finally {
            selectedField.SetValue(_controller, prevSelected);
            Invoke("SetLanguage", prevLang ?? "zh");
            Call("RefreshUnlockerPlugin");
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    static void CheckOpenRrFullSpoofOverrides(Assembly asm, string settingsRoot)
    {
        var recType = asm.GetType("OptScalerNR.Launcher.ProxyRecommendations", true);
        var gameType = asm.GetType("OptScalerNR.Launcher.GameInfo", true);
        var tempDir = Path.Combine(Path.GetFullPath(settingsRoot), "openrr-spoof-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try {
            var rec = Activator.CreateInstance(recType, new object[] { tempDir });
            var shouldFull = recType.GetMethod("ShouldDefaultOpenRrFullSpoof", new[] { gameType });
            var applyOv = recType.GetMethod("ApplyOverridesPayload", new[] { typeof(byte[]) });
            var revProp = recType.GetProperty("EmbeddedOverrideRevision");
            var baseRev = (long)revProp.GetValue(null, null);

            Func<string, object> makeGame = delegate(string exe) {
                var g = Activator.CreateInstance(gameType);
                gameType.GetField("Id").SetValue(g, "smoke:" + exe);
                gameType.GetField("Exe").SetValue(g, @"C:\Games\Test\" + exe);
                return g;
            };

            Check((bool)shouldFull.Invoke(rec, new object[] { makeGame("CrimsonDesert.exe") }),
                "CrimsonDesert.exe defaults to OpenRR full spoofing");
            Check((bool)shouldFull.Invoke(rec, new object[] { makeGame("crimsondesert.exe") }),
                "crimsondesert.exe matches case-insensitively");
            Check(!(bool)shouldFull.Invoke(rec, new object[] { makeGame("Cyberpunk2077.exe") }),
                "Cyberpunk2077.exe stays on OpenRR auto spoofing");

            var customJson = "{\"schema\":1,\"revision\":" + (baseRev + 1) +
                ",\"reviewed\":\"2026-12-23\",\"proxies\":[\"dxgi.dll\",\"winmm.dll\",\"d3d12.dll\",\"winhttp.dll\",\"wininet.dll\",\"dbghelp.dll\",\"version.dll\"],\"openRrFullSpoofExes\":[\"CustomSpoofGame.exe\"],\"profiles\":[]}";
            var res = (string)applyOv.Invoke(rec, new object[] { System.Text.Encoding.UTF8.GetBytes(customJson) });
            Check(res.StartsWith("updated:", StringComparison.Ordinal), "ApplyOverridesPayload accepts custom openRrFullSpoofExes: " + res);
            Check((bool)shouldFull.Invoke(rec, new object[] { makeGame("CustomSpoofGame.exe") }),
                "hot-updated openRrFullSpoofExes enables CustomSpoofGame.exe");
            Check(!(bool)shouldFull.Invoke(rec, new object[] { makeGame("CrimsonDesert.exe") }),
                "hot-updated openRrFullSpoofExes replaces embedded list");

            var emptyJson = "{\"schema\":1,\"revision\":" + (baseRev + 2) +
                ",\"reviewed\":\"2026-12-23\",\"proxies\":[\"dxgi.dll\",\"winmm.dll\",\"d3d12.dll\",\"winhttp.dll\",\"wininet.dll\",\"dbghelp.dll\",\"version.dll\"],\"openRrFullSpoofExes\":[],\"profiles\":[]}";
            applyOv.Invoke(rec, new object[] { System.Text.Encoding.UTF8.GetBytes(emptyJson) });
            Check(!(bool)shouldFull.Invoke(rec, new object[] { makeGame("CustomSpoofGame.exe") }),
                "explicit empty openRrFullSpoofExes disables defaults");

            foreach (var badExe in new[] { "../bad.exe", "not_an_exe" }) {
                var badJson = "{\"schema\":1,\"revision\":" + (baseRev + 3) +
                    ",\"reviewed\":\"2026-12-23\",\"proxies\":[\"dxgi.dll\",\"winmm.dll\",\"d3d12.dll\",\"winhttp.dll\",\"wininet.dll\",\"dbghelp.dll\",\"version.dll\"],\"openRrFullSpoofExes\":[\"" + badExe + "\"],\"profiles\":[]}";
                bool threwInvalid = false;
                try {
                    applyOv.Invoke(rec, new object[] { System.Text.Encoding.UTF8.GetBytes(badJson) });
                } catch (TargetInvocationException tie) {
                    threwInvalid = tie.InnerException is InvalidDataException;
                }
                Check(threwInvalid, "invalid openRrFullSpoofExes entry throws InvalidDataException: " + badExe);
            }
        } finally {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    static void CheckOpenRrFullSpoofController(Assembly asm)
    {
        var gameType = asm.GetType("OptScalerNR.Launcher.GameInfo", true);
        var getSpoof = _controller.GetType().GetMethod("GetOpenRrSpoof", BindingFlags.Instance | BindingFlags.NonPublic);
        var map = (Dictionary<string, string>)Member(_controller, "_openRrSpoofByGame");
        var gCd = Activator.CreateInstance(gameType);
        gameType.GetField("Id").SetValue(gCd, "smoke-crimsondesert");
        gameType.GetField("Exe").SetValue(gCd, @"C:\Games\CrimsonDesert\CrimsonDesert.exe");
        var gOther = Activator.CreateInstance(gameType);
        gameType.GetField("Id").SetValue(gOther, "smoke-cyberpunk");
        gameType.GetField("Exe").SetValue(gOther, @"C:\Games\Cyberpunk\Cyberpunk2077.exe");
        try {
            map.Remove("smoke-crimsondesert");
            map.Remove("smoke-cyberpunk");
            Check((string)getSpoof.Invoke(_controller, new object[] { gCd }) == "full",
                "GetOpenRrSpoof defaults to full for CrimsonDesert.exe");
            Check((string)getSpoof.Invoke(_controller, new object[] { gOther }) == "auto",
                "GetOpenRrSpoof defaults to auto for Cyberpunk2077.exe");
            map["smoke-crimsondesert"] = "auto";
            Check((string)getSpoof.Invoke(_controller, new object[] { gCd }) == "auto",
                "GetOpenRrSpoof honors explicit user auto override for CrimsonDesert.exe");
        } finally {
            map.Remove("smoke-crimsondesert");
            map.Remove("smoke-cyberpunk");
        }
    }

    static void CheckCommunityPresets(Assembly asm)
    {
        const BindingFlags staticMethods = BindingFlags.Static | BindingFlags.NonPublic;
        var json = asm.GetType("OptScalerNR.Launcher.JsonUtil", true).GetMethod("Read");
        var updateManager = asm.GetType("OptScalerNR.Launcher.LauncherUpdateManager", true);
        Check((string)updateManager.GetField("ManifestUrl").GetRawConstantValue() ==
            "https://raw.githubusercontent.com/TheAutomatic/dlss-5-amd-project/v2.0/assets/updates/manifest.json",
            "community presets use the official manifest by default");
        var manifestType = asm.GetType("OptScalerNR.Launcher.UpdateManifestDocument", true);
        var readManifest = json.MakeGenericMethod(manifestType);
        var button = (Button)Find("CommunityPresetsButton");
        Check(button.Visibility == Visibility.Collapsed, "community entry hidden without a manifest block");
        var manifest = readManifest.Invoke(null, new object[] {
            "{\"schema\":1,\"communityPresets\":{\"schema\":1,\"enabled\":true,\"minLauncherVersion\":\"2.3.3\",\"indexUrls\":[\"https://mirror.example/index.json\",\"https://example.org/index.json\"],\"relayEndpoint\":\"\"}}"
        });
        var config = Member(manifest, "CommunityPresets");
        var configType = config.GetType();
        var enabled = configType.GetMethod("IsEnabledFor", BindingFlags.Instance | BindingFlags.NonPublic);
        Check((bool)enabled.Invoke(config, new object[] { "2.3.3" }) && !(bool)enabled.Invoke(config, new object[] { "2.3.3-alpha1" }),
            "community manifest respects minimum launcher version");
        Check(((string[])Member(config, "IndexUrls"))[0] == "https://mirror.example/index.json",
            "community manifest preserves index fallback order");
        configType.GetProperty("MinLauncherVersion").SetValue(config, "", null);
        Call("UpdateCommunityPresetsButton", config);
        Check(button.Visibility == Visibility.Visible, "community browsing available with an empty relay");
        configType.GetProperty("Enabled").SetValue(config, false, null);
        Call("UpdateCommunityPresetsButton", config);
        Check(button.Visibility == Visibility.Collapsed, "community kill switch hides the entry");

        var url = configType.GetMethod("HttpsUrl", staticMethods);
        Check(url.Invoke(null, new object[] { "https://example.org/relay", true }) != null &&
            url.Invoke(null, new object[] { "https://example.org:9999", true }) == null &&
            url.Invoke(null, new object[] { "http://example.org", true }) == null &&
            url.Invoke(null, new object[] { "https://user@example.org", true }) == null,
            "community submission only accepts HTTPS 443 relay URLs without user info");

        var presetType = asm.GetType("OptScalerNR.Launcher.CommunityPreset", true);
        var presets = json.MakeGenericMethod(presetType.MakeArrayType()).Invoke(null, new object[] {
            "[{\"id\":\"1\",\"game\":\"Game\",\"gameNameEn\":\"English\\u202e Name\",\"gameNameZh\":\"中文名\",\"code\":\"placeholder\",\"createdAt\":\"2026-12-15T00:00:00Z\",\"useCount\":3}," +
            "{\"id\":\"2\",\"kind\":\"dlssnr-mz5\",\"exe\":\"Game.exe\",\"game\":\"Alias\",\"code\":\"placeholder\",\"createdAt\":\"2026-12-16T00:00:00Z\"}," +
            "{\"id\":\"3\",\"kind\":\"camerafilters\",\"game\":\"Game\"}," +
            "{\"id\":\"4\",\"kind\":\"dlssnr-cf-mz6\",\"exe\":\"Game.exe\",\"game\":\"Alias\",\"code\":\"placeholder\",\"createdAt\":\"2026-12-17T00:00:00Z\"}," +
            "{\"id\":\"5\",\"kind\":\"camerafilters-mz6\",\"exe\":\"Game.exe\",\"game\":\"Alias\",\"code\":\"placeholder\",\"createdAt\":\"2026-12-18T00:00:00Z\"}," +
            "{\"id\":\"6\",\"kind\":\"dlssnr-mz6\",\"exe\":\"Game.exe\",\"game\":\"Alias\",\"code\":\"placeholder\",\"createdAt\":\"2026-12-19T00:00:00Z\"}]"
        });
        var client = asm.GetType("OptScalerNR.Launcher.CommunityPresetClient", true);
        var select = client.GetMethod("SelectPresets", staticMethods);
        var newest = (Array)select.Invoke(null, new[] { presets, "Game" });
        Check(newest.Length == 5 && (string)Member(newest.GetValue(0), "Id") == "6" &&
            (string)Member(newest.GetValue(1), "Id") == "5" &&
            (string)Member(newest.GetValue(2), "Id") == "4" &&
            (string)Member(newest.GetValue(3), "Id") == "2" &&
            (string)Member(newest.GetValue(4), "Id") == "1",
            "community matches exe or game, accepts MZ5/MZ6 kinds, ignores unknown kinds and legacy counts, and lists newest first");
        var displayName = presetType.GetMethod("DisplayName", BindingFlags.Instance | BindingFlags.NonPublic);
        var named = newest.GetValue(4);
        Check((string)displayName.Invoke(named, new object[] { false }) == "English Name" &&
            (string)displayName.Invoke(named, new object[] { true }) == "中文名", "community display names use index locale and strip control characters");
        var displayText = client.GetMethod("DisplayText", staticMethods);
        Check((string)displayText.Invoke(null, new object[] { "GPU\r\nName", 7 }) == "GPU Nam", "community display text is single-line and bounded");

        var catalogType = asm.GetType("OptScalerNR.Launcher.CommunityTagCatalog", true);
        var defaults = catalogType.GetField("Default", staticMethods).GetValue(null);
        var groups = (Array)Member(defaults, "Groups");
        var label = catalogType.GetMethod("Label", BindingFlags.Instance | BindingFlags.NonPublic);
        int tagCount = 0;
        foreach (var group in groups) tagCount += ((Array)Member(group, "Tags")).Length;
        Check(tagCount == 18 && (string)label.Invoke(defaults, new object[] { "other", false }) == "Other", "community offline catalog supplies 18 tags including other");
        var dynamicCatalog = json.MakeGenericMethod(catalogType).Invoke(null, new object[] {
            "{\"schema\":1,\"maxTagsPerPreset\":8,\"groups\":[{\"labelEn\":\"Custom group\",\"tags\":[{\"id\":\"new-tag\",\"labelEn\":\"New tag\"}]}]}"
        });
        catalogType.GetMethod("Normalize", staticMethods).Invoke(null, new[] { dynamicCatalog });
        Check((int)Member(dynamicCatalog, "MaxTags") == 3 &&
            (string)label.Invoke(dynamicCatalog, new object[] { "new-tag", false }) == "New tag", "community loads dynamic tags and enforces the three-tag limit");

        var proxyType = asm.GetType("OptScalerNR.Launcher.UpdateProxyConfig", true);
        var usesTunnel = client.GetMethod("UsesTunnelProxy", staticMethods);
        Func<string, bool> isTunnel = mode => {
            var p = Activator.CreateInstance(proxyType);
            proxyType.GetField("Mode").SetValue(p, mode);
            return (bool)usesTunnel.Invoke(null, new object[] { p });
        };
        Check(isTunnel("socks5") && isTunnel("socks4") && isTunnel("https") &&
            !isTunnel("direct") && !isTunnel("http") && !isTunnel("system") &&
            !(bool)usesTunnel.Invoke(null, new object[] { null }),
            "community preset client routes https/socks4/socks5 through tunnel transport");

        var isReqFail = client.GetMethod("IsRequestFailure", staticMethods);
        Func<Exception, bool> reqFail = ex => (bool)isReqFail.Invoke(null, new object[] { ex });
        Check(reqFail(new System.Net.Sockets.SocketException(10060)) &&
            reqFail(new IOException("io")) &&
            reqFail(new System.Net.WebException("web")) &&
            reqFail(new TimeoutException("timeout")) &&
            reqFail(new InvalidDataException("data")) &&
            !reqFail(new InvalidOperationException("op")),
            "community preset request failure classification includes socket errors");

        // Generic EXE inference, publish game-name resolution, and current-game matching
        var gamePaths = asm.GetType("OptScalerNR.Launcher.GamePaths", true);
        var inferName = gamePaths.GetMethod("InferGameNameFromExe", BindingFlags.Static | BindingFlags.Public);
        Check((string)inferName.Invoke(null, new object[] { @"D:\鸣潮\Wuthering Waves Game\Client\Binaries\Win64\Client-Win64-Shipping.exe", null }) == "Wuthering Waves Game",
            "InferGameNameFromExe walks up WuWa UE directories");
        Check((string)inferName.Invoke(null, new object[] { @"D:\Where Winds Meet\Engine\Binaries\Win64r\yysls.exe", null }) == "Where Winds Meet",
            "InferGameNameFromExe walks up WWM Engine/Binaries/Win64r");
        Check((string)inferName.Invoke(null, new object[] { @"D:\SilverPalace\Binaries\Win64\SilverPalaceClient-Win64-Shipping.exe", null }) == "SilverPalace",
            "InferGameNameFromExe walks up Silver Palace Binaries/Win64");
        Check((string)inferName.Invoke(null, new object[] { @"D:\Cyberpunk 2077\bin\x64\Cyberpunk2077.exe", null }) == "Cyberpunk 2077",
            "InferGameNameFromExe walks up Cyberpunk bin/x64");
        Check((string)inferName.Invoke(null, new object[] { @"D:\Games\Client-Win64-Shipping.exe", null }) == "Client-Win64-Shipping",
            "InferGameNameFromExe stops before container folder Games");

        var isGenericTag = client.GetMethod("IsGenericExeTag", staticMethods);
        Check((bool)isGenericTag.Invoke(null, new object[] { "Client-Win64-Shipping" }) &&
            (bool)isGenericTag.Invoke(null, new object[] { "Client-Win64-Shipping.exe" }) &&
            !(bool)isGenericTag.Invoke(null, new object[] { "SilverPalaceClient-Win64-Shipping" }) &&
            !(bool)isGenericTag.Invoke(null, new object[] { "Game | 4K" }) &&
            !(bool)isGenericTag.Invoke(null, new object[] { "Game \"Test\"" }),
            "IsGenericExeTag matches generic engine exe names only and handles invalid path chars");

        var isUsableName = client.GetMethod("IsUsableCustomGameName", staticMethods);
        Check((bool)isUsableName.Invoke(null, new object[] { "Game | 4K", "Client-Win64-Shipping" }) &&
            (bool)isUsableName.Invoke(null, new object[] { "Game \"Test\"", "Client-Win64-Shipping" }),
            "IsUsableCustomGameName accepts titles containing pipe or quotes without throwing");

        var gameInfoType = asm.GetType("OptScalerNR.Launcher.GameInfo", true);
        var resolveName = client.GetMethod("ResolvePublishGameName", staticMethods);
        var matchesCurrent = client.GetMethod("MatchesCurrentGame", staticMethods);
        Func<string, string, string, string, object> makeGame = (name, custom, exe, root) => {
            var g = Activator.CreateInstance(gameInfoType);
            SetMember(g, "Name", name);
            SetMember(g, "CustomName", custom);
            SetMember(g, "Exe", exe);
            SetMember(g, "Root", root);
            return g;
        };
        var wuwaLegacy = makeGame("Client-Win64-Shipping", "", @"D:\鸣潮\Wuthering Waves Game\Client\Binaries\Win64\Client-Win64-Shipping.exe", @"D:\鸣潮\Wuthering Waves Game\Client\Binaries\Win64");
        Check((string)resolveName.Invoke(null, new object[] { wuwaLegacy, "Client-Win64-Shipping" }) == "Wuthering Waves",
            "ResolvePublishGameName recovers WuWa from legacy Client-Win64-Shipping cache");
        var wwmLegacy = makeGame("Win64r", "", @"D:\Where Winds Meet\Engine\Binaries\Win64r\yysls.exe", @"D:\Where Winds Meet\Engine\Binaries\Win64r");
        Check((string)resolveName.Invoke(null, new object[] { wwmLegacy, "yysls" }) == "Where Winds Meet",
            "ResolvePublishGameName recovers WWM from legacy Win64r cache");
        var customRenamed = makeGame("Client-Win64-Shipping", "My Custom WuWa", @"D:\鸣潮\Wuthering Waves Game\Client\Binaries\Win64\Client-Win64-Shipping.exe", @"D:\鸣潮");
        Check((string)resolveName.Invoke(null, new object[] { customRenamed, "Client-Win64-Shipping" }) == "My Custom WuWa",
            "ResolvePublishGameName prefers non-generic CustomName");
        var specialCharCustom = makeGame("Client-Win64-Shipping", "Game | 4K", @"D:\Games\Client-Win64-Shipping.exe", @"D:\Games");
        Check((string)resolveName.Invoke(null, new object[] { specialCharCustom, "Client-Win64-Shipping" }) == "Game | 4K",
            "ResolvePublishGameName handles CustomName with pipe character without throwing");
        var otherGeneric = makeGame("Client-Win64-Shipping", "", @"D:\Games\Client-Win64-Shipping.exe", @"D:\Games");
        Check((string)resolveName.Invoke(null, new object[] { otherGeneric, "Client-Win64-Shipping" }) == "Client-Win64-Shipping",
            "ResolvePublishGameName does not false-identify unrelated Client-Win64-Shipping game");

        var wuwaPreset = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"9\",\"exe\":\"Client-Win64-Shipping\",\"game\":\"wuwa\",\"gameName\":\"Wuthering Waves\",\"gameNameZh\":\"鸣潮\",\"gameNameEn\":\"Wuthering Waves\",\"code\":\"placeholder\"}"
        });
        Check((bool)matchesCurrent.Invoke(null, new object[] { wuwaPreset, wuwaLegacy, "Client-Win64-Shipping", "wuwa", "Wuthering Waves", null }),
            "MatchesCurrentGame matches WuWa community preset for WuWa game");
        Check(!(bool)matchesCurrent.Invoke(null, new object[] { wuwaPreset, otherGeneric, "Client-Win64-Shipping", "", "Client-Win64-Shipping", null }),
            "MatchesCurrentGame does not star WuWa for unrelated Client-Win64-Shipping game");
        var otherGenericWithTitle = makeGame("Some Other UE Game", "", @"D:\Some Other UE Game\Client\Binaries\Win64\Client-Win64-Shipping.exe", @"D:\Some Other UE Game");
        Check(!(bool)matchesCurrent.Invoke(null, new object[] { wuwaPreset, otherGenericWithTitle, "Client-Win64-Shipping", "", "Some Other UE Game", null }),
            "MatchesCurrentGame does not star WuWa for differently named generic UE game");
        var nteGame = makeGame("异环", "", @"D:\NTE\Game.exe", @"D:\NTE");
        var ntePreset = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"20\",\"exe\":\"Game\",\"game\":\"HT-Win64-Shipping\",\"gameName\":\"Neverness to Everness\",\"gameNameZh\":\"异环\",\"gameNameEn\":\"Neverness to Everness\",\"code\":\"placeholder\"}"
        });
        Check((bool)matchesCurrent.Invoke(null, new object[] { ntePreset, nteGame, "Game", "nte", "NTE", null }),
            "MatchesCurrentGame matches NTE generic-EXE preset to HT-Win64-Shipping archive entry");
        var rawGenericPreset = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"21\",\"exe\":\"Client-Win64-Shipping\",\"game\":\"Client-Win64-Shipping\",\"gameName\":\"Client-Win64-Shipping\",\"code\":\"placeholder\"}"
        });
        var uncatGenericPreset = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"22\",\"exe\":\"Client-Win64-Shipping\",\"game\":\"unclassified\",\"gameName\":\"Uncategorized\",\"gameNameZh\":\"未分类\",\"gameNameEn\":\"Uncategorized\",\"code\":\"placeholder\"}"
        });
        Check(!(bool)matchesCurrent.Invoke(null, new object[] { rawGenericPreset, wuwaLegacy, "Client-Win64-Shipping", "wuwa", "Wuthering Waves", null }),
            "MatchesCurrentGame does not star unclassified generic-EXE preset for WuWa");
        Check(!(bool)matchesCurrent.Invoke(null, new object[] { uncatGenericPreset, wuwaLegacy, "Client-Win64-Shipping", "wuwa", "Wuthering Waves", null }),
            "MatchesCurrentGame does not star unclassified bucket preset for WuWa");

        var catType = asm.GetType("OptScalerNR.Launcher.PresetBrowserCategory", true);
        var chromeType = asm.GetType("OptScalerNR.Launcher.PresetBrowserChrome", true);
        var cats = Array.CreateInstance(catType, 4);
        var catAll = Activator.CreateInstance(catType); SetMember(catAll, "Key", "all"); SetMember(catAll, "Label", "全部");
        var catUncat = Activator.CreateInstance(catType); SetMember(catUncat, "Key", "unclassified"); SetMember(catUncat, "Label", "AAA 未分类"); SetMember(catUncat, "IsBottom", true);
        var catZ = Activator.CreateInstance(catType); SetMember(catZ, "Key", "zzz"); SetMember(catZ, "Label", "ZZZ"); SetMember(catZ, "Count", 2);
        var catA = Activator.CreateInstance(catType); SetMember(catA, "Key", "aaa"); SetMember(catA, "Label", "AAA"); SetMember(catA, "Count", 1);
        cats.SetValue(catUncat, 0); cats.SetValue(catA, 1); cats.SetValue(catZ, 2); cats.SetValue(catAll, 3);
        var ordered = (Array)chromeType.GetMethod("OrderCategories", staticMethods).Invoke(null, new object[] { cats });
        Check((string)Member(ordered.GetValue(0), "Key") == "all" &&
            (string)Member(ordered.GetValue(1), "Key") == "zzz" &&
            (string)Member(ordered.GetValue(2), "Key") == "aaa" &&
            (string)Member(ordered.GetValue(3), "Key") == "unclassified",
            "OrderCategories orders regular games by count descending and keeps unclassified bucket at the bottom");

        // CommunityGameCatalog deserialization, exact/regex/nickname/typo matching, and locale prompt labels
        var aliasDocType = asm.GetType("OptScalerNR.Launcher.CommunityAliasDocument", true);
        var gameCatalogType = asm.GetType("OptScalerNR.Launcher.CommunityGameCatalog", true);
        var aliasJson =
            "{\"schema\":1,\"aliases\":{" +
            "\"ZenlessZoneZero\":{\"canonicalExe\":\"ZenlessZoneZero\",\"displayName\":\"Zenless Zone Zero\",\"displayNameZh\":\"绝区零\",\"displayNameEn\":\"Zenless Zone Zero\",\"nicknames\":[\"ZZZ\",\"绝区0\"]}," +
            "\"b1-Win64-Shipping\":{\"canonicalExe\":\"b1-Win64-Shipping\",\"displayName\":\"Black Myth: Wukong\",\"displayNameZh\":\"黑神话：悟空\",\"displayNameEn\":\"Black Myth: Wukong\",\"nicknames\":[\"BMW\",\"Wukong\",\"黑猴\"]}," +
            "\"HT-Win64-Shipping\":{\"canonicalExe\":\"HT-Win64-Shipping\",\"displayName\":\"Neverness to Everness\",\"displayNameZh\":\"异环\",\"displayNameEn\":\"Neverness to Everness\",\"nicknames\":[\"NTE\"]}," +
            "\"SilverPalaceClient-Win64-Shipping\":{\"canonicalExe\":\"SilverPalaceClient-Win64-Shipping\",\"displayName\":\"Silver Palace\",\"displayNameZh\":\"白银之城\",\"displayNameEn\":\"Silver Palace\",\"nicknames\":[\"白银城\"]}," +
            "\"re2\":{\"canonicalExe\":\"re2\",\"displayName\":\"Resident Evil 2\",\"displayNameZh\":\"生化危机 2 重制版\",\"displayNameEn\":\"Resident Evil 2\",\"nicknames\":[\"RE2\",\"生化危机2\"]}," +
            "\"re3\":{\"canonicalExe\":\"re3\",\"displayName\":\"Resident Evil 3\",\"displayNameZh\":\"生化危机 3 重制版\",\"displayNameEn\":\"Resident Evil 3\",\"nicknames\":[\"RE3\",\"生化危机3\"]}" +
            "},\"nameAliases\":[" +
            "{\"canonicalExe\":\"wuwa\",\"displayName\":\"Wuthering Waves\",\"displayNameZh\":\"鸣潮\",\"displayNameEn\":\"Wuthering Waves\",\"names\":[\"Wuthering Waves\",\"鸣潮\",\"WuWa\",\"鸣朝\"]}" +
            "]}";
        var aliasDoc = json.MakeGenericMethod(aliasDocType).Invoke(null, new object[] { aliasJson });
        var gameCat = gameCatalogType.GetMethod("FromDocument", staticMethods).Invoke(null, new[] { aliasDoc });
        var matchMethod = gameCatalogType.GetMethod("Match", BindingFlags.Instance | BindingFlags.NonPublic);
        Func<string, string, Tuple<string, string, string, string>> runMatch = (input, exe) => {
            var m = matchMethod.Invoke(gameCat, new object[] { input, exe });
            var kind = Member(m, "Kind").ToString();
            var entry = Member(m, "Entry");
            if (entry == null) return Tuple.Create(kind, "", "", "");
            var prompt = entry.GetType().GetMethod("PromptLabel", BindingFlags.Instance | BindingFlags.NonPublic);
            return Tuple.Create(
                kind,
                (string)Member(entry, "DisplayName"),
                (string)prompt.Invoke(entry, new object[] { true }),
                (string)prompt.Invoke(entry, new object[] { false }));
        };
        var mWuwaExact = runMatch("鸣潮", "Client-Win64-Shipping");
        Check(mWuwaExact.Item1 == "Exact" && mWuwaExact.Item2 == "Wuthering Waves", "CommunityGameCatalog exact matches 鸣潮");
        var mWuwaEnExact = runMatch("Wuthering Waves", "Client-Win64-Shipping");
        Check(mWuwaEnExact.Item1 == "Exact" && mWuwaEnExact.Item2 == "Wuthering Waves", "CommunityGameCatalog exact matches Wuthering Waves");
        var mZzzExact = runMatch("绝区零", "ZenlessZoneZero");
        Check(mZzzExact.Item1 == "Exact" && mZzzExact.Item2 == "Zenless Zone Zero", "CommunityGameCatalog exact matches 绝区零");
        var mWuwaFuzzy = runMatch("鸣潮a", "Client-Win64-Shipping");
        Check(mWuwaFuzzy.Item1 == "Fuzzy" && mWuwaFuzzy.Item2 == "Wuthering Waves" &&
            mWuwaFuzzy.Item3 == "鸣潮（Wuthering Waves）" && mWuwaFuzzy.Item4 == "Wuthering Waves",
            "CommunityGameCatalog fuzzy matches 鸣潮a and formats localized prompt labels without English parens");
        var mZzzNick = runMatch("ZZZ", "Game");
        var mZzzVer = runMatch("zzz 1.5", "Game");
        Check(mZzzNick.Item1 == "Fuzzy" && mZzzNick.Item2 == "Zenless Zone Zero" &&
            mZzzVer.Item1 == "Fuzzy" && mZzzVer.Item2 == "Zenless Zone Zero",
            "CommunityGameCatalog fuzzy matches ZZZ and zzz 1.5");
        var mWukongNick = runMatch("黑猴", "Game");
        Check(mWukongNick.Item1 == "Fuzzy" && mWukongNick.Item2 == "Black Myth: Wukong",
            "CommunityGameCatalog fuzzy matches 黑猴 nickname");
        var mSpTypo = runMatch("白银之诚", "Game");
        var mWuwaTypo = runMatch("Wutherng Waves", "Game");
        Check(mSpTypo.Item1 == "Fuzzy" && mSpTypo.Item2 == "Silver Palace" &&
            mWuwaTypo.Item1 == "Fuzzy" && mWuwaTypo.Item2 == "Wuthering Waves",
            "CommunityGameCatalog fuzzy matches single-char CJK and Latin typos");
        Check(runMatch("content", "Game").Item1 == "None" &&
            runMatch("Random Unlisted Indie", "Game").Item1 == "None" &&
            runMatch("Game | 4K", "Game").Item1 == "None",
            "CommunityGameCatalog does not false-match content/unlisted/special-char titles");
        Check(runMatch("生化危机2", "re3").Item2 == "Resident Evil 2",
            "CommunityGameCatalog distinguishes sequel numbers cleanly");
        var mExactSeq = runMatch("生化危机2", "Game");
        Check(mExactSeq.Item1 == "Fuzzy" && mExactSeq.Item2 == "Resident Evil 2",
            "CommunityGameCatalog never confuses 生化危机2 with 生化危机3");

        // NFKC + Roman + CJK sequel-numeral folding parity with sync_community_presets.py
        var normName = client.GetMethod("NormalizeNameKey", staticMethods);
        Func<string, string> nk = s => (string)normName.Invoke(null, new object[] { s });
        Check(nk("暗黑4") == "暗黑4" && nk("暗黑 4") == "暗黑4" && nk("暗黑 IV") == "暗黑4" &&
            nk("暗黑IV") == "暗黑4" && nk("暗黑四") == "暗黑4" && nk("暗黑 ４") == "暗黑4",
            "NormalizeNameKey folds Diablo 4 spacing, Roman, CJK, and full-width variants");
        Check(nk("Dark Souls 3") == nk("DARK SOULS III") &&
            nk("FINAL FANTASY 7 REBIRTH") == nk("FINAL FANTASY VII REBIRTH") &&
            nk("Witcher III") == nk("Witcher 3") &&
            nk("GTA 5") == nk("GTA V"),
            "NormalizeNameKey folds Latin Roman numerals cleanly");
        Check(nk("AI LIMIT") == "ailimit" &&
            nk("I Am Alive") == "iamalive" &&
            nk("燕云十六声") == "燕云十六声" &&
            nk("二重螺旋") == "二重螺旋" &&
            nk("Resident Evil Village") == "residentevilvillage",
            "NormalizeNameKey does not mangle non-sequel words");

        var d4Doc = json.MakeGenericMethod(aliasDocType).Invoke(null, new object[] {
            "{\"schema\":1,\"aliases\":{\"Diablo IV\":{\"canonicalExe\":\"Diablo IV\",\"displayName\":\"Diablo IV\",\"displayNameZh\":\"暗黑破坏神 4\",\"displayNameEn\":\"Diablo IV\",\"nicknames\":[\"D4\",\"暗黑4\",\"暗黑破坏神4\"]}}}"
        });
        var d4Cat = gameCatalogType.GetMethod("FromDocument", staticMethods).Invoke(null, new[] { d4Doc });
        foreach (var v in new[] { "暗黑4", "暗黑 4", "暗黑 IV", "暗黑IV", "暗黑四", "暗黑 ４" })
        {
            var m = matchMethod.Invoke(d4Cat, new object[] { v, "Game" });
            var entry = Member(m, "Entry");
            var prompt = entry.GetType().GetMethod("PromptLabel", BindingFlags.Instance | BindingFlags.NonPublic);
            Check(Member(m, "Kind").ToString() == "Fuzzy" &&
                (string)Member(entry, "DisplayName") == "Diablo IV" &&
                (string)prompt.Invoke(entry, new object[] { true }) == "暗黑破坏神 4（Diablo IV）" &&
                (string)prompt.Invoke(entry, new object[] { false }) == "Diablo IV",
                "CommunityGameCatalog fuzzy-matches Diablo IV variant: " + v);
        }
        foreach (var v in new[] { "暗黑破坏神 IV", "Diablo 4" })
        {
            var m = matchMethod.Invoke(d4Cat, new object[] { v, "Game" });
            Check(Member(m, "Kind").ToString() == "Exact" &&
                (string)Member(Member(m, "Entry"), "DisplayName") == "Diablo IV",
                "CommunityGameCatalog exact-matches Diablo IV canonical variant: " + v);
        }

        // Sequel-number guard, compact Roman prefix, CJK edition suffix, unified catalog match, and null Exe guard
        var seqDoc = json.MakeGenericMethod(aliasDocType).Invoke(null, new object[] {
            "{\"schema\":1,\"aliases\":{" +
            "\"tlou-i\":{\"canonicalExe\":\"tlou-i\",\"displayName\":\"The Last of Us Part I\",\"displayNameZh\":\"最后生还者 第一部\",\"displayNameEn\":\"The Last of Us Part I\",\"nicknames\":[\"TLOU1\",\"The Last of Us 1\"]}," +
            "\"tlou-ii\":{\"canonicalExe\":\"tlou-ii\",\"displayName\":\"The Last of Us Part II Remastered\",\"displayNameZh\":\"最后生还者 第二部 重制版\",\"displayNameEn\":\"The Last of Us Part II Remastered\",\"nicknames\":[\"TLOU2\",\"The Last of Us Part 2\"]}," +
            "\"Spider-Man\":{\"canonicalExe\":\"Spider-Man\",\"displayName\":\"Marvel's Spider-Man Remastered\",\"displayNameZh\":\"漫威蜘蛛侠：重制版\",\"displayNameEn\":\"Marvel's Spider-Man Remastered\",\"nicknames\":[\"Spider-Man 1\",\"Spider-Man Remastered\"]}," +
            "\"Spider-Man2\":{\"canonicalExe\":\"Spider-Man2\",\"displayName\":\"Marvel's Spider-Man 2\",\"displayNameZh\":\"漫威蜘蛛侠 2\",\"displayNameEn\":\"Marvel's Spider-Man 2\",\"nicknames\":[\"Spider-Man 2\"]}," +
            "\"DeathStranding\":{\"canonicalExe\":\"DeathStranding\",\"displayName\":\"Death Stranding\",\"displayNameZh\":\"死亡搁浅\",\"displayNameEn\":\"Death Stranding\",\"nicknames\":[\"DeathStranding\"]}," +
            "\"re4\":{\"canonicalExe\":\"re4\",\"displayName\":\"Resident Evil 4\",\"displayNameZh\":\"生化危机 4 重制版\",\"displayNameEn\":\"Resident Evil 4\",\"nicknames\":[\"RE4\",\"生化危机4重制版\"]}," +
            "\"ff7rebirth_\":{\"canonicalExe\":\"ff7rebirth_\",\"displayName\":\"FINAL FANTASY VII REBIRTH\",\"displayNameZh\":\"最终幻想 7：重生\",\"displayNameEn\":\"FINAL FANTASY VII REBIRTH\",\"nicknames\":[\"FF7Rebirth\"]}," +
            "\"b1-Win64-Shipping\":{\"canonicalExe\":\"b1-Win64-Shipping\",\"displayName\":\"Black Myth: Wukong\",\"displayNameZh\":\"黑神话：悟空\",\"displayNameEn\":\"Black Myth: Wukong\",\"nicknames\":[\"BMW\",\"Wukong\",\"黑猴\",\"黑神话悟空\"]}," +
            "\"GenshinImpact\":{\"canonicalExe\":\"GenshinImpact\",\"displayName\":\"Genshin Impact\",\"displayNameZh\":\"原神\",\"displayNameEn\":\"Genshin Impact\",\"nicknames\":[\"Genshin\"]}," +
            "\"YuanShen\":{\"canonicalExe\":\"GenshinImpact\",\"displayName\":\"Genshin Impact\",\"displayNameZh\":\"原神\",\"displayNameEn\":\"Genshin Impact\",\"nicknames\":[\"YuanShen\"]}," +
            "\"ZenlessZoneZero\":{\"canonicalExe\":\"ZenlessZoneZero\",\"displayName\":\"Zenless Zone Zero\",\"displayNameZh\":\"绝区零\",\"displayNameEn\":\"Zenless Zone Zero\",\"nicknames\":[\"ZZZ\"]}" +
            "}}"
        });
        var seqCat = gameCatalogType.GetMethod("FromDocument", staticMethods).Invoke(null, new[] { seqDoc });
        Func<string, string> seqMatchName = input => {
            var m = matchMethod.Invoke(seqCat, new object[] { input, "Game" });
            var e = Member(m, "Entry");
            return e == null ? "" : (string)Member(e, "DisplayName");
        };
        Check(seqMatchName("The Last of Us Part II PC") == "The Last of Us Part II Remastered" &&
            seqMatchName("Spider-Man II PC") == "Marvel's Spider-Man 2" &&
            seqMatchName("Death Stranding 2") == "" &&
            seqMatchName("生化危机20") == "" &&
            seqMatchName("黑神话：钟馗") == "" &&
            seqMatchName("生化危机四重制版") == "Resident Evil 4" &&
            seqMatchName("FFVII Rebirth") == "FINAL FANTASY VII REBIRTH",
            "CommunityGameCatalog enforces sequel-number guard and folds compact Roman/CJK edition forms");

        var yuanGame = makeGame("原神", "", @"D:\Games\YuanShen.exe", @"D:\Games");
        var genshinPreset = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"30\",\"exe\":\"GenshinImpact\",\"game\":\"GenshinImpact\",\"gameName\":\"Genshin Impact\",\"code\":\"placeholder\"}"
        });
        Check((bool)matchesCurrent.Invoke(null, new object[] { genshinPreset, yuanGame, "YuanShen", "", "Genshin Impact", seqCat }),
            "MatchesCurrentGame matches YuanShen to GenshinImpact via shared catalog");
        var zzzLocal = makeGame("ZZZ", "", @"D:\Games\Game.exe", @"D:\Games");
        var zzzPreset = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"31\",\"exe\":\"ZenlessZoneZero\",\"game\":\"ZenlessZoneZero\",\"gameNameZh\":\"绝区零\",\"code\":\"placeholder\"}"
        });
        Check((bool)matchesCurrent.Invoke(null, new object[] { zzzPreset, zzzLocal, "Game", "", "ZZZ", seqCat }),
            "MatchesCurrentGame matches local ZZZ to ZenlessZoneZero via shared catalog");
        var nullExePreset = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"32\",\"game\":\"wuwa\",\"gameName\":\"Wuthering Waves\",\"code\":\"placeholder\"}"
        });
        Check((bool)matchesCurrent.Invoke(null, new object[] { nullExePreset, wuwaLegacy, "Client-Win64-Shipping", "wuwa", "Wuthering Waves", seqCat }),
            "MatchesCurrentGame handles legacy preset with null Exe without NullReferenceException");

        // Global #ID search matching (exact #<digits> matching vs normal bare-digit search)
        var matchesSearch = client.GetMethod("MatchesSearch", staticMethods);
        var preset1 = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"1\",\"exe\":\"Cyberpunk2077\",\"game\":\"Cyberpunk2077\",\"gameName\":\"Cyberpunk 2077\",\"gameNameZh\":\"赛博朋克 2077\",\"code\":\"placeholder\"}"
        });
        var preset10 = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"10\",\"exe\":\"SilverPalaceClient-Win64-Shipping\",\"game\":\"SilverPalaceClient-Win64-Shipping\",\"gameName\":\"Silver Palace\",\"code\":\"placeholder\"}"
        });
        var preset11 = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"11\",\"exe\":\"yysls\",\"game\":\"wwm\",\"gameName\":\"Where Winds Meet\",\"code\":\"placeholder\"}"
        });
        var wwmPreset19 = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"19\",\"kind\":\"dlssnr-cf-mz6\",\"exe\":\"yysls\",\"game\":\"wwm\",\"gameName\":\"Where Winds Meet\",\"gameNameZh\":\"燕云十六声\",\"gameNameEn\":\"Where Winds Meet\",\"tags\":[\"cinematic\"],\"code\":\"placeholder\"}"
        });
        var wuwaPreset90 = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"90\",\"exe\":\"Client-Win64-Shipping\",\"game\":\"wuwa\",\"gameName\":\"Wuthering Waves\",\"gameNameZh\":\"鸣潮\",\"code\":\"placeholder\"}"
        });
        Func<object, string, bool> searchHit = (p, q) => (bool)matchesSearch.Invoke(null, new object[] { p, q, defaults, true });
        Check(searchHit(wuwaPreset, "9") &&
            searchHit(wuwaPreset, "#9") &&
            searchHit(wuwaPreset, "鸣潮 #9") &&
            !searchHit(wuwaPreset90, "#9") &&
            !searchHit(wuwaPreset90, "鸣潮 #9") &&
            !searchHit(wwmPreset19, "#9") &&
            searchHit(wwmPreset19, "#19") &&
            searchHit(wwmPreset19, "19") &&
            !searchHit(wuwaPreset, "#19") &&
            searchHit(preset1, "#1") &&
            !searchHit(preset10, "#1") &&
            !searchHit(preset11, "#1") &&
            !searchHit(wwmPreset19, "#1") &&
            searchHit(preset1, "1") &&
            searchHit(preset10, "1") &&
            searchHit(preset11, "1") &&
            searchHit(wwmPreset19, "1"),
            "MatchesSearch matches #<digits> exactly (#1 != #10/#11/#19, 鸣潮 #9 != #90) while keeping bare digits searchable");

        // MochizukiShareCode.ContentFingerprint parity with Python sync_community_presets.preset_content_sha256
        var shareCodeType = asm.GetType("OptScalerNR.Launcher.MochizukiShareCode", true);
        var crc16Method = shareCodeType.GetMethod("Crc16", BindingFlags.Static | BindingFlags.Public);
        var decodeCodeMethod = shareCodeType.GetMethod("Decode", BindingFlags.Static | BindingFlags.Public);
        var fingerprintMethod = shareCodeType.GetMethod("ContentFingerprint", BindingFlags.Static | BindingFlags.Public);
        Func<string, string, string[], string> buildShareCode = (prefix, tag, rows) => {
            var b64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", rows)));
            var payload = "1|" + tag + "||" + b64;
            var crc = (ushort)crc16Method.Invoke(null, new object[] { payload });
            return prefix + ":" + payload + ";" + crc.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
        };
        const string expectedParitySha = "3b94370b4d92c6f4c9e48bd7b6dcd175bd711d94eab4e91c15b59b72bd3fdf3b";
        var fpCodeA = buildShareCode("MZ6", "yysls", new[] {
            "L\t2\tNRStyle\t1",
            "G\tRenoDX\tNRIntensity\t0.85",
            "C\tCameraFilters\tCasEnable\tTrue",
            "L\t1\tProcessing\tRenoDX",
            "G\tNetwork\tModel\tCC_SMALL_FP8_OPTIMIZED"
        });
        var fpCodeB = buildShareCode("MZ6", "wwm", new[] {
            "C\tcamerafilters\tcasenable\ttrue",
            "G\tnetwork\tmodel\tcc_small_fp8_optimized",
            "G\trenodx\tnrintensity\t0.85",
            "L\t1\tprocessing\trenodx",
            "L\t2\tnrstyle\t1"
        });
        var fpA = (string)fingerprintMethod.Invoke(null, new[] { decodeCodeMethod.Invoke(null, new object[] { fpCodeA }) });
        var fpB = (string)fingerprintMethod.Invoke(null, new[] { decodeCodeMethod.Invoke(null, new object[] { fpCodeB }) });
        Check(fpA == expectedParitySha && fpB == expectedParitySha,
            "ContentFingerprint matches Python parity SHA-256 vector across row order, case, and game tag");

        var fpMz5 = (string)fingerprintMethod.Invoke(null, new[] {
            decodeCodeMethod.Invoke(null, new object[] { buildShareCode("MZ5", "yysls", new[] { "G\tRenoDX\tNRIntensity\t0.85", "L\t1\tEnabled\t1" }) })
        });
        var fpMz6 = (string)fingerprintMethod.Invoke(null, new[] {
            decodeCodeMethod.Invoke(null, new object[] { buildShareCode("MZ6", "wwm", new[] { "L\t1\tenabled\t1", "G\trenodx\tnrintensity\t0.85" }) })
        });
        Check(fpMz5 == fpMz6 && fpMz5.Length == 64 &&
            (string)fingerprintMethod.Invoke(null, new object[] { null }) == "",
            "ContentFingerprint unifies MZ5/MZ6 identical parameters and handles null cleanly");

        // MZ4 & legacy migration SHA-256 parity vectors shared verbatim with Python test_sync_community_presets.py
        const string expectedMz4FastSha = "327a38b5242da7b2044f27008755c0f0d1aa85a56220df0745895c89eef7869d";
        const string expectedLegacyModelSha = "0f6ca1b2acbba694bca03978af869ab5142cbcc796aaae055d5cd53643813694";
        const string expectedOptLayersSha = "dde33e5acce1cc5c099b33b23a89776bfc037beb54b1b0b0379646ef677160d4";
        var fpMz4Fast = (string)fingerprintMethod.Invoke(null, new object[] {
            decodeCodeMethod.Invoke(null, new object[] { buildShareCode("MZ4", "Cyberpunk2077", new[] { "G\tRenoDX\tNRFastMethod\t0", "L\t1\tFastMethod\t4" }) })
        });
        var fpMz5Fast = (string)fingerprintMethod.Invoke(null, new object[] {
            decodeCodeMethod.Invoke(null, new object[] { buildShareCode("MZ5", "Cyberpunk2077", new[] { "G\tRenoDX\tNRFastMethod\t1", "L\t1\tFastMethod\t0" }) })
        });
        var fpLegacyModel = (string)fingerprintMethod.Invoke(null, new object[] {
            decodeCodeMethod.Invoke(null, new object[] { buildShareCode("MZ5", "Cyberpunk2077", new[] { "G\tNetwork\tModel\tCC_SMALL_FP8_EXPERIMENTAL", "L\t1\tNetwork\tCC_SMALL_FP8_EXPERIMENTAL" }) })
        });
        var fpOptLayersSolo = (string)fingerprintMethod.Invoke(null, new object[] {
            decodeCodeMethod.Invoke(null, new object[] { buildShareCode("MZ5", "Cyberpunk2077", new[] { "G\tNetwork\tOptimizedLayers\t2" }) })
        });
        var fpOptLayersBoth = (string)fingerprintMethod.Invoke(null, new object[] {
            decodeCodeMethod.Invoke(null, new object[] { buildShareCode("MZ5", "Cyberpunk2077", new[] { "G\tNetwork\tOptimizedLayers\t1", "G\tCC_SILVER_AARDWOLD_OPTIMIZED\tLayers\t2" }) })
        });
        Check(fpMz4Fast == expectedMz4FastSha && fpMz5Fast == expectedMz4FastSha &&
            fpLegacyModel == expectedLegacyModelSha &&
            fpOptLayersSolo == expectedOptLayersSha && fpOptLayersBoth == expectedOptLayersSha,
            "ContentFingerprint matches Python parity SHA-256 vectors for MZ4 FastMethod, CC_SMALL_FP8_EXPERIMENTAL, and Network.OptimizedLayers");

        // 2-tier CameraFilters ignored local keys: omitted on Encode, silently dropped on Decode, preserved on ApplyCameraFilters, parity SHA-256
        const string expectedCfIgnoredSha = "f1019182dfc8de8a8c34a4fdb0a8ea4fd1fc6226444ad87273bfc4eb80841913";
        var encodeCfMethod = shareCodeType.GetMethod("Encode", BindingFlags.Static | BindingFlags.Public, null,
            new[] { typeof(byte[]), typeof(byte[]), typeof(string), typeof(string) }, null);
        var applyCfMethod = shareCodeType.GetMethod("ApplyCameraFilters", BindingFlags.Static | BindingFlags.Public);
        var cfSrcIni = System.Text.Encoding.UTF8.GetBytes(
            "[CameraFilters]\r\nFilterGuard=0\r\nCompareFKey=4\r\nSkipVulkanHooks=1\r\nUeDump=1\r\nEnable=1\r\nSaturation=1.2\r\n");
        var encodedCfClean = (string)encodeCfMethod.Invoke(null, new object[] { null, cfSrcIni, "Cyberpunk2077", null });
        var decodedCfClean = decodeCodeMethod.Invoke(null, new object[] { encodedCfClean });
        var cleanCfEntries = (System.Collections.IList)Member(decodedCfClean, "CameraFiltersEntries");
        Check(cleanCfEntries.Count == 2 &&
            (string)fingerprintMethod.Invoke(null, new object[] { decodedCfClean }) == expectedCfIgnoredSha,
            "Encode omits ignored local CameraFilters keys (FilterGuard, CompareFKey, SkipVulkanHooks, UeDump)");

        var oldCfWithLocal = buildShareCode("MZ6", "Cyberpunk2077", new[] {
            "C\tCameraFilters\tFilterGuard\t0",
            "C\tCameraFilters\tCompareFKey\t4",
            "C\tCameraFilters\tEnable\t1",
            "C\tCameraFilters\tSaturation\t1.2"
        });
        var decodedOldCf = decodeCodeMethod.Invoke(null, new object[] { oldCfWithLocal });
        var oldCfEntries = (System.Collections.IList)Member(decodedOldCf, "CameraFiltersEntries");
        Check(oldCfEntries.Count == 2 &&
            (string)fingerprintMethod.Invoke(null, new object[] { decodedOldCf }) == expectedCfIgnoredSha,
            "Decode silently drops ignored local CameraFilters keys and matches clean Python parity SHA-256");

        var existingTargetCf = System.Text.Encoding.UTF8.GetBytes(
            "[CameraFilters]\r\nFilterGuard=1\r\nCompareFKey=7\r\nSaturation=0.9\r\n");
        var appliedTargetCfBytes = (byte[])applyCfMethod.Invoke(null, new object[] { existingTargetCf, oldCfWithLocal });
        var appliedTargetCf = appliedTargetCfBytes.Length >= 2 && appliedTargetCfBytes[0] == 0xFF && appliedTargetCfBytes[1] == 0xFE
            ? System.Text.Encoding.Unicode.GetString(appliedTargetCfBytes, 2, appliedTargetCfBytes.Length - 2)
            : System.Text.Encoding.UTF8.GetString(appliedTargetCfBytes);
        Check(appliedTargetCf.Contains("FilterGuard=1") &&
            appliedTargetCf.Contains("CompareFKey=7") &&
            appliedTargetCf.Contains("Saturation=1.2") &&
            !appliedTargetCf.Contains("FilterGuard=0") &&
            !appliedTargetCf.Contains("CompareFKey=4"),
            "ApplyCameraFilters preserves target FilterGuard/CompareFKey when applying legacy MZ6 code");

        var onlyIgnoredCfCode = buildShareCode("MZ6", "Cyberpunk2077", new[] { "C\tCameraFilters\tFilterGuard\t0" });
        bool onlyIgnoredRejected = false;
        try { decodeCodeMethod.Invoke(null, new object[] { onlyIgnoredCfCode }); }
        catch (TargetInvocationException tex) { onlyIgnoredRejected = tex.InnerException != null && tex.InnerException.GetType().Name == "CodeException"; }
        Check(onlyIgnoredRejected, "Decode rejects CF-only MZ6 containing only ignored local keys");

        var shippedPresetsPath = Environment.GetEnvironmentVariable("REDOTTER_SMOKE_COMMUNITY_PRESETS");
        if (!string.IsNullOrEmpty(shippedPresetsPath) && File.Exists(shippedPresetsPath))
        {
            var matchesKindAndCode = client.GetMethod("MatchesKindAndCode", staticMethods);
            var presetListType = client.GetNestedType("PresetList", BindingFlags.NonPublic);
            var shippedList = json.MakeGenericMethod(presetListType).Invoke(null, new object[] { File.ReadAllText(shippedPresetsPath, System.Text.Encoding.UTF8) });
            var shippedArr = (Array)Member(shippedList, "Presets");
            Check(shippedArr.Length >= 15, "shipped community presets.json contains at least 15 presets");
            for (int si = 0; si < shippedArr.Length; si++)
            {
                var sp = shippedArr.GetValue(si);
                var dec = decodeCodeMethod.Invoke(null, new object[] { Member(sp, "Code") });
                var okKind = (bool)matchesKindAndCode.Invoke(null, new object[] { Member(sp, "Kind"), dec });
                Check(okKind, "shipped community preset #" + Member(sp, "Id") + " decodes cleanly in C#");
            }
        }

        // CommunityPresetClient.FindDuplicatePreset same-game vs cross-game detection (aliases, generic EXEs, fuzzy names)
        var findDup = client.GetMethod("FindDuplicatePreset", staticMethods);
        var dmcPreset7 = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"7\",\"exe\":\"DevilMayCry5\",\"game\":\"DevilMayCry5\",\"gameName\":\"Devil May Cry 5\",\"gameNameZh\":\"鬼泣 5\",\"gameNameEn\":\"Devil May Cry 5\",\"code\":\"placeholder\"}"
        });
        var pbzPreset8 = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"8\",\"exe\":\"PBZ\",\"game\":\"PBZ\",\"gameName\":\"Phantom Blade Zero\",\"gameNameZh\":\"影之刃零\",\"gameNameEn\":\"Phantom Blade Zero\",\"code\":\"placeholder\"}"
        });
        var customUePreset = json.MakeGenericMethod(presetType).Invoke(null, new object[] {
            "{\"id\":\"40\",\"exe\":\"Client-Win64-Shipping\",\"game\":\"CustomUE\",\"gameName\":\"Some Custom UE Game\",\"code\":\"placeholder\"}"
        });
        var dupPresets = Array.CreateInstance(presetType, 5);
        dupPresets.SetValue(dmcPreset7, 0);
        dupPresets.SetValue(pbzPreset8, 1);
        dupPresets.SetValue(wuwaPreset, 2);
        dupPresets.SetValue(wwmPreset19, 3);
        dupPresets.SetValue(customUePreset, 4);
        var dupFps = new[] { fpA, fpA, fpMz5, fpMz6, fpMz5 };

        // 1. Prefers same-game (#8 PBZ) over earlier cross-game (#7 DMC5) with identical fingerprint
        var pbzGame = makeGame("影之刃零", "", @"D:\Games\PBZ\PBZ.exe", @"D:\Games\PBZ");
        var dupPbz = findDup.Invoke(null, new object[] { dupPresets, dupFps, fpA, "PBZ", "影之刃零", pbzGame, "pbz", "Phantom Blade Zero", null });
        Check(dupPbz != null && (bool)Member(dupPbz, "IsSameGame") && (string)Member(Member(dupPbz, "Preset"), "Id") == "8",
            "FindDuplicatePreset prefers same-game match (#8) over earlier cross-game match (#7)");

        // 2. Cross-game only returns first match with IsSameGame == false
        var cpGame = makeGame("Cyberpunk 2077", "", @"D:\Games\Cyberpunk2077.exe", @"D:\Games");
        var dupCross = findDup.Invoke(null, new object[] { dupPresets, dupFps, fpA, "Cyberpunk2077", "赛博朋克 2077", cpGame, "cp2077", "Cyberpunk 2077", null });
        Check(dupCross != null && !(bool)Member(dupCross, "IsSameGame") && (string)Member(Member(dupCross, "Preset"), "Id") == "7",
            "FindDuplicatePreset reports cross-game duplicate with IsSameGame=false");

        // 3. EXE alias (wwm publishing against archived yysls/wwm #19) -> same game
        var wwmGlobalGame = makeGame("Where Winds Meet", "", @"D:\Steam\wwm.exe", @"D:\Steam");
        var dupWwmAlias = findDup.Invoke(null, new object[] { dupPresets, dupFps, fpMz6, "wwm", "Where Winds Meet", wwmGlobalGame, "wwm", "Where Winds Meet", null });
        Check(dupWwmAlias != null && (bool)Member(dupWwmAlias, "IsSameGame") && (string)Member(Member(dupWwmAlias, "Preset"), "Id") == "19",
            "FindDuplicatePreset matches EXE alias wwm to archived yysls/wwm preset #19");

        // 4. Generic EXE (Client-Win64-Shipping): 鸣潮 hits #9 as same-game, 异环 does NOT hit #9 as same-game
        var dupWuwa = findDup.Invoke(null, new object[] { dupPresets, dupFps, fpMz5, "Client-Win64-Shipping", "鸣潮", wuwaLegacy, "wuwa", "Wuthering Waves", null });
        Check(dupWuwa != null && (bool)Member(dupWuwa, "IsSameGame") && (string)Member(Member(dupWuwa, "Preset"), "Id") == "9",
            "FindDuplicatePreset treats Client-Win64-Shipping + 鸣潮 as same game as #9");
        var dupNteOnGeneric = findDup.Invoke(null, new object[] { dupPresets, dupFps, fpMz5, "Client-Win64-Shipping", "异环", wuwaLegacy, "wuwa", "Wuthering Waves", null });
        Check(dupNteOnGeneric != null && !(bool)Member(dupNteOnGeneric, "IsSameGame"),
            "FindDuplicatePreset does NOT treat Client-Win64-Shipping + 异环 as same game as 鸣潮 #9");

        // 5. Fuzzy nickname ("燕云") stays cross-game until confirmed as canonical "Where Winds Meet"
        var dupFuzzyBefore = findDup.Invoke(null, new object[] { dupPresets, dupFps, fpMz6, "Client-Win64-Shipping", "燕云", otherGeneric, "", "Client-Win64-Shipping", null });
        Check(dupFuzzyBefore != null && !(bool)Member(dupFuzzyBefore, "IsSameGame"),
            "FindDuplicatePreset waits for confirmation on unconfirmed fuzzy nickname on generic EXE");
        var dupFuzzyConfirmed = findDup.Invoke(null, new object[] { dupPresets, dupFps, fpMz6, "Client-Win64-Shipping", "Where Winds Meet", otherGeneric, "", "Client-Win64-Shipping", null });
        Check(dupFuzzyConfirmed != null && (bool)Member(dupFuzzyConfirmed, "IsSameGame") && (string)Member(Member(dupFuzzyConfirmed, "Preset"), "Id") == "19",
            "FindDuplicatePreset detects same-game duplicate after confirming canonical game title");

        // 6. Unlisted generic EXE matches same custom name, never mismatches WuWa, and unique hash returns null
        var dupCustomSame = findDup.Invoke(null, new object[] { dupPresets, dupFps, fpMz5, "Client-Win64-Shipping", "Some Custom UE Game", otherGeneric, "", "Some Custom UE Game", null });
        Check(dupCustomSame != null && (bool)Member(dupCustomSame, "IsSameGame") && (string)Member(Member(dupCustomSame, "Preset"), "Id") == "40",
            "FindDuplicatePreset matches unlisted generic-EXE game by normalized title");
        var dupNone = findDup.Invoke(null, new object[] { dupPresets, dupFps, "0000000000000000000000000000000000000000000000000000000000000000", "Cyberpunk2077", "Cyberpunk 2077", cpGame, "cp2077", "Cyberpunk 2077", null });
        Check(dupNone == null, "FindDuplicatePreset returns null when no fingerprint matches");
    }

    static void CheckGameBitness(string settingsDirectory)
    {
        Invoke("SetTheme", "light");
        Invoke("SetLanguage", "zh");
        var previous = Member(_controller, "_selectedGame");
        var directory = Path.Combine(settingsDirectory, "game-bitness");
        Directory.CreateDirectory(directory);
        var executable = Path.Combine(directory, "ClassicGame.exe");
        File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86), "where.exe"), executable);
        var game = Activator.CreateInstance(previous.GetType());
        SetMember(game, "Id", "manual:game-bitness");
        SetMember(game, "Name", "经典游戏 · 32 位");
        SetMember(game, "Exe", executable);
        SetMember(game, "Root", directory);
        SetMember(game, "Source", "Manual");
        ((System.Collections.IList)Member(_controller, "_allGames")).Add(game);
        Call("RefreshGameListView");
        var list = (ListBox)Find("GameList");
        foreach (var item in list.Items)
            if (ReferenceEquals(Member(item, "Info"), game)) { list.SelectedItem = item; break; }
        WaitForInspection(false);
        var opti = (RadioButton)Find("ModeOptiScalerRadio");
        var standalone = (RadioButton)Find("ModeStandaloneRadio");
        var reshade = (RadioButton)Find("ModeReShadeRadio");
        var auto = (RadioButton)Find("GameBitnessAutoRadio");
        var x86 = (RadioButton)Find("GameBitness32Radio");
        var x64 = (RadioButton)Find("GameBitness64Radio");
        var bitness = (TextBlock)Find("GameBitnessText");
        var restriction = (TextBlock)Find("GameBitnessRestriction");
        Check(auto.IsChecked == true && reshade.IsChecked == true && !opti.IsEnabled && !standalone.IsEnabled &&
            restriction.IsVisible && bitness.Text == "32 位游戏 · 自动识别", "x86 EXE automatically selects ReShade and disables 64-bit routes");
        var scroll = (ScrollViewer)Find("DetailsScroll");
        scroll.ScrollToTop(); Pump(100);
        Shot("reshade-game-bitness-auto-light-zh", false);
        var section = (FrameworkElement)Find("InstallModeSection");
        scroll.ScrollToVerticalOffset(section.TranslatePoint(new Point(), (UIElement)scroll.Content).Y - 8);
        Pump(150);
        Shot("reshade-game-bitness-controls-light-zh", false);

        x64.IsChecked = true;
        Check(opti.IsEnabled && standalone.IsEnabled && !restriction.IsVisible &&
            bitness.Text == "64 位游戏 · 手动设置", "manual 64-bit unlocks other modes");
        Pump(150);
        Shot("reshade-game-bitness-override-light-zh", false);
        var saved = File.ReadAllText(Path.Combine(settingsDirectory, "settings.json"));
        Check(saved.Contains("gameBitnessOverrides") && saved.Contains("manual:game-bitness"), "override persisted to settings");
        Call("SelectGame", previous); WaitForInspection(false);
        Check(auto.IsChecked == true && opti.IsEnabled && standalone.IsEnabled, "override does not affect another game");
        Call("SelectGame", game); WaitForInspection(false);
        Check(x64.IsChecked == true && opti.IsEnabled, "override restored on reselection");
        x86.IsChecked = true;
        Check(!opti.IsEnabled && bitness.Text == "32 位游戏 · 手动设置", "manual 32-bit restricts modes");
        auto.IsChecked = true;
        Check(!opti.IsEnabled && bitness.Text == "32 位游戏 · 自动识别", "Auto clears override and returns to PE detection");
        Call("SelectGame", previous); WaitForInspection(false);
    }

    static void CheckProxyModes(string settingsDirectory)
    {
        Invoke("SetTheme", "light");
        Invoke("SetLanguage", "zh");
        var previous = Member(_controller, "_selectedGame");
        var directory = Path.Combine(settingsDirectory, "proxy-mode-game", "64bit");
        Directory.CreateDirectory(directory);
        var executable = Path.Combine(directory, "obs64.exe");
        File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "where.exe"), executable, true);
        var marker = Path.Combine(directory, "amd-presr-install.txt");
        File.WriteAllText(marker, "installMode=standalone\r\n");
        var game = Activator.CreateInstance(previous.GetType());
        SetMember(game, "Id", "manual:proxy-modes");
        SetMember(game, "Name", "64bit");
        SetMember(game, "Exe", executable);
        SetMember(game, "Root", directory);
        SetMember(game, "Source", "Manual");
        ((System.Collections.IList)Member(_controller, "_allGames")).Add(game);
        Call("RefreshGameListView");
        Call("SelectGame", game);
        WaitForInspection(false);
        var required = (Button)Find("ProxyRequiredButton");
        foreach (var mode in new[] { "standalone", "reshade" }) {
            ((RadioButton)Find("ModeOptiScalerRadio")).IsChecked = true;
            Call("SelectProxy", ""); Pump(100);
            Check((string)Member(_controller, "CurrentSelectedProxy") == "" && required.Visibility == Visibility.Visible, "proxy required for OptiScaler without a proxy: " + mode);
            ((RadioButton)Find(mode == "standalone" ? "ModeStandaloneRadio" : "ModeReShadeRadio")).IsChecked = true;
            Pump(100);
            Console.WriteLine("PROXY_MODE switch " + mode + ": selected=" + Call("GetSelectedBaseMode") + ", proxy='" + Member(_controller, "CurrentSelectedProxy") + "', required=" + required.Visibility);
            Check(required.Visibility == Visibility.Collapsed, "proxy required hidden after switching to " + mode);
            if (mode == "standalone") {
                Check((string)Member(Member(_controller, "_lastInspectResult"), "InstalledMode") == "standalone", "fixture inspection detects installed Standalone");
                ((ScrollViewer)Find("DetailsScroll")).ScrollToTop(); Pump(100);
                Shot("proxy-64bit-standalone-light-zh", false);
                ((ScrollViewer)Find("DetailsScroll")).ScrollToVerticalOffset(360); Pump(100);
                Shot("proxy-64bit-standalone-guidance-light-zh", false);
                Call("RefreshProxySummary");
                Check(required.Visibility == Visibility.Collapsed, "explicit refresh disproves an incorrect mode gate");
            }
        }
        foreach (var installed in new[] { "standalone", "reshade-feeder" }) {
            Call("SelectGame", previous); WaitForInspection(false);
            ((RadioButton)Find("ModeOptiScalerRadio")).IsChecked = true;
            Call("SelectProxy", "");
            File.WriteAllText(marker, "installMode=" + installed + "\r\n");
            Call("SelectGame", game); WaitForInspection(false);
            var expected = installed == "standalone" ? "standalone" : "reshade";
            Check((string)Call("GetSelectedBaseMode") == expected, "inspection restores installed " + installed);
            Console.WriteLine("PROXY_MODE restore " + installed + ": selected=" + Call("GetSelectedBaseMode") + ", required=" + required.Visibility);
            Check(required.Visibility == Visibility.Collapsed, "proxy required hidden after restoring installed " + installed);
        }
        Call("SelectGame", (object)null);
        Check(required.Visibility == Visibility.Collapsed, "no proxy warning without a selected game");
        Call("SelectGame", previous); WaitForInspection(false);
    }

    static double Luminance(Color color)
    {
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }
    static double Linear(byte channel)
    {
        double value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    static void CheckPreferences(Type controllerType, string settingsDirectory)
    {
        var root = Path.Combine(settingsDirectory, "preference-fixtures");
        Directory.CreateDirectory(root);
        var legacy = Path.Combine(root, "legacy-settings.json");
        var local = Path.Combine(root, "local", "settings.json");
        File.WriteAllText(legacy, "{\"Language\":\"en\",\"Theme\":\"classic\",\"OptiScalerConfigExpanded\":true,\"InstallLogExpanded\":true,\"RecentGameId\":\"do-not-migrate\",\"ShowAdvancedOptions\":true}");
        var read = controllerType.GetMethod("ReadSettingsWithMigration", BindingFlags.Static | BindingFlags.NonPublic);
        var migrated = read.Invoke(null, new object[] { local, legacy });
        Check((string)Member(migrated, "Theme") == "classic" && (string)Member(migrated, "Language") == "en", "legacy UI preferences migrate to LocalAppData file");
        Check((bool)Member(migrated, "InstallLogExpanded") && !File.ReadAllText(local).Contains("OptiScalerConfigExpanded"), "log collapse migrates without obsolete profiles key");
        Check(Member(migrated, "RecentGameId") == null && !File.ReadAllText(local).Contains("ShowAdvancedOptions"), "migration excludes game state and obsolete key");
        File.WriteAllText(local, "{\"Theme\":\"midnight\",\"Language\":\"zh\"}");
        File.Delete(legacy);
        var fresh = read.Invoke(null, new object[] { local, Path.Combine(root, "fresh-zip", "settings.json") });
        Check((string)Member(fresh, "Theme") == "midnight", "fresh launcher directory restores existing LocalAppData appearance");
        File.WriteAllText(legacy, "{\"Theme\":\"light\"}");
        Check((string)Member(read.Invoke(null, new object[] { local, legacy }), "Theme") == "midnight", "LocalAppData takes precedence over old launcher preferences");
        var blocked = Path.Combine(root, "blocked-localappdata");
        File.WriteAllText(blocked, "not a directory");
        var fallback = read.Invoke(null, new object[] { Path.Combine(blocked, "settings.json"), legacy });
        Check((string)Member(fallback, "Theme") == "light", "unwritable LocalAppData falls back without crashing");
        File.WriteAllText(local, "not json");
        Check(read.Invoke(null, new object[] { local, legacy }) == null, "malformed preferences do not crash");
    }

    static void CheckProfileStores(string settingsDirectory)
    {
        var game = Member(_controller, "_selectedGame");
        var directory = Path.GetDirectoryName((string)Member(game, "Exe"));
        var asi = Path.Combine(directory, "dlssnr-amd.ini");
        var opti = Path.Combine(directory, "OptiScaler.ini");
        Check(!((Button)Find("IniExportButton")).IsEnabled, "OptiScaler export disabled without any source");
        Check(!(bool)Call("SaveAsiProfile", "Missing"), "missing dlssnr INI blocks profile save");
        Check(((TextBlock)Find("IniProfileStatus")).Text.Contains("dlssnr-amd.ini"), "missing ASI profile reports noasi");
        var mochiPresetBtn = (Button)Find("MochiShareCodeButton");
        var styleInBtn = (Button)Find("StyleInButton");
        Check(mochiPresetBtn.IsVisible && mochiPresetBtn.IsEnabled && PanelLabelText(mochiPresetBtn.Content) == "推荐预设",
            "MochiShareCodeButton displays 推荐预设 and stays enabled without dlssnr-amd.ini (zh)");
        Check(styleInBtn.IsVisible && !styleInBtn.IsEnabled,
            "StyleInButton is disabled without dlssnr-amd.ini");
        Invoke("SetLanguage", "en");
        Check(PanelLabelText(mochiPresetBtn.Content) == "Curated" && mochiPresetBtn.IsEnabled,
            "MochiShareCodeButton displays Curated and stays enabled without dlssnr-amd.ini (en)");
        Invoke("SetLanguage", "zh");
        File.WriteAllText(opti, "[OptiScaler]\r\nName=legacy\r\n[Plugins]\r\nLoadAsiPlugins=true\r\n");
        Check((bool)Call("SaveIniProfile", "Existing OptiScaler profile"), "existing OptiScaler profile store remains usable");
        var optiBytes = File.ReadAllBytes(opti);
        var optiExport = Path.Combine(settingsDirectory, "exported-opti.ini");
        var optiIdentity = Call("CaptureIniGame");
        var optiPicker = (Microsoft.Win32.SaveFileDialog)Call("CreateIniExportPicker");
        Check(optiPicker.FileName == "OptiScaler.ini" && optiPicker.Filter == "INI (*.ini)|*.ini" && optiPicker.OverwritePrompt && optiPicker.RestoreDirectory, "OptiScaler export picker configuration");
        File.WriteAllText(opti, "[OptiScaler]\r\nName=current\r\n");
        Check((bool)Call("ExportIniProfileCore", optiIdentity, "Existing OptiScaler profile", optiExport) && File.ReadAllText(optiExport) == System.Text.Encoding.UTF8.GetString(optiBytes), "OptiScaler export uses selected profile bytes, not game INI");
        Check((bool)Call("ExportIniProfileCore", optiIdentity, "", optiExport) && File.ReadAllText(optiExport) == File.ReadAllText(opti), "current-game OptiScaler export preserves bytes");
        File.Delete(opti);
        Call("RefreshProfileActions");
        Check(((Button)Find("IniExportButton")).IsEnabled, "saved OptiScaler profile exports even without a game INI");
        Check(!(bool)Call("ExportIniProfileCore", optiIdentity, "", optiExport), "missing current OptiScaler INI blocks export");
        ((ComboBox)Find("IniProfileCombo")).SelectedIndex = 0;
        Check(!((Button)Find("IniExportButton")).IsEnabled, "current-game export disabled after its INI disappears");
        Check(!(bool)Call("ExportIniProfileCore", optiIdentity, "Gone", optiExport), "missing named OptiScaler profile blocks export");
        File.WriteAllBytes(opti, optiBytes);
        Check(!(bool)Call("ExportIniProfileCore", optiIdentity, "", directory), "unwritable export destination reports failure without crashing");
        Call("RefreshProfileActions");
        Check(((Button)Find("IniExportButton")).IsEnabled, "current-game export re-enabled when INI is restored");
        var original = "[NR]\r\nEnabled=true\r\n[Custom]\r\nValue=preserved\r\n";
        File.WriteAllText(asi, original);
        Check((bool)Call("SaveAsiProfile", "Shared look"), "dlssnr profile saved");
        var asiStore = Member(_controller, "_asiProfiles");
        var optiStore = Member(_controller, "_iniProfiles");
        Check((string)Member(asiStore, "RootDirectory") != (string)Member(optiStore, "RootDirectory"), "profile stores have independent folders");
        var builtInType = _controller.GetType().Assembly.GetType("OptScalerNR.Launcher.BuiltInAsiPresets", true);
        var builtInPresets = (Array)builtInType.GetField("All").GetValue(null);
        Check(builtInPresets.Length == 44, "fifteen original presets, eighteen universal variants, three previous game presets and eight new game presets registered");
        var expectedCards = 0;
        var hasUniversalVariant = false;
        foreach (var cardObj in builtInPresets)
        {
            var tierZh = (string)cardObj.GetType().GetField("TierZh").GetValue(cardObj);
            if (string.IsNullOrEmpty(tierZh)) expectedCards++;
            else hasUniversalVariant = true;
        }
        if (hasUniversalVariant) expectedCards++;
        var shareType = _controller.GetType().Assembly.GetType("OptScalerNR.Launcher.MochizukiShareCode", true);
        var decodeMethod = shareType.GetMethod("Decode", new[] { typeof(string) });
        var applyMethod = shareType.GetMethod("Apply", new[] { typeof(byte[]), typeof(string) });
        var compressionBaseline = System.Text.Encoding.UTF8.GetBytes("[RenoDX]\nNRSpatialCompression=0\n[Layer2]\nNRSpatialCompression=0\n");
        foreach (var presetObj in builtInPresets)
        {
            var code = (string)presetObj.GetType().GetMethod("GetShareCode").Invoke(presetObj, null);
            var decoded = decodeMethod.Invoke(null, new object[] { code });
            var presetId = (string)presetObj.GetType().GetField("Id").GetValue(presetObj);
            var mTagZh = (string)presetObj.GetType().GetField("ModelTagZh").GetValue(presetObj);
            var mTagEn = (string)presetObj.GetType().GetField("ModelTagEn").GetValue(presetObj);
            Check((mTagZh == "Small" || mTagZh == "Silver") && mTagZh == mTagEn, "built-in preset uses unified Small/Silver tag: " + presetId);
            Check(decoded != null && !string.IsNullOrEmpty(code), "built-in preset encodes/decodes cleanly: " + presetId);
            var silverPalace = presetId == "al-feibi-silver-palace-hyperreal" || presetId == "al-feibi-silver-palace-hyperreal-2";
            if (silverPalace || presetId == "al-feibi-wuwa-cutscene")
            {
                var merged = System.Text.Encoding.UTF8.GetString((byte[])applyMethod.Invoke(null, new object[] { compressionBaseline, code }));
                var layer2 = merged.Substring(merged.IndexOf("[Layer2]", StringComparison.Ordinal));
                var enabled = silverPalace;
                Check(layer2.Contains("NRSpatialCompression=" + (enabled ? "1" : "0") + "\n") &&
                    (!enabled || !layer2.Contains("NRSpatialCompression=0\n")) &&
                    merged.Substring(0, merged.IndexOf("[Layer2]", StringComparison.Ordinal)).Contains("NRSpatialCompression=0\n"),
                    "Layer2 spatial compression merge: " + presetId);
            }
        }
        var detectCat = builtInType.GetMethod("DetectCategory", new[] { typeof(string), typeof(string), typeof(string), typeof(string) });
        Check((string)detectCat.Invoke(null, new object[] { "3513350", "", "", "" }) == "wuwa", "DetectCategory matches WuWa by Steam AppID");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\Games\HT-Win64-Shipping.exe", "", "" }) == "nte", "DetectCategory matches NTE by unique EXE");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\Games\Cyberpunk2077.exe", "", "" }) == "cp2077", "DetectCategory matches Cyberpunk 2077 by EXE");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\Games\ForzaHorizon6.exe", "", "" }) == "fh6", "DetectCategory matches FH6 by EXE");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\NetEase\yysls.exe", "", "" }) == "wwm", "DetectCategory matches WWM CN by yysls.exe");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\Steam\Engine\Binaries\Win64r\wwm.exe", "", "" }) == "wwm", "DetectCategory matches WWM Global by wwm.exe");
        Check((string)detectCat.Invoke(null, new object[] { "1685960", "", "", "" }) == "fallendoll", "DetectCategory matches Fallen Doll by Steam AppID");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\Games\FallenDoll\Binaries\Win64\FallenDoll-Win64-Shipping.exe", "", "" }) == "fallendoll", "DetectCategory matches Fallen Doll by EXE");
        Check((string)detectCat.Invoke(null, new object[] { "292030", "", "", "" }) == "witcher3", "DetectCategory matches Witcher 3 by Steam AppID");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\Games\The Witcher 3\bin\x64_dx12\witcher3.exe", "", "" }) == "witcher3", "DetectCategory matches Witcher 3 by EXE");
        Check((string)detectCat.Invoke(null, new object[] { "4115450", "", "", "" }) == "pbz", "DetectCategory matches Phantom Blade Zero by Steam AppID");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\Games\PBZ\PBZ.exe", "", "" }) == "pbz", "DetectCategory matches Phantom Blade Zero by EXE");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\Games\SomeOtherUEGame\Client-Win64-Shipping.exe", @"D:\Games\SomeOtherUEGame", "Some Other Game" }) == "", "DetectCategory does not false-match generic Client-Win64-Shipping.exe");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\鸣潮\Wuthering Waves Game\Client-Win64-Shipping.exe", @"D:\鸣潮", "鸣潮" }) == "wuwa", "DetectCategory matches WuWa CN by path/title");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\影之刃零\Game.exe", @"D:\影之刃零", "影之刃零" }) == "pbz", "DetectCategory matches Phantom Blade Zero CN by path/title");
        Check((string)detectCat.Invoke(null, new object[] { "", "", "", "白银之城" }) == "silver-palace", "DetectCategory matches Silver Palace by localized title");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\SilverPalace\Game.exe", "", "" }) == "silver-palace", "DetectCategory matches Silver Palace by path");
        Check((string)detectCat.Invoke(null, new object[] { "", @"D:\SP\SilverPalaceClient-Win64-Shipping.exe", "", "" }) == "silver-palace", "DetectCategory matches Silver Palace by unique EXE");
        var presetLibBtn = (Button)Find("PresetLibraryButton");
        var expectedCardsText = expectedCards.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Check(presetLibBtn.IsVisible && presetLibBtn.IsEnabled && ((string)presetLibBtn.Content).Contains(expectedCardsText),
            "PresetLibraryButton visible with " + expectedCardsText + " preset cards");
        Check(styleInBtn.IsEnabled, "StyleInButton becomes enabled once dlssnr-amd.ini exists");
        Check(((ComboBox)Find("IniProfileCombo")).Items.Count == 2 && ((ComboBox)Find("AsiProfileCombo")).Items.Count == 2, "both profile dropdowns stay pure (current + user profiles)");
        var changed = "[NR]\r\nEnabled=false\r\n";
        File.WriteAllText(asi, changed);
        Check((bool)Call("ApplyAsiProfile"), "dlssnr profile applies through guarded controller");
        Check(File.ReadAllText(asi) == original && File.ReadAllText(opti).Contains("Name=legacy"), "dlssnr round trip preserves all sections without changing OptiScaler INI");
        var backups = Directory.GetFiles(directory, "dlssnr-amd.ini.bak-*");
        Check(backups.Length == 1 && File.ReadAllText(backups[0]) == changed, "atomic dlssnr apply creates exact original backup");
        var exported = Path.Combine(settingsDirectory, "exported.ini");
        var identity = Call("CaptureIniGame");
        Check((bool)Call("RunAsiProfileAction", identity, "export", exported, "Shared look") && File.ReadAllText(exported) == original, "dlssnr profile export round trip");
        Check((bool)Call("RunAsiProfileAction", identity, "import", "Imported look", exported), "dlssnr profile import");
        Check((bool)Call("RunAsiProfileAction", identity, "rename", "Renamed look", "Imported look"), "dlssnr profile rename");
        Check((bool)Call("RunAsiProfileAction", identity, "delete", "", "Renamed look"), "dlssnr profile delete");
        var invalid = Path.Combine(settingsDirectory, "invalid.ini");
        File.WriteAllText(invalid, "not an ini");
        Check(!(bool)Call("RunAsiProfileAction", identity, "import", "Invalid", invalid), "invalid dlssnr profile rejected");
        var dlssnrWithLog = Path.Combine(settingsDirectory, "dlssnr-amd.ini");
        File.WriteAllText(dlssnrWithLog, "[Network]\r\nModel=CC_SMALL_FP8_OPTIMIZED\r\n[Log]\r\nEnabled=1\r\n");
        Check(!(bool)Call("ImportIniProfile", dlssnrWithLog, "Wrong dlssnr"), "dlssnr-amd.ini rejected by OptiScaler profile import even with [Log]");
        Check(!(bool)Call("RunAsiProfileAction", identity, "import", "Wrong opti", opti), "OptiScaler.ini rejected by dlssnr profile import");
        Check(((ComboBox)Find("AsiProfileCombo")).Items.Count == 2 && ((ComboBox)Find("IniProfileCombo")).Items.Count == 2, "failed import preserves both stores");
        var combo = (ComboBox)Find("AsiProfileCombo");
        combo.SelectedIndex = 1;
        Check((string)Member(_controller, "_asiSelectedProfile") == "Shared look", "main dropdown selects dlssnr profile");
        var builtInTag = "builtin:al-feibi-wuwa-hyperreal";
        Check(!(bool)Call("RunAsiProfileAction", identity, "delete", "", builtInTag), "built-in preset rejects delete");
        var presetExport = Path.Combine(settingsDirectory, "preset-export.ini");
        Check((bool)Call("RunAsiProfileAction", identity, "export", presetExport, builtInTag) && File.ReadAllText(presetExport).Contains("CC_SMALL_FP8_OPTIMIZED"), "built-in preset exports applied INI");
        Check((bool)Call("RunAsiProfileAction", identity, "apply", "", builtInTag) && File.ReadAllText(asi).Contains("[Layer1]") && File.ReadAllText(asi).Contains("[Layer2]"), "built-in preset applies cleanly to game INI");
        combo.SelectedIndex = 1;
        var optiCombo = (ComboBox)Find("IniProfileCombo");
        optiCombo.SelectedIndex = 0;
        Check(((string)((ComboBoxItem)optiCombo.SelectedItem).Content).Contains("OptiScaler.ini"), "OptiScaler dropdown identifies current INI");

        // CameraFilters.ini full profile round-trip (including create-on-missing apply and cross-kind rejection).
        var cfPath = Path.Combine(directory, "CameraFilters.ini");
        if (File.Exists(cfPath)) File.Delete(cfPath);
        var cfOriginal = "[CameraFilters]\r\nEnable=1\r\nHdrMode=1\r\nHdrPaperWhite=203\r\n";
        var cfSourceFile = Path.Combine(settingsDirectory, "cf-source.ini");
        File.WriteAllText(cfSourceFile, cfOriginal);
        Check((bool)Call("RunCfProfileAction", identity, "import", "Shared CF", cfSourceFile), "CameraFilters profile import");
        Check(((ComboBox)Find("CfProfileCombo")).Items.Count == 2, "CameraFilters dropdown contains current + imported profile");
        Check((bool)Call("ApplyCfProfile") && File.ReadAllText(cfPath) == cfOriginal, "CameraFilters apply creates CameraFilters.ini when missing");
        Check(Directory.GetFiles(directory, "CameraFilters.ini.bak-*").Length == 0, "creating missing CameraFilters.ini emits no backup");
        var cfChanged = "[CameraFilters]\r\nEnable=0\r\n";
        File.WriteAllText(cfPath, cfChanged);
        Check((bool)Call("ApplyCfProfile") && File.ReadAllText(cfPath) == cfOriginal, "CameraFilters apply overwrites existing CameraFilters.ini");
        var cfBackups = Directory.GetFiles(directory, "CameraFilters.ini.bak-*");
        Check(cfBackups.Length == 1 && File.ReadAllText(cfBackups[0]) == cfChanged, "atomic CameraFilters apply creates exact original backup");
        var cfExported = Path.Combine(settingsDirectory, "cf-exported.ini");
        Check((bool)Call("RunCfProfileAction", identity, "export", cfExported, "Shared CF") && File.ReadAllText(cfExported) == cfOriginal, "CameraFilters profile export round trip");
        Check((bool)Call("SaveCfProfile", "Saved CF"), "CameraFilters profile save from game INI");
        Check((bool)Call("RunCfProfileAction", identity, "rename", "Renamed CF", "Saved CF"), "CameraFilters profile rename");
        Check((bool)Call("RunCfProfileAction", identity, "delete", "", "Renamed CF"), "CameraFilters profile delete");
        var cfPresetOnly = Path.Combine(settingsDirectory, "cf-preset-only.ini");
        File.WriteAllText(cfPresetOnly, "[Preset]\r\nName=Warm\r\nExposure=0.25\r\n");
        Check(!(bool)Call("RunCfProfileAction", identity, "import", "Bad preset", cfPresetOnly), "14-slider [Preset] rejected by CameraFilters.ini profile import");
        Check(!(bool)Call("RunCfProfileAction", identity, "import", "Wrong nr", asi), "dlssnr-amd.ini rejected by CameraFilters profile import");
        Check(!(bool)Call("RunCfProfileAction", identity, "import", "Wrong opti", opti), "OptiScaler.ini rejected by CameraFilters profile import");
        Check(!(bool)Call("RunAsiProfileAction", identity, "import", "Wrong cf", cfExported), "CameraFilters.ini rejected by dlssnr profile import");
        Check(!(bool)Call("ImportIniProfile", cfExported, "Wrong cf"), "CameraFilters.ini rejected by OptiScaler profile import");
        Check(((ComboBox)Find("CfProfileCombo")).Items.Count == 2 && ((ComboBox)Find("AsiProfileCombo")).Items.Count == 2 && ((ComboBox)Find("IniProfileCombo")).Items.Count == 2, "failed CF cross-kind imports preserve all three stores");
        var cfCombo = (ComboBox)Find("CfProfileCombo");
        cfCombo.SelectedIndex = 0;
        Check(((string)((ComboBoxItem)cfCombo.SelectedItem).Content).Contains("CameraFilters.ini"), "CameraFilters dropdown identifies current INI");
    }

    static void CheckProfileRows(string language)
    {
        var root = (UIElement)_window.Content;
        var label = (TextBlock)Find("AsiProfilesHeading");
        var cfLabel = (TextBlock)Find("CfProfilesHeading");
        var optiLabel = (TextBlock)Find("OptiScalerConfigHeading");
        var combo = (ComboBox)Find("AsiProfileCombo");
        var cfCombo = (ComboBox)Find("CfProfileCombo");
        var optiCombo = (ComboBox)Find("IniProfileCombo");
        var a = label.TranslatePoint(new Point(), root);
        var b = combo.TranslatePoint(new Point(), root);
        var cfA = cfLabel.TranslatePoint(new Point(), root);
        var cfB = cfCombo.TranslatePoint(new Point(), root);
        Check(label.Text == (language == "zh" ? "dlssnr-amd 配置" : "dlssnr-amd config"), "inline profile label: " + language);
        Check(cfLabel.Text == (language == "zh" ? "CameraFilters 配置" : "CameraFilters config"), "CameraFilters inline label: " + language);
        Check(optiLabel.Text == (language == "zh" ? "OptiScaler 配置" : "OptiScaler config"), "OptiScaler inline label: " + language);
        Check((string)((ComboBoxItem)combo.Items[0]).Content == (language == "zh" ? "当前游戏 dlssnr-amd.ini" : "Current game dlssnr-amd.ini"), "NR current-game item keeps filename: " + language);
        Check((string)((ComboBoxItem)cfCombo.Items[0]).Content == (language == "zh" ? "当前游戏 CameraFilters.ini" : "Current game CameraFilters.ini"), "CF current-game item keeps filename: " + language);
        Check((string)((ComboBoxItem)optiCombo.Items[0]).Content == (language == "zh" ? "当前游戏 OptiScaler.ini" : "Current game OptiScaler.ini"), "OptiScaler current-game item keeps filename: " + language);
        Check(Math.Abs(a.Y + label.ActualHeight / 2 - b.Y - combo.ActualHeight / 2) < 1, "NR label shares dropdown row: " + language);
        Check(Math.Abs(cfA.Y + cfLabel.ActualHeight / 2 - cfB.Y - cfCombo.ActualHeight / 2) < 1, "CF label shares dropdown row: " + language);
        Check(label.FontSize == optiLabel.FontSize && label.Foreground.ToString() == optiLabel.Foreground.ToString(), "profile label typography matches");
        Check(cfLabel.FontSize == optiLabel.FontSize && cfLabel.Foreground.ToString() == optiLabel.Foreground.ToString(), "CF profile label typography matches");
        Check(Math.Abs(a.X - optiLabel.TranslatePoint(new Point(), root).X) < 1, "profile labels align");
        Check(Math.Abs(cfA.X - optiLabel.TranslatePoint(new Point(), root).X) < 1, "CF profile label aligns");
        Check(((StackPanel)Find("ProfilesCardBody")).IsVisible, "OptiScaler row stays expanded: " + language);
        Check(((StackPanel)Find("CfProfileSection")).IsVisible, "CameraFilters profile row visible in OptiScaler mode: " + language);
        foreach (var pair in new[] { new[] { "AsiProfileCombo", "IniProfileCombo" }, new[] { "IniAsiImportButton", "IniImportButton" }, new[] { "IniAsiExportButton", "IniExportButton" }, new[] { "AsiProfileApplyButton", "IniApplyButton" }, new[] { "AsiProfileMoreButton", "ProfileMoreButton" }, new[] { "CfProfileCombo", "IniProfileCombo" }, new[] { "IniCfImportButton", "IniImportButton" }, new[] { "IniCfExportButton", "IniExportButton" }, new[] { "CfProfileApplyButton", "IniApplyButton" }, new[] { "CfProfileMoreButton", "ProfileMoreButton" } }) {
            var first = (FrameworkElement)Find(pair[0]); var second = (FrameworkElement)Find(pair[1]);
            Check(Math.Abs(first.TranslatePoint(new Point(), root).X - second.TranslatePoint(new Point(), root).X) < 1, "paired profile columns align: " + language + pair[0]);
        }
        Check(((Button)Find("AsiProfileApplyButton")).FontWeight == ((Button)Find("IniApplyButton")).FontWeight, "apply buttons share weight");
        Check(((Button)Find("CfProfileApplyButton")).FontWeight == ((Button)Find("IniApplyButton")).FontWeight, "CF apply button shares weight");
        Check(Math.Abs(optiLabel.TranslatePoint(new Point(), root).Y + optiLabel.ActualHeight / 2 - optiCombo.TranslatePoint(new Point(), root).Y - 16) < 1, "OptiScaler controls share label row");
        Call("SetIniStatus", "", ""); Pump(50);
        Check(((TextBlock)Find("IniProfileStatus")).Visibility == Visibility.Collapsed, "empty profile status uses no space");
        Check(cfA.Y - combo.TranslatePoint(new Point(0, combo.ActualHeight), root).Y <= 28, "no empty band between NR and CF profile rows");
        Check(optiLabel.TranslatePoint(new Point(), root).Y - cfCombo.TranslatePoint(new Point(0, cfCombo.ActualHeight), root).Y <= 28, "no empty band between CF and OptiScaler profile rows");
        Call("SetIniStatus", "io", "");
        Check(((TextBlock)Find("IniProfileStatus")).Visibility == Visibility.Visible, "profile errors remain visible");
        Call("SetIniStatus", "", "");
        Check((string)((Button)Find("IniExportButton")).Content == (language == "zh" ? "导出…" : "Export…"), "OptiScaler export label: " + language);

        // CameraFilters card right-side row-0 alignment with MochiCard and shortened description.
        var cfFb = (Button)Find("CfFeedbackButton");
        var cfPr = (Button)Find("CfPresetButton");
        var cfDesc = (TextBlock)Find("CameraFiltersDescription");
        var cfToggle = (CheckBox)Find("CameraFiltersToggle");
        var mochiPr = (Button)Find("MochiShareCodeButton");
        Check(cfFb.IsVisible && cfFb.IsEnabled && cfPr.IsVisible && cfPr.IsEnabled, "CF right-side tool buttons visible and enabled: " + language);
        Check(cfFb.Content is StackPanel && cfPr.Content is StackPanel, "CF right-side buttons use styled StackPanel vector icons: " + language);
        Check(PanelLabelText(cfFb.Content) == (language == "zh" ? "反馈分析" : "Feedback"), "CF feedback label matches: " + language);
        Check(PanelLabelText(cfPr.Content) == (language == "zh" ? "基础预设" : "Presets"), "CF presets label matches: " + language);
        var cfFbPt = cfFb.TranslatePoint(new Point(), root);
        var cfPrPt = cfPr.TranslatePoint(new Point(), root);
        var mochiPrPt = mochiPr.TranslatePoint(new Point(), root);
        Check(Math.Abs(cfFbPt.Y - cfPrPt.Y) < 1, "CF right-side buttons share row 0: " + language);
        Check(cfFbPt.X + cfFb.ActualWidth + 4 <= cfPrPt.X, "CF feedback button sits left of presets button: " + language);
        Check(cfToggle.TranslatePoint(new Point(cfToggle.ActualWidth, 0), root).X + 4 < cfFbPt.X, "CF toggle does not overlap right-side buttons: " + language);
        Check(Math.Abs(cfPrPt.X - mochiPrPt.X) < 1 && Math.Abs(cfPr.ActualWidth - mochiPr.ActualWidth) < 1, "CF presets column aligns with Mochizuki curated column: " + language);
        Check(cfDesc.Text.IndexOf("PLUGINS", StringComparison.OrdinalIgnoreCase) < 0, "CF description removes Insert -> PLUGINS hint: " + language);
    }

    // Top of the details pane plus two scrolled pages so the lower sections are reviewable too.
    static void Preview(string name)
    {
        var scroll = (ScrollViewer)Find("DetailsScroll");
        scroll.ScrollToTop(); Pump(250); Shot(name);
        scroll.ScrollToVerticalOffset(scroll.ViewportHeight * 0.9); Pump(250); Shot(name + "-2");
        scroll.ScrollToBottom(); Pump(250); Shot(name + "-3");
        scroll.ScrollToTop(); Pump(150);
    }

    static void CheckMochizukiImportCopy(string language)
    {
        var requirement = (TextBlock)Find("ModelImportRequirement");
        var button = (Button)Find("ModelImportButton");
        Check(requirement.Text == (language == "zh" ? "需要 nvngx_dlssnr.dll（310.9.16 或 310.8.0）" : "Needs nvngx_dlssnr.dll (310.9.16 or 310.8.0)"), "model filename and versions: " + language);
        Check((string)button.Content == (language == "zh" ? "导入 dlssnr.dll…" : "Import dlssnr.dll…"), "model button names DLL: " + language);
        Check(((string)button.ToolTip).Contains(language == "zh" ? "复制到启动器目录" : "copied into the launcher folder"), "model button explains copy destination: " + language);
        var picker = (Microsoft.Win32.OpenFileDialog)Call("CreateMochizukiSourcePicker");
        Check(picker.Filter == "nvngx_dlssnr.dll|nvngx_dlssnr.dll" && picker.CheckFileExists && picker.RestoreDirectory, "Mochizuki picker filters to exact source DLL");
        Check(picker.Title.Contains("nvngx_dlssnr.dll"), "Mochizuki picker names source DLL");
        Check(((TextBlock)Find("ModeOptiDesc")).Text == (language == "zh" ? "大多数场景选这个" : "Best for most cases"), "OptiScaler mode recommendation: " + language);
        Check(((TextBlock)Find("ModeReShadeDesc")).Text == (language == "zh" ? "推荐老游戏和 DX9 游戏" : "Best for older and DX9 games"), "ReShade mode recommendation: " + language);
    }

    static object Find(string name)
    {
        var o = _window.FindName(name);
        if (o == null) throw new InvalidOperationException("missing x:Name " + name);
        return o;
    }

    static void Invoke(string method, string arg)
    {
        var m = _controller.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (m == null) throw new MissingMethodException(method);
        m.Invoke(_controller, new object[] { arg });
        Pump(300);
    }

    static bool SelectGame(ListBox list, bool rtxMc)
    {
        for (int i = 0; i < list.Items.Count; i++)
        {
            var info = Member(list.Items[i], "Info") ?? list.Items[i];
            var isMc = Member(info, "IsRtxRemixMinecraft") as bool? == true;
            if (isMc == rtxMc)
            {
                if (list.SelectedIndex != i) { list.SelectedIndex = i; Pump(150); }
                WaitForInspection();
                return true;
            }
        }
        return false;
    }

    static object Member(object o, string name)
    {
        if (o == null) return null;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var f = o.GetType().GetField(name, flags);
        if (f != null) return f.GetValue(o);
        var p = o.GetType().GetProperty(name, flags);
        return p != null ? p.GetValue(o, null) : null;
    }

    static object Call(string name, params object[] args)
    {
        return _controller.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Invoke(_controller, args);
    }
    static void SetMember(object target, string name, object value)
    {
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(target, value);
    }

    static void CheckEnglish(string lang)
    {
        if (lang != "en") return;
        var status = (TextBlock)Find("StatusText");
        foreach (var c in status.Text ?? "")
            if (c >= 0x4E00 && c <= 0x9FFF) { Fail("English mode StatusText contains Chinese: " + status.Text); return; }
    }

    static void AssertLayout(string state)
    {
        var root = (FrameworkElement)_window.Content;
        var w = root.ActualWidth; var h = root.ActualHeight;
        foreach (var name in new[] { "SearchBox", "RefreshButton", "ThemeToggle", "SettingsTab", "MinBtn", "MaxBtn", "CloseBtn",
                                     "AddMenuButton", "GameList", "PrimaryButton", "StatusText", "DetailsScroll" })
        {
            var el = _window.FindName(name) as FrameworkElement;
            if (el == null) { Fail(state + ": missing " + name); continue; }
            if (!el.IsVisible) continue;
            var tl = el.TranslatePoint(new Point(0, 0), root);
            var br = el.TranslatePoint(new Point(el.ActualWidth, el.ActualHeight), root);
            if (tl.X < -0.5 || tl.Y < -0.5 || br.X > w + 0.5 || br.Y > h + 0.5)
                Fail(state + ": " + name + " outside the window (" + tl + " .. " + br + " in " + w + "x" + h + ")");
            if (el.ActualWidth < 1 || el.ActualHeight < 1) Fail(state + ": " + name + " has zero size");
        }
        // Hero action buttons must not be squeezed below their desired width (text clipping).
        foreach (var name in new[] { "PrimaryButton", "LaunchGameButton", "ManageGameButton", "OpenFolderButton", "PackLogButton", "UninstallButton" })
        {
            var el = _window.FindName(name) as FrameworkElement;
            if (el == null || !el.IsVisible) continue;
            // DesiredSize includes the margin; ActualWidth does not.
            if (el.ActualWidth + el.Margin.Left + el.Margin.Right + 0.5 < el.DesiredSize.Width) Fail(state + ": " + name + " clipped (" + el.ActualWidth + " < " + el.DesiredSize.Width + ")");
        }
    }

    static void Shot(string name)
    {
        Shot(name, true);
    }

    static void Shot(string name, bool settle)
    {
        try
        {
            if (settle) WaitForInspection();
            var root = (FrameworkElement)_window.Content;
            int w = (int)Math.Ceiling(root.ActualWidth), h = (int)Math.Ceiling(root.ActualHeight);
            if (w < 1 || h < 1) return;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var bg = _window.Background as SolidColorBrush;
                // Mica/transparent canvases render as the solid fallback colour.
                dc.DrawRectangle(bg != null && bg.Color.A > 0 ? (Brush)bg : (_window.FindResource("ThemeBackground") as Brush), null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(Path.Combine(_out, name + ".png"))) enc.Save(fs);
        }
        catch (Exception ex) { Fail("screenshot " + name + ": " + ex.Message); }
    }

    static void ShotWindow(Window win, string name)
    {
        try
        {
            var root = win.Content as FrameworkElement;
            if (root == null) return;
            int w = (int)Math.Ceiling(root.ActualWidth), h = (int)Math.Ceiling(root.ActualHeight);
            if (w < 1 || h < 1) return;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var bg = win.Background as SolidColorBrush;
                dc.DrawRectangle(bg != null && bg.Color.A > 0 ? (Brush)bg : (_window.FindResource("ThemeBackground") as Brush), null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(Path.Combine(_out, name + ".png"))) enc.Save(fs);
        }
        catch (Exception ex) { Fail("screenshot " + name + ": " + ex.Message); }
    }

    static void Check(bool ok, string what)
    {
        if (!ok) Fail(what);
    }

    static void Fail(string message)
    {
        Failures.Add(message);
        Console.WriteLine("FAIL: " + message);
    }

    static void WaitForInspection()
    {
        WaitForInspection(true);
    }

    static void WaitForInspection(bool refreshText)
    {
        var end = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < end) {
            var session = Member(_controller, "_session");
            if (session == null && !(bool)Member(_controller, "_presentationBusy") && Member(_controller, "_lastInspectResult") != null) {
                Pump(100);
                if (Member(_controller, "_session") == null && !(bool)Member(_controller, "_presentationBusy")) {
                    if (refreshText) Call("RefreshInspectionText");
                    Pump(100);
                    if (Member(_controller, "_session") == null && !(bool)Member(_controller, "_presentationBusy")) return;
                }
            }
            Pump(50);
        }
        throw new TimeoutException("Inspection did not settle before screenshot");
    }

    static byte[] BuildSyntheticPe64WithExports(string[] exports, string extraAscii)
    {
        var buf = new byte[0x1000];
        buf[0] = (byte)'M'; buf[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(buf, 0x3C);
        int pe = 0x80;
        buf[pe] = (byte)'P'; buf[pe + 1] = (byte)'E';
        BitConverter.GetBytes((ushort)0x8664).CopyTo(buf, pe + 4);
        BitConverter.GetBytes((ushort)1).CopyTo(buf, pe + 6);
        BitConverter.GetBytes((ushort)0xF0).CopyTo(buf, pe + 20);
        int opt = pe + 24;
        BitConverter.GetBytes((ushort)0x020B).CopyTo(buf, opt);
        BitConverter.GetBytes((uint)16).CopyTo(buf, opt + 108);
        BitConverter.GetBytes((uint)0x1000).CopyTo(buf, opt + 112);
        BitConverter.GetBytes((uint)0x400).CopyTo(buf, opt + 116);
        int sec = opt + 0xF0;
        BitConverter.GetBytes((uint)0x600).CopyTo(buf, sec + 8);
        BitConverter.GetBytes((uint)0x1000).CopyTo(buf, sec + 12);
        BitConverter.GetBytes((uint)0x600).CopyTo(buf, sec + 16);
        BitConverter.GetBytes((uint)0x400).CopyTo(buf, sec + 20);
        int expOff = 0x400;
        BitConverter.GetBytes((uint)exports.Length).CopyTo(buf, expOff + 24);
        BitConverter.GetBytes((uint)0x1040).CopyTo(buf, expOff + 32);
        int namesOff = 0x440;
        int strOff = 0x480;
        for (int i = 0; i < exports.Length; i++)
        {
            BitConverter.GetBytes((uint)(0x1000 + (strOff - 0x400))).CopyTo(buf, namesOff + i * 4);
            var nb = System.Text.Encoding.ASCII.GetBytes(exports[i]);
            Array.Copy(nb, 0, buf, strOff, nb.Length);
            strOff += nb.Length + 1;
        }
        if (!string.IsNullOrEmpty(extraAscii))
        {
            var eb = System.Text.Encoding.ASCII.GetBytes(extraAscii);
            Array.Copy(eb, 0, buf, strOff, eb.Length);
        }
        return buf;
    }

    static void WriteSyntheticJar(string path, string entryName, string content)
    {
        using (var fs = File.Create(path))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            if (!string.IsNullOrEmpty(entryName))
            {
                var e = zip.CreateEntry(entryName);
                using (var sw = new StreamWriter(e.Open(), System.Text.Encoding.UTF8))
                    sw.Write(content);
            }
        }
    }

    static void CheckRtxRemixMcVersionDetection(Assembly asm)
    {
        var gp = asm.GetType("OptScalerNR.Launcher.GamePaths", true);
        var inspect = gp.GetMethod("InspectRtxRemixMcVersion", BindingFlags.Static | BindingFlags.Public);
        Func<string, string, string, string> warnOf = delegate(string sdk, string patch, string field)
        {
            var res = inspect.Invoke(null, new object[] { sdk, patch });
            return Convert.ToString(Member(res, field));
        };
        var root = Path.Combine(Path.GetTempPath(), "redotter-mc-ver-" + Guid.NewGuid().ToString("N"));
        try
        {
            // 1) Marker 0.1.0 -> legacy_01x on patch 0.2.0-amd.1, none on patch 0.1.1-amd.4
            var mc1 = Path.Combine(root, "mc1");
            var sdk1 = Path.Combine(mc1, "remix-sdk");
            Directory.CreateDirectory(sdk1);
            File.WriteAllText(Path.Combine(mc1, ".rtx-remix-version"), "0.1.0-202610230634-170197a|remix-sdk-win64");
            Check(warnOf(sdk1, "0.2.0-amd.1", "WarningKind") == "legacy_01x", "MC 0.1.0 marker triggers legacy_01x");
            Check(warnOf(sdk1, "0.2.0-amd.1", "DetectedVersion") == "0.1.0", "MC 0.1.0 detected version");
            Check(warnOf(sdk1, "0.1.1-amd.4", "WarningKind") == "", "MC 0.1.0 allowed on 0.1.1 patch");

            // 2) Mod JAR 0.1.1 -> legacy_01x
            var mc2 = Path.Combine(root, "mc2");
            var sdk2 = Path.Combine(mc2, "remix-sdk");
            var mods2 = Path.Combine(mc2, "mods");
            Directory.CreateDirectory(sdk2); Directory.CreateDirectory(mods2);
            WriteSyntheticJar(Path.Combine(mods2, "rtx-remix-renderer-0.1.1-202611060211-7d2ba9f.jar"), "fabric.mod.json", "{\"id\":\"rtx-remix-renderer\",\"version\":\"0.1.1\"}");
            Check(warnOf(sdk2, "0.2.0-amd.1", "WarningKind") == "legacy_01x", "MC 0.1.1 JAR triggers legacy_01x");
            Check(warnOf(sdk2, "0.2.0-amd.1", "DetectedVersion") == "0.1.1", "MC 0.1.1 detected version");

            // 3) Matching 0.2.0, 0.2.1, 0.3.0 -> no warning
            foreach (var v in new[] { "0.2.0", "0.2.1", "0.3.0" })
            {
                var mc = Path.Combine(root, "ok-" + v);
                var sdk = Path.Combine(mc, "remix-sdk");
                var mods = Path.Combine(mc, "mods");
                Directory.CreateDirectory(sdk); Directory.CreateDirectory(mods);
                File.WriteAllText(Path.Combine(mc, ".rtx-remix-version"), v + "-20261227|remix-sdk-win64");
                WriteSyntheticJar(Path.Combine(mods, "rtx-remix-renderer-" + v + "-mc1.21.1-fabric.jar"), null, null);
                Check(warnOf(sdk, "0.2.0-amd.1", "WarningKind") == "", "MC matching " + v + " passes cleanly");
            }

            // 4) Unlaunched upgrades: 0.2.0 over 0.1.1, and 0.2.1 over 0.2.0
            var mcUp1 = Path.Combine(root, "up1");
            var sdkUp1 = Path.Combine(mcUp1, "remix-sdk");
            var modsUp1 = Path.Combine(mcUp1, "mods");
            Directory.CreateDirectory(sdkUp1); Directory.CreateDirectory(modsUp1);
            File.WriteAllText(Path.Combine(mcUp1, ".rtx-remix-version"), "0.1.1-20261106|remix-sdk-win64");
            WriteSyntheticJar(Path.Combine(modsUp1, "rtx-remix-renderer-0.2.0-mc1.21.1-fabric.jar"), null, null);
            Check(warnOf(sdkUp1, "0.2.0-amd.1", "WarningKind") == "unlaunched_upgrade", "MC 0.2.0 over 0.1.1 triggers unlaunched_upgrade");

            var mcUp2 = Path.Combine(root, "up2");
            var sdkUp2 = Path.Combine(mcUp2, "remix-sdk");
            var modsUp2 = Path.Combine(mcUp2, "mods");
            Directory.CreateDirectory(sdkUp2); Directory.CreateDirectory(modsUp2);
            File.WriteAllText(Path.Combine(mcUp2, ".rtx-remix-version"), "0.2.0-20261227|remix-sdk-win64");
            WriteSyntheticJar(Path.Combine(modsUp2, "rtx-remix-renderer-0.2.1-mc1.21.1-neoforge.jar"), null, null);
            Check(warnOf(sdkUp2, "0.2.0-amd.1", "WarningKind") == "unlaunched_upgrade", "MC 0.2.1 over 0.2.0 triggers unlaunched_upgrade");

            // 5) Missing marker on 0.3.0 -> fail open (no warning)
            var mc3 = Path.Combine(root, "mc3");
            var sdk3 = Path.Combine(mc3, "remix-sdk");
            var mods3 = Path.Combine(mc3, "mods");
            Directory.CreateDirectory(sdk3); Directory.CreateDirectory(mods3);
            WriteSyntheticJar(Path.Combine(mods3, "rtx-remix-renderer-0.3.0-mc1.21.4-fabric.jar"), null, null);
            Check(warnOf(sdk3, "0.2.0-amd.1", "WarningKind") == "", "MC 0.3.0 missing marker fails open");

            // 6) PE64 export table fallback (legacy vs v0.2.0 vs already patched)
            var sdkPeOld = Path.Combine(root, "pe-old");
            Directory.CreateDirectory(sdkPeOld);
            File.WriteAllBytes(Path.Combine(sdkPeOld, "remixbridge.dll"), BuildSyntheticPe64WithExports(new[] { "Java_com_nvidia_rtxremix_RemixBridge_initialize" }, null));
            Check(warnOf(sdkPeOld, "0.2.0-amd.1", "WarningKind") == "legacy_01x", "PE64 legacy remixbridge triggers legacy_01x");

            var sdkPeNew = Path.Combine(root, "pe-new");
            Directory.CreateDirectory(sdkPeNew);
            File.WriteAllBytes(Path.Combine(sdkPeNew, "remixbridge.dll"), BuildSyntheticPe64WithExports(new[] { "Java_com_nvidia_rtxremix_RemixBridge_initialize", "Java_com_nvidia_rtxremix_RemixBridge_waterNormalsTextureSize" }, null));
            Check(warnOf(sdkPeNew, "0.2.0-amd.1", "WarningKind") == "", "PE64 v0.2.0 remixbridge passes cleanly");

            var sdkPePatched = Path.Combine(root, "pe-patched");
            Directory.CreateDirectory(sdkPePatched);
            File.WriteAllBytes(Path.Combine(sdkPePatched, "remixbridge.dll"), BuildSyntheticPe64WithExports(new[] { "Java_com_nvidia_rtxremix_RemixBridge_initialize" }, "OptiScaler.dll"));
            Check(warnOf(sdkPePatched, "0.2.0-amd.1", "WarningKind") == "", "Patched remixbridge skipped safely");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    static void Pump(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        do
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new DispatcherOperationCallback(delegate(object f) { ((DispatcherFrame)f).Continue = false; return null; }), frame);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(15);
        } while (DateTime.UtcNow < end);
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace OptScalerNR.Launcher
{
    internal sealed class PresetBrowserCategory
    {
        internal string Key;
        internal string Label;
        internal int Count;
        internal bool IsCurrentGame;
        internal bool IsPinned;
        internal bool IsBottom;
        internal bool UseSparkle;
    }

    internal sealed class PresetBrowserFilterBar
    {
        internal Grid Root;
        internal ComboBox CategoryCombo;
        internal TextBox SearchBox;
        internal Button ClearButton;
        internal TextBlock Placeholder;
        internal Action Changed;
        bool _updating;
        string _selectedCategory = "all";

        internal string Query { get { return SearchBox == null ? "" : (SearchBox.Text ?? "").Trim(); } }
        internal string SelectedCategory { get { return _selectedCategory; } }

        internal void SetCategories(PresetBrowserCategory[] ordered, string activeKey, bool chinese)
        {
            _updating = true;
            try
            {
                _selectedCategory = string.IsNullOrEmpty(activeKey) ? "all" : activeKey;
                CategoryCombo.Items.Clear();
                int selectedIndex = 0;
                for (int i = 0; i < ordered.Length; i++)
                {
                    var cat = ordered[i];
                    var text = cat.Label + " (" + cat.Count.ToString(CultureInfo.CurrentCulture) + ")" + (cat.IsCurrentGame ? " ★" : "");
                    CategoryCombo.Items.Add(new ComboBoxItem { Content = text, Tag = cat.Key });
                    if (string.Equals(cat.Key, _selectedCategory, StringComparison.OrdinalIgnoreCase))
                        selectedIndex = i;
                }
                if (CategoryCombo.Items.Count > 0)
                {
                    CategoryCombo.SelectedIndex = selectedIndex;
                    _selectedCategory = (string)((ComboBoxItem)CategoryCombo.SelectedItem).Tag;
                }
            }
            finally { _updating = false; }
        }

        internal void NotifySelection(string key)
        {
            if (_updating) return;
            _selectedCategory = string.IsNullOrEmpty(key) ? "all" : key;
            if (Changed != null) Changed();
        }

        internal void NotifyTextChanged()
        {
            var hasText = SearchBox != null && !string.IsNullOrEmpty(SearchBox.Text);
            if (Placeholder != null) Placeholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
            if (ClearButton != null) ClearButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
            if (!_updating && Changed != null) Changed();
        }

        internal bool IsUpdating { get { return _updating; } }
    }

    internal static class PresetBrowserChrome
    {
        internal static PresetBrowserCategory[] OrderCategories(IEnumerable<PresetBrowserCategory> items)
        {
            if (items == null) return new PresetBrowserCategory[0];
            return items
                .Where(item => item != null && !string.IsNullOrEmpty(item.Key))
                .OrderBy(item => string.Equals(item.Key, "all", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(item => item.IsCurrentGame ? 0 : 1)
                .ThenBy(item => item.IsPinned ? 0 : 1)
                .ThenBy(item => item.IsBottom ? 1 : 0)
                .ThenBy(item => item.Label ?? "", StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        internal static bool MatchesQuery(string query, params string[] fields)
        {
            if (string.IsNullOrWhiteSpace(query)) return true;
            var tokens = query.Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) return true;
            foreach (var token in tokens)
            {
                bool matched = false;
                if (fields != null)
                {
                    for (int i = 0; i < fields.Length; i++)
                    {
                        var field = fields[i];
                        if (!string.IsNullOrEmpty(field) && field.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            matched = true;
                            break;
                        }
                    }
                }
                if (!matched) return false;
            }
            return true;
        }

        internal static PresetBrowserFilterBar CreateFilterBar(
            Func<string, Brush> brushLookup,
            string searchPlaceholder,
            string comboAccessibleName,
            string searchAccessibleName)
        {
            var bar = new PresetBrowserFilterBar();
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var combo = new ComboBox {
                Height = 30,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(combo, comboAccessibleName);
            combo.SelectionChanged += delegate
            {
                if (bar.IsUpdating) return;
                var item = combo.SelectedItem as ComboBoxItem;
                if (item != null) bar.NotifySelection(item.Tag as string);
            };
            Grid.SetColumn(combo, 0);
            grid.Children.Add(combo);

            var searchBorder = new Border {
                Height = 30,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Background = brushLookup("ThemeSurface"),
                BorderBrush = brushLookup("ThemeBorder"),
                Padding = new Thickness(8, 0, 4, 0)
            };
            var searchGrid = new Grid();
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var placeholder = new TextBlock {
                Text = searchPlaceholder,
                FontSize = 12,
                Foreground = brushLookup("ThemeMuted"),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(placeholder, 0);
            searchGrid.Children.Add(placeholder);

            var box = new TextBox {
                FontSize = 12,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = brushLookup("ThemeInk"),
                CaretBrush = brushLookup("ThemeInk"),
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0)
            };
            AutomationProperties.SetName(box, searchAccessibleName);
            Grid.SetColumn(box, 0);
            searchGrid.Children.Add(box);

            var clear = new Button {
                Content = "×",
                Width = 22,
                Height = 22,
                Padding = new Thickness(0),
                FontSize = 13,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = brushLookup("ThemeMuted"),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            clear.Click += delegate { box.Text = ""; box.Focus(); };
            Grid.SetColumn(clear, 1);
            searchGrid.Children.Add(clear);

            box.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                // Prevent pressing Enter in the search box from activating the dialog's IsDefault button
                // (e.g. "Apply to game"). IME commit uses Key.ImeProcessed and remains unaffected.
                if (e.Key == Key.Enter)
                    e.Handled = true;
            };
            box.TextChanged += delegate { bar.NotifyTextChanged(); };
            searchBorder.Child = searchGrid;
            Grid.SetColumn(searchBorder, 2);
            grid.Children.Add(searchBorder);

            bar.Root = grid;
            bar.CategoryCombo = combo;
            bar.SearchBox = box;
            bar.ClearButton = clear;
            bar.Placeholder = placeholder;
            return bar;
        }

        internal static void RenderQuickPills(
            WrapPanel host,
            PresetBrowserCategory[] ordered,
            string activeKey,
            int maxNonPinnedGames,
            Func<PresetBrowserCategory, bool, object> labelFactory,
            Func<bool, Brush> bgFactory,
            Func<bool, Brush> fgFactory,
            Func<bool, Brush> borderFactory,
            Action<string> onSelect)
        {
            host.Children.Clear();
            var shown = new List<PresetBrowserCategory>();
            var addedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int nonPinnedCount = 0;
            for (int i = 0; i < ordered.Length; i++)
            {
                var cat = ordered[i];
                bool alwaysShow = string.Equals(cat.Key, "all", StringComparison.OrdinalIgnoreCase) ||
                                  cat.IsCurrentGame || cat.IsPinned ||
                                  string.Equals(cat.Key, activeKey, StringComparison.OrdinalIgnoreCase);
                if (alwaysShow || nonPinnedCount < maxNonPinnedGames)
                {
                    if (addedKeys.Add(cat.Key))
                    {
                        shown.Add(cat);
                        if (!string.Equals(cat.Key, "all", StringComparison.OrdinalIgnoreCase) &&
                            !cat.IsCurrentGame && !cat.IsPinned)
                            nonPinnedCount++;
                    }
                }
            }
            foreach (var cat in shown)
            {
                var captured = cat;
                bool isActive = string.Equals(activeKey, captured.Key, StringComparison.OrdinalIgnoreCase);
                var btn = new Button {
                    Tag = captured.Key,
                    Content = labelFactory(captured, isActive),
                    Height = 28,
                    Padding = new Thickness(10, 0, 10, 0),
                    Margin = new Thickness(0, 0, 6, 6),
                    FontSize = 12,
                    FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                    Background = bgFactory(isActive),
                    Foreground = fgFactory(isActive),
                    BorderBrush = borderFactory(isActive),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand
                };
                btn.Click += delegate { if (onSelect != null) onSelect(captured.Key); };
                host.Children.Add(btn);
            }
        }
    }
}

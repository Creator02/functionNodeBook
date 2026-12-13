using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Text.RegularExpressions;
using FileManagerTool.Services;

namespace FileManagerTool.Views
{
    public sealed class FindReplaceWindow : Window
    {
        private readonly Func<DocumentView[]> _documents;
        private readonly Func<DocumentView> _activeDocument;
        private readonly Action<DocumentView> _activateDocument;
        private readonly TextBox _find = new TextBox();
        private readonly TextBox _replace = new TextBox();
        private readonly CheckBox _matchCase = new CheckBox { Content = "区分大小写" };
        private readonly CheckBox _wholeWord = new CheckBox { Content = "全词匹配" };
        private readonly CheckBox _reverse = new CheckBox { Content = "向前查找", ToolTip = "从光标位置向文件开头查找。" };
        private readonly CheckBox _wrap = new CheckBox { Content = "循环查找", IsChecked = true };
        private readonly CheckBox _newline = new CheckBox { Content = "允许“.”匹配换行", ToolTip = "仅用于正则表达式模式；勾选后，“.”也可以匹配换行符。" };
        private readonly ComboBox _mode = new ComboBox { Width = 180, ItemsSource = new[] { "普通", @"扩展（\n、\r、\t、\xHH）", "正则表达式" }, SelectedIndex = 0 };
        private readonly ComboBox _scope = new ComboBox { Width = 155, ItemsSource = new[] { "当前文件", "所有打开文件" }, SelectedIndex = 0 };
        private readonly TabControl _tabs = new TabControl();
        private readonly StackPanel _replacementRow;
        private readonly StackPanel _findActions = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly StackPanel _replaceActions = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly ListBox _results = new ListBox { DisplayMemberPath = "Label" };
        private readonly TextBlock _status = new TextBlock { Text = "输入内容后查找。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        private readonly Grid _workspace;
        private SearchResult _last;
        private string _lastQuery;
        private bool _busy, _closed;

        private sealed class SearchSnapshot
        {
            public DocumentView Document;
            public string Text;
            public List<TextSearchMatch> Matches;
        }

        private sealed class SearchResult
        {
            public SearchSnapshot Snapshot;
            public TextSearchMatch Match;
            public string Label => Snapshot.Document.File.Name + "  (" + Match.Line + ", " + Match.Column + ")  " + Match.Preview;
        }

        public FindReplaceWindow(Window owner, Func<DocumentView[]> documents, Func<DocumentView> activeDocument, Action<DocumentView> activateDocument)
        {
            Owner = owner;
            _documents = documents;
            _activeDocument = activeDocument;
            _activateDocument = activateDocument;
            Title = "查找与替换";
            Width = 850; Height = 570; MinWidth = 800; MinHeight = 480;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(244, 246, 250));
            Foreground = new SolidColorBrush(Color.FromRgb(32, 36, 43));
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            System.Windows.Automation.AutomationProperties.SetName(_find, "查找内容");
            System.Windows.Automation.AutomationProperties.SetName(_replace, "替换为");
            System.Windows.Automation.AutomationProperties.SetName(_results, "查找结果");
            _workspace = new Grid { Margin = new Thickness(18) };
            for (int i = 0; i < 7; i++) _workspace.RowDefinitions.Add(new RowDefinition { Height = i == 5 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Content = _workspace;
            _tabs.Items.Add(new TabItem { Header = "查找", Padding = new Thickness(16, 6, 16, 6) });
            _tabs.Items.Add(new TabItem { Header = "替换", Padding = new Thickness(16, 6, 16, 6) });
            _tabs.SelectedIndex = 0;
            AddRow(_tabs, 0);
            var fields = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            fields.Children.Add(InputRow("查找内容", _find));
            _replacementRow = InputRow("替换为", _replace);
            fields.Children.Add(_replacementRow);
            AddRow(fields, 1);
            var options = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var flags = new WrapPanel();
            foreach (var option in new[] { _matchCase, _wholeWord, _reverse, _wrap, _newline })
            {
                option.Margin = new Thickness(0, 4, 18, 4);
                flags.Children.Add(option);
            }
            options.Children.Add(flags);
            var searchSettings = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            searchSettings.Children.Add(new TextBlock { Text = "查找模式：", VerticalAlignment = VerticalAlignment.Center });
            searchSettings.Children.Add(_mode);
            searchSettings.Children.Add(new TextBlock { Text = "  查找范围：", VerticalAlignment = VerticalAlignment.Center });
            searchSettings.Children.Add(_scope);
            options.Children.Add(searchSettings);
            _replace.ToolTip = "留空可删除匹配内容。正则模式支持 $1、${名称} 等捕获组引用。";
            AddRow(options, 2);
            var actions = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
            AddButton(_findActions, "查找下一个", () => FindNextAsync());
            AddButton(_findActions, "计数", () => FindAllAsync(_scope.SelectedIndex == 1, true));
            AddButton(_findActions, "在当前文件中查找", () => FindAllAsync(false));
            AddButton(_findActions, "查找所有打开文件", () => FindAllAsync(true));
            AddButton(_replaceActions, "查找下一个", () => FindNextAsync());
            AddButton(_replaceActions, "替换", ReplaceOneAsync);
            AddButton(_replaceActions, "全部替换（当前文件）", () => ReplaceAllAsync(false));
            AddButton(_replaceActions, "替换所有打开文件", () => ReplaceAllAsync(true));
            actions.Children.Add(_findActions);
            actions.Children.Add(_replaceActions);
            AddRow(actions, 3);
            AddRow(new TextBlock
            {
                Text = "范围为已打开的文本（Markdown / TXT / JSON / XML，含未保存内容）。双击结果定位；替换可撤销。",
                Foreground = Brushes.SlateGray, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap
            }, 4);
            AddRow(_results, 5);
            AddRow(_status, 6);
            _tabs.SelectionChanged += (sender, args) => { if (args.Source == _tabs) UpdateTab(); };
            _mode.SelectionChanged += (sender, args) => { _newline.IsEnabled = _mode.SelectedIndex == 2; };
            _newline.IsEnabled = false;
            _results.MouseDoubleClick += (sender, args) => { if (_results.SelectedItem is SearchResult result) Navigate(result); };
            _results.KeyDown += (sender, args) => { if (args.Key == Key.Enter && _results.SelectedItem is SearchResult result) { Navigate(result); args.Handled = true; } };
            PreviewKeyDown += async (sender, args) =>
            {
                if (args.Key == Key.Escape) { Close(); args.Handled = true; }
                else if ((args.Key == Key.F || args.Key == Key.H) && Keyboard.Modifiers == ModifierKeys.Control) { FocusQuery(false, args.Key == Key.H); args.Handled = true; }
                else if (args.Key == Key.Enter && !_results.IsKeyboardFocusWithin) { args.Handled = true; await ExecuteAsync(FindNextAsync); }
            };
            Closed += (sender, args) => _closed = true;
            UpdateTab();
        }

        private void AddRow(UIElement element, int row) { Grid.SetRow(element, row); _workspace.Children.Add(element); }

        private static StackPanel InputRow(string label, TextBox input)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(new TextBlock { Text = label, Width = 80, VerticalAlignment = VerticalAlignment.Center });
            input.Width = 650;
            row.Children.Add(input);
            return row;
        }

        private void AddButton(Panel panel, string label, Func<Task> action)
        {
            var button = new Button { Content = label };
            button.Click += async (sender, args) => await ExecuteAsync(action);
            panel.Children.Add(button);
        }

        private async Task ExecuteAsync(Func<Task> action)
        {
            if (_busy) return;
            _busy = true;
            _workspace.IsEnabled = false;
            _status.Text = "正在处理…";
            try { await action(); }
            catch (RegexMatchTimeoutException) { _status.Text = "正则表达式执行超时，请简化表达式后重试。内容未替换。"; }
            catch (Exception exception) { _status.Text = exception.Message; }
            finally { _busy = false; _workspace.IsEnabled = true; }
        }

        private void UpdateTab()
        {
            bool replace = _tabs.SelectedIndex == 1;
            _replacementRow.Visibility = _replaceActions.Visibility = replace ? Visibility.Visible : Visibility.Collapsed;
            _findActions.Visibility = replace ? Visibility.Collapsed : Visibility.Visible;
        }

        public void FocusQuery(bool seedSelection = true, bool replace = false)
        {
            _tabs.SelectedIndex = replace ? 1 : 0;
            string selection = _activeDocument()?.SelectedSearchText;
            if (seedSelection && !string.IsNullOrEmpty(selection) && selection.Length <= 1000 && !selection.Contains("\n") && !selection.Contains("\r"))
            {
                _find.Text = selection;
                _mode.SelectedIndex = 0;
            }
            Activate();
            _find.Focus();
            _find.SelectAll();
        }

        private async Task<List<SearchSnapshot>> SearchAsync(bool all, bool replacing = false)
        {
            var active = _activeDocument();
            var documents = all ? _documents().Where(document => document.CanSearchText).ToArray() :
                active?.CanSearchText == true ? new[] { active } : new DocumentView[0];
            if (documents.Length == 0) throw new InvalidOperationException("请先打开可编辑的文本文件（Markdown / TXT / JSON / XML）。");
            var snapshots = documents.Select(document => new SearchSnapshot { Document = document, Text = document.SearchText }).ToList();
            var options = new TextSearchOptions
            {
                Pattern = _find.Text, MatchCase = _matchCase.IsChecked == true, WholeWord = _wholeWord.IsChecked == true,
                Mode = (TextSearchMode)_mode.SelectedIndex, MatchNewline = _mode.SelectedIndex == 2 && _newline.IsChecked == true
            };
            string replacement = replacing ? _replace.Text : null;
            await Task.Run(() => { foreach (var snapshot in snapshots) snapshot.Matches = TextSearchService.FindAll(snapshot.Text, options, replacement); });
            if (_closed) return null;
            if (snapshots.Any(snapshot => !IsCurrent(snapshot))) throw new InvalidOperationException("文件内容或打开状态已变化，请重新查找。未执行替换。");
            return snapshots;
        }

        private bool IsCurrent(SearchSnapshot snapshot) => _documents().Contains(snapshot.Document) && snapshot.Document.CanSearchText && snapshot.Document.SearchText == snapshot.Text;

        private string QueryKey => _find.Text + "\0" + _mode.SelectedIndex + ":" + _matchCase.IsChecked + ":" + _wholeWord.IsChecked + ":" + _newline.IsChecked;

        private bool Navigate(SearchResult result)
        {
            if (!IsCurrent(result.Snapshot)) { _status.Text = "该结果已过期或文件已关闭，请重新查找。"; return false; }
            _activateDocument(result.Snapshot.Document);
            result.Snapshot.Document.SelectSearchMatch(result.Match);
            _last = result;
            _lastQuery = QueryKey;
            return true;
        }

        private async Task FindAllAsync(bool all, bool countOnly = false)
        {
            var snapshots = await SearchAsync(all);
            if (snapshots == null) return;
            int count = snapshots.Sum(snapshot => snapshot.Matches.Count);
            _results.ItemsSource = countOnly ? null : snapshots.SelectMany(snapshot => snapshot.Matches.Select(match => new SearchResult { Snapshot = snapshot, Match = match })).Take(2000).ToArray();
            _status.Text = "在 " + snapshots.Count + " 个文件中找到 " + count + " 处匹配。" + (!countOnly && count > 2000 ? "结果列表显示前 2000 处，请缩小范围查看其余结果。" : "");
        }

        private async Task FindNextAsync()
        {
            var active = _activeDocument();
            bool reverse = _reverse.IsChecked == true, wrap = _wrap.IsChecked == true;
            var snapshots = await SearchAsync(_scope.SelectedIndex == 1);
            if (snapshots == null) return;
            int activeIndex = snapshots.FindIndex(snapshot => snapshot.Document == active);
            if (activeIndex < 0) activeIndex = reverse ? snapshots.Count - 1 : 0;
            var current = snapshots[activeIndex];
            int start = reverse ? current.Document.SearchSelectionStart : current.Document.SearchSelectionStart + current.Document.SearchSelectionLength;
            bool skipEmpty = _last != null && _lastQuery == QueryKey && _last.Snapshot.Document == current.Document &&
                _last.Snapshot.Text == current.Text && _last.Match.Length == 0 && _last.Match.Offset == start;
            var location = TextSearchService.FindNext(snapshots.Select(snapshot => snapshot.Matches).ToArray(), activeIndex, start, reverse, wrap, skipEmpty);
            if (location == null) { _status.Text = "未找到匹配项，或已到达查找范围边界。"; return; }
            var target = snapshots[location.DocumentIndex];
            var match = location.Match;
            Navigate(new SearchResult { Snapshot = target, Match = match });
            _status.Text = target.Document.File.Name + " · 第 " + match.Line + " 行，第 " + match.Column + " 列";
        }

        private async Task ReplaceOneAsync()
        {
            var snapshots = await SearchAsync(false, true);
            if (snapshots == null) return;
            var snapshot = snapshots[0];
            var document = snapshot.Document;
            var match = snapshot.Matches.FirstOrDefault(item => item.Offset == document.SearchSelectionStart && item.Length == document.SearchSelectionLength &&
                (item.Length > 0 || _last?.Snapshot.Document == document && _lastQuery == QueryKey && _last.Match.Offset == item.Offset && _last.Snapshot.Text == snapshot.Text));
            if (match == null) { await FindNextAsync(); return; }
            document.ReplaceSearchMatches(snapshot.Text, new[] { match });
            int end = match.Offset + match.Replacement.Length;
            document.SelectSearchMatch(new TextSearchMatch { Offset = _reverse.IsChecked == true ? match.Offset : end, Length = 0, Line = match.Line, Column = match.Column });
            _results.ItemsSource = null;
            _last = match.Length == 0 ? new SearchResult { Snapshot = new SearchSnapshot { Document = document, Text = document.SearchText }, Match = new TextSearchMatch { Offset = _reverse.IsChecked == true ? match.Offset : end, Length = 0 } } : null;
            _lastQuery = QueryKey;
            // Searching again is a separate user action, so replacement feedback stays visible.
            _status.Text = "已替换 1 处。点击“查找下一个”继续；Ctrl+S 保存文件。";
        }

        private async Task ReplaceAllAsync(bool all)
        {
            var snapshots = await SearchAsync(all, true);
            if (snapshots == null) return;
            // All patterns and replacement groups are validated before any editor is changed.
            foreach (var snapshot in snapshots)
                if (snapshot.Matches.Count > 0) snapshot.Document.ReplaceSearchMatches(snapshot.Text, snapshot.Matches);
            _results.ItemsSource = null;
            _last = null;
            _status.Text = "已在 " + snapshots.Count(snapshot => snapshot.Matches.Count > 0) + " 个文件中替换 " + snapshots.Sum(snapshot => snapshot.Matches.Count) + " 处。可在各文件中 Ctrl+Z 撤销；Ctrl+S 保存。";
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FileManagerTool.Models;
using FileManagerTool.Services;
using FileManagerTool.ViewModels;
using FileManagerTool.Views;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace FileManagerTool
{
    public partial class MainWindow : Window
    {
        private readonly AppPaths _paths;
        private readonly LibraryRepository _repository;
        private readonly DraftStore _draftStore;
        private readonly NavigationService _navigation;
        private readonly MainWindowViewModel _viewModel = new MainWindowViewModel();
        private readonly ObservableCollection<DocumentView> _documents = new ObservableCollection<DocumentView>();
        private readonly List<PinnedImageWindow> _pinnedImages = new List<PinnedImageWindow>();
        private readonly FileWatchService _watchers = new FileWatchService();
        private readonly DispatcherTimer _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private List<GroupNode> _groups = new List<GroupNode>();
        private GroupNode _selectedGroup;
        private NavigationNode _selectedNode;
        private HotkeyService _hotkey;
        private AppPreferences _preferences;
        private FindReplaceWindow _findReplace;
        private bool _loadingTree, _capturing, _closed;
        private bool _closingInProgress, _exitApproved;
        private bool _deletingFiles;
        private readonly HashSet<DocumentView> _closingDocuments = new HashSet<DocumentView>();
        private int _refreshVersion;
        private DocumentView ActiveDocument => DocumentTabs.SelectedItem as DocumentView;
        private FileItem FileForAction(object sender)
        {
            return (sender as MenuItem)?.Parent is ContextMenu ? _selectedNode?.File : ActiveDocument?.File ?? _selectedNode?.File;
        }

        public MainWindow(AppPaths paths, LibraryRepository repository)
        {
            _paths = paths; _repository = repository; _navigation = new NavigationService(repository);
            _draftStore = new DraftStore(paths);
            InitializeComponent(); DataContext = _viewModel; DocumentTabs.ItemsSource = _documents;
            _preferences = AppPreferences.Load(repository); ApplyAppearance();
            _refreshTimer.Tick += async (sender, args) => { _refreshTimer.Stop(); await RefreshFilesAsync(); };
            _watchers.Renamed += (oldPath, newPath) =>
            {
                try { _repository.TrackRename(oldPath, newPath); }
                catch (Exception exception) { App.Log(exception.ToString()); }
            };
            _watchers.Changed += () => Dispatcher.BeginInvoke(new Action(ScheduleRefresh));
            SourceInitialized += (sender, args) =>
            {
                _hotkey = new HotkeyService(this, AppPreferences.ParseShortcut(_preferences.Shortcuts["Capture"]));
                _hotkey.Pressed += () => Dispatcher.BeginInvoke(new Action(async () => await CaptureAsync()));
            };
            Loaded += OnLoaded; Closing += OnClosing;
            Closed += (sender, args) => { _closed = true; foreach (var pin in _pinnedImages.ToArray()) pin.Close(); _refreshVersion++; _refreshTimer.Stop(); _hotkey?.Dispose(); _watchers.Dispose(); foreach (var document in _documents) document.Dispose(); };
        }

        private async void OnLoaded(object sender, RoutedEventArgs args)
        {
            _repository.HideLegacyRoot();
            _groups = _repository.GetGroups();
            _selectedGroup = _groups.FirstOrDefault(group => group.Id == _repository.GetSetting("lastGroup")) ?? _groups.FirstOrDefault();
            await Task.Run(() => _repository.RecoverNearbyFiles());
            await RefreshFilesAsync();
            try
            {
                var drafts = await _draftStore.LoadAllAsync();
                var files = _repository.GetFiles();
                foreach (var draft in drafts)
                {
                    if (_closed || _closingInProgress) return;
                    var file = files.FirstOrDefault(item => item.Id == draft.DocumentId) ??
                        files.FirstOrDefault(item => string.Equals(item.Path, draft.Original.Path, StringComparison.OrdinalIgnoreCase)) ??
                        new FileItem { Id = draft.DocumentId, Path = draft.Original.Path };
                    await OpenDocumentAsync(file, draft);
                }
                if (drafts.Count > 0) _viewModel.Status = "已恢复 " + drafts.Count + " 份草稿；Ctrl+S 保存原文件，关闭时继续保留草稿。";
            }
            catch (Exception exception) { App.Log(exception.ToString()); MessageBox.Show(this, "草稿恢复未完成，已保留草稿数据库。\n" + exception.Message, "草稿恢复"); }
            if (_closed || _closingInProgress) return;
            if (!_hotkey.Registered) MessageBox.Show(this, _preferences.Shortcuts["Capture"] + " 已被其他程序占用，可通过首选项修改，或通过“文件 → 截图”使用。", "截图快捷键");
        }

        private async void OnClosing(object sender, CancelEventArgs args)
        {
            if (_deletingFiles) { args.Cancel = true; _viewModel.Status = "正在处理删除任务，请完成后再退出。"; return; }
            if (_exitApproved) return;
            args.Cancel = true;
            if (_closingInProgress) return;
            _closingInProgress = true;
            _findReplace?.Close();
            IsEnabled = false;
            try
            {
                foreach (var document in _documents.ToArray()) await document.PreserveDraftAsync();
                _exitApproved = true;
            }
            catch (Exception exception)
            {
                App.Log(exception.ToString());
                MessageBox.Show("草稿未能完整留存，已取消退出。请 Ctrl+S 保存或另存为后重试。\n" + exception.Message, "退出未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally { IsEnabled = true; _closingInProgress = false; }
            // Finish the original Closing event before requesting the approved close.
            if (_exitApproved) _ = Dispatcher.BeginInvoke(new Action(Close));
        }

        private static IEnumerable<NavigationNode> Flatten(IEnumerable<NavigationNode> roots)
        {
            foreach (var node in roots)
            {
                yield return node;
                foreach (var child in Flatten(node.Children)) yield return child;
            }
        }

        private async Task RefreshFilesAsync(string openFileId = null)
        {
            if (_closed) return;
            int version = ++_refreshVersion;
            string query = SearchBox.Text.Trim();
            string scope = GlobalSearch.IsChecked == true ? null : _selectedGroup?.Id;
            var groupSnapshot = _repository.GetGroups();
            var roots = await Task.Run(() =>
            {
                foreach (var group in groupSnapshot.Where(group => !string.IsNullOrEmpty(group.SourcePath)))
                {
                    try { _navigation.SynchronizeDirectory(group.Id, group.SourcePath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return _navigation.Build(query, scope);
            });
            if (_closed || version != _refreshVersion) return;
            var previous = Flatten(_viewModel.Roots).Where(node => !node.IsPlaceholder).GroupBy(node => node.Key).ToDictionary(group => group.Key, group => group.First().IsExpanded);
            string selectedKey = openFileId == null ? _selectedNode?.Key : Flatten(roots).FirstOrDefault(node => node.File?.Id == openFileId)?.Key;
            var selectedKeys = openFileId == null ? GroupTree.SelectedNodes.Select(node => node.Key).ToArray() : selectedKey == null ? new string[0] : new[] { selectedKey };
            string selectionAnchor = openFileId == null ? GroupTree.SelectionAnchor : selectedKey;
            _loadingTree = true;
            _groups = groupSnapshot;
            _selectedGroup = _groups.FirstOrDefault(group => group.Id == _selectedGroup?.Id) ?? _groups.FirstOrDefault();
            _viewModel.Roots.Clear();
            _selectedNode = null;
            foreach (var node in Flatten(roots))
            {
                bool expanded;
                if (previous.TryGetValue(node.Key, out expanded)) node.IsExpanded = expanded;
            }
            foreach (var root in roots) _viewModel.Roots.Add(root);
            GroupTree.RestoreSelection(selectedKeys, selectionAnchor, selectedKey);
            _selectedNode = GroupTree.PrimaryNode;
            if (_selectedNode != null) _selectedGroup = _groups.FirstOrDefault(group => group.Id == _selectedNode.GroupId);
            _loadingTree = false;
            var files = _repository.GetFiles();
            _watchers.Reset(files, groupSnapshot);
            foreach (var document in _documents)
            {
                var file = files.FirstOrDefault(item => item.Id == document.File.Id);
                if (file != null) document.UpdateFile(file);
            }
            _viewModel.Status = files.Count + " 项文件与目录 · " + files.Count(file => !file.Exists) + " 项不可用 · 截图 " + _preferences.Shortcuts["Capture"];
            if (GroupTree.SelectedNodes.Count > 1) _viewModel.Status += " · 已选择 " + GroupTree.SelectedNodes.Count + " 项";
            if (openFileId != null)
            {
                var file = files.FirstOrDefault(item => item.Id == openFileId);
                if (file != null) await OpenDocumentAsync(file);
            }
        }

        private async void OnGroupSelected(object sender, NavigationSelectionChangedEventArgs args)
        {
            if (_loadingTree) return;
            var node = args.Primary;
            if (node == null || node.IsPlaceholder) { _selectedNode = null; _selectedGroup = null; return; }
            _selectedNode = node;
            _selectedGroup = _groups.FirstOrDefault(group => group.Id == node.GroupId);
            _repository.SetSetting("lastGroup", _selectedGroup?.Id);
            _viewModel.Status = GroupTree.SelectedNodes.Count > 1 ? "已选择 " + GroupTree.SelectedNodes.Count + " 项" : node.ToolTip ?? node.Name;
            if (args.OpenRequested && node.File != null && !node.File.IsDirectory) await OpenDocumentAsync(node.File);
        }

        private async void OnNodeExpanded(object sender, RoutedEventArgs args)
        {
            var item = args.OriginalSource as TreeViewItem;
            var node = item?.DataContext as NavigationNode;
            if (node?.NeedsDirectoryLoad != true) return;
            node.NeedsDirectoryLoad = false;
            try
            {
                var children = await Task.Run(() => _navigation.LoadDirectory(node));
                if (_closed) return;
                node.Children.Clear(); foreach (var child in children) node.Children.Add(child);
                _watchers.Reset(_repository.GetFiles(), _groups);
            }
            catch (Exception exception) { node.NeedsDirectoryLoad = true; _viewModel.Status = "目录加载未完成：" + exception.Message; }
        }

        private async Task OpenDocumentAsync(FileItem file, NoteDraft draft = null)
        {
            if (_closed || _closingInProgress) return;
            var document = _documents.FirstOrDefault(item => item.File.Id == file.Id || string.Equals(item.File.Path, file.Path, StringComparison.OrdinalIgnoreCase));
            if (document != null) { DocumentTabs.SelectedItem = document; return; }
            if (draft == null && NoteFileService.CanEdit(file.Path)) draft = await _draftStore.FindAsync(file.Id, file.Path);
            if (_closed || _closingInProgress) return;
            document = _documents.FirstOrDefault(item => item.File.Id == file.Id || string.Equals(item.File.Path, file.Path, StringComparison.OrdinalIgnoreCase));
            if (document != null) { DocumentTabs.SelectedItem = document; return; }
            document = new DocumentView(file, _draftStore);
            document.Saved += saved => { RelinkDocument(saved, saved.File.Path); _viewModel.Status = "已保存：" + saved.File.Path; ScheduleRefresh(); };
            _documents.Add(document); DocumentTabs.SelectedItem = document;
            UpdateWorkspace(); await document.LoadAsync(draft: draft);
        }

        private void RelinkDocument(DocumentView document, string path)
        {
            if (_repository.GetFiles().Any(file => file.Id == document.File.Id)) _repository.Relink(document.File.Id, path);
        }

        private void UpdateWorkspace()
        {
            DocumentTabs.Visibility = _documents.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            EmptyWorkspace.Visibility = _documents.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void CloseDocument(DocumentView document)
        {
            if (document != null) await CloseDocumentsAsync(new[] { document });
        }

        private async Task CloseDocumentsAsync(IEnumerable<DocumentView> documents)
        {
            var targets = documents.Where(document => document != null && _documents.Contains(document)).Distinct().ToArray();
            if (_closingInProgress || targets.Length == 0) return;
            if (targets.Any(document => _closingDocuments.Contains(document))) { _viewModel.Status = "文件正在处理中，请稍后重试。"; return; }
            var active = ActiveDocument;
            int activeIndex = _documents.IndexOf(active);
            foreach (var document in targets) { _closingDocuments.Add(document); document.IsEnabled = false; }
            try
            {
                foreach (var document in targets) await document.PreserveDraftAsync();
                foreach (var document in targets) { _documents.Remove(document); document.Dispose(); }
                if (active != null && _documents.Contains(active)) DocumentTabs.SelectedItem = active;
                else if (_documents.Count > 0) DocumentTabs.SelectedIndex = Math.Max(0, Math.Min(activeIndex, _documents.Count - 1));
                UpdateWorkspace();
                _viewModel.Status = "已关闭 " + targets.Length + " 个标签；未保存内容已留存草稿。";
            }
            catch (Exception exception) { if (!_closed) MessageBox.Show(this, "草稿留存失败，未关闭标签页。\n" + exception.Message, "关闭未完成"); }
            finally { foreach (var document in targets) { document.IsEnabled = true; _closingDocuments.Remove(document); } }
        }
        private void OnCloseTab(object sender, RoutedEventArgs args) { CloseDocument(((Button)sender).Tag as DocumentView); args.Handled = true; }
        private void OnCloseCurrentTab(object sender, RoutedEventArgs args) { CloseDocument(ActiveDocument); }
        private void OnSaveDocument(object sender, RoutedEventArgs args) { if (!_deletingFiles) ActiveDocument?.Save(); }
        private void OnSaveAsDocument(object sender, RoutedEventArgs args)
        {
            SaveAsDocument(ActiveDocument);
        }
        private void SaveAsDocument(DocumentView document)
        {
            if (_deletingFiles || document == null || document.File.IsDirectory || !_documents.Contains(document)) return;
            var dialog = new SaveFileDialog { Title = "另存为", FileName = document.File.Name, InitialDirectory = Path.GetDirectoryName(document.File.Path), OverwritePrompt = true,
                Filter = NoteFileService.CanEdit(document.File.Path) ? "Markdown 文件|*.md|Markdown 文件|*.markdown|文本文件|*.txt|JSON 文件|*.json|XML 文件|*.xml" : "原文件类型|*" + Path.GetExtension(document.File.Path),
                FilterIndex = Math.Max(1, Array.IndexOf(new[] { ".md", ".markdown", ".txt", ".json", ".xml" }, Path.GetExtension(document.File.Path).ToLowerInvariant()) + 1) };
            if (dialog.ShowDialog(this) != true) return;
            string destination = Path.GetFullPath(dialog.FileName);
            if (_repository.GetFiles().Any(file => file.Id != document.File.Id && string.Equals(file.Path, destination, StringComparison.OrdinalIgnoreCase)))
            { MessageBox.Show(this, "目标文件已在资料库中引用，请选择其他路径，避免合并或覆盖已有引用。", "另存为"); return; }
            if (_documents.Any(other => other != document && string.Equals(other.File.Path, destination, StringComparison.OrdinalIgnoreCase)))
            { MessageBox.Show(this, "目标文件已在其他标签页打开，请选择其他路径。", "另存为"); return; }
            // State and cache are removed on uninstall and must never hold user-owned exports.
            ValidateScreenshotFolder(Path.GetDirectoryName(destination));
            document.SaveAs(destination, path => RelinkDocument(document, path));
        }

        private void OnTabOverflowChanged(object sender, RoutedEventArgs args)
        {
            var panel = args.OriginalSource as OverflowTabPanel;
            var button = DocumentTabs.Template.FindName("HiddenTabsButton", DocumentTabs) as Button;
            if (panel == null || button == null) return;
            button.Visibility = panel.HiddenTabs.Count > 0 ? Visibility.Visible : Visibility.Hidden;
            button.ToolTip = "展开隐藏的标签页（" + panel.HiddenTabs.Count + "）";
        }

        private void OnHiddenTabs(object sender, RoutedEventArgs args)
        {
            var panel = DocumentTabs.Template.FindName("HeaderPanel", DocumentTabs) as OverflowTabPanel;
            if (panel == null || panel.HiddenTabs.Count == 0) return;
            var menu = new ContextMenu { PlacementTarget = (Button)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MaxHeight = SystemParameters.WorkArea.Height * 0.7 };
            foreach (var tab in panel.HiddenTabs)
            {
                var document = tab.Content as DocumentView;
                if (document == null) continue;
                var item = new MenuItem { Header = new TextBlock { Text = document.DocumentTitle }, ToolTip = document.File.Path, Tag = document };
                item.Click += (source, eventArgs) => { if (_documents.Contains(document)) DocumentTabs.SelectedItem = document; };
                item.ContextMenu = BuildTabMenu(document);
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        private void OnTabRightClick(object sender, MouseButtonEventArgs args)
        {
            var tab = sender as TabItem;
            var document = tab?.Content as DocumentView;
            if (document == null) return;
            DocumentTabs.SelectedItem = document;
            var menu = BuildTabMenu(document);
            menu.PlacementTarget = tab;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.IsOpen = true;
            args.Handled = true;
        }

        private ContextMenu BuildTabMenu(DocumentView document)
        {
            var menu = new ContextMenu();
            AddTabAction(menu.Items, "关闭当前文件", async () => await CloseDocumentsAsync(new[] { document }));
            var multiple = new MenuItem { Header = "关闭多个标签" };
            foreach (var entry in new[]
            {
                new { Label = "全部关闭", Scope = TabCloseScope.All }, new { Label = "关闭其他", Scope = TabCloseScope.Others },
                new { Label = "关闭左边", Scope = TabCloseScope.Left }, new { Label = "关闭右边", Scope = TabCloseScope.Right }
            })
            {
                var scope = entry.Scope;
                AddTabAction(multiple.Items, entry.Label, async () => await CloseDocumentsAsync(TabLayoutService.CloseTargets(_documents, document, scope)));
            }
            menu.Items.Add(multiple);
            menu.Items.Add(new Separator());
            AddTabAction(menu.Items, "当前文件另存为…", () => { SaveAsDocument(document); return Task.CompletedTask; });
            AddTabAction(menu.Items, "打开所在文件夹", () =>
            {
                string folder = document.File.IsDirectory ? document.File.Path : Path.GetDirectoryName(document.File.Path);
                if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("所在文件夹已不存在。");
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true });
                return Task.CompletedTask;
            });
            AddTabAction(menu.Items, "重新载入", async () => await ReloadDocumentAsync(document));
            return menu;
        }

        private void AddTabAction(ItemCollection items, string label, Func<Task> action)
        {
            var item = new MenuItem { Header = label };
            item.Click += async (sender, args) =>
            {
                try { await action(); }
                catch (Exception exception) { if (!_closed) _viewModel.Status = label + "未完成：" + exception.Message; }
            };
            items.Add(item);
        }

        private async Task ReloadDocumentAsync(DocumentView document)
        {
            if (_closingInProgress || !_documents.Contains(document) || !_closingDocuments.Add(document)) return;
            document.IsEnabled = false;
            try
            {
                var backup = await document.ReloadAsync();
                if (_closed || !_documents.Contains(document)) return;
                if (backup != null) await OpenDocumentAsync(new FileItem { Id = backup.DocumentId, Path = backup.Original.Path }, backup);
                DocumentTabs.SelectedItem = document;
                _viewModel.Status = backup == null ? "已重新载入：" + document.File.Path : "已重新载入；旧修改保留在“重载前草稿”标签页，可另存为。";
            }
            finally { document.IsEnabled = true; _closingDocuments.Remove(document); }
        }
        private void OnDocumentTabSelected(object sender, SelectionChangedEventArgs args)
        {
            if (args.OriginalSource != DocumentTabs || ActiveDocument == null) return;
            _selectedNode = Flatten(_viewModel.Roots).FirstOrDefault(node => node.File?.Id == ActiveDocument.File.Id);
            if (_selectedNode != null)
            {
                _selectedGroup = _groups.FirstOrDefault(group => group.Id == _selectedNode.GroupId);
                GroupTree.ActivateNode(_selectedNode);
            }
            _viewModel.Status = ActiveDocument.File.Path;
        }
        private void OnExit(object sender, RoutedEventArgs args) { Close(); }
        private void OnWindowKeyDown(object sender, KeyEventArgs args)
        {
            if (_deletingFiles) { args.Handled = true; return; }
            Key key = args.Key == Key.System ? args.SystemKey : args.Key;
            if (Keyboard.Modifiers == ModifierKeys.Control && (key == Key.F || key == Key.H))
            {
                ShowFindReplace(key == Key.H); args.Handled = true; return;
            }
            if (_preferences.Matches("Save", key, Keyboard.Modifiers)) { ActiveDocument?.Save(); args.Handled = true; }
            else if (_preferences.Matches("SaveAs", key, Keyboard.Modifiers)) { OnSaveAsDocument(sender, args); args.Handled = true; }
            else if (_preferences.Matches("Close", key, Keyboard.Modifiers)) { CloseDocument(ActiveDocument); args.Handled = true; }
            else if (_preferences.Matches("New", key, Keyboard.Modifiers)) { OnNewText(sender, args); args.Handled = true; }
            else if (_preferences.Matches("Refresh", key, Keyboard.Modifiers)) { OnRefresh(sender, args); args.Handled = true; }
        }
        private void OnFind(object sender, RoutedEventArgs args) { ShowFindReplace(false); }
        private void OnReplace(object sender, RoutedEventArgs args) { ShowFindReplace(true); }
        private void ShowFindReplace(bool replace)
        {
            if (_findReplace == null)
            {
                _findReplace = new FindReplaceWindow(this, () => _documents.ToArray(), () => ActiveDocument,
                    document => { if (_documents.Contains(document)) DocumentTabs.SelectedItem = document; });
                _findReplace.Closed += (sender, args) => _findReplace = null;
                _findReplace.Show();
            }
            _findReplace.FocusQuery(true, replace);
        }
        private void OnExpandGroups(object sender, RoutedEventArgs args) { foreach (var node in Flatten(_viewModel.Roots).Where(node => node.Group != null)) node.IsExpanded = true; }
        private void OnCollapseGroups(object sender, RoutedEventArgs args) { foreach (var node in Flatten(_viewModel.Roots)) node.IsExpanded = false; }
        private void ScheduleRefresh() { if (_closed) return; _refreshTimer.Stop(); _refreshTimer.Start(); }
        private void OnSearchChanged(object sender, RoutedEventArgs args) { if (IsLoaded) ScheduleRefresh(); }
        private bool RequireGroup() { if (_selectedGroup != null) return true; MessageBox.Show(this, "请先选择一个分组，或通过“文件”菜单新建分组。", "文件管理器"); return false; }
        private string PickFolder(string description) { using (var dialog = new Forms.FolderBrowserDialog { Description = description, ShowNewFolderButton = true }) return dialog.ShowDialog(new WindowHandle(this)) == Forms.DialogResult.OK ? dialog.SelectedPath : null; }

        private void OnAddRoot(object sender, RoutedEventArgs args) { AddGroup(false); }
        private void OnAddChild(object sender, RoutedEventArgs args) { if (RequireGroup()) AddGroup(true); }
        private async void AddGroup(bool child)
        {
            var dialog = new InputDialog(this, "新建分组", "分组名称"); if (dialog.ShowDialog() != true) return;
            string id = _repository.AddGroup(dialog.Value, child ? _selectedGroup.Id : null);
            _selectedGroup = _repository.GetGroups().First(group => group.Id == id); await RefreshFilesAsync();
        }
        private async void OnAddDirectoryGroup(object sender, RoutedEventArgs args)
        {
            string path = PickFolder("选择关联的磁盘目录"); if (path == null) return;
            string name = Path.GetFileName(path.TrimEnd('\\'));
            string id = _repository.AddGroup(string.IsNullOrEmpty(name) ? path : name, null, path);
            _selectedGroup = _repository.GetGroups().First(group => group.Id == id); await RefreshFilesAsync();
        }
        private async void OnDirectoryItemGroup(object sender, RoutedEventArgs args)
        {
            var file = FileForAction(sender); if (file == null || !file.IsDirectory || !file.Exists) return;
            string id = _repository.AddGroup(file.Name, _selectedGroup?.Id, file.Path);
            _selectedGroup = _repository.GetGroups().First(group => group.Id == id); await RefreshFilesAsync();
        }
        private async void OnRenameGroup(object sender, RoutedEventArgs args)
        {
            if (!RequireGroup()) return;
            var dialog = new InputDialog(this, "重命名分组", "分组名称", _selectedGroup.Name); if (dialog.ShowDialog() != true) return;
            _repository.RenameGroup(_selectedGroup.Id, dialog.Value); await RefreshFilesAsync();
        }
        private async void OnDeleteGroup(object sender, RoutedEventArgs args)
        {
            if (_deletingFiles) return;
            var selected = GroupTree.SelectedNodes.ToArray();
            if (selected.Length == 0 || selected.Any(node => node.Group == null))
            { MessageBox.Show(this, "请选择要移除的分组。文件和目录不能单独移除，只能随所属分组一起移除引用。", "移除分组及内容"); return; }
            var ids = selected.Select(node => node.Group.Id).Distinct().ToArray();
            if (MessageBox.Show(this, "移除选中的 " + ids.Length + " 个分组及其所有下级分组和文件引用？\n只清理分组、引用及不再使用的标签记录；磁盘文件、目录和 data 文件均不删除，已打开的编辑也会保留。", "移除分组及内容", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            GroupTree.IsEnabled = false;
            try { await Task.Run(() => _repository.DeleteGroups(ids)); await RefreshFilesAsync(); }
            finally { GroupTree.IsEnabled = true; }
        }
        private async void OnAddFiles(object sender, RoutedEventArgs args)
        {
            if (!RequireGroup()) return; var dialog = new OpenFileDialog { Multiselect = true, Title = "引用文件" };
            if (dialog.ShowDialog(this) == true) await AddPathsAsync(dialog.FileNames, false);
        }
        private async void OnImportFiles(object sender, RoutedEventArgs args)
        {
            if (!RequireGroup()) return; var dialog = new OpenFileDialog { Multiselect = true, Title = "导入文件副本" };
            if (dialog.ShowDialog(this) == true) await AddPathsAsync(dialog.FileNames, true);
        }
        private async void OnAddFolder(object sender, RoutedEventArgs args) { if (!RequireGroup()) return; string path = PickFolder("选择需要引用的目录"); if (path != null) await AddPathsAsync(new[] { path }, false); }
        private async Task AddPathsAsync(string[] paths, bool copy)
        {
            string groupId = _selectedGroup.Id; string directory = copy ? _paths.GroupDirectory(groupId) : null; string last = null;
            var errors = new List<string>();
            await Task.Run(() =>
            {
                foreach (string path in paths)
                {
                    string target = path; bool copied = false;
                    try { if (copy) { target = UniquePath(directory, Path.GetFileName(path)); File.Copy(path, target, false); copied = true; } last = _repository.AddPath(groupId, target, copy); }
                    catch (Exception exception) { if (copied) System.IO.File.Delete(target); errors.Add(Path.GetFileName(path) + " — " + exception.Message); }
                }
            });
            await RefreshFilesAsync(last); if (errors.Count > 0) MessageBox.Show(this, string.Join("\n", errors), "部分文件未能加入");
        }
        private static string UniquePath(string directory, string name)
        {
            string path = Path.Combine(directory, name);
            for (int suffix = 2; File.Exists(path) || Directory.Exists(path); suffix++) path = Path.Combine(directory, Path.GetFileNameWithoutExtension(name) + " (" + suffix + ")" + Path.GetExtension(name));
            return path;
        }
        private async void OnNewText(object sender, RoutedEventArgs args)
        {
            if (!RequireGroup()) return;
            var dialog = new InputDialog(this, "新建笔记", "文件名，例如 笔记.md", "笔记.md"); if (dialog.ShowDialog() != true) return;
            string name = dialog.Value.Trim();
            if (string.IsNullOrEmpty(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name == "." || name == "..") throw new ArgumentException("请输入有效文件名。");
            if (Path.GetExtension(name).Length == 0) name += ".md";
            if (!NoteFileService.CanEdit(name)) throw new ArgumentException("文本支持 .md、.markdown、.txt、.json 和 .xml 文件。");
            string path = UniquePath(_paths.GroupDirectory(_selectedGroup.Id), name);
            File.WriteAllText(path, "", new UTF8Encoding(false));
            string id; try { id = _repository.AddPath(_selectedGroup.Id, path, true); } catch { File.Delete(path); throw; }
            await RefreshFilesAsync(id);
        }
        private async void OnRefresh(object sender, RoutedEventArgs args) { await Task.Run(() => _repository.RecoverNearbyFiles()); await RefreshFilesAsync(); }
        private async void OnLogicalDelete(object sender, RoutedEventArgs args) { await DeleteSelectedFilesAsync(false); }
        private async void OnPhysicalDelete(object sender, RoutedEventArgs args) { await DeleteSelectedFilesAsync(true); }

        private async Task DeleteSelectedFilesAsync(bool physical)
        {
            if (_deletingFiles || _closingInProgress) return;
            var selected = GroupTree.SelectedNodes.ToArray();
            if (selected.Length == 0) return;
            if (physical && selected.Any(node => node.File == null && string.IsNullOrEmpty(node.Group?.SourcePath))) { _viewModel.Status = "虚拟分组没有对应磁盘目录，请使用逻辑删除或移除分组及内容。"; return; }
            _deletingFiles = true;
            GroupTree.IsEnabled = false;
            var locked = new List<DocumentView>();
            try
            {
                if (!physical)
                {
                    await Task.Run(() => _repository.DeleteReferences(selected));
                    await RefreshFilesAsync();
                    _viewModel.Status = "已逻辑删除 " + selected.Length + " 项引用/分组；磁盘文件、文件标签及已打开的编辑保留。可通过“引用文件/目录”重新加入。";
                    return;
                }
                var deletion = new FileDeletionService(_paths);
                var plan = await Task.Run(() => deletion.Plan(selected.Select(node => node.File ?? new FileItem { Path = node.Group.SourcePath, IsDirectory = true })));
                var affected = _documents.Where(document => plan.Any(target => FileDeletionService.Matches(document.File.Path, target))).ToArray();
                if (affected.Any(document => _closingDocuments.Contains(document))) throw new IOException("相关标签页正在处理中，请稍后重试。");
                if (new DeletionConfirmationDialog(this, plan).ShowDialog() != true) return;
                foreach (var document in affected) { _closingDocuments.Add(document); document.IsEnabled = false; locked.Add(document); }
                foreach (var document in affected) await document.PreserveDraftAsync();
                var result = await Task.Run(() => deletion.Delete(plan));
                try { await Task.Run(() => _repository.ForgetDeletedPaths(result.Deleted)); }
                catch (Exception exception) { throw new IOException("磁盘删除已执行，但引用清理失败。请刷新检查不可用项目；不能通过重试恢复已删除的文件。", exception); }
                await RefreshFilesAsync();
                _viewModel.Status = "已物理删除 " + result.Deleted.Count + " 项；已打开的未保存内容保留为草稿，可另存为。";
                if (result.Errors.Count > 0)
                {
                    _viewModel.Status += " · " + result.Errors.Count + " 项失败";
                    MessageBox.Show(this, "以下项目未完整删除，目录中可能已有部分内容被删除；失败项目的引用仍保留。\n\n" + string.Join("\n", result.Errors), "部分删除未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception exception) { if (!_closed) MessageBox.Show(this, exception.Message, physical ? "物理删除未完成" : "逻辑删除未完成", MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally
            {
                foreach (var document in locked) { document.IsEnabled = true; _closingDocuments.Remove(document); }
                GroupTree.IsEnabled = true; _deletingFiles = false;
            }
        }
        private void OnTreeMenuOpening(object sender, ContextMenuEventArgs args)
        {
            var selected = GroupTree.SelectedNodes;
            bool single = selected.Count == 1, oneGroup = selected.Select(node => node.GroupId).Distinct().Count() == 1;
            foreach (var item in GroupTree.ContextMenu.Items.OfType<MenuItem>())
            {
                string header = item.Header as string;
                item.IsEnabled = header == "新建顶层分组…" || selected.Count > 0;
                if (selected.Count == 0) continue;
                if (header == "重命名分组…") item.IsEnabled = single && _selectedNode?.Group != null;
                if (header == "移除分组及内容…") item.IsEnabled = selected.All(node => node.Group != null);
                if (header == "逻辑删除（仅移除引用）…") item.IsEnabled = selected.All(node => node.File != null || node.Group != null);
                if (header == "物理删除（删除磁盘文件）…") item.IsEnabled = selected.All(node => node.File != null || !string.IsNullOrEmpty(node.Group?.SourcePath));
                if (header == "外部打开" || header == "定位" || header == "重新关联…") item.IsEnabled = single && _selectedNode?.File != null;
                if (header == "将目录建为分组") item.IsEnabled = single && _selectedNode?.File?.IsDirectory == true;
                if (header == "新建笔记…" || header == "新建子分组…" || header == "引用文件…") item.IsEnabled = oneGroup;
            }
        }
        private NavigationNode[] GetTagTargets()
        {
            var targets = GroupTree.SelectedNodes.Where(node => node.Group != null || node.File != null)
                .GroupBy(node => node.Group != null ? "group:" + node.Group.Id : "file:" + node.File.Id).Select(group => group.First()).ToArray();
            if (targets.Length == 0) MessageBox.Show(this, "请先选择文件、目录或分组。", "标签");
            return targets;
        }
        private string[] TagsFor(NavigationNode[] targets) => targets.SelectMany(node => _repository.GetTags(node.Group?.Id ?? node.File.Id, node.Group != null)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase).ToArray();
        private async void OnViewTags(object sender, RoutedEventArgs args)
        {
            var targets = GetTagTargets(); if (targets.Length == 0) return;
            var tags = await Task.Run(() => TagsFor(targets));
            MessageBox.Show(this, tags.Length == 0 ? "尚未添加标签。" : string.Join("\n", tags), (targets.Length == 1 ? targets[0].Name : "选中 " + targets.Length + " 项的合并标签") + " · 标签");
        }
        private async void OnAddTags(object sender, RoutedEventArgs args)
        {
            var targets = GetTagTargets(); if (targets.Length == 0) return;
            var dialog = new InputDialog(this, "添加标签", "为" + (targets.Length == 1 ? "“" + targets[0].Name + "”" : "选中的 " + targets.Length + " 项") + "添加标签，多个标签用逗号分隔。"); if (dialog.ShowDialog() != true) return;
            string value = dialog.Value;
            await Task.Run(() => { foreach (var node in targets) _repository.AddTags(node.Group?.Id ?? node.File.Id, value, node.Group != null); });
            await RefreshFilesAsync();
        }
        private async void OnDeleteTags(object sender, RoutedEventArgs args)
        {
            var targets = GetTagTargets(); if (targets.Length == 0) return; var tags = await Task.Run(() => TagsFor(targets));
            if (tags.Length == 0) { MessageBox.Show(this, "尚未添加标签。", "删除标签"); return; }
            var dialog = new TagSelectionDialog(this, targets.Length == 1 ? targets[0].Name : "选中的 " + targets.Length + " 项", tags); if (dialog.ShowDialog() != true) return;
            var selectedTags = dialog.SelectedTags.ToArray();
            await Task.Run(() => { foreach (var node in targets) _repository.RemoveTags(node.Group?.Id ?? node.File.Id, selectedTags, node.Group != null); });
            await RefreshFilesAsync();
        }
        private async void OnRelink(object sender, RoutedEventArgs args)
        {
            var file = FileForAction(sender); if (file == null) return; string path;
            if (file.IsDirectory) path = PickFolder("选择目录的新位置");
            else { var dialog = new OpenFileDialog { Title = "选择“" + file.Name + "”的新位置" }; path = dialog.ShowDialog(this) == true ? dialog.FileName : null; }
            if (path == null) return; _repository.Relink(file.Id, path); await RefreshFilesAsync();
        }
        private void OnExternalOpen(object sender, RoutedEventArgs args) { var file = FileForAction(sender); if (file != null) Process.Start(new ProcessStartInfo(file.Path) { UseShellExecute = true }); }
        private void OnLocate(object sender, RoutedEventArgs args) { var file = FileForAction(sender); if (file != null) Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + file.Path + "\"") { UseShellExecute = true }); }
        private void OnDragOver(object sender, DragEventArgs args) { args.Effects = args.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None; args.Handled = true; }
        private async void OnDrop(object sender, DragEventArgs args) { if (args.Data.GetDataPresent(DataFormats.FileDrop) && RequireGroup()) await AddPathsAsync((string[])args.Data.GetData(DataFormats.FileDrop), false); }

        private async void OnCapture(object sender, RoutedEventArgs args) { await CaptureAsync(); }
        private async Task CaptureAsync()
        {
            if (_capturing || _closed || _closingInProgress || _deletingFiles) return;
            var note = IsActive && ActiveDocument?.HasNoteFocus == true ? ActiveDocument : null;
            int offset = note?.NoteInsertionOffset ?? 0;
            _capturing = true;
            try
            {
                CaptureWindow capture;
                bool completed;
                try
                {
                    Hide();
                    await Task.Delay(180);
                    if (_closed) return;
                    capture = new CaptureWindow(note != null);
                    completed = capture.ShowDialog() == true;
                }
                finally { if (!_closed) { Show(); Activate(); } }
                if (!completed || _closed) return;
                if (capture.PinRequested)
                {
                    var pin = new PinnedImageWindow(capture.Result, capture.SelectionOrigin);
                    _pinnedImages.Add(pin);
                    pin.Closed += (sender, args) => _pinnedImages.Remove(pin);
                    pin.Show();
                }
                _viewModel.Status = capture.PinRequested ? "截图已钉在桌面，可拖动，点击 × 关闭" : "截图已复制到剪贴板";
                if (capture.SaveToNote && note != null)
                {
                    string folder = _repository.GetSetting("screenshotDirectory");
                    if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(Path.GetDirectoryName(note.File.Path), "截图");
                    ValidateScreenshotFolder(folder);
                    string path = ScreenCaptureService.SaveImage(capture.Result, folder);
                    note.InsertScreenshot(path, offset);
                    _viewModel.Status += " · 图片已保存并插入原笔记，Ctrl+S 保存笔记：" + path;
                }
            }
            catch (Exception exception)
            {
                App.Log(exception.ToString());
                MessageBox.Show(this, exception.Message, "截图操作未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally { _capturing = false; }
        }
        private void ApplyAppearance()
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_preferences.Background));
            Application.Current.Resources["WorkspaceBackground"] = brush; Background = brush;
            Color color = brush.Color;
            Application.Current.Resources["WorkspaceForeground"] = new SolidColorBrush(0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B < 140 ? Colors.WhiteSmoke : Color.FromRgb(32, 36, 43));
            MenuItem[] menus = { NewNoteMenu, SaveMenu, SaveAsMenu, CloseTabMenu, RefreshMenu, CaptureMenu };
            for (int i = 0; i < menus.Length; i++) menus[i].InputGestureText = _preferences.Shortcuts[AppPreferences.Actions[i]];
        }
        private void OnPreferences(object sender, RoutedEventArgs args)
        {
            _hotkey.Suspend();
            try
            {
                new PreferencesDialog(this, _preferences, value =>
                {
                    if (value.ScreenshotDirectory != null) ValidateScreenshotFolder(value.ScreenshotDirectory);
                    bool registered = _hotkey.TryUpdate(AppPreferences.ParseShortcut(value.Shortcuts["Capture"]));
                    _hotkey.Suspend();
                    if (!registered) throw new ArgumentException("截图快捷键被其他应用占用，请更换按键。原设置保持不变。");
                    value.Save(_repository);
                    _preferences = value; ApplyAppearance(); ScheduleRefresh(); return true;
                }).ShowDialog();
            }
            finally
            {
                if (!_closed && !_hotkey.TryUpdate(AppPreferences.ParseShortcut(_preferences.Shortcuts["Capture"])))
                {
                    _hotkey.Suspend();
                    MessageBox.Show(this, "截图快捷键当前被其他应用占用，可重新设置，或通过“文件 → 截图”使用。", "截图快捷键");
                }
            }
        }
        private void ValidateScreenshotFolder(string folder)
        {
            string fullPath = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
            foreach (string reserved in new[] { _paths.State, _paths.Cache }) if (fullPath.StartsWith(reserved.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("请选择用户文件目录或 data 目录，state 和 cache 会在卸载时清除。");
        }
        private sealed class WindowHandle : Forms.IWin32Window
        {
            public IntPtr Handle { get; }
            public WindowHandle(Window window) { Handle = new System.Windows.Interop.WindowInteropHelper(window).Handle; }
        }
    }
}

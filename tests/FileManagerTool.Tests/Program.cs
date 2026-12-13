using System;
using System.Data.SQLite;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FileManagerTool.Services;
using FileManagerTool.Models;
using FileManagerTool.Views;

internal static class Program
{
    private static int _passed;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL " + name);
        Console.WriteLine("PASS " + name); _passed++;
    }

    [STAThread]
    private static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "FileManagerTool-Tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            string systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string privateCompiler = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Environment.Is64BitProcess ? "x64" : "x86", "D3DCompiler_47.dll");
            var compilerLog = new System.Collections.Generic.List<string>();
            Check(NativeStartupCheck.CheckCompiler(Path.Combine(root, "missing-system-compiler.dll"), privateCompiler, compilerLog.Add) == null &&
                compilerLog.Count == 2 && compilerLog[1].Contains(privateCompiler),
                "NativeStartup_MissingSystemCompiler_LoadsPrivateRedistributable");
            compilerLog.Clear();
            Check(NativeStartupCheck.CheckCompiler(Path.Combine(systemDirectory, "kernel32.dll"), privateCompiler, compilerLog.Add) == null &&
                compilerLog.Count == 2 && compilerLog[0].Contains("127"),
                "NativeStartup_SystemMissingCompileExport_UsesPrivateRedistributable");
            string wrongArchitectureCompiler = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Environment.Is64BitProcess ? "x86" : "x64", "D3DCompiler_47.dll");
            Check(NativeStartupCheck.Probe(wrongArchitectureCompiler, "D3DCompile") == 193,
                "NativeStartup_WrongArchitectureCompiler_ReportsBadImage");
            Check(NativeStartupCheck.CheckCompiler(Path.Combine(root, "missing-system.dll"), Path.Combine(root, "missing-private.dll"), compilerLog.Add) != null,
                "NativeStartup_BothCompilersMissing_BlocksBeforeWpf");
            Check(NativeStartupCheck.Probe(Path.Combine(systemDirectory, "kernel32.dll"), "GetTickCount") == 0,
                "NativeStartup_ValidModuleAndExport_LoadsSuccessfully");
            Check(NativeStartupCheck.Probe(Path.Combine(root, "missing-native.dll"), "MissingExport") == 126,
                "NativeStartup_MissingModule_ReportsWindows126");
            Check(NativeStartupCheck.Probe(Path.Combine(systemDirectory, "kernel32.dll"), "FileManagerToolMissingExport") == 127,
                "NativeStartup_MissingExport_ReportsWindows127");
            var nativeLog = new System.Collections.Generic.List<string>();
            Check(NativeStartupCheck.Check(nativeLog.Add) == null && nativeLog.Count >= 2 && nativeLog.Last().Contains("WindowsCodecs.dll"),
                "NativeStartup_WpfDependenciesAvailable_RecordsBothModules");
            string nativeError = NativeStartupCheck.DescribeFailure("D3DCompiler_47.dll", "C:\\Windows\\System32\\D3DCompiler_47.dll", 126, new Version(6, 1));
            Check(nativeError.Contains("完整新版安装包") && nativeError.Contains("126") && nativeError.Contains("System32"),
                "NativeStartup_Win7MissingCompiler_IdentifiesPrivateComponentRepair");
            Check(!NativeStartupCheck.DescribeFailure("D3DCompiler_47.dll", "test", 193, new Version(10, 0)).Contains("KB4019990"),
                "NativeStartup_Win10BadCompiler_DoesNotSuggestWin7Patch");
            Check(!NativeStartupCheck.DescribeFailure("WindowsCodecs.dll", "test", 126, new Version(6, 1)).Contains("KB4019990"),
                "NativeStartup_MissingCodec_DoesNotSuggestCompilerPatch");
            var paths = new AppPaths(Path.Combine(root, "application")); paths.Initialize();
            var repository = new LibraryRepository(paths);
            string original = Path.Combine(root, "原始文档.txt"); File.WriteAllText(original, "你好，世界");
            string parent = repository.AddGroup("资料");
            string child = repository.AddGroup("资料", parent);
            Check(repository.GetGroups().Count == 2, "AddGroup_DuplicateNames_UsesDistinctIds");
            string file = repository.AddPath(parent, original);
            Check(repository.AddPath(parent, original) == file && repository.GetFiles(parent).Count == 1, "AddPath_Retry_DeduplicatesMembership");
            repository.AddPath(child, original);
            repository.SetTags(file, "工作, 项目，工作;SQL%_标签; O'Reilly");
            Check(repository.GetFiles(null, "SQL%_").Count == 1, "Search_LiteralWildcardCharacters_MatchesTag");
            Check(repository.GetFiles(null, "O'Reilly").Count == 1, "Search_Quote_UsesParameters");
            Check(repository.GetFiles(null, "原始文档").Count == 1, "Search_ChineseName_FindsReference");
            repository.AddTags(file, "追加标签,工作,追加标签");
            Check(repository.GetTags(file).Contains("项目") && repository.GetTags(file).Count(tag => tag == "追加标签") == 1, "AddTags_ExistingTags_PreservesAndDeduplicates");
            repository.RemoveTags(file, new[] { "追加标签", "o'reilly" });
            Check(!repository.GetTags(file).Contains("追加标签") && !repository.GetTags(file).Contains("O'Reilly") && repository.GetTags(file).Contains("工作"), "RemoveTags_SelectedTags_PreservesOthersAndIgnoresCase");
            using (var oldConnection = new SQLiteConnection(new SQLiteConnectionStringBuilder { DataSource = paths.Database, Pooling = false }.ToString()))
            {
                oldConnection.Open();
                using (var command = oldConnection.CreateCommand()) { command.CommandText = "DROP TABLE GroupTags; PRAGMA user_version=1;"; command.ExecuteNonQuery(); }
            }
            repository = new LibraryRepository(paths);
            Check(repository.GetTags(file).Contains("工作") && repository.GetFiles(parent).Count == 1, "Repository_UpgradeFromVersionOne_PreservesFilesAndTags");
            repository.AddTags(parent, "分组标签,分组标签", true);
            Check(repository.GetTags(parent, true).SequenceEqual(new[] { "分组标签" }) && !repository.GetTags(file).Contains("分组标签"), "AddTags_Group_KeepsGroupAndFileTagsIndependent");
            Check(repository.GetFiles(null, "分组标签").Single().Id == file, "Search_GroupTag_FindsGroupedFiles");
            repository.RemoveTags(parent, new[] { "分组标签" }, true);
            Check(repository.GetTags(parent, true).Count == 0 && repository.GetTags(file).Contains("工作"), "RemoveTags_Group_PreservesFileTags");
            repository.AddTags(parent, "持久分组标签", true);
            repository.RenameGroup(parent, "新资料");
            Check(repository.GetFiles(child).Single().Path == original && File.Exists(original), "RenameGroup_ReferencedFile_PreservesPath");
            string renamed = Path.Combine(root, "重命名.txt"); File.Move(original, renamed);
            repository.TrackRename(original, renamed);
            Check(repository.GetFiles(parent).Single().Path == renamed && repository.GetFiles(child).Single().Tags.Contains("工作"), "TrackRename_SameFile_PreservesAllMembershipsAndTags");
            string editorTemporary = Path.Combine(root, "editor-save.tmp"); File.WriteAllText(editorTemporary, "edited content");
            File.Replace(editorTemporary, renamed, null);
            string afterSaveRename = Path.Combine(root, "保存后改名.txt"); File.Move(renamed, afterSaveRename);
            repository.TrackRename(renamed, afterSaveRename);
            Check(repository.GetFiles(parent).Single().Path == afterSaveRename && repository.GetFiles(parent).Single().Tags.Contains("工作"), "TrackRename_AfterAtomicSave_PreservesAssociationAndTags");
            renamed = afterSaveRename;
            string offlineRename = Path.Combine(root, "离线改名.txt"); File.Move(renamed, offlineRename);
            Check(repository.RecoverNearbyFiles() == 1 && repository.GetFiles(parent).Single().Path == offlineRename, "RecoverNearbyFiles_MissedRename_RelocatesByIdentity");
            string folder = Path.Combine(root, "目录"); Directory.CreateDirectory(folder);
            string subfile = Path.Combine(folder, "nested.txt"); File.WriteAllText(subfile, "nested");
            string nestedId = repository.AddPath(child, subfile);
            string newFolder = Path.Combine(root, "目录新名称"); Directory.Move(folder, newFolder);
            repository.TrackRename(folder, newFolder);
            Check(repository.GetFiles(child).Single(item => item.Id == nestedId).Path == Path.Combine(newFolder, "nested.txt"), "TrackRename_Directory_UpdatesDescendantReferences");
            string removableGroup = repository.AddGroup("临时引用组"); repository.AddPath(removableGroup, offlineRename);
            repository.DeleteGroup(removableGroup);
            Check(repository.GetFiles(parent).Any(item => item.Id == file) && repository.GetFiles(child).Any(item => item.Id == file) && File.Exists(offlineRename), "DeleteGroup_SharedFile_PreservesOtherGroupsAndOriginal");
            Check(repository.GetFiles(child).Single(item => item.Id == file).Tags.Contains("工作"), "DeleteGroup_SharedFile_PreservesTagsForRemainingReferences");
            Check(typeof(LibraryRepository).GetMethod("DeleteReferences") != null, "Library_LogicalDeletion_IsAvailableForIndividualReferences");
            string managed = Path.Combine(paths.GroupDirectory(child), "笔记.md"); File.WriteAllText(managed, "# 标题\n内容");
            repository.AddPath(child, managed, true);
            var reopened = new LibraryRepository(paths);
            Check(reopened.GetFiles(child).Count == 3, "Repository_Reopen_PersistsSQLiteState");
            Check(reopened.GetTags(parent, true).Contains("持久分组标签"), "Repository_Reopen_PersistsGroupTags");
            File.Delete(offlineRename);
            Check(!repository.GetFiles(child).Single(item => item.Id == file).Exists, "GetFiles_MissingFile_PreservesUnavailableRecord");
            string replacement = Path.Combine(root, "重新关联.txt"); File.WriteAllText(replacement, "replacement");
            repository.Relink(file, replacement);
            Check(repository.GetFiles(child).Single(item => item.Id == file).Tags.Contains("工作"), "Relink_ExplicitReplacement_PreservesTags");
            Check(PreviewService.LoadAsync(managed).Result.Kind == "markdown", "Preview_Markdown_LoadsContent");
            Check(PreviewService.LoadAsync(replacement).Result.Text == "replacement", "Preview_Text_LoadsContent");
            string smallImage = Path.Combine(root, "small.png");
            var imageEncoder = new PngBitmapEncoder();
            imageEncoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(10, 10, 96, 96, PixelFormats.Bgra32, null, new byte[400], 40)));
            using (var imageStream = File.Create(smallImage)) imageEncoder.Save(imageStream);
            Check(PreviewService.LoadAsync(smallImage).Result.Image.PixelWidth == 10, "Preview_SmallImage_PreservesPixelDimensions");
            string gbText = Path.Combine(root, "gbk.txt"); File.WriteAllText(gbText, "中文编码", Encoding.GetEncoding(936));
            Check(PreviewService.LoadAsync(gbText).Result.Text == "中文编码", "Preview_Gbk_DecodesChinese");
            string docx = Path.Combine(root, "sample.docx");
            using (var archive = ZipFile.Open(docx, ZipArchiveMode.Create)) AddXml(archive, "word/document.xml", "<w:document xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:body><w:p><w:r><w:t>文档内容</w:t></w:r></w:p><w:tbl><w:tr><w:tc><w:p><w:r><w:t>表格内容</w:t></w:r></w:p></w:tc></w:tr></w:tbl></w:body></w:document>");
            Check(PreviewService.LoadAsync(docx).Result.Paragraphs.Count == 2, "Preview_Docx_ReadsParagraphsAndTables");
            string xlsx = Path.Combine(root, "sample.xlsx");
            using (var archive = ZipFile.Open(xlsx, ZipArchiveMode.Create))
            {
                AddXml(archive, "xl/workbook.xml", "<workbook xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><sheets><sheet name='销售' r:id='rId1'/><sheet name='明细' r:id='rId2'/></sheets></workbook>");
                AddXml(archive, "xl/_rels/workbook.xml.rels", "<Relationships><Relationship Id='rId1' Target='worksheets/sheet1.xml'/><Relationship Id='rId2' Target='/xl/worksheets/sheet2.xml'/></Relationships>");
                AddXml(archive, "xl/sharedStrings.xml", "<sst xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><si><t>产品</t></si></sst>");
                AddXml(archive, "xl/worksheets/sheet1.xml", "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData><row r='1'><c r='A1' t='s'><v>0</v></c><c r='C1'><f>1+2</f><v>3</v></c></row></sheetData></worksheet>");
                AddXml(archive, "xl/worksheets/sheet2.xml", "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData><row r='1'><c r='A1' t='inlineStr'><is><t>第二张表</t></is></c></row></sheetData></worksheet>");
            }
            var excel = PreviewService.LoadAsync(xlsx).Result;
            Check(excel.Sheets.Count == 2 && (string)excel.Table.Rows[0]["A"] == "产品" && (string)excel.Table.Rows[0]["C"] == "3", "Preview_Xlsx_ReadsSharedStringsSparseColumnsAndFormulaCache");
            Check((string)PreviewService.LoadAsync(xlsx, 1).Result.Table.Rows[0]["A"] == "第二张表", "Preview_Xlsx_SwitchSheet_ResolvesAbsoluteRelationship");
            RunNoteChecks(root);
            repository.AddPath(child, newFolder);
            var fileTree = NavigationService.BuildFiles(child, repository.GetFiles(child));
            Check(fileTree.Single(node => node.File.Path == newFolder).Children.Any(node => node.File.Id == nestedId) && !fileTree.Any(node => node.File.Id == nestedId), "Navigation_TrackedDescendant_AppearsUnderDirectoryOnce");
            var navigation = new NavigationService(repository);
            var searchTree = navigation.Build("nested.txt", child);
            var childGroup = searchTree.Single().Children.Single(node => node.Group?.Id == child);
            Check(childGroup.Children.Single(node => node.File?.Path == newFolder).Children.Single().File.Id == nestedId, "Navigation_Search_PreservesGroupAndDirectoryAncestors");
            string deeper = Path.Combine(newFolder, "第二层"); Directory.CreateDirectory(deeper);
            File.WriteAllText(Path.Combine(deeper, "层级笔记.md"), "# 深层笔记");
            var directoryNode = fileTree.Single(node => node.File.Path == newFolder);
            var expandedChildren = navigation.LoadDirectory(directoryNode);
            var deeperNode = expandedChildren.Single(node => node.File.Path == deeper);
            Check(navigation.LoadDirectory(deeperNode).Single().File.Name == "层级笔记.md", "Navigation_ExpandPhysicalDirectories_LoadsMultipleLevels");
            var driveTree = NavigationService.BuildFiles(child, new[] { new FileItem { Id = "drive", Path = Path.GetPathRoot(root), IsDirectory = true }, new FileItem { Id = "drive-file", Path = replacement } });
            Check(driveTree.Count == 1 && driveTree.Single().Children.Single().File.Id == "drive-file", "Navigation_DriveRoot_PreservesDescendantHierarchy");
            repository.DeleteGroup(parent);
            Check(repository.GetGroups().Count == 0 && repository.GetFiles().Count == 0 && File.Exists(managed) && File.Exists(replacement) && Directory.Exists(newFolder), "DeleteGroup_Recursive_PreservesManagedAndExternalFiles");
            Check(repository.GetTags(parent, true).Count == 0, "DeleteGroup_CascadesGroupTags");
            RunPreferencesAndRootChecks(root, repository);
            RunScreenshotChecks(root);
            RunOcrChecks(root);
            RunFindReplaceChecks(root);
            RunDraftAndFormattingChecks(root);
            RunPreferenceCaptureChecks(root);
            RunTabAndReloadChecks(root);
            RunNavigationSelectionChecks(root);
            RunDeletionChecks(root);
            RunMarkdownImageChecks(root);
            Console.WriteLine("Passed " + _passed + " behavioral checks.");
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
        finally
        {
            string absoluteRoot = Path.GetFullPath(root);
            string tempPrefix = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + "\\FileManagerTool-Tests-";
            if (absoluteRoot.StartsWith(tempPrefix, StringComparison.OrdinalIgnoreCase) && Directory.Exists(absoluteRoot)) Directory.Delete(absoluteRoot, true);
        }
    }

    private static void RunNoteChecks(string root)
    {
        string path = Path.Combine(root, "editable.md");
        File.WriteAllText(path, "# 原笔记", new UTF8Encoding(false));
        var note = NoteFileService.Load(path);
        NoteFileService.Save(note, "# 已修改\n\n**粗体内容**");
        Check(File.ReadAllText(path) == "# 已修改\n\n**粗体内容**" && note.Text == File.ReadAllText(path), "Note_Save_UpdatesFileAndSnapshot");
        Check(!File.ReadAllBytes(path).Take(3).SequenceEqual(new byte[] { 0xef, 0xbb, 0xbf }), "Note_Save_Utf8WithoutBom_PreservesEncoding");
        NoteFileService.Save(note, "第二次保存");
        Check(File.ReadAllText(path) == "第二次保存" && !Directory.GetFiles(root).Any(file => file.StartsWith(path + ".", StringComparison.OrdinalIgnoreCase)), "Note_RepeatedSave_CleansTemporaryAndBackupFiles");
        File.WriteAllText(path, "外部修改");
        bool conflict = false;
        try { NoteFileService.Save(note, "编辑器中的修改"); } catch (IOException) { conflict = true; }
        Check(conflict && File.ReadAllText(path) == "外部修改", "Note_ExternalModification_RejectsOverwrite");
        File.WriteAllText(path, "带 BOM", new UTF8Encoding(true));
        note = NoteFileService.Load(path); NoteFileService.Save(note, "保留 BOM");
        Check(File.ReadAllBytes(path).Take(3).SequenceEqual(new byte[] { 0xef, 0xbb, 0xbf }), "Note_Save_Utf8Bom_PreservesPreamble");
        File.WriteAllText(path, "中文编码", Encoding.GetEncoding(936));
        note = NoteFileService.Load(path); NoteFileService.Save(note, "中文修改");
        Check(Encoding.GetEncoding(54936).GetString(File.ReadAllBytes(path)) == "中文修改", "Note_Save_ChineseLegacyEncoding_PreservesText");
        File.WriteAllText(path, "宽字符", new UnicodeEncoding(true, true));
        note = NoteFileService.Load(path); NoteFileService.Save(note, "宽字符修改");
        Check(File.ReadAllText(path) == "宽字符修改" && File.ReadAllBytes(path).Take(2).SequenceEqual(new byte[] { 0xfe, 0xff }), "Note_Save_Utf16BigEndian_PreservesEncoding");
        File.Delete(path); conflict = false;
        try { NoteFileService.Save(note, "不应重建"); } catch (IOException) { conflict = true; }
        Check(conflict && !File.Exists(path), "Note_MissingFile_SaveDoesNotRecreateUnexpectedly");
        File.WriteAllText(path, "# 原文件\r\n", new UTF8Encoding(true));
        note = NoteFileService.Load(path);
        string export = Path.Combine(root, "另存为.md");
        var exported = NoteFileService.SaveAs(note, "# 未保存的新内容\r\n", export);
        Check(File.ReadAllText(path) == "# 原文件\r\n" && exported.Path == export && exported.Text == "# 未保存的新内容\r\n", "SaveAs_NewPath_PreservesOriginalAndExportsUnsavedContent");
        Check(File.ReadAllBytes(export).Take(3).SequenceEqual(new byte[] { 0xef, 0xbb, 0xbf }), "SaveAs_NewPath_PreservesEncodingAndBom");
        NoteFileService.Save(exported, "更新导出文件");
        Check(File.ReadAllText(export) == "更新导出文件" && File.ReadAllText(path) == "# 原文件\r\n", "SaveAs_SubsequentSave_UpdatesDestinationOnly");
        var overwritten = NoteFileService.SaveAs(note, "覆盖目标内容", export);
        Check(overwritten.Text == "覆盖目标内容" && File.ReadAllText(export) == "覆盖目标内容", "SaveAs_ExistingDestination_ReplacesTarget");
        bool invalidExtension = false;
        try { NoteFileService.SaveAs(note, "内容", Path.Combine(root, "invalid.exe")); } catch (ArgumentException) { invalidExtension = true; }
        Check(invalidExtension && !File.Exists(Path.Combine(root, "invalid.exe")), "SaveAs_InvalidExtension_DoesNotWriteFile");
        RunLiveMarkdownChecks(root);
    }

    private static void RunPreferencesAndRootChecks(string root, LibraryRepository repository)
    {
        var preferences = new AppPreferences { Background = "#243040" };
        preferences.Shortcuts["Save"] = "Ctrl+Alt+W";
        preferences.Save(repository);
        var loaded = AppPreferences.Load(repository);
        Check(loaded.Background == "#243040" && loaded.Matches("Save", System.Windows.Input.Key.W, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt), "Preferences_Reopen_PreservesColorAndShortcut");
        bool duplicate = false;
        preferences.Shortcuts["Capture"] = preferences.Shortcuts["SaveAs"];
        try { preferences.Validate(); } catch (ArgumentException) { duplicate = true; }
        Check(duplicate, "Preferences_DuplicateShortcut_RejectsConflict");
        bool reserved = false;
        try { AppPreferences.ParseShortcut("Ctrl+C"); } catch (ArgumentException) { reserved = true; }
        Check(reserved, "Preferences_EditingShortcut_PreservesCopyCommand");
        repository.HideLegacyRoot();
        Check(repository.GetGroups().Count == 0 && new NavigationService(repository).Build("", null).Count == 0, "Navigation_EmptyLibrary_DoesNotCreateDefaultRoot");
        string first = repository.AddGroup("工作"), second = repository.AddGroup("学习");
        var roots = new NavigationService(repository).Build("", null);
        Check(roots.Count == 2 && roots.All(node => node.Group.ParentId == null), "Navigation_CustomGroups_CreatesIndependentRoots");
        string path = Path.Combine(root, "关联来源.md"); File.WriteAllText(path, "来源");
        string id = repository.AddPath(first, path); repository.AddPath(second, path); repository.AddTags(id, "保留标签");
        string target = Path.Combine(root, "关联目标.md");
        NoteFileService.SaveAs(NoteFileService.Load(path), "目标", target); repository.Relink(id, target);
        Check(repository.GetFiles(first).Single().Path == target && repository.GetFiles(second).Single().Path == target && repository.GetTags(id).Contains("保留标签") && File.ReadAllText(path) == "来源", "SaveAs_Relink_PreservesMembershipsTagsAndOriginal");
        var migrationPaths = new AppPaths(Path.Combine(root, "legacy")); migrationPaths.Initialize();
        var legacy = new LibraryRepository(migrationPaths);
        string oldRoot = legacy.AddGroup("我的文件"); string child = legacy.AddGroup("自定义顶层", oldRoot); string fileId = legacy.AddPath(oldRoot, path);
        legacy.AddTags(fileId, "旧标签"); legacy.HideLegacyRoot();
        roots = new NavigationService(legacy).Build("", null);
        Check(roots.Count == 2 && roots.Any(node => node.Group?.Id == child) && roots.Any(node => node.File?.Id == fileId) && legacy.GetTags(fileId).Contains("旧标签"), "Navigation_LegacyRoot_FlattensWithoutLosingFilesOrTags");
        legacy.AddGroup("我的文件"); legacy.HideLegacyRoot();
        Check(new NavigationService(legacy).Build("", null).Any(node => node.Group?.Name == "我的文件"), "Navigation_Migration_RunsOnceAndAllowsCustomName");
    }

    private static void RunLiveMarkdownChecks(string root)
    {
        string headings = "# 标题一\r\n## 标题二\r\n### 标题三\r\n#### 标题四\r\n##### 标题五\r\n###### 标题六\r\n";
        var layout = MarkdownLiveLayout.Parse(headings);
        Check(layout.Styles.Where(style => style.Kind == "heading").Select(style => style.HeadingLevel).SequenceEqual(new[] { 1, 2, 3, 4, 5, 6 }), "LiveMarkdown_AtxHeadings_RecognizesAllSixLevels");
        Check(layout.Concealments.All(token => headings.Substring(token.Start, token.Length).Trim().All(character => character == '#')), "LiveMarkdown_HeadingConcealment_HidesOnlySourceMarkers");
        Check(!MarkdownLiveLayout.Parse("#没有空格\n价格 #123").Styles.Any(style => style.Kind == "heading"), "LiveMarkdown_LiteralHash_DoesNotBecomeHeading");
        string code = "```md\n# 代码中的标题\n**字面量**\n```\n\n# 真正的标题\n";
        var codeLayout = MarkdownLiveLayout.Parse(code);
        Check(codeLayout.Styles.Count(style => style.Kind == "heading") == 1 && !codeLayout.Styles.Any(style => style.Kind == "bold"), "LiveMarkdown_CodeFence_PreservesLiteralMarkdown");
        var inline = MarkdownLiveLayout.Parse("这是**粗体**、*斜体*和`代码`。");
        Check(inline.Styles.Any(style => style.Kind == "bold") && inline.Styles.Any(style => style.Kind == "italic") && inline.Styles.Any(style => style.Kind == "code"), "LiveMarkdown_InlineFormatting_RecognizesEmphasisAndCode");
        var setext = MarkdownLiveLayout.Parse("一级标题\n====\n");
        Check(setext.Styles.Any(style => style.Kind == "heading" && style.HeadingLevel == 1) && setext.Concealments.Any(token => token.Length == 4), "LiveMarkdown_SetextHeading_ConcealsUnderline");
        var unicode = MarkdownLiveLayout.Parse("😀 **中文**");
        Check(unicode.Concealments.Count == 2 && unicode.Concealments.First().Start == 3, "LiveMarkdown_Unicode_UsesCorrectSourceOffsets");
        var editor = new LiveMarkdownEditor { MarkdownEnabled = true, Text = headings + "正文\r\n" };
        string original = editor.Text;
        editor.TextArea.Caret.Line = 2;
        editor.TextArea.Caret.Line = 1;
        Check(editor.Text == original, "LiveEditor_CaretMovement_PreservesFullMarkdownSource");
        editor.Document.UndoStack.ClearAll();
        editor.Document.Insert(editor.Document.TextLength, "编辑内容");
        editor.Document.UndoStack.Undo();
        Check(editor.Text == original, "LiveEditor_Undo_RestoresSourceText");
        editor.Document.UndoStack.Redo();
        Check(editor.Text.EndsWith("编辑内容"), "LiveEditor_Redo_RestoresEdit");
        editor.Text = original;
        editor.Select(0, editor.Text.Length);
        Check(editor.SelectedText == original, "LiveEditor_SelectAll_IncludesConcealedMarkdownMarkers");
        string path = Path.Combine(root, "live-editor.md");
        File.WriteAllText(path, original, new UTF8Encoding(false));
        var snapshot = NoteFileService.Load(path);
        NoteFileService.Save(snapshot, editor.Text);
        Check(File.ReadAllText(path) == original, "LiveEditor_Save_PreservesMarkersAndCrLf");
    }

    private static void RunScreenshotChecks(string root)
    {
        RunScreenshotEditorChecks(root);
        var display = new System.Windows.Size(1280, 720);
        var pixels = ScreenCaptureService.GetPixelBounds(new System.Windows.Rect(100, 50, 200, 100), display, 1920, 1080);
        Check(pixels == new System.Windows.Int32Rect(150, 75, 300, 150), "Capture_ScaledDisplay_MapsToPhysicalPixels");
        pixels = ScreenCaptureService.GetPixelBounds(new System.Windows.Rect(-10, -20, 1400, 800), display, 1920, 1080);
        Check(pixels == new System.Windows.Int32Rect(0, 0, 1920, 1080), "Capture_OutOfBounds_ClampsToPrimaryScreen");
        Check(ScreenCaptureService.GetPixelBounds(new System.Windows.Rect(10, 10, 0, 0), display, 1920, 1080).IsEmpty, "Capture_ClickWithoutDrag_RejectsEmptySelection");
        pixels = ScreenCaptureService.GetPixelBounds(new System.Windows.Rect(1278.5, 718.5, 1.5, 1.5), display, 1920, 1080);
        Check(pixels.X + pixels.Width == 1920 && pixels.Y + pixels.Height == 1080, "Capture_FractionalBottomRight_PreservesEdgePixels");
        var image = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null,
            new byte[] { 0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 255, 255, 255, 255, 255 }, 8);
        string folder = Path.Combine(root, "截图 测试");
        string first = ScreenCaptureService.SaveImage(image, folder), second = ScreenCaptureService.SaveImage(image, folder);
        var decoded = new BitmapImage(); decoded.BeginInit(); decoded.CacheOption = BitmapCacheOption.OnLoad; decoded.UriSource = new Uri(first); decoded.EndInit();
        byte[] actual = new byte[16]; decoded.CopyPixels(actual, 8, 0);
        Check(first != second && System.IO.File.Exists(first) && System.IO.File.Exists(second) && decoded.PixelWidth == 2 && actual[2] == 255, "Capture_SavePng_PreservesPixelsAndAvoidsOverwrite");
        string note = Path.Combine(root, "笔记.md");
        string reference = ScreenCaptureService.ImageReference(note, first, true);
        Check(reference.StartsWith("![截图](<") && reference.EndsWith(">)") && !reference.Contains(" ") && !reference.Contains("\\"), "Capture_MarkdownReference_UsesEscapedRelativeUri");
        Check(ScreenCaptureService.ImageReference(note, first, false) == first, "Capture_PlainTextNote_InsertsFilePath");
        System.IO.File.WriteAllText(note, "原有笔记\r\n", new UTF8Encoding(false));
        var view = new DocumentView(new FileItem { Id = "capture-note", Path = note });
        var previousContext = System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try
        {
            var load = view.LoadAsync();
            if (!load.IsCompleted)
            {
                var frame = new System.Windows.Threading.DispatcherFrame();
                load.GetAwaiter().OnCompleted(() => frame.Continue = false);
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }
            load.GetAwaiter().GetResult();
            var editor = (LiveMarkdownEditor)view.FindName("Editor");
            editor.Text += "未保存的编辑";
            string edited = editor.Text;
            editor.Document.UndoStack.ClearAll();
            view.InsertScreenshot(first, 4);
            Check(editor.Text.StartsWith("原有笔记\r\n![截图]") && editor.Text.EndsWith("未保存的编辑") && view.IsDirty && System.IO.File.ReadAllText(note) == "原有笔记\r\n", "Capture_InsertIntoDirtyNote_PreservesEditsAndDefersNoteSave");
            editor.Document.UndoStack.Undo();
            Check(editor.Text == edited, "Capture_UndoInsertion_PreservesPreviousEdits");
        }
        finally { view.Dispose(); System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext); }
    }

    private static void RunFindReplaceChecks(string root)
    {
        var options = new TextSearchOptions { Pattern = "a.b" };
        Check(TextSearchService.FindAll("a.b axb A.B", options).Count == 2, "Find_NormalMode_TreatsRegexCharactersLiterallyAndIgnoresCase");
        options.MatchCase = true;
        Check(TextSearchService.FindAll("a.b axb A.B", options).Count == 1, "Find_MatchCase_ExcludesDifferentCase");
        options.Pattern = "cat"; options.WholeWord = true;
        Check(TextSearchService.FindAll("cat scatter cat_ cat2 (cat)", options).Count == 2, "Find_WholeWord_RejectsWordSuffixesAndPrefixes");
        options.Pattern = "中文";
        Check(TextSearchService.FindAll("中文 中文字", options).Count == 1, "Find_WholeWord_HandlesChineseBoundaries");
        options = new TextSearchOptions { Pattern = @"\r\n\t", Mode = TextSearchMode.Extended };
        var matches = TextSearchService.FindAll("首行\r\n\t次行", options, @"\n$1");
        Check(matches.Single().Length == 3 && matches[0].Replacement == "\n$1", "Find_ExtendedMode_DecodesEscapesWithoutExpandingGroups");
        options = new TextSearchOptions { Pattern = @"(\w+)=(\d+)", Mode = TextSearchMode.Regex };
        matches = TextSearchService.FindAll("值=16\r\n值=17", options, "$1:${2}");
        Check(matches.Count == 2 && matches[1].Line == 2 && matches[1].Column == 1 && matches[0].Replacement == "值:16", "Find_RegexMode_ReportsLinesAndExpandsReplacementGroups");
        options = new TextSearchOptions { Pattern = "a.b", Mode = TextSearchMode.Regex };
        Check(TextSearchService.FindAll("a\nb", options).Count == 0, "Find_RegexDot_DefaultDoesNotCrossNewlines");
        options.MatchNewline = true;
        Check(TextSearchService.FindAll("a\nb", options).Count == 1, "Find_RegexDot_OptionalNewlineMatchWorks");
        options.Pattern = "^";
        matches = TextSearchService.FindAll("甲\n乙", options, ">");
        Check(matches.Count == 2 && matches[0].Length == 0 && matches[1].Offset == 2, "Find_ZeroLengthRegex_AdvancesAcrossLines");
        bool invalid = false;
        try { TextSearchService.FindAll("text", new TextSearchOptions { Pattern = "[", Mode = TextSearchMode.Regex }); }
        catch (ArgumentException) { invalid = true; }
        Check(invalid, "Find_InvalidRegex_RejectsBeforeEditing");
        invalid = false;
        try { TextSearchService.FindAll("text", new TextSearchOptions { Pattern = "" }); }
        catch (ArgumentException) { invalid = true; }
        Check(invalid, "Find_EmptyQuery_RejectsUnboundedSearch");
        var navigation = new[]
        {
            TextSearchService.FindAll("cat cat", new TextSearchOptions { Pattern = "cat" }),
            TextSearchService.FindAll("empty", new TextSearchOptions { Pattern = "cat" }),
            TextSearchService.FindAll("末尾cat", new TextSearchOptions { Pattern = "cat" })
        };
        var next = TextSearchService.FindNext(navigation, 0, 3, false, false);
        Check(next.DocumentIndex == 0 && next.Match.Offset == 4, "FindNext_CurrentFile_ContinuesAfterSelection");
        next = TextSearchService.FindNext(navigation, 0, 7, false, false);
        Check(next.DocumentIndex == 2, "FindNext_AllOpenFiles_SkipsFilesWithoutMatches");
        Check(TextSearchService.FindNext(navigation, 2, 5, false, false) == null, "FindNext_NoWrap_StopsAtLastFile");
        next = TextSearchService.FindNext(navigation, 2, 5, false, true);
        Check(next.DocumentIndex == 0 && next.Match.Offset == 0, "FindNext_Wrap_RestartsAtFirstFile");
        next = TextSearchService.FindNext(navigation, 2, 0, true, false);
        Check(next.DocumentIndex == 0 && next.Match.Offset == 4, "FindNext_Reverse_SkipsEmptyFileAndFindsPreviousMatch");
        var zeroNavigation = new[] { TextSearchService.FindAll("a\nb", new TextSearchOptions { Pattern = "^", Mode = TextSearchMode.Regex }) };
        next = TextSearchService.FindNext(zeroNavigation, 0, 0, false, false, true);
        Check(next.Match.Offset == 2, "FindNext_ZeroLengthMatch_DoesNotGetStuckAtSameOffset");
        bool timedOut = false;
        try { TextSearchService.FindAll(new string('a', 20000) + "!", new TextSearchOptions { Pattern = "(a+)+$", Mode = TextSearchMode.Regex }); }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { timedOut = true; }
        Check(timedOut, "Find_PathologicalRegex_TimesOut");
        var first = LoadSearchDocument(Path.Combine(root, "查找一.md"), "cat 原文 cat\r\n");
        var second = LoadSearchDocument(Path.Combine(root, "查找二.txt"), "第二份 cat");
        try
        {
            var firstEditor = (LiveMarkdownEditor)first.FindName("Editor");
            var secondEditor = (LiveMarkdownEditor)second.FindName("Editor");
            firstEditor.Text += "未保存的 cat";
            string before = first.SearchText;
            firstEditor.Document.UndoStack.ClearAll();
            options = new TextSearchOptions { Pattern = "cat", MatchCase = true };
            var documents = new[] { first, second };
            var snapshots = documents.Select(document => new { Document = document, Text = document.SearchText }).ToArray();
            var plans = snapshots.Select(snapshot => TextSearchService.FindAll(snapshot.Text, options, "$1狗")).ToArray();
            Check(plans.Sum(plan => plan.Count) == 4, "Find_AllOpenDocuments_IncludesUnsavedBufferContent");
            for (int i = 0; i < snapshots.Length; i++) snapshots[i].Document.ReplaceSearchMatches(snapshots[i].Text, plans[i]);
            Check(first.SearchText == before.Replace("cat", "$1狗") && second.SearchText == "第二份 $1狗" && first.IsDirty && second.IsDirty,
                "Replace_AllOpenDocuments_ChangesBuffersWithLiteralReplacement");
            Check(File.ReadAllText(first.File.Path) == "cat 原文 cat\r\n" && File.ReadAllText(second.File.Path) == "第二份 cat", "Replace_AllOpenDocuments_DoesNotWriteFilesAutomatically");
            firstEditor.Document.UndoStack.Undo();
            Check(first.SearchText == before && second.SearchText == "第二份 $1狗", "Replace_AllOccurrences_UndoesInOneStepPerDocument");
            bool stale = false;
            try { second.ReplaceSearchMatches(snapshots[1].Text, plans[1]); } catch (InvalidOperationException) { stale = true; }
            Check(stale && second.SearchText == "第二份 $1狗", "Replace_StaleResults_RejectsWithoutChangingContent");
            secondEditor.Document.UndoStack.Undo();
            var zeroMatches = TextSearchService.FindAll(second.SearchText, new TextSearchOptions { Pattern = "(?=cat)|$", Mode = TextSearchMode.Regex }, ">");
            second.ReplaceSearchMatches(second.SearchText, zeroMatches);
            Check(second.SearchText == "第二份 >cat>", "Replace_ZeroLengthRegex_InsertsWithoutOffsetDrift");
            second.Dispose();
            bool closed = false;
            try { second.ReplaceSearchMatches(second.SearchText, zeroMatches); } catch (InvalidOperationException) { closed = true; }
            Check(closed, "Replace_ClosedDocument_RejectsMutation");
        }
        finally { first.Dispose(); second.Dispose(); }
        bool reserved = false;
        try { AppPreferences.ParseShortcut("Ctrl+F"); } catch (ArgumentException) { reserved = true; }
        Check(reserved, "Preferences_FindShortcut_CannotBeAssignedToOtherActions");
    }

    private static DocumentView LoadSearchDocument(string path, string text)
    {
        File.WriteAllText(path, text, new UTF8Encoding(false));
        var view = new DocumentView(new FileItem { Id = Guid.NewGuid().ToString("N"), Path = path });
        var previousContext = System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try
        {
            var load = view.LoadAsync();
            if (!load.IsCompleted)
            {
                var frame = new System.Windows.Threading.DispatcherFrame();
                load.GetAwaiter().OnCompleted(() => frame.Continue = false);
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }
            load.GetAwaiter().GetResult();
            return view;
        }
        finally { System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext); }
    }

    private static void RunDraftAndFormattingChecks(string root)
    {
        var paths = new AppPaths(Path.Combine(root, "draft-application")); paths.Initialize();
        var store = new DraftStore(paths);
        string source = Path.Combine(root, "草稿原文.txt");
        File.WriteAllText(source, "原文内容\r\n", new UnicodeEncoding(true, true));
        var original = NoteFileService.Load(source);
        string edited = "修改\0中文😀\ud800\r\n未保存";
        var record = NoteDraft.Capture("draft-'一", original, edited, 2, 3, 5);
        store.SaveAsync(record).GetAwaiter().GetResult();
        store = new DraftStore(paths);
        var restored = store.LoadAllAsync().GetAwaiter().GetResult().Single();
        Check(restored.Text == edited && restored.Original.Text == original.Text && restored.SelectionStart == 2 && restored.SelectionLength == 3 && restored.CaretOffset == 5,
            "Draft_Reopen_RestoresUnicodeNulUnfinishedSurrogateAndSelection");
        Check(restored.Original.Encoding.CodePage == original.Encoding.CodePage && File.ReadAllText(source) == original.Text,
            "Draft_Save_PreservesOriginalEncodingAndDoesNotWriteSource");
        NoteFileService.Save(restored.Original, "已保存中文");
        Check(File.ReadAllBytes(source).Take(2).SequenceEqual(new byte[] { 0xfe, 0xff }) && File.ReadAllText(source) == "已保存中文", "Draft_RecoveredSnapshot_SavePreservesOriginalBomAndEncoding");
        store.DeleteAsync(restored.DocumentId).GetAwaiter().GetResult();
        var writes = new System.Threading.Tasks.Task[] { store.SaveAsync(record), store.DeleteAsync(record.DocumentId) };
        System.Threading.Tasks.Task.WhenAll(writes).GetAwaiter().GetResult();
        Check(store.LoadAllAsync().GetAwaiter().GetResult().Count == 0, "Draft_QueuedSaveThenDelete_DoesNotResurrectSavedDraft");

        string timedSource = Path.Combine(root, "自动草稿.md"); File.WriteAllText(timedSource, "原始", new UTF8Encoding(false));
        var item = new FileItem { Id = "timer-note", Path = timedSource };
        var view = OpenDraftDocument(item, store);
        var editor = (LiveMarkdownEditor)view.FindName("Editor");
        editor.Text = "自动保留的修改\r\n";
        editor.Select(2, 3);
        editor.CaretOffset = 2;
        RunUi(async () =>
        {
            for (int i = 0; i < 40; i++)
            {
                var saved = await store.FindAsync(item.Id, item.Path);
                if (saved?.Text == editor.Text) return;
                await System.Threading.Tasks.Task.Delay(100);
            }
            throw new Exception("Automatic draft timer did not persist edits.");
        });
        restored = store.FindAsync(item.Id, item.Path).GetAwaiter().GetResult();
        Check(restored.Text == editor.Text && File.ReadAllText(timedSource) == "原始", "Draft_Timer_PersistsEditsWithoutSavingOriginal");
        view.Dispose();
        view = OpenDraftDocument(item, new DraftStore(paths), restored);
        editor = (LiveMarkdownEditor)view.FindName("Editor");
        Check(view.IsDirty && view.SearchText == restored.Text && editor.SelectionStart == 2 && editor.SelectionLength == 3 && editor.CaretOffset == 2, "Draft_Restart_RestoresDirtyBufferSelectionAndCaretDirection");
        Check(view.Save(), "Draft_ExplicitSave_WritesRecoveredBuffer");
        RunUi(() => view.PreserveDraftAsync());
        Check(store.FindAsync(item.Id, item.Path).GetAwaiter().GetResult() == null && File.ReadAllText(timedSource) == restored.Text, "Draft_AfterExplicitSave_ClearsRecoveryRecord");
        editor.Text = "另外的修改";
        RunUi(() => view.PreserveDraftAsync());
        editor.Text = File.ReadAllText(timedSource);
        RunUi(() => view.PreserveDraftAsync());
        Check(store.FindAsync(item.Id, item.Path).GetAwaiter().GetResult() == null, "Draft_UndoBackToSavedText_RemovesRecoveryRecord");
        editor.Text = "不可丢失的草稿";
        RunUi(() => view.PreserveDraftAsync());
        view.Dispose();
        restored = store.FindAsync(item.Id, item.Path).GetAwaiter().GetResult();
        File.WriteAllText(timedSource, "外部更新");
        view = OpenDraftDocument(item, store, restored);
        Check(view.SearchText == "不可丢失的草稿" && view.IsDirty, "Draft_ExternallyModifiedSource_StillShowsRecoveryBuffer");
        bool conflict = false;
        try { NoteFileService.Save(restored.Original, restored.Text); } catch (IOException) { conflict = true; }
        Check(conflict && File.ReadAllText(timedSource) == "外部更新", "Draft_ExternalConflict_RejectsOverwriteWithOriginalSnapshot");
        view.Dispose();
        File.Delete(timedSource);
        view = OpenDraftDocument(item, store, restored);
        Check(view.SearchText == restored.Text && view.CanSearchText && view.IsDirty && !File.Exists(timedSource), "Draft_MissingSource_RestoresEditableBufferWithoutRecreatingFile");
        string recoveredPath = Path.Combine(root, "草稿导出.json");
        Check(view.SaveAs(recoveredPath, path => { }) && File.ReadAllText(recoveredPath) == restored.Text && !File.Exists(timedSource), "Draft_MissingSource_SaveAsExportsRecoveryWithoutRecreatingOriginal");
        RunUi(() => view.PreserveDraftAsync());
        Check(store.FindAsync(item.Id, item.Path).GetAwaiter().GetResult() == null, "Draft_SaveAs_ClearsOldRecoveryKey");
        view.Dispose();

        File.WriteAllText(timedSource, "原始");
        record = NoteDraft.Capture(item.Id, NoteFileService.Load(timedSource), "已落盘", 0, 0, 0);
        store.SaveAsync(record).GetAwaiter().GetResult();
        File.WriteAllText(timedSource, record.Text);
        view = OpenDraftDocument(new FileItem { Id = item.Id, Path = timedSource }, store, record);
        Check(!view.IsDirty && store.FindAsync(item.Id, timedSource).GetAwaiter().GetResult() == null, "Draft_SaveCompletedBeforeCleanup_DoesNotRestoreObsoleteBaseline");
        view.Dispose();

        string json = "{\"大整数\":123456789012345678901234567890,\"指数\":1e+300,\"重复\":1,\"重复\":2,\"数组\":[true,null,{\"s\":\"\\u4e2d\\n\\\\\"}]}";
        string pretty = TextFormattingService.FormatJson(json, "\n");
        Check(pretty.Contains("\n    \"大整数\": 123456789012345678901234567890") && pretty.Contains("1e+300") && pretty.Contains("\\u4e2d\\n\\\\") && System.Text.RegularExpressions.Regex.Matches(pretty, "重复").Count == 2,
            "FormatJson_PreciseValues_PreservesNumberLexemesDuplicateKeysAndStringEscapes");
        Check(TextFormattingService.FormatJson(pretty, "\n") == pretty && TextFormattingService.FormatJson("[]", "\n") == "[]", "FormatJson_FormattedInput_IsStable");
        bool invalid = false;
        foreach (string bad in new[] { "{\"a\":1,}", "[01]", "{\"a\":NaN}", "[1 2]", "\"bad\\q\"", "true false", "", "// comment\n{}" })
        {
            invalid = false;
            try { TextFormattingService.FormatJson(bad); } catch (FormatException) { invalid = true; }
            if (!invalid) throw new Exception("Invalid JSON accepted: " + bad);
        }
        Check(invalid, "FormatJson_InvalidSyntax_RejectsWithoutProducingReplacement");
        invalid = false;
        try { TextFormattingService.FormatJson(new string('[', 140) + "0" + new string(']', 140)); } catch (FormatException) { invalid = true; }
        Check(invalid, "FormatJson_ExcessiveNesting_RejectsBeforeStackOverflow");
        string xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<r xmlns=\"urn:测试\"><a v=\"1\">中文</a><!--注释--><b/></r>";
        pretty = TextFormattingService.FormatXml(xml, "\n");
        Check(pretty.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<r") && pretty.Contains("\n    <a") && pretty.Contains("<!--注释-->") && pretty.Contains("urn:测试"), "FormatXml_ElementContent_IndentsAndPreservesDeclarationNamespaceAndComments");
        Check(TextFormattingService.FormatXml(pretty, "\n") == pretty, "FormatXml_FormattedInput_IsStable");
        xml = "<r><p>你好 <b>世界</b> !</p><s xml:space=\"preserve\">  <v/>  </s><c><![CDATA[<原文>]]></c></r>";
        var parsed = System.Xml.Linq.XDocument.Parse(TextFormattingService.FormatXml(xml, "\n"), System.Xml.Linq.LoadOptions.PreserveWhitespace);
        Check(parsed.Root.Element("p").Value == "你好 世界 !" && parsed.Root.Element("s").Value == "    " && parsed.Root.Element("c").Nodes().OfType<System.Xml.Linq.XCData>().Single().Value == "<原文>",
            "FormatXml_MixedContent_PreservesTextSpacesXmlSpaceAndCdata");
        invalid = false;
        try { TextFormattingService.FormatXml("<!DOCTYPE r [<!ENTITY x SYSTEM 'file:///missing-local-file'>]><r>&x;</r>"); } catch (System.Xml.XmlException) { invalid = true; }
        Check(invalid, "FormatXml_Dtd_RejectsExternalEntityResolution");
        invalid = false;
        try { TextFormattingService.FormatXml("<r><a></r>"); } catch (System.Xml.XmlException) { invalid = true; }
        Check(invalid, "FormatXml_InvalidSyntax_RejectsBeforeEditing");

        view = LoadSearchDocument(Path.Combine(root, "选区美化.txt"), "前缀\r\n{\"a\":1}\r\n后缀");
        editor = (LiveMarkdownEditor)view.FindName("Editor");
        string before = editor.Text;
        editor.Document.UndoStack.ClearAll();
        editor.Select(before.IndexOf('{'), "{\"a\":1}".Length);
        RunUi(() => view.FormatTextAsync(true));
        Check(view.SearchText.StartsWith("前缀\r\n{\r\n    \"a\": 1\r\n}") && view.SearchText.EndsWith("\r\n后缀") && File.ReadAllText(view.File.Path) == before && view.IsDirty,
            "Format_Selection_ChangesOnlySelectionAndLeavesDiskUntouched");
        editor.Document.UndoStack.Undo();
        Check(editor.Text == before, "Format_Undo_RestoresFullPriorBufferInOneStep");
        editor.Select(0, 2);
        invalid = false;
        try { RunUi(() => view.FormatTextAsync(true)); } catch (FormatException) { invalid = true; }
        Check(invalid && editor.Text == before, "Format_InvalidSelection_PreservesEntireBuffer");
        editor.Text = "{\"x\":2}"; editor.Select(0, 0);
        RunUi(() => view.FormatTextAsync(true));
        Check(editor.Text.Contains("\"x\": 2"), "Format_NoSelection_FormatsWholeDocument");
        var context = editor.ContextMenu;
        var formatMenu = context.Items.OfType<System.Windows.Controls.MenuItem>().Single(menu => (string)menu.Header == "整理代码格式");
        Check(formatMenu.Items.Count == 2 && formatMenu.Items.OfType<System.Windows.Controls.MenuItem>().Select(menu => (string)menu.Header).SequenceEqual(new[] { "格式化 JSON", "格式化 XML" }), "Format_ContextMenu_ProvidesJsonAndXmlOptions");
        view.Dispose();
        view = LoadSearchDocument(Path.Combine(root, "可编辑.json"), "{}");
        Check(view.CanSearchText && !((LiveMarkdownEditor)view.FindName("Editor")).MarkdownEnabled, "Note_JsonExtension_OpensEditableWithoutMarkdownRendering");
        view.Dispose();
        view = LoadSearchDocument(Path.Combine(root, "可编辑.xml"), "<r/>");
        Check(view.CanSearchText && !((LiveMarkdownEditor)view.FindName("Editor")).MarkdownEnabled, "Note_XmlExtension_OpensEditableWithoutMarkdownRendering");
        view.Dispose();
    }

    private static DocumentView OpenDraftDocument(FileItem file, DraftStore store, NoteDraft draft = null)
    {
        var view = new DocumentView(file, store);
        RunUi(() => view.LoadAsync(draft: draft));
        return view;
    }

    private static void RunUi(Func<System.Threading.Tasks.Task> operation)
    {
        var previousContext = System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try
        {
            var task = operation();
            if (!task.IsCompleted)
            {
                var frame = new System.Windows.Threading.DispatcherFrame();
                task.GetAwaiter().OnCompleted(() => frame.Continue = false);
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }
            task.GetAwaiter().GetResult();
        }
        finally { System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext); }
    }

    private static void RunPreferenceCaptureChecks(string root)
    {
        var paths = new AppPaths(Path.Combine(root, "preference-capture")); paths.Initialize();
        var repository = new LibraryRepository(paths);
        string directory = Path.Combine(root, "截图 固定目录");
        repository.SetSetting("screenshotDirectory", directory);
        var preferences = AppPreferences.Load(repository);
        Check(preferences.ScreenshotDirectory == directory, "Preferences_ScreenshotDirectory_LoadsExistingSetting");
        preferences.Shortcuts["Capture"] = "F1";
        preferences.Shortcuts["New"] = "F2";
        preferences.Background = "#234567";
        preferences.Save(repository);
        var loaded = AppPreferences.Load(repository);
        Check(loaded.Matches("Capture", System.Windows.Input.Key.F1, System.Windows.Input.ModifierKeys.None) && loaded.Matches("New", System.Windows.Input.Key.F2, System.Windows.Input.ModifierKeys.None) && loaded.ScreenshotDirectory == directory && loaded.Background == "#234567", "Preferences_FunctionKeys_PersistForGlobalCaptureAndLocalActions");
        bool allFunctionKeys = true;
        for (var key = System.Windows.Input.Key.F1; key <= System.Windows.Input.Key.F24; key++)
            allFunctionKeys &= AppPreferences.ParseShortcut(AppPreferences.CaptureShortcut(key, System.Windows.Input.ModifierKeys.None)).Key == key;
        Check(allFunctionKeys, "ShortcutCapture_FunctionRow_RecordsF1ThroughF24WithoutModifiers");
        Check(AppPreferences.CaptureShortcut(System.Windows.Input.Key.F2, System.Windows.Input.ModifierKeys.Shift) == "Shift+F2", "ShortcutCapture_ShiftFunctionKey_IsSupported");
        Check(AppPreferences.CaptureShortcut(System.Windows.Input.Key.S, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt) == "Ctrl+Alt+S", "ShortcutCapture_ModifierCombination_IsNormalized");
        var input = new ShortcutCaptureBox { Text = "F1" };
        string hint = null; input.CaptureHint += value => hint = value;
        Check(input.IsReadOnly && input.RecordShortcut(System.Windows.Input.Key.F2, System.Windows.Input.ModifierKeys.None) && input.Text == "F2" && hint.Contains("F2"), "ShortcutCapture_ReadOnlyField_RecordsKeyAndDisplaysFeedback");
        Check(!input.RecordShortcut(System.Windows.Input.Key.LeftCtrl, System.Windows.Input.ModifierKeys.Control) && input.Text == "F2", "ShortcutCapture_ModifierOnly_PreservesPreviousValue");
        Check(!input.RecordShortcut(System.Windows.Input.Key.A, System.Windows.Input.ModifierKeys.None) && input.Text == "F2", "ShortcutCapture_BareLetter_PreservesPreviousValue");
        Check(!input.RecordShortcut(System.Windows.Input.Key.C, System.Windows.Input.ModifierKeys.Control) && input.Text == "F2", "ShortcutCapture_ReservedEditingKey_IsRejectedWithoutChangingField");
        Check(!input.RecordShortcut(System.Windows.Input.Key.F4, System.Windows.Input.ModifierKeys.Alt) && input.Text == "F2", "ShortcutCapture_SystemCloseKey_IsRejectedWithoutChangingField");
        Check(!input.RecordShortcut(System.Windows.Input.Key.F2, System.Windows.Input.ModifierKeys.Windows) && input.Text == "F2", "ShortcutCapture_WindowsCombination_IsRejectedWithoutChangingField");
        preferences.Shortcuts["Save"] = "F2";
        bool duplicate = false;
        try { preferences.Save(repository); } catch (ArgumentException) { duplicate = true; }
        Check(duplicate && AppPreferences.Load(repository).Shortcuts["Save"] == "Ctrl+S", "Preferences_DuplicateFunctionKey_RejectsWithoutWritingSettings");
        preferences = AppPreferences.Load(repository);
        using (var connection = new SQLiteConnection(new SQLiteConnectionStringBuilder { DataSource = paths.Database, Pooling = false }.ToString()))
        {
            connection.Open();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "CREATE TRIGGER RejectPreferenceWrite BEFORE INSERT ON Settings WHEN NEW.Key='shortcut.Capture' BEGIN SELECT RAISE(ABORT,'test preference write failure'); END";
                command.ExecuteNonQuery();
            }
            preferences.Background = "#abcdef"; preferences.ScreenshotDirectory = Path.Combine(root, "其他截图目录"); preferences.Shortcuts["Capture"] = "F3";
            bool failed = false;
            try { preferences.Save(repository); } catch (SQLiteException) { failed = true; }
            loaded = AppPreferences.Load(repository);
            Check(failed && loaded.Background == "#234567" && loaded.ScreenshotDirectory == directory && loaded.Shortcuts["Capture"] == "F1", "Preferences_PersistenceFailure_RollsBackAppearanceScreenshotAndShortcutsTogether");
            using (var command = connection.CreateCommand()) { command.CommandText = "DROP TRIGGER RejectPreferenceWrite"; command.ExecuteNonQuery(); }
        }
        loaded.ScreenshotDirectory = null;
        loaded.Save(repository);
        Check(AppPreferences.Load(repository).ScreenshotDirectory == null, "Preferences_BesideNoteMode_ClearsPreviouslyFixedDirectory");
        loaded.ScreenshotDirectory = "relative-folder";
        bool invalid = false;
        try { loaded.Validate(); } catch (ArgumentException) { invalid = true; }
        Check(invalid, "Preferences_RelativeScreenshotDirectory_RejectsInvalidPath");
    }

    private static void RunTabAndReloadChecks(string root)
    {
        var names = new[] { "a", "b", "c", "d" };
        Check(TabLayoutService.VisibleStart(new double[] { 120, 120, 120, 120 }, 250, 3) == 2, "TabOverflow_NarrowHeader_HidesEarlierTabs");
        Check(TabLayoutService.VisibleStart(new double[] { 120, 120, 120, 120 }, 500, 3) == 0, "TabOverflow_WideHeader_ShowsAllTabs");
        Check(TabLayoutService.VisibleStart(new double[] { 240, 240 }, 50, 1) == 1, "TabOverflow_VeryNarrowHeader_KeepsOneTab");
        Check(TabLayoutService.CloseTargets(names, "b", TabCloseScope.Current).SequenceEqual(new[] { "b" }), "Tabs_CloseCurrent_TargetsClickedTab");
        Check(TabLayoutService.CloseTargets(names, "b", TabCloseScope.All).SequenceEqual(names), "Tabs_CloseAll_IncludesEveryOpenTab");
        Check(TabLayoutService.CloseTargets(names, "b", TabCloseScope.Others).SequenceEqual(new[] { "a", "c", "d" }), "Tabs_CloseOthers_PreservesClickedTab");
        Check(TabLayoutService.CloseTargets(names, "c", TabCloseScope.Left).SequenceEqual(new[] { "a", "b" }), "Tabs_CloseLeft_PreservesTargetAndRightSide");
        Check(TabLayoutService.CloseTargets(names, "b", TabCloseScope.Right).SequenceEqual(new[] { "c", "d" }), "Tabs_CloseRight_PreservesTargetAndLeftSide");
        Check(TabLayoutService.CloseTargets(names, "a", TabCloseScope.Left).Length == 0 && TabLayoutService.CloseTargets(names, "d", TabCloseScope.Right).Length == 0 && TabLayoutService.CloseTargets(names, "missing", TabCloseScope.All).Length == 0, "Tabs_CloseBoundariesAndStaleTarget_AreSafe");
        var panel = new OverflowTabPanel();
        for (int i = 0; i < 5; i++) panel.Children.Add(new System.Windows.Controls.TabItem { Header = "标签" + i });
        panel.Measure(new System.Windows.Size(260, 36)); panel.Arrange(new System.Windows.Rect(0, 0, 260, 36));
        Check(panel.HiddenTabs.Count == 3 && panel.HiddenTabs.All(tab => tab.Opacity == 0 && !tab.IsHitTestVisible) && panel.Children[4].Opacity == 1, "TabOverflow_Layout_HidesEarlierHeadersWithoutWrapping");
        panel.Measure(new System.Windows.Size(1000, 36)); panel.Arrange(new System.Windows.Rect(0, 0, 1000, 36));
        Check(panel.HiddenTabs.Count == 0 && panel.Children.Cast<System.Windows.UIElement>().All(tab => tab.Opacity == 1 && tab.IsHitTestVisible), "TabOverflow_Resize_RestoresHiddenHeaders");

        var paths = new AppPaths(Path.Combine(root, "reload-application")); paths.Initialize();
        var store = new DraftStore(paths);
        string source = Path.Combine(root, "重新载入.md"); File.WriteAllText(source, "旧磁盘内容");
        var file = new FileItem { Id = "reload-original", Path = source };
        var view = OpenDraftDocument(file, store);
        var editor = (LiveMarkdownEditor)view.FindName("Editor");
        editor.Text = "尚未保存的编辑";
        RunUi(() => view.PreserveDraftAsync());
        File.WriteAllText(source, "新的磁盘内容");
        NoteDraft backup = null;
        RunUi(async () => backup = await view.ReloadAsync());
        Check(view.SearchText == "新的磁盘内容" && !view.IsDirty && File.ReadAllText(source) == "新的磁盘内容", "Reload_DirtyDocument_ReadsDiskWithoutOverwritingSource");
        var records = store.LoadAllAsync().GetAwaiter().GetResult();
        Check(backup != null && backup.Text == "尚未保存的编辑" && backup.DocumentId != file.Id && backup.Original.Path != source && records.Count == 1 && records[0].DocumentId == backup.DocumentId, "Reload_DirtyDocument_PreservesOldEditsAsIndependentRecoveryDraft");
        var recovery = OpenDraftDocument(new FileItem { Id = backup.DocumentId, Path = backup.Original.Path }, store, backup);
        Check(recovery.SearchText == "尚未保存的编辑" && recovery.IsDirty && !File.Exists(backup.Original.Path), "Reload_RecoveryCopy_OpensAsEditableUnsavedTab");
        editor.Text += "保存的新改动";
        Check(view.Save(), "Reload_AfterReload_UsesNewDiskBaselineForSave");
        RunUi(() => view.PreserveDraftAsync());
        Check(store.LoadAllAsync().GetAwaiter().GetResult().Single().DocumentId == backup.DocumentId, "Reload_SavingOriginal_DoesNotDeleteRecoveryCopy");
        string export = Path.Combine(root, "重载前修改导出.md");
        Check(recovery.SaveAs(export, path => { }) && File.ReadAllText(export) == "尚未保存的编辑", "Reload_RecoveryCopy_SaveAsExportsPreservedEdits");
        RunUi(() => recovery.PreserveDraftAsync());
        recovery.Dispose();
        RunUi(async () => backup = await view.ReloadAsync());
        Check(backup == null && store.LoadAllAsync().GetAwaiter().GetResult().Count == 0, "Reload_CleanDocument_DoesNotCreateUnnecessaryRecoveryCopy");
        editor.Text = "丢失文件时仍保留此内容";
        File.Delete(source);
        bool missing = false;
        try { RunUi(() => view.ReloadAsync()); } catch (FileNotFoundException) { missing = true; }
        Check(missing && view.SearchText == "丢失文件时仍保留此内容" && view.IsDirty, "Reload_MissingFile_PreservesCurrentEditorBuffer");
        RunUi(() => view.PreserveDraftAsync());
        view.Dispose();
    }

    private static void RunNavigationSelectionChecks(string root)
    {
        var first = new NavigationNode { Group = new GroupNode { Id = "g1", Name = "组一" }, GroupId = "g1", IsExpanded = true };
        var a = new NavigationNode { File = new FileItem { Id = "a", Path = Path.Combine(root, "a.txt") }, GroupId = "g1" };
        var directory = new NavigationNode { File = new FileItem { Id = "dir", Path = root, IsDirectory = true }, GroupId = "g1", IsExpanded = false };
        var hidden = new NavigationNode { File = new FileItem { Id = "hidden", Path = Path.Combine(root, "hidden.txt") }, GroupId = "g1" };
        directory.Children.Add(hidden); directory.Children.Add(new NavigationNode { IsPlaceholder = true });
        var b = new NavigationNode { File = new FileItem { Id = "b", Path = Path.Combine(root, "b.txt") }, GroupId = "g1" };
        first.Children.Add(a); first.Children.Add(directory); first.Children.Add(b);
        var second = new NavigationNode { Group = new GroupNode { Id = "g2", Name = "组二" }, GroupId = "g2", IsExpanded = true };
        var c = new NavigationNode { File = new FileItem { Id = "a", Path = a.File.Path }, GroupId = "g2" }; second.Children.Add(c);
        var roots = new[] { first, second };
        var visible = NavigationSelectionService.VisibleNodes(roots).ToList();
        Check(visible.SequenceEqual(new[] { first, a, directory, b, second, c }), "TreeSelection_VisibleOrder_ExcludesCollapsedChildrenAndPlaceholders");
        var selection = new NavigationSelectionService();
        selection.Select(visible, a, false, false);
        selection.Select(visible, c, true, false);
        Check(selection.Keys.OrderBy(key => key).SequenceEqual(new[] { a.Key, c.Key }.OrderBy(key => key)), "TreeSelection_ControlClick_KeepsDistinctReferencesToSameFile");
        selection.Select(visible, a, true, false);
        Check(selection.Keys.SequenceEqual(new[] { c.Key }), "TreeSelection_ControlClickAgain_TogglesOnlyClickedItem");
        selection.Select(visible, a, false, false); selection.Select(visible, c, false, true);
        Check(selection.Keys.Count() == 5 && !selection.Keys.Contains(hidden.Key) && selection.AnchorKey == a.Key, "TreeSelection_ShiftClick_SelectsVisibleRangeWithoutHiddenChildren");
        selection.Select(visible, directory, false, true);
        Check(selection.Keys.OrderBy(key => key).SequenceEqual(new[] { a.Key, directory.Key }.OrderBy(key => key)) && selection.AnchorKey == a.Key, "TreeSelection_RepeatedShiftClick_UsesOriginalAnchor");
        selection.Select(visible, c, true, false); selection.Select(visible, second, true, true);
        Check(selection.Keys.Contains(a.Key) && selection.Keys.Contains(directory.Key) && selection.Keys.Contains(second.Key) && selection.Keys.Contains(c.Key), "TreeSelection_ControlShiftClick_AddsRangeToExistingSelection");
        selection.Select(visible, c, false, false); selection.Select(visible, a, false, true);
        Check(selection.Keys.Count() == 5, "TreeSelection_ReverseShiftClick_SelectsInclusiveRange");
        var tree = new MultiSelectTreeView(); tree.Items.Add(first); tree.Items.Add(second);
        bool openRequested = true; tree.SelectionSetChanged += (sender, args) => openRequested = args.OpenRequested;
        tree.SelectNode(a, open: true);
        Check(openRequested && tree.SelectedNodes.Single() == a, "TreeSelection_PlainClick_RequestsOpeningOnlyClickedFile");
        tree.SelectNode(b, control: true);
        Check(!openRequested && tree.SelectedNodes.Count == 2 && a.IsMultiSelected && b.IsMultiSelected, "TreeSelection_ControlClick_UpdatesHighlightsWithoutOpeningFiles");
        tree.ActivateNode(a);
        Check(tree.SelectedNodes.Count == 2 && tree.PrimaryNode == a, "TreeSelection_RightClickSelectedItem_PreservesOtherSelections");
        tree.ActivateNode(c);
        Check(tree.SelectedNodes.Single() == c && tree.SelectionAnchor == c.Key, "TreeSelection_RightClickUnselectedItem_ReplacesSelectionAndAnchor");
        tree.SelectNode(a); tree.SelectNode(b, shift: true);
        var keys = tree.SelectedNodes.Select(node => node.Key).ToArray();
        var replacementRoot = new NavigationNode { Group = first.Group, GroupId = first.GroupId, IsExpanded = true };
        foreach (var original in new[] { a, directory, b }) replacementRoot.Children.Add(new NavigationNode { File = original.File, GroupId = original.GroupId });
        tree.Items.Clear(); tree.Items.Add(replacementRoot); tree.Items.Add(second);
        tree.RestoreSelection(keys, a.Key, b.Key);
        Check(tree.SelectedNodes.Count == 3 && tree.SelectedNodes.All(node => node.IsMultiSelected) && tree.PrimaryNode.Key == b.Key && tree.SelectionAnchor == a.Key, "TreeSelection_Refresh_RebindsSelectionAndAnchorToNewNodes");
        tree.RestoreSelection(new[] { "missing", b.Key }, "missing", "missing");
        Check(tree.SelectedNodes.Single().Key == b.Key && tree.PrimaryNode.Key == b.Key, "TreeSelection_RefreshMissingNode_DropsStaleKeys");
        tree.ClearSelection(); Check(tree.SelectedNodes.Count == 0 && tree.PrimaryNode == null, "TreeSelection_Clear_DeselectsAllNodes");

        var paths = new AppPaths(Path.Combine(root, "group-removal-policy")); paths.Initialize();
        var repository = new LibraryRepository(paths);
        string removeParent = repository.AddGroup("待移除组"), removeChild = repository.AddGroup("待移除子组", removeParent), removeOther = repository.AddGroup("另一移除组"), keep = repository.AddGroup("保留组");
        string external = Path.Combine(root, "外部引用不能单独移除.txt"); File.WriteAllText(external, "用户原文");
        string sharedId = repository.AddPath(removeParent, external); repository.AddPath(removeChild, external); repository.AddPath(keep, external); repository.AddTags(sharedId, "共享标签");
        string managed = Path.Combine(paths.GroupDirectory(removeChild), "托管原文.md"); File.WriteAllText(managed, "托管文档"); repository.AddPath(removeChild, managed, true);
        string originalDirectory = Path.Combine(root, "外部目录不可删除"); Directory.CreateDirectory(originalDirectory); File.WriteAllText(Path.Combine(originalDirectory, "child.txt"), "保留子文件"); repository.AddPath(removeOther, originalDirectory);
        repository.DeleteGroups(new[] { removeParent, removeChild, removeOther, removeParent });
        Check(repository.GetGroups().Single().Id == keep && repository.GetFiles(keep).Single().Id == sharedId && repository.GetTags(sharedId).Contains("共享标签"), "DeleteGroups_ParentsChildrenAndDuplicates_PreservesOtherGroupReferencesAndTags");
        Check(File.ReadAllText(external) == "用户原文" && File.ReadAllText(managed) == "托管文档" && File.ReadAllText(Path.Combine(originalDirectory, "child.txt")) == "保留子文件", "DeleteGroups_ManagedAndExternalContents_NeverDeletesDiskFilesOrDirectories");
        string one = repository.AddGroup("应回滚"), two = repository.AddGroup("阻止删除");
        using (var connection = new SQLiteConnection(new SQLiteConnectionStringBuilder { DataSource = paths.Database, Pooling = false }.ToString()))
        {
            connection.Open();
            using (var command = connection.CreateCommand()) { command.CommandText = "CREATE TRIGGER RejectGroupDelete BEFORE DELETE ON Groups WHEN OLD.Name='阻止删除' BEGIN SELECT RAISE(ABORT,'test group removal rollback'); END"; command.ExecuteNonQuery(); }
            bool failed = false;
            try { repository.DeleteGroups(new[] { one, two }); } catch (SQLiteException) { failed = true; }
            Check(failed && repository.GetGroups().Any(group => group.Id == one) && repository.GetGroups().Any(group => group.Id == two), "DeleteGroups_PartialFailure_RollsBackEntireBatch");
            using (var command = connection.CreateCommand()) { command.CommandText = "DROP TRIGGER RejectGroupDelete"; command.ExecuteNonQuery(); }
        }
    }

    private static void RunDeletionChecks(string root)
    {
        var paths = new AppPaths(Path.Combine(root, "deletion-app")); paths.Initialize();
        var repository = new LibraryRepository(paths);
        string sourceRoot = Path.Combine(root, "deletion-user-files"); Directory.CreateDirectory(sourceRoot);
        string a = repository.AddGroup("删除组", null, sourceRoot), b = repository.AddGroup("共享组");
        string shared = Path.Combine(sourceRoot, "共享文件.txt"); File.WriteAllText(shared, "原始内容");
        string sharedId = repository.AddPath(a, shared); repository.AddPath(b, shared); repository.AddTags(sharedId, "保留标签");
        repository.DeleteReferences(new[] { new NavigationNode { GroupId = a, File = repository.GetFiles(a).Single() } });
        Check(repository.GetFiles(a).Count == 0 && repository.GetFiles(b).Single().Id == sharedId && File.ReadAllText(shared) == "原始内容", "LogicalDelete_SharedFile_RemovesOnlyCurrentGroupReference");
        new NavigationService(repository).SynchronizeDirectory(a, sourceRoot);
        Check(repository.GetFiles(a).Count == 0, "LogicalDelete_SourceSynchronization_DoesNotReAddExcludedFile");
        repository.DeleteReferences(new[] { new NavigationNode { GroupId = b, File = repository.GetFiles(b).Single() } });
        Check(repository.GetFiles().Count == 0 && repository.GetTags(sharedId).Contains("保留标签") && File.Exists(shared), "LogicalDelete_LastReference_HidesItemButPreservesTagsAndDisk");
        Check(repository.AddPath(a, shared) == sharedId && repository.GetTags(sharedId).Contains("保留标签"), "LogicalDelete_ExplicitReAdd_RestoresReferenceAndTags");

        string folder = Path.Combine(sourceRoot, "目录_%'"), neighbor = folder + "邻居"; Directory.CreateDirectory(folder); Directory.CreateDirectory(neighbor);
        string child = Path.Combine(folder, "子项.txt"), other = Path.Combine(neighbor, "不能误删.txt"); File.WriteAllText(child, "保留子项"); File.WriteAllText(other, "保留邻居");
        string folderId = repository.AddPath(a, folder), childId = repository.AddPath(a, child); repository.AddPath(b, folder); repository.AddPath(b, child); repository.AddPath(a, neighbor); repository.AddPath(a, other);
        repository.DeleteReferences(new[] { new NavigationNode { GroupId = a, File = repository.GetFiles(a).Single(file => file.Id == folderId) } });
        Check(!repository.GetFiles(a).Any(file => file.Id == folderId || file.Id == childId) && repository.GetFiles(a).Any(file => file.Path == other) && repository.GetFiles(b).Count == 2 && File.ReadAllText(child) == "保留子项", "LogicalDelete_Directory_RemovesOnlyItsGroupSubtreeAndPreservesNeighbor");
        Check(repository.AddPath(a, child, false, true) == null && repository.AddPath(a, folder, false, true) == null, "LogicalDelete_DirectoryExclusion_BlocksDescendantSynchronization");
        repository.AddPath(a, folder); repository.AddPath(a, child, false, true);
        Check(repository.GetFiles(a).Any(file => file.Id == childId), "LogicalDelete_ReAddDirectory_AllowsItsContentsAgain");
        string detached = Path.Combine(sourceRoot, "独立草稿.txt"); File.WriteAllText(detached, "独立"); string detachedId = repository.AddPath(a, detached); repository.AddTags(detachedId, "独立标签");
        repository.DeleteReferences(new[] { new NavigationNode { GroupId = a, File = repository.GetFiles(a).Single(file => file.Id == detachedId) } });
        repository.DeleteGroup(b);
        Check(repository.GetTags(detachedId).Contains("独立标签"), "LogicalDelete_DetachedTags_AreNotErasedByUnrelatedGroupRemoval");
        string logicalGroup = repository.AddGroup("可逻辑删除的分组"), logicalChild = repository.AddGroup("下级分组", logicalGroup);
        string groupFile = Path.Combine(sourceRoot, "分组逻辑删除不动原文.txt"); File.WriteAllText(groupFile, "组内原文"); string groupFileId = repository.AddPath(logicalChild, groupFile); repository.AddTags(groupFileId, "恢复用标签");
        repository.DeleteReferences(new[] { new NavigationNode { Group = new GroupNode { Id = logicalGroup }, GroupId = logicalGroup } });
        Check(!repository.GetGroups().Any(group => group.Id == logicalGroup || group.Id == logicalChild) && File.ReadAllText(groupFile) == "组内原文" && repository.GetTags(groupFileId).Contains("恢复用标签"), "LogicalDelete_Group_RemovesHierarchyWithoutDeletingDiskOrFileTags");

        var deletion = new FileDeletionService(paths);
        var plan = deletion.Plan(new[] { new FileItem { Path = folder, IsDirectory = true }, new FileItem { Path = child }, new FileItem { Path = folder, IsDirectory = true } });
        Check(plan.Count == 1 && plan[0].Path == folder, "PhysicalDelete_ParentAndChildSelection_DeduplicatesPhysicalRoots");
        var result = deletion.Delete(plan); repository.ForgetDeletedPaths(result.Deleted);
        Check(result.Errors.Count == 0 && result.Deleted.Count == 1 && !Directory.Exists(folder) && File.ReadAllText(other) == "保留邻居", "PhysicalDelete_Directory_RemovesDiskSubtreeWithoutTouchingNeighbor");
        Check(!repository.GetFiles().Any(file => file.Path == folder || file.Path == child) && repository.GetFiles(a).Any(file => file.Path == other), "PhysicalDelete_Success_CleansReferencesUnderDeletedPaths");
        repository.AddPath(b = repository.AddGroup("物理共享组"), shared);
        plan = deletion.Plan(new[] { new FileItem { Path = shared } }); result = deletion.Delete(plan); repository.ForgetDeletedPaths(result.Deleted);
        Check(!File.Exists(shared) && !repository.GetFiles().Any(file => file.Id == sharedId), "PhysicalDelete_SharedFile_RemovesDiskAndAllGroupReferences");

        bool protectedPaths = true;
        foreach (string path in new[] { paths.Root, paths.State, paths.Cache, Path.Combine(paths.Root, "FileManagerTool.exe"), root, Path.GetPathRoot(root) })
        {
            try { deletion.Plan(new[] { new FileItem { Path = path, IsDirectory = true } }); protectedPaths = false; }
            catch (InvalidOperationException) { }
        }
        Check(protectedPaths && Directory.Exists(paths.State), "PhysicalDelete_ProtectedApplicationAndDriveRoots_AreRejected");
        string managed = Path.Combine(paths.GroupDirectory(a), "可删除新建文件.md"); File.WriteAllText(managed, "托管内容");
        result = deletion.Delete(deletion.Plan(new[] { new FileItem { Path = managed } }));
        Check(result.Errors.Count == 0 && !File.Exists(managed), "PhysicalDelete_ManagedDataFile_IsAllowed");
        string sourceDirectory = Path.Combine(sourceRoot, "关联目录物理删除"); Directory.CreateDirectory(sourceDirectory); string insideSource = Path.Combine(sourceDirectory, "内部.txt"); File.WriteAllText(insideSource, "内部");
        string sourceGroup = repository.AddGroup("关联目录组", null, sourceDirectory); repository.AddPath(sourceGroup, insideSource); repository.AddPath(sourceGroup, groupFile);
        result = deletion.Delete(deletion.Plan(new[] { new FileItem { Path = sourceDirectory, IsDirectory = true } })); repository.ForgetDeletedPaths(result.Deleted);
        Check(!Directory.Exists(sourceDirectory) && !repository.GetGroups().Any(group => group.Id == sourceGroup) && File.ReadAllText(groupFile) == "组内原文", "PhysicalDelete_AssociatedDirectory_RemovesGroupButPreservesOutsideReferencesOnDisk");
        string locked = Path.Combine(sourceRoot, "锁定文件.txt"), free = Path.Combine(sourceRoot, "普通文件.txt"); File.WriteAllText(locked, "锁定"); File.WriteAllText(free, "普通");
        plan = deletion.Plan(new[] { new FileItem { Path = locked }, new FileItem { Path = free } });
        using (var stream = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) result = deletion.Delete(plan);
        Check(result.Errors.Count == 1 && result.Deleted.Count == 1 && File.Exists(locked) && !File.Exists(free), "PhysicalDelete_LockedFile_ReportsFailureAndContinuesOtherApprovedTargets");
        string missing = Path.Combine(sourceRoot, "初次不存在.txt"); plan = deletion.Plan(new[] { new FileItem { Path = missing } }); File.WriteAllText(missing, "确认后新建，不能删除"); result = deletion.Delete(plan);
        Check(result.Errors.Count == 1 && File.Exists(missing), "PhysicalDelete_NewFileAfterConfirmation_RejectsChangedTarget");
        string replaced = Path.Combine(sourceRoot, "被替换.txt"); File.WriteAllText(replaced, "原版"); plan = deletion.Plan(new[] { new FileItem { Path = replaced } });
        File.Move(replaced, replaced + ".old"); File.WriteAllText(replaced, "新版不可删除"); result = deletion.Delete(plan);
        Check(result.Errors.Count == 1 && File.ReadAllText(replaced) == "新版不可删除", "PhysicalDelete_ReplacedFileIdentity_DoesNotDeleteNewVersion");
        string typeChange = Path.Combine(sourceRoot, "类型改变"); File.WriteAllText(typeChange, "原文件"); plan = deletion.Plan(new[] { new FileItem { Path = typeChange } }); File.Delete(typeChange); Directory.CreateDirectory(typeChange); result = deletion.Delete(plan);
        Check(result.Errors.Count == 1 && Directory.Exists(typeChange), "PhysicalDelete_ChangedType_RejectsWithoutRecursing");
        string junctionRoot = Path.Combine(sourceRoot, "含联接目录"), junctionTarget = Path.Combine(sourceRoot, "联接目标不应删除"); Directory.CreateDirectory(junctionRoot); Directory.CreateDirectory(junctionTarget); File.WriteAllText(Path.Combine(junctionTarget, "保留.txt"), "保留");
        string link = Path.Combine(junctionRoot, "link");
        using (var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + junctionTarget + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
        {
            process.StandardOutput.ReadToEnd(); process.StandardError.ReadToEnd(); process.WaitForExit();
            if (process.ExitCode == 0)
            {
                result = deletion.Delete(deletion.Plan(new[] { new FileItem { Path = junctionRoot, IsDirectory = true } }));
                Check(result.Errors.Count == 0 && !Directory.Exists(junctionRoot) && File.ReadAllText(Path.Combine(junctionTarget, "保留.txt")) == "保留", "PhysicalDelete_Junction_DoesNotTraverseExternalTarget");
            }
            else Console.WriteLine("SKIP PhysicalDelete_Junction_EnvironmentDoesNotPermitJunctionCreation");
        }
        var view = OpenDraftDocument(new FileItem { Id = "physical-draft", Path = locked }, new DraftStore(paths));
        ((LiveMarkdownEditor)view.FindName("Editor")).Text = "物理删除前未保存内容"; RunUi(() => view.PreserveDraftAsync());
        result = deletion.Delete(deletion.Plan(new[] { new FileItem { Path = locked } }));
        Check(!File.Exists(locked) && view.IsDirty && view.SearchText == "物理删除前未保存内容" && new DraftStore(paths).LoadAllAsync().GetAwaiter().GetResult().Any(draft => draft.Text == view.SearchText), "PhysicalDelete_OpenDirtyEditor_PreservesBufferAndRecoveryDraft");
        string export = Path.Combine(sourceRoot, "删除后导出.txt"); Check(view.SaveAs(export, path => { }) && File.ReadAllText(export) == "物理删除前未保存内容", "PhysicalDelete_RecoveredContent_CanBeExportedWithSaveAs"); RunUi(() => view.PreserveDraftAsync()); view.Dispose();
    }

    private static void RunOcrChecks(string root)
    {
        string arranged = OcrTextLayout.Format(new[]
        {
            new OcrTextFragment { Text = "第二行右侧", Bounds = new System.Windows.Rect(300, 51, 100, 20) },
            new OcrTextFragment { Text = "第一行左侧", Bounds = new System.Windows.Rect(10, 10, 100, 20) },
            new OcrTextFragment { Text = "第二行左侧", Bounds = new System.Windows.Rect(10, 50, 100, 20) },
            new OcrTextFragment { Text = "第一行右侧", Bounds = new System.Windows.Rect(300, 12, 100, 20) }
        });
        Check(arranged == "第一行左侧\t第一行右侧" + Environment.NewLine + "第二行左侧\t第二行右侧",
            "OcrLayout_SeparateBlocksWithBaselineOffsets_PreservesVisualRowsAndLeftToRightOrder");
        Check(OcrTextLayout.Format(new[]
        {
            new OcrTextFragment { Text = "TOP", Bounds = new System.Windows.Rect(0, 0, 40, 20) },
            new OcrTextFragment { Text = "BOTTOM", Bounds = new System.Windows.Rect(0, 25, 80, 20) },
            new OcrTextFragment { Text = "NEIGHBOR", Bounds = new System.Windows.Rect(50, 8, 80, 20) }
        }) == "TOP NEIGHBOR" + Environment.NewLine + "BOTTOM", "OcrLayout_NearbyDistinctRows_DoesNotJoinThroughOverlappingFragments");
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, 2600, 300));
            context.DrawText(new FormattedText("FILE MANAGER OCR 12345", System.Globalization.CultureInfo.InvariantCulture,
                System.Windows.FlowDirection.LeftToRight, new Typeface("Arial"), 52, Brushes.Black, 1.0), new System.Windows.Point(40, 30));
            context.DrawText(new FormattedText("文件管理器 文字识别", System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),
                System.Windows.FlowDirection.LeftToRight, new Typeface("Microsoft YaHei"), 48, Brushes.Black, 1.0), new System.Windows.Point(40, 150));
            foreach (var row in new[] { new { Text = "RIGHT ONE", Y = 30 }, new { Text = "RIGHT TWO", Y = 150 } })
                context.DrawText(new FormattedText(row.Text, System.Globalization.CultureInfo.InvariantCulture,
                    System.Windows.FlowDirection.LeftToRight, new Typeface("Arial"), 52, Brushes.Black, 1.0), new System.Windows.Point(1500, row.Y));
        }
        var image = new RenderTargetBitmap(2600, 300, 96, 96, PixelFormats.Pbgra32); image.Render(visual); image.Freeze();
        var service = new OcrService();
        var result = service.RecognizeAsync(image, OcrLanguage.ChineseAndEnglish, true, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
        string compact = new string(result.Text.Where(character => !char.IsWhiteSpace(character)).ToArray());
        Check(compact.Contains("FILEMANAGEROCR12345") && compact.Contains("文件管理器") && compact.Contains("文字识别") && result.Confidence > 0,
            "Ocr_MixedLanguageScreenshot_RecognizesChineseAndEnglishOffline");
        var lines = result.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        Check(lines.Length == 2 && lines[0].Contains("FILE MANAGER OCR 12345") && lines[0].Contains("RIGHT ONE") &&
            lines[1].Contains("RIGHT TWO"), "Ocr_SparseScreenshotWithDistantColumns_KeepsSameRowTogether");
        result = service.RecognizeAsync(image, OcrLanguage.English, false, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
        Check(result.Text.Contains("FILE MANAGER OCR 12345"), "Ocr_EnglishDocumentMode_RecognizesPrintedText");
        var blank = BitmapSource.Create(200, 100, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat((byte)255, 200 * 100 * 4).ToArray(), 200 * 4); blank.Freeze();
        Check(string.IsNullOrWhiteSpace(service.RecognizeAsync(blank, OcrLanguage.Chinese, true, System.Threading.CancellationToken.None).GetAwaiter().GetResult().Text),
            "Ocr_BlankImage_ReturnsEmptyResult");
        bool missing = false;
        try { new OcrService(Path.Combine(root, "missing-models")).RecognizeAsync(image, OcrLanguage.English, false, System.Threading.CancellationToken.None).GetAwaiter().GetResult(); }
        catch (InvalidOperationException exception) { missing = exception.Message.Contains("eng.traineddata"); }
        Check(missing, "Ocr_MissingLanguageModel_ReportsRepairInstructions");
        bool canceled = false;
        using (var cancellation = new System.Threading.CancellationTokenSource())
        {
            cancellation.Cancel();
            try { service.RecognizeAsync(image, OcrLanguage.English, false, cancellation.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { canceled = true; }
        }
        Check(canceled, "Ocr_CanceledRequest_DoesNotStartRecognition");
        bool invalid = false;
        try { OcrService.LanguageCode((OcrLanguage)100); } catch (ArgumentOutOfRangeException) { invalid = true; }
        Check(invalid, "Ocr_InvalidLanguage_RejectsUnsupportedModelName");
        string path = Path.Combine(root, "OCR 原图.png"); ScreenCaptureService.SaveImageToFile(image, path);
        var loaded = OcrService.LoadImage(path); File.Move(path, path + ".moved");
        Check(loaded.PixelWidth == 2600 && loaded.IsFrozen, "Ocr_LoadOriginalImage_PreservesResolutionAndReleasesFileLock");
        string textPath = Path.Combine(root, "OCR 文字.txt"), text = "手动校对的文字\r\nFILE MANAGER 123";
        OcrService.SaveText(textPath, text);
        Check(File.ReadAllText(textPath, Encoding.UTF8) == text && !File.ReadAllBytes(textPath).Take(3).SequenceEqual(new byte[] { 239, 187, 191 }),
            "Ocr_SaveEditedText_PreservesUnicodeAsUtf8WithoutBom");
    }

    private static void RunScreenshotEditorChecks(string root)
    {
        var source = BitmapSource.Create(200, 120, 96, 96, PixelFormats.Bgra32, null,
            Enumerable.Repeat((byte)255, 200 * 120 * 4).ToArray(), 200 * 4);
        var editor = new ScreenshotEditor(source);
        var viewport = (System.Windows.Controls.ScrollViewer)editor.Children[1];
        var zoomSurface = (System.Windows.Controls.Border)viewport.Content;
        var canvas = (System.Windows.Controls.Canvas)zoomSurface.Child;
        var annotations = (System.Collections.Generic.List<System.Windows.UIElement>)typeof(ScreenshotEditor)
            .GetField("_annotations", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(editor);
        var rectangle = new System.Windows.Shapes.Rectangle { Width = 40, Height = 30, Stroke = Brushes.Red, StrokeThickness = 3 };
        System.Windows.Controls.Canvas.SetLeft(rectangle, 20); System.Windows.Controls.Canvas.SetTop(rectangle, 20);
        var ellipse = new System.Windows.Shapes.Ellipse { Width = 40, Height = 30, Stroke = Brushes.Red, StrokeThickness = 3 };
        System.Windows.Controls.Canvas.SetLeft(ellipse, 80); System.Windows.Controls.Canvas.SetTop(ellipse, 20);
        var text = new System.Windows.Controls.TextBlock { Text = "截图文字", FontSize = 20, Foreground = Brushes.Red };
        System.Windows.Controls.Canvas.SetLeft(text, 20); System.Windows.Controls.Canvas.SetTop(text, 70);
        foreach (var annotation in new System.Windows.UIElement[] { rectangle, ellipse, text }) { canvas.Children.Add(annotation); annotations.Add(annotation); }
        byte[] baseline = null;
        foreach (double zoom in new[] { 1.0, 0.5, 2.0 })
        {
            zoomSurface.LayoutTransform = new ScaleTransform(zoom, zoom);
            editor.Measure(new System.Windows.Size(320, 240)); editor.Arrange(new System.Windows.Rect(0, 0, 320, 240)); editor.UpdateLayout();
            viewport.ScrollToHorizontalOffset(50); viewport.ScrollToVerticalOffset(30);
            var result = editor.Export();
            byte[] bytes = new byte[200 * 120 * 4]; result.CopyPixels(bytes, 200 * 4, 0);
            Check(result.PixelWidth == 200 && result.PixelHeight == 120 && result.IsFrozen &&
                (baseline == null || baseline.SequenceEqual(bytes)), "CaptureEditor_Zoom" + zoom + "AndScroll_ExportsOriginalPixelCoordinates");
            baseline = bytes;
        }
        Func<int, int, bool> isRed = (x, y) => baseline[(y * 200 + x) * 4 + 2] > 200 && baseline[(y * 200 + x) * 4 + 1] < 100;
        Check(isRed(20, 30) && isRed(100, 20) && Enumerable.Range(70, 35).Any(y => Enumerable.Range(20, 90).Any(x => isRed(x, y))),
            "CaptureEditor_RectangleEllipseAndText_AppearInExport");
        string path = Path.Combine(root, "标注截图.png");
        ScreenCaptureService.SaveImageToFile(editor.Export(), path);
        var decoded = new BitmapImage(); decoded.BeginInit(); decoded.CacheOption = BitmapCacheOption.OnLoad; decoded.UriSource = new Uri(path); decoded.EndInit();
        byte[] saved = new byte[200 * 120 * 4]; decoded.CopyPixels(saved, 200 * 4, 0);
        Check(decoded.PixelWidth == 200 && decoded.PixelHeight == 120 && baseline.SequenceEqual(saved), "CaptureEditor_SaveAnnotatedPng_PreservesOriginalDimensionsAndAnnotations");
        var tools = (System.Windows.Controls.WrapPanel)editor.Children[0];
        var undo = tools.Children.OfType<System.Windows.Controls.Button>().Single(button => (string)button.Content == "撤销");
        for (int i = 0; i < 3; i++) undo.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(object.ReferenceEquals(editor.Export(), source) && canvas.Children.Count == 1, "CaptureEditor_UndoAllAnnotations_RestoresOriginalImage");
    }

    private sealed class ImageHttpHandler : System.Net.Http.HttpMessageHandler
    {
        public int Requests;
        public byte[] Bytes;
        public System.Net.HttpStatusCode Status = System.Net.HttpStatusCode.OK;
        public long? AdvertisedLength;
        public bool WaitForCancellation;
        protected override async System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, System.Threading.CancellationToken cancellation)
        {
            System.Threading.Interlocked.Increment(ref Requests);
            if (WaitForCancellation) await System.Threading.Tasks.Task.Delay(System.Threading.Timeout.Infinite, cancellation);
            var response = new System.Net.Http.HttpResponseMessage(Status) { Content = new System.Net.Http.ByteArrayContent(Bytes) };
            if (AdvertisedLength != null) response.Content.Headers.ContentLength = AdvertisedLength;
            return response;
        }
    }

    private static void RunMarkdownImageChecks(string root)
    {
        string folder = Path.Combine(root, "Markdown 图片"); Directory.CreateDirectory(folder);
        string imagePath = Path.Combine(folder, "截图 空格.png"), notePath = Path.Combine(folder, "笔记.md");
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(80, 40, 96, 96, PixelFormats.Bgra32, null, new byte[80 * 40 * 4], 80 * 4)));
        using (var stream = File.Create(imagePath)) encoder.Save(stream);
        byte[] bytes = File.ReadAllBytes(imagePath);
        string source = "😀 ![截图](<截图%20空格.png>)\n![](https://example.invalid/image.png)\n![参照][pic]\n\n[pic]: https://example.invalid/reference.jpg\n";
        var layout = MarkdownLiveLayout.Parse(source);
        var images = layout.Concealments.Where(token => token.ImageUrl != null).ToArray();
        Check(images.Length == 3 && images[0].ImageUrl == "截图%20空格.png" && images[0].ImageAlt == "截图" && images[1].ImageAlt == "" && images[2].ImageUrl == "https://example.invalid/reference.jpg", "MarkdownImages_InlineEmptyAltAndReferenceSyntax_ProduceImageTokens");
        Check(images.All(token => source.Substring(token.Start, token.Length).StartsWith("![")) && layout.Concealments.Zip(layout.Concealments.Skip(1), (left, right) => left.Start + left.Length <= right.Start).All(valid => valid), "MarkdownImages_UnicodeOffsets_ConsumeExactSyntaxWithoutOverlappingTokens");
        Check(!MarkdownLiveLayout.Parse("```md\n![不要加载](https://example.invalid/code.png)\n```\n`![也不加载](a.png)`").Concealments.Any(token => token.ImageUrl != null), "MarkdownImages_CodeBlocksAndInlineCode_DoNotLoadImages");
        Check(MarkdownImageService.Resolve("截图%20空格.png", notePath).LocalPath == imagePath, "MarkdownImages_RelativeEscapedPath_ResolvesAgainstNoteFolder");
        Check(MarkdownImageService.Resolve(imagePath, notePath).LocalPath == imagePath && MarkdownImageService.Resolve("https://example.invalid/a.png", notePath).Scheme == "https", "MarkdownImages_AbsoluteFileAndHttps_AreAccepted");
        bool unsupported = false;
        try { MarkdownImageService.Resolve("ftp://example.invalid/image.png", notePath); } catch (InvalidDataException) { unsupported = true; }
        Check(unsupported, "MarkdownImages_UnsupportedProtocol_IsRejected");
        using (var service = new MarkdownImageService())
        {
            var result = service.LoadAsync("截图%20空格.png", notePath).GetAwaiter().GetResult();
            Check(result.Image != null && result.Image.PixelWidth == 80 && result.Image.PixelHeight == 40 && result.Image.IsFrozen, "MarkdownImages_LocalPng_LoadsFrozenBitmapOffUiThread");
            File.Move(imagePath, imagePath + ".moved");
            Check(result.Image.PixelWidth == 80 && File.Exists(imagePath + ".moved"), "MarkdownImages_LoadedBitmap_DoesNotKeepSourceFileLocked");
            File.Move(imagePath + ".moved", imagePath);
            result = service.LoadAsync("missing.png", notePath).GetAwaiter().GetResult();
            Check(result.Image == null && !string.IsNullOrWhiteSpace(result.Error), "MarkdownImages_MissingFile_ReturnsDisplayableFailure");
        }
        var handler = new ImageHttpHandler { Bytes = bytes };
        using (var client = new System.Net.Http.HttpClient(handler))
        using (var service = new MarkdownImageService(client))
        {
            var one = service.LoadAsync("https://example.invalid/image.png", notePath);
            var two = service.LoadAsync("https://example.invalid/image.png", notePath);
            var result = one.GetAwaiter().GetResult();
            Check(object.ReferenceEquals(one, two) && result.Image?.PixelWidth == 80 && handler.Requests == 1, "MarkdownImages_HttpFetch_CachesRepeatedImageRequests");
            service.Clear(); result = service.LoadAsync("https://example.invalid/image.png", notePath).GetAwaiter().GetResult();
            Check(result.Image != null && handler.Requests == 2, "MarkdownImages_ReloadImages_FetchesAgain");
            handler.Status = System.Net.HttpStatusCode.NotFound;
            result = service.LoadAsync("http://example.invalid/missing.png", notePath).GetAwaiter().GetResult();
            Check(result.Image == null && !string.IsNullOrEmpty(result.Error), "MarkdownImages_HttpNotFound_ReturnsFailureWithoutThrowingIntoEditor");
            handler.Status = System.Net.HttpStatusCode.OK; handler.AdvertisedLength = MarkdownImageService.MaximumBytes + 1;
            result = service.LoadAsync("https://example.invalid/too-large.png", notePath).GetAwaiter().GetResult();
            Check(result.Image == null && result.Error.Contains("16 MB"), "MarkdownImages_OversizedDownload_IsRejectedBeforeDecoding");
            handler.AdvertisedLength = null; handler.Bytes = Encoding.UTF8.GetBytes("<html>not an image</html>");
            result = service.LoadAsync("https://example.invalid/not-image", notePath).GetAwaiter().GetResult();
            Check(result.Image == null && !string.IsNullOrEmpty(result.Error), "MarkdownImages_NonImageResponse_ProducesFailurePlaceholder");
        }
        handler = new ImageHttpHandler { Bytes = bytes, WaitForCancellation = true };
        using (var client = new System.Net.Http.HttpClient(handler))
        {
            var service = new MarkdownImageService(client);
            var pending = service.LoadAsync("https://example.invalid/slow.png", notePath);
            service.Dispose();
            Check(pending.GetAwaiter().GetResult().Image == null, "MarkdownImages_CloseDocument_CancelsPendingDownload");
        }
        string largePath = Path.Combine(folder, "large.png");
        encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2000, 1000, 96, 96, PixelFormats.Bgra32, null, new byte[2000 * 1000 * 4], 2000 * 4)));
        using (var stream = File.Create(largePath)) encoder.Save(stream);
        using (var service = new MarkdownImageService())
        {
            var result = service.LoadAsync(largePath, notePath).GetAwaiter().GetResult();
            Check(result.Image != null && result.Image.PixelWidth == 1200 && result.Image.PixelHeight == 600, "MarkdownImages_LargeBitmap_DownscalesToBoundedPreviewSize");
        }
        var view = LoadSearchDocument(notePath, "正文\n");
        var editor = (LiveMarkdownEditor)view.FindName("Editor");
        Check(editor.DocumentPath == notePath, "MarkdownImages_DocumentView_SuppliesNotePathToEditor");
        view.InsertScreenshot(imagePath, editor.Text.Length);
        var imageToken = MarkdownLiveLayout.Parse(editor.Text).Concealments.Single(token => token.ImageUrl != null);
        using (var service = new MarkdownImageService())
            Check(service.LoadAsync(imageToken.ImageUrl, notePath).GetAwaiter().GetResult().Image != null, "MarkdownImages_InsertScreenshot_EscapedUnicodeReferenceLoadsActualImage");
        Check(editor.TextArea.Caret.Line > editor.Document.GetLineByOffset(imageToken.Start).LineNumber, "MarkdownImages_InsertScreenshot_MovesCaretPastImageSoItCanRender");
        string before = editor.Text;
        editor.RefreshImages(); editor.TextArea.Caret.Line = 1;
        Check(editor.Text == before && view.IsDirty, "MarkdownImages_RefreshAndCaretMovement_PreserveSourceAndUnsavedContent");
        string movedNote = Path.Combine(root, "另存为图片笔记.md");
        Check(view.SaveAs(movedNote, path => { }) && editor.DocumentPath == movedNote, "MarkdownImages_SaveAs_UpdatesImageResolutionBasePath");
        view.Dispose();
    }

    private static void AddXml(ZipArchive archive, string name, string xml)
    {
        using (var writer = new StreamWriter(archive.CreateEntry(name).Open(), Encoding.UTF8)) writer.Write(xml);
    }
}

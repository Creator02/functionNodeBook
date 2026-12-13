using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Input;
using System.Windows.Media;

namespace FileManagerTool.Services
{
    public sealed class AppPreferences
    {
        public static readonly string[] Actions = { "New", "Save", "SaveAs", "Close", "Refresh", "Capture" };
        public static readonly string[] Labels = { "新建笔记", "保存", "另存为", "关闭标签页", "刷新列表", "全局截图" };
        private static readonly string[] Defaults = { "Ctrl+N", "Ctrl+S", "Ctrl+Shift+S", "Ctrl+W", "F5", "Ctrl+Alt+S" };
        public string Background { get; set; } = "#F4F6FA";
        public string ScreenshotDirectory { get; set; }
        public Dictionary<string, string> Shortcuts { get; } = new Dictionary<string, string>();

        public AppPreferences() { for (int i = 0; i < Actions.Length; i++) Shortcuts[Actions[i]] = Defaults[i]; }
        public static KeyGesture ParseShortcut(string text)
        {
            var gesture = (KeyGesture)new KeyGestureConverter().ConvertFromInvariantString(text.Trim());
            if (gesture == null || gesture.Key == Key.None || (gesture.Modifiers & ModifierKeys.Windows) != 0)
                throw new ArgumentException("请输入有效快捷键，不支持 Windows 键。");
            if (gesture.Modifiers == ModifierKeys.None && (gesture.Key < Key.F1 || gesture.Key > Key.F24))
                throw new ArgumentException("普通按键须搭配 Ctrl 或 Alt。");
            if (gesture.Modifiers == ModifierKeys.Shift && !IsFunctionKey(gesture.Key) || gesture.Modifiers == ModifierKeys.Control &&
                new[] { Key.A, Key.C, Key.V, Key.X, Key.Z, Key.Y, Key.F, Key.H }.Contains(gesture.Key))
                throw new ArgumentException("请保留选择、复制、粘贴、撤销和查找替换等编辑快捷键。");
            if ((gesture.Modifiers & ModifierKeys.Alt) != 0 && gesture.Key == Key.F4)
                throw new ArgumentException("Alt+F4 为系统关闭快捷键。");
            return gesture;
        }
        public static bool IsFunctionKey(Key key) => key >= Key.F1 && key <= Key.F24;

        public static string CaptureShortcut(Key key, ModifierKeys modifiers)
        {
            if (new[] { Key.None, Key.LeftCtrl, Key.RightCtrl, Key.LeftAlt, Key.RightAlt, Key.LeftShift, Key.RightShift, Key.LWin, Key.RWin, Key.System, Key.ImeProcessed, Key.DeadCharProcessed }.Contains(key))
                return null;
            string text = new KeyGestureConverter().ConvertToInvariantString(new KeyGesture(key, modifiers));
            return new KeyGestureConverter().ConvertToInvariantString(ParseShortcut(text));
        }
        public void Validate()
        {
            var color = (Color)ColorConverter.ConvertFromString(Background);
            if (color.A != 255) throw new ArgumentException("背景颜色必须不透明，例如 #F4F6FA。");
            var used = new HashSet<string>();
            foreach (string action in Actions)
            {
                var gesture = ParseShortcut(Shortcuts[action]);
                string normalized = new KeyGestureConverter().ConvertToInvariantString(gesture);
                if (!used.Add(normalized)) throw new ArgumentException("快捷键不能重复。");
                Shortcuts[action] = normalized;
            }
            if (!string.IsNullOrWhiteSpace(ScreenshotDirectory))
            {
                if (!Path.IsPathRooted(ScreenshotDirectory)) throw new ArgumentException("请选择截图保存文件夹的完整路径。");
                ScreenshotDirectory = Path.GetFullPath(ScreenshotDirectory);
            }
            else ScreenshotDirectory = null;
        }
        public static AppPreferences Load(LibraryRepository repository)
        {
            var result = new AppPreferences();
            result.Background = repository.GetSetting("appearance.background") ?? result.Background;
            result.ScreenshotDirectory = repository.GetSetting("screenshotDirectory");
            foreach (string action in Actions) result.Shortcuts[action] = repository.GetSetting("shortcut." + action) ?? result.Shortcuts[action];
            try { result.Validate(); return result; } catch { return new AppPreferences(); }
        }
        public void Save(LibraryRepository repository)
        {
            Validate();
            var values = new Dictionary<string, string> { { "appearance.background", Background }, { "screenshotDirectory", ScreenshotDirectory } };
            foreach (string action in Actions) values.Add("shortcut." + action, Shortcuts[action]);
            repository.SetSettings(values);
        }
        public bool Matches(string action, Key key, ModifierKeys modifiers)
        {
            var gesture = ParseShortcut(Shortcuts[action]);
            return gesture.Key == key && gesture.Modifiers == modifiers;
        }
    }
}

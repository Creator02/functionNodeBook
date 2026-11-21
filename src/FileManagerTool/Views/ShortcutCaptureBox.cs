using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FileManagerTool.Services;

namespace FileManagerTool.Views
{
    public sealed class ShortcutCaptureBox : TextBox
    {
        private string _previous;
        public event Action<string> CaptureHint;

        public ShortcutCaptureBox()
        {
            IsReadOnly = true;
            IsUndoEnabled = false;
            AllowDrop = false;
            Cursor = Cursors.Hand;
            ToolTip = "点击后直接按快捷键，例如 F1、F2、Ctrl+S；Tab 切换，Esc 还原。";
            ContextMenu = new ContextMenu();
            InputMethod.SetIsInputMethodEnabled(this, false);
            DataObject.AddPastingHandler(this, (sender, args) => args.CancelCommand());
            GotKeyboardFocus += (sender, args) =>
            {
                _previous = Text;
                SelectAll();
                CaptureHint?.Invoke("请直接按快捷键，支持 F1–F24。Tab 切换，Esc 还原本次录入。");
            };
            PreviewTextInput += (sender, args) => args.Handled = true;
        }

        public bool RecordShortcut(Key key, ModifierKeys modifiers)
        {
            try
            {
                string text = AppPreferences.CaptureShortcut(key, modifiers);
                if (text == null) return false;
                Text = text;
                SelectAll();
                CaptureHint?.Invoke("已录入 " + text + "。点击“应用”保存设置。");
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException || exception is NotSupportedException)
            {
                CaptureHint?.Invoke("此按键不能作为快捷键；请使用 F1–F24 或 Ctrl / Alt 组合键，并保留编辑快捷键。");
                return false;
            }
        }

        protected override void OnPreviewKeyDown(KeyEventArgs args)
        {
            Key key = args.Key == Key.System ? args.SystemKey : args.Key == Key.ImeProcessed ? args.ImeProcessedKey : args.Key;
            if (key == Key.Tab && (Keyboard.Modifiers == ModifierKeys.None || Keyboard.Modifiers == ModifierKeys.Shift))
            {
                base.OnPreviewKeyDown(args);
                return;
            }
            args.Handled = true;
            if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
            {
                Text = _previous ?? Text;
                CaptureHint?.Invoke("已还原本次录入。Tab 切换到其他设置。");
                return;
            }
            if (!args.IsRepeat) RecordShortcut(key, Keyboard.Modifiers);
        }
    }
}

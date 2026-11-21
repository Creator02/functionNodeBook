using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;

namespace FileManagerTool.Services
{
    public sealed class HotkeyService : IDisposable
    {
        private const int Id = 0x4611;
        private readonly IntPtr _handle;
        private readonly HwndSource _source;
        public event Action Pressed;
        public bool Registered { get; private set; }
        private KeyGesture _gesture;
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr window, int id);

        public HotkeyService(Window window, KeyGesture gesture)
        {
            _handle = new WindowInteropHelper(window).Handle;
            _source = HwndSource.FromHwnd(_handle);
            _source.AddHook(HandleMessage);
            TryUpdate(gesture);
        }

        public bool TryUpdate(KeyGesture gesture)
        {
            if (Registered && _gesture.Key == gesture.Key && _gesture.Modifiers == gesture.Modifiers) return true;
            var previous = _gesture;
            if (Registered) UnregisterHotKey(_handle, Id);
            Registered = RegisterHotKey(_handle, Id, (uint)gesture.Modifiers | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(gesture.Key));
            if (Registered) { _gesture = gesture; return true; }
            if (previous != null) Registered = RegisterHotKey(_handle, Id, (uint)previous.Modifiers | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(previous.Key));
            return false;
        }

        private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x0312 && wParam.ToInt32() == Id) { handled = true; if (Registered) Pressed?.Invoke(); }
            return IntPtr.Zero;
        }

        public void Suspend()
        {
            if (Registered) UnregisterHotKey(_handle, Id);
            Registered = false;
        }

        public void Dispose()
        {
            if (Registered) UnregisterHotKey(_handle, Id);
            _source.RemoveHook(HandleMessage);
        }
    }
}

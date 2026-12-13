using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace FileManagerTool.Models
{
    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Notify([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public sealed class GroupNode : ObservableObject
    {
        private bool _isSelected;
        public string Id { get; set; }
        public string ParentId { get; set; }
        public string Name { get; set; }
        public string SourcePath { get; set; }
        public bool IsSelected { get => _isSelected; set { _isSelected = value; Notify(); } }
        public string DisplayName => string.IsNullOrEmpty(SourcePath) ? Name : Name + "  ↗";
        public ObservableCollection<GroupNode> Children { get; } = new ObservableCollection<GroupNode>();
    }

    public sealed class FileItem : ObservableObject
    {
        public string Id { get; set; }
        public string Path { get; set; }
        public string Identity { get; set; }
        public bool Managed { get; set; }
        public bool IsDirectory { get; set; }
        public string Tags { get; set; }
        public string GroupName { get; set; }
        public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/'));
        public string Kind => IsDirectory ? "文件夹" : System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();
        public string Storage => Managed ? "工具内保存" : "原位置文件";
        public bool Exists => IsDirectory ? Directory.Exists(Path) : File.Exists(Path);
        public string Availability => Exists ? "可用" : "暂时找不到文件";
    }
}

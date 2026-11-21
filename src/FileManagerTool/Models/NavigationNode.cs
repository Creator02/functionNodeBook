using System.Collections.ObjectModel;

namespace FileManagerTool.Models
{
    public sealed class NavigationNode : ObservableObject
    {
        private bool _isSelected;
        private bool _isMultiSelected;
        private bool _isExpanded;
        public GroupNode Group { get; set; }
        public FileItem File { get; set; }
        public string GroupId { get; set; }
        public bool IsPlaceholder { get; set; }
        public bool NeedsDirectoryLoad { get; set; }
        public string Key => Group != null ? "group:" + Group.Id : File != null ? GroupId + ":" + File.Id : "placeholder";
        public string Name => Group != null ? Group.DisplayName : File != null ? File.Name : "加载中…";
        public string Icon => Group != null || File?.IsDirectory == true ? "▸" : "·";
        public string ToolTip => Group?.SourcePath ?? File?.Path;
        public bool IsSelected { get => _isSelected; set { _isSelected = value; Notify(); } }
        public bool IsMultiSelected { get => _isMultiSelected; set { if (_isMultiSelected != value) { _isMultiSelected = value; Notify(); } } }
        public bool IsExpanded { get => _isExpanded; set { _isExpanded = value; Notify(); } }
        public ObservableCollection<NavigationNode> Children { get; } = new ObservableCollection<NavigationNode>();
    }
}

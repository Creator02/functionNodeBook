using System.Collections.ObjectModel;
using FileManagerTool.Models;

namespace FileManagerTool.ViewModels
{
    public sealed class MainWindowViewModel : ObservableObject
    {
        private string _title = "我的文件";
        private string _status = "就绪";
        public ObservableCollection<NavigationNode> Roots { get; } = new ObservableCollection<NavigationNode>();
        public string Title { get => _title; set { _title = value; Notify(); } }
        public string Status { get => _status; set { _status = value; Notify(); } }
    }
}

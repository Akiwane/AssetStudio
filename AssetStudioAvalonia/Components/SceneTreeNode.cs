using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace AssetStudioAvalonia
{
    /// <summary>
    /// 场景层级节点，替代 WinForm TreeNode，供 Avalonia TreeView 绑定。
    /// </summary>
    public class SceneTreeNode : INotifyPropertyChanged
    {
        private bool _isChecked;
        private bool _isExpanded;
        private bool _isSelected;

        public string Text { get; set; }
        public SceneTreeNode Parent { get; set; }
        public ObservableCollection<SceneTreeNode> Nodes { get; } = new ObservableCollection<SceneTreeNode>();

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked == value)
                    return;
                _isChecked = value;
                OnPropertyChanged();
            }
        }

        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (_isExpanded == value)
                    return;
                _isExpanded = value;
                OnPropertyChanged();
            }
        }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                    return;
                _isSelected = value;
                OnPropertyChanged();
            }
        }

        public string FullPath
        {
            get
            {
                if (Parent == null || string.IsNullOrEmpty(Parent.FullPath))
                    return Text;
                return Parent.FullPath + Path.DirectorySeparatorChar + Text;
            }
        }

        public SceneTreeNode(string text)
        {
            Text = text;
        }

        public void Add(SceneTreeNode child)
        {
            child.Parent = this;
            Nodes.Add(child);
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

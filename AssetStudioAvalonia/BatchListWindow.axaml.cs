using Avalonia.Controls;
using Avalonia.Interactivity;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace AssetStudioAvalonia
{
    public partial class BatchListWindow : Window
    {
        public ObservableCollection<BatchTransparentItem> VisibleItems { get; } = new ObservableCollection<BatchTransparentItem>();

        private readonly List<AssetItem> _selectedAssets;
        private BatchTransparentFile _file;

        public BatchListWindow() : this(null)
        {
        }

        public BatchListWindow(IEnumerable<AssetItem> selectedAssets)
        {
            _selectedAssets = selectedAssets?.ToList() ?? new List<AssetItem>();
            InitializeComponent();
            DataContext = this;
            _file = BatchTransparentFile.Load();
            RefreshVisible();
        }

        private void FilterBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshVisible();

        private void RefreshVisible()
        {
            var keyword = FilterBox?.Text ?? "";
            VisibleItems.Clear();
            foreach (var item in _file.Items)
            {
                if (string.IsNullOrEmpty(keyword)
                    || (item.Name ?? "").IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    VisibleItems.Add(item);
            }
        }

        private void AddSelected_Click(object sender, RoutedEventArgs e)
        {
            var added = 0;
            foreach (var asset in _selectedAssets)
            {
                if (TextureDiskPatch.IsImageAsset(asset) && _file.TryAdd(asset))
                    added++;
            }
            RefreshVisible();
            Title = added > 0 ? $"管理批量处理列表（已添加 {added}）" : "管理批量处理列表";
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            var selected = ItemGrid.SelectedItems.OfType<BatchTransparentItem>().ToList();
            foreach (var item in selected)
                _file.Items.Remove(item);
            RefreshVisible();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            _file.Save();
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    }
}

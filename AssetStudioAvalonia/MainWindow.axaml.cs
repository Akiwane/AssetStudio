using AssetStudio;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CubismLive2DExtractor;
using Newtonsoft.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;
using static AssetStudioAvalonia.Studio;
using Object = AssetStudio.Object;

namespace AssetStudioAvalonia
{
    public partial class MainWindow : Window
    {
        public ObservableCollection<SceneTreeNode> SceneRoots { get; } = new ObservableCollection<SceneTreeNode>();
        public ObservableCollection<AssetItem> VisibleAssets { get; } = new ObservableCollection<AssetItem>();
        public ObservableCollection<TypeTreeItem> ClassItems { get; } = new ObservableCollection<TypeTreeItem>();

        public ObservableCollection<SceneTreeNode> DumpRoots { get; } = new ObservableCollection<SceneTreeNode>();

        private readonly List<SceneTreeNode> _treeSearchHits = new List<SceneTreeNode>();
        private int _treeSearchIndex;
        private readonly System.Timers.Timer _filterTimer;
        private readonly HashSet<string> _checkedFilterTypes = new HashSet<string>();
        private AssetItem _lastSelectedItem;
        private string _openDirectoryBackup = string.Empty;
        private string _saveDirectoryBackup = string.Empty;
        private string _guiTitle;
        private GUILogger _logger;
        private Bitmap _previewBitmap;
        private readonly bool[] _textureChannels = { true, true, true, true };
        private FMOD.System _fmodSystem;
        private FMOD.Sound _fmodSound;
        private FMOD.Channel _fmodChannel;
        private FMOD.MODE _fmodLoopMode = FMOD.MODE.LOOP_OFF;
        private byte[] _soundBuff;
        private uint _fmodLenMs;
        private float _fmodVolume = 0.8f;
        private readonly DispatcherTimer _audioTimer;
        private bool _fmodReady;

        public MainWindow()
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("en-US");
            InitializeComponent();
            DataContext = this;

            var appAssembly = typeof(Program).Assembly.GetName();
            _guiTitle = $"{appAssembly.Name} v{appAssembly.Version}";
            Title = _guiTitle;

            DisplayAllMenu.IsChecked = Settings.Default.displayAll;
            EnablePreviewMenu.IsChecked = Settings.Default.enablePreview;
            DisplayInfoMenu.IsChecked = Settings.Default.displayInfo;
            BuildTreeMenu.IsChecked = Settings.Default.buildTreeStructure;
            UseTypeTreeMenu.IsChecked = Settings.Default.useTypetreeLoading;
            MeshLazyLoadMenu.IsChecked = Settings.Default.meshLazyLoad;
            DecompressToDiskMenu.IsChecked = Settings.Default.decompressToDisk;
            FileLoggerMenu.IsChecked = Settings.Default.useFileLogger;
            ShowConsoleMenu.IsChecked = Settings.Default.showConsole;
            ShowDebugMsgMenu.IsChecked = false;
            UseDumpTreeMenu.IsChecked = Settings.Default.useDumpTreeView;
            AutoPlayAudioMenu.IsChecked = Settings.Default.autoplayAudio;
            DumpTree.IsVisible = Settings.Default.useDumpTreeView;
            DumpBox.IsVisible = !Settings.Default.useDumpTreeView;

            assetsManager.Options.BundleOptions.DecompressToDisk = Settings.Default.decompressToDisk;
            assetsManager.LoadViaTypeTree = Settings.Default.useTypetreeLoading;
            assetsManager.MeshLazyLoad = Settings.Default.meshLazyLoad;
            InitFbx(Settings.Default.fbxSettings);

            _logger = new GUILogger(UpdateStatus, msg =>
                Dispatcher.UIThread.Post(() => { _ = MessageBox(this, "Error", msg); }));
            Logger.Default = _logger;
            _logger.UseFileLogger = Settings.Default.useFileLogger;
            _logger.ShowConsole = Settings.Default.showConsole;
            Progress.Default = new Progress<int>(SetProgress);
            StatusStripUpdate = UpdateStatus;

            RequestAssemblyFolder = () =>
            {
                if (Dispatcher.UIThread.CheckAccess())
                    return null;
                return Dispatcher.UIThread.InvokeAsync(() => PickFolderAsync()).GetAwaiter().GetResult();
            };

            _filterTimer = new System.Timers.Timer(500) { AutoReset = false };
            _filterTimer.Elapsed += (_, _) => Dispatcher.UIThread.Post(() => ApplyAssetFilter());
            _audioTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _audioTimer.Tick += AudioTimer_Tick;
            FmodInit();
            SessionFileBackup.DeleteOrphanTempUnpackDirs();
            Closed += (_, _) =>
            {
                FmodReset();
                // 先关掉已加载文件句柄，再删自动解压临时目录。
                assetsManager.Clear();
                SessionFileBackup.DeleteSessionFiles();
            };

            AddHandler(DragDrop.DragOverEvent, (_, e) =>
            {
                e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;
            });
            AddHandler(DragDrop.DropEvent, async (_, e) =>
            {
                var files = e.Data.GetFiles();
                if (files == null)
                    return;
                var paths = files.Select(x => x.TryGetLocalPath()).Where(x => !string.IsNullOrEmpty(x)).ToList();
                await LoadPathsAsync(paths);
            });
        }

        /// <summary>
        /// 初始化 FBX 导出选项，空配置则写入默认值。
        /// </summary>
        private static void InitFbx(string base64String)
        {
            if (string.IsNullOrEmpty(base64String))
            {
                FbxSettings = new Fbx.Settings();
                Settings.Default.fbxSettings = FbxSettings.ToBase64();
                Settings.Default.Save();
            }
            else
            {
                FbxSettings = Fbx.Settings.FromBase64(base64String);
            }
        }

        private void UpdateStatus(string text)
        {
            Dispatcher.UIThread.Post(() => StatusText.Text = text);
        }

        private void SetProgress(int value)
        {
            Dispatcher.UIThread.Post(() =>
            {
                StatusProgress.Value = Math.Clamp(value, 0, 100);
                ProgressLabel.Text = value > 0 ? $"{value}%" : "";
            });
        }

        private async Task<string> PickFolderAsync(string title = "Select folder")
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false
            });
            return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        }

        private async Task<IReadOnlyList<string>> PickFilesAsync(string title)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = true
            });
            return files.Select(x => x.TryGetLocalPath()).Where(x => !string.IsNullOrEmpty(x)).ToList();
        }

        private async void LoadFile_Click(object sender, RoutedEventArgs e)
        {
            var paths = await PickFilesAsync("Load file");
            if (paths.Count > 0)
                await LoadPathsAsync(paths.ToList());
        }

        private async void LoadFolder_Click(object sender, RoutedEventArgs e)
        {
            var folder = await PickFolderAsync("Load folder");
            if (!string.IsNullOrEmpty(folder))
                await LoadPathsAsync(new List<string> { folder });
        }

        private async void ExtractFile_Click(object sender, RoutedEventArgs e)
        {
            var files = await PickFilesAsync("Extract file");
            if (files.Count == 0)
                return;
            var save = await PickFolderAsync("Select the save folder");
            if (string.IsNullOrEmpty(save))
                return;
            var count = await Task.Run(() => ExtractFile(files.ToArray(), save));
            Logger.Info($"Finished extracting {count} files.");
        }

        private async void ExtractFolder_Click(object sender, RoutedEventArgs e)
        {
            var src = await PickFolderAsync("Extract folder");
            if (string.IsNullOrEmpty(src))
                return;
            var save = await PickFolderAsync("Select the save folder");
            if (string.IsNullOrEmpty(save))
                return;
            var count = await Task.Run(() => ExtractFolder(src, save));
            Logger.Info($"Finished extracting {count} files.");
        }

        /// <summary>
        /// 加载文件或文件夹并构建资产列表与场景树。
        /// </summary>
        private async Task LoadPathsAsync(List<string> pathList)
        {
            assetsManager.LoadOptionFiles(pathList);
            if (pathList.Count == 0)
                return;
            ResetForm();
            await Task.Run(() => assetsManager.LoadFilesAndFolders(out _openDirectoryBackup, pathList));
            _saveDirectoryBackup = _openDirectoryBackup;
            await BuildAssetStructures();
        }

        private async Task BuildAssetStructures()
        {
            if (assetsManager.AssetsFileList.Count == 0)
            {
                Logger.Info("No Unity file can be loaded.");
                return;
            }

            var (productName, treeNodeCollection) = await Task.Run(BuildAssetData);
            var typeMap = await Task.Run(BuildClassStructure);
            productName = string.IsNullOrEmpty(productName) ? "no productName" : productName;

            var serializedFile = assetsManager.AssetsFileList[0];
            var tuanjieString = serializedFile.version.IsTuanjie ? " - Tuanjie Engine" : "";
            Title = $"{_guiTitle} - {productName} - {serializedFile.version} - {serializedFile.targetPlatformString}{tuanjieString}";

            SceneRoots.Clear();
            foreach (var node in treeNodeCollection)
                SceneRoots.Add(node);

            VisibleAssets.Clear();
            foreach (var asset in visibleAssets)
                VisibleAssets.Add(asset);

            ClassItems.Clear();
            foreach (var version in typeMap)
            {
                foreach (var uclass in version.Value)
                    ClassItems.Add(uclass.Value);
            }

            RebuildFilterTypeMenu();

            var log = $"Finished loading {assetsManager.AssetsFileList.Count} file(s) with {visibleAssets.Count} exportable assets";
            var unityVer = assetsManager.AssetsFileList[0].version;
            var m_ObjectsCount = unityVer > 2020
                ? assetsManager.AssetsFileList.Sum(x => x.m_Objects.LongCount(y => y.classID != (int)ClassIDType.Shader))
                : assetsManager.AssetsFileList.Sum(x => x.m_Objects.Count);
            var objectsCount = assetsManager.AssetsFileList.Sum(x => x.Objects.Count);
            if (m_ObjectsCount != objectsCount)
                log += $" and {m_ObjectsCount - objectsCount} assets failed to read";
            Logger.Info(log);
        }

        private void RebuildFilterTypeMenu()
        {
            while (FilterTypeMenu.Items.Count > 1)
                FilterTypeMenu.Items.RemoveAt(1);
            _checkedFilterTypes.Clear();
            FilterAllMenu.IsChecked = true;

            var types = new SortedSet<string>(exportableAssets.Select(x => x.TypeString));
            if (l2dModelDict.Count > 0)
                types.Add("MonoBehaviour (Live2D Model)");
            foreach (var typeString in types)
            {
                var item = new MenuItem
                {
                    Header = typeString,
                    ToggleType = MenuItemToggleType.CheckBox,
                    Tag = typeString
                };
                item.Click += FilterType_Click;
                FilterTypeMenu.Items.Add(item);
            }
        }

        private void ResetForm()
        {
            if (assetsManager.AssetsFileList.Count > 0)
                Logger.Info("Resetting program...");

            Title = _guiTitle;
            assetsManager.Clear();
            assemblyLoader.Clear();
            exportableAssets.Clear();
            visibleAssets.Clear();
            l2dModelDict.Clear();
            SceneRoots.Clear();
            VisibleAssets.Clear();
            ClassItems.Clear();
            DumpRoots.Clear();
            _lastSelectedItem = null;
            ClearPreview();
        }

        private void DisplayAll_Click(object sender, RoutedEventArgs e)
        {
            Settings.Default.displayAll = DisplayAllMenu.IsChecked == true;
            Settings.Default.Save();
        }

        private void UseTypeTree_Click(object sender, RoutedEventArgs e)
        {
            var enabled = UseTypeTreeMenu.IsChecked == true;
            assetsManager.LoadViaTypeTree = enabled;
            Settings.Default.useTypetreeLoading = enabled;
            Settings.Default.Save();
        }

        private void MeshLazyLoad_Click(object sender, RoutedEventArgs e)
        {
            var enabled = MeshLazyLoadMenu.IsChecked == true;
            assetsManager.MeshLazyLoad = enabled;
            Settings.Default.meshLazyLoad = enabled;
            Settings.Default.Save();
        }

        private void EnablePreview_Click(object sender, RoutedEventArgs e)
        {
            Settings.Default.enablePreview = EnablePreviewMenu.IsChecked == true;
            Settings.Default.Save();
            if (Settings.Default.enablePreview)
                PreviewAsset(_lastSelectedItem);
            else
                ClearPreview();
        }

        private void DisplayInfo_Click(object sender, RoutedEventArgs e)
        {
            Settings.Default.displayInfo = DisplayInfoMenu.IsChecked == true;
            Settings.Default.Save();
            if (Settings.Default.displayInfo)
                ShowAssetInfo(_lastSelectedItem);
            else
                AssetInfoText.IsVisible = false;
        }

        private void BuildTree_Click(object sender, RoutedEventArgs e)
        {
            Settings.Default.buildTreeStructure = BuildTreeMenu.IsChecked == true;
            Settings.Default.Save();
        }

        private void DecompressToDisk_Click(object sender, RoutedEventArgs e)
        {
            var enabled = DecompressToDiskMenu.IsChecked == true;
            assetsManager.Options.BundleOptions.DecompressToDisk = enabled;
            Settings.Default.decompressToDisk = enabled;
            Settings.Default.Save();
        }

        private void FileLogger_Click(object sender, RoutedEventArgs e)
        {
            var enabled = FileLoggerMenu.IsChecked == true;
            _logger.UseFileLogger = enabled;
            Settings.Default.useFileLogger = enabled;
            Settings.Default.Save();
        }

        private void ShowConsole_Click(object sender, RoutedEventArgs e)
        {
            var enabled = ShowConsoleMenu.IsChecked == true;
            _logger.ShowConsole = enabled;
            Settings.Default.showConsole = enabled;
            Settings.Default.Save();
        }

        private void ShowDebugMsg_Click(object sender, RoutedEventArgs e)
        {
            GUILogger.ShowDebugMessage = ShowDebugMsgMenu.IsChecked == true;
        }

        private void UseDumpTree_Click(object sender, RoutedEventArgs e)
        {
            var enabled = UseDumpTreeMenu.IsChecked == true;
            Settings.Default.useDumpTreeView = enabled;
            Settings.Default.Save();
            DumpTree.IsVisible = enabled;
            DumpBox.IsVisible = !enabled;
            ShowDump(_lastSelectedItem);
        }

        private void AutoPlayAudio_Click(object sender, RoutedEventArgs e)
        {
            Settings.Default.autoplayAudio = AutoPlayAudioMenu.IsChecked == true;
            Settings.Default.Save();
        }

        private void BlockInfoCompression_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsInitialized)
                return;
            assetsManager.Options.BundleOptions.CustomBlockInfoCompression = GetCustomCompression(BlockInfoCompressionBox.SelectedIndex);
        }

        private void BlockCompression_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsInitialized)
                return;
            assetsManager.Options.BundleOptions.CustomBlockCompression = GetCustomCompression(BlockCompressionBox.SelectedIndex);
        }

        private static CompressionType GetCustomCompression(int index) => index switch
        {
            1 => CompressionType.Zstd,
            2 => CompressionType.Oodle,
            3 => CompressionType.Lz4HC,
            4 => CompressionType.Lzma,
            _ => CompressionType.Auto
        };

        private async void SaveOptions_Click(object sender, RoutedEventArgs e)
        {
            var folder = await PickFolderAsync("Select the save folder");
            if (!string.IsNullOrEmpty(folder))
                assetsManager.Options.SaveToFile(folder);
        }

        private void UnityVersion_LostFocus(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(UnityVersionBox.Text))
            {
                assetsManager.Options.CustomUnityVersion = null;
                return;
            }
            try
            {
                assetsManager.Options.CustomUnityVersion = new UnityVersion(UnityVersionBox.Text);
            }
            catch (Exception ex)
            {
                Logger.Error(ex.Message);
            }
        }

        private async void ExportOptions_Click(object sender, RoutedEventArgs e)
        {
            var window = new ExportOptionsWindow();
            await window.ShowDialog(this);
        }

        private async void About_Click(object sender, RoutedEventArgs e)
        {
            var window = new AboutWindow();
            await window.ShowDialog(this);
        }

        private void ThemeSystem_Click(object sender, RoutedEventArgs e) => SetTheme(GuiColorTheme.System);
        private void ThemeLight_Click(object sender, RoutedEventArgs e) => SetTheme(GuiColorTheme.Light);
        private void ThemeDark_Click(object sender, RoutedEventArgs e) => SetTheme(GuiColorTheme.Dark);

        private static void SetTheme(GuiColorTheme theme)
        {
            Settings.Default.guiColorTheme = theme;
            Settings.Default.Save();
            App.ApplySavedTheme();
        }

        private void FilterType_Click(object sender, RoutedEventArgs e)
        {
            if (sender == FilterAllMenu && FilterAllMenu.IsChecked == true)
            {
                _checkedFilterTypes.Clear();
                foreach (var obj in FilterTypeMenu.Items.OfType<MenuItem>().Skip(1))
                    obj.IsChecked = false;
            }
            else if (sender is MenuItem item && item != FilterAllMenu)
            {
                FilterAllMenu.IsChecked = false;
                var name = item.Tag as string ?? item.Header?.ToString();
                if (item.IsChecked == true)
                    _checkedFilterTypes.Add(name);
                else
                    _checkedFilterTypes.Remove(name);
            }
            ApplyAssetFilter();
        }

        private void ListSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            _filterTimer.Stop();
            _filterTimer.Start();
        }

        private void ListSearchMode_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (IsInitialized)
                ApplyAssetFilter();
        }

        /// <summary>
        /// 按类型勾选与搜索框过滤资产列表。
        /// </summary>
        private void ApplyAssetFilter()
        {
            if (exportableAssets.Count < 1)
                return;

            List<AssetItem> filtered;
            if (FilterAllMenu.IsChecked == true || _checkedFilterTypes.Count == 0)
            {
                filtered = exportableAssets;
            }
            else
            {
                var filterMoc = _checkedFilterTypes.Contains("MonoBehaviour (Live2D Model)");
                var show = _checkedFilterTypes
                    .Where(x => x != "MonoBehaviour (Live2D Model)")
                    .Select(x => (ClassIDType)Enum.Parse(typeof(ClassIDType), x))
                    .ToHashSet();
                filtered = filterMoc
                    ? exportableAssets.FindAll(x => (x.Asset is MonoBehaviour mono && l2dModelDict.ContainsKey(mono)) || show.Contains(x.Type))
                    : exportableAssets.FindAll(x => show.Contains(x.Type));
            }

            var keyword = ListSearchBox.Text ?? "";
            if (!string.IsNullOrWhiteSpace(keyword))
            {
                var mode = (ListSearchFilterMode)ListSearchMode.SelectedIndex;
                switch (mode)
                {
                    case ListSearchFilterMode.Include:
                        filtered = filtered.FindAll(x =>
                            x.Text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0
                            || (x.Container ?? "").IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0
                            || x.m_PathID.ToString().IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0);
                        break;
                    case ListSearchFilterMode.Exclude:
                        filtered = filtered.FindAll(x =>
                            x.Text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0
                            && (x.Container ?? "").IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0
                            && x.m_PathID.ToString().IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0);
                        break;
                    case ListSearchFilterMode.RegexName:
                    case ListSearchFilterMode.RegexContainer:
                        try
                        {
                            var options = RegexOptions.IgnoreCase | RegexOptions.Singleline;
                            filtered = mode == ListSearchFilterMode.RegexName
                                ? filtered.FindAll(x => Regex.IsMatch(x.Text, keyword, options))
                                : filtered.FindAll(x => Regex.IsMatch(x.Container ?? "", keyword, options));
                        }
                        catch (Exception ex)
                        {
                            UpdateStatus($"Regex error: {ex.Message}");
                            return;
                        }
                        break;
                }
            }

            visibleAssets = filtered;
            VisibleAssets.Clear();
            foreach (var asset in visibleAssets)
                VisibleAssets.Add(asset);
        }

        private void TreeSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                TreeSearchNext_Click(sender, e);
        }

        private void TreeSearchNext_Click(object sender, RoutedEventArgs e)
        {
            var keyword = TreeSearchBox.Text ?? "";
            if (string.IsNullOrEmpty(keyword))
                return;
            _treeSearchHits.Clear();
            foreach (var root in SceneRoots)
                CollectSearchHits(root, keyword, ExactSearchCheck.IsChecked == true, _treeSearchHits);
            if (_treeSearchHits.Count == 0)
            {
                UpdateStatus("No matching GameObject.");
                return;
            }
            _treeSearchIndex %= _treeSearchHits.Count;
            var hit = _treeSearchHits[_treeSearchIndex];
            ExpandAncestors(hit);
            SceneTree.SelectedItem = hit;
            hit.IsSelected = true;
            _treeSearchIndex++;
        }

        private static void CollectSearchHits(SceneTreeNode node, string keyword, bool exact, List<SceneTreeNode> hits)
        {
            var match = exact
                ? string.Equals(node.Text, keyword, StringComparison.OrdinalIgnoreCase)
                : (node.Text ?? "").IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
            if (match)
                hits.Add(node);
            foreach (var child in node.Nodes)
                CollectSearchHits(child, keyword, exact, hits);
        }

        /// <summary>
        /// 展开命中节点的全部祖先，使 TreeView 能滚到可见位置。
        /// </summary>
        private static void ExpandAncestors(SceneTreeNode node)
        {
            for (var parent = node?.Parent; parent != null; parent = parent.Parent)
                parent.IsExpanded = true;
        }

        private static void WalkTree(IEnumerable<SceneTreeNode> nodes, Action<SceneTreeNode> action)
        {
            foreach (var node in nodes)
            {
                action(node);
                WalkTree(node.Nodes, action);
            }
        }

        private void SceneSelectAll_Click(object sender, RoutedEventArgs e)
            => WalkTree(SceneRoots, n => n.IsChecked = true);

        private void SceneClearSelection_Click(object sender, RoutedEventArgs e)
            => WalkTree(SceneRoots, n => n.IsChecked = false);

        private void SceneExpandAll_Click(object sender, RoutedEventArgs e)
            => WalkTree(SceneRoots, n => n.IsExpanded = true);

        private void SceneCollapseAll_Click(object sender, RoutedEventArgs e)
            => WalkTree(SceneRoots, n => n.IsExpanded = false);

        /// <summary>
        /// 按当前选中场景节点填充 Related assets 子菜单，对齐 WinForm 右键菜单。
        /// </summary>
        private void SceneContext_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            RelatedAssetsMenu.Items.Clear();
            var selected = SceneTree.SelectedItem as SceneTreeNode;
            if (selected == null)
                return;

            var related = visibleAssets.FindAll(x => x.TreeNode == selected);
            if (related.Count == 0)
                return;

            if (related.Count > 1)
            {
                var allItem = new MenuItem { Header = "Select all" };
                allItem.Click += (_, _) => SelectRelatedAssets(related);
                RelatedAssetsMenu.Items.Add(allItem);
            }

            foreach (var asset in related)
            {
                var menuItem = new MenuItem { Header = $"({asset.TypeString}) {asset.Text}", Tag = asset };
                menuItem.Click += (_, _) => SelectRelatedAssets(new List<AssetItem> { asset });
                RelatedAssetsMenu.Items.Add(menuItem);
            }
        }

        private void SelectRelatedAssets(List<AssetItem> assets)
        {
            LeftTabs.SelectedIndex = 1;
            AssetGrid.SelectedItems.Clear();
            foreach (var asset in assets)
                AssetGrid.SelectedItems.Add(asset);
            if (assets.Count > 0)
                AssetGrid.ScrollIntoView(assets[0], null);
        }

        private async void DumpCopy_Click(object sender, RoutedEventArgs e)
        {
            if (DumpTree.SelectedItem is SceneTreeNode node)
                await Clipboard.SetTextAsync(node.Text ?? "");
        }

        private void DumpExpandAll_Click(object sender, RoutedEventArgs e)
            => WalkTree(DumpRoots, n => n.IsExpanded = true);

        private void DumpCollapseAll_Click(object sender, RoutedEventArgs e)
            => WalkTree(DumpRoots, n => n.IsExpanded = false);

        private void SceneNodeCheck_Click(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox { DataContext: SceneTreeNode node })
                SetCheckedRecursive(node, node.IsChecked);
        }

        private static void SetCheckedRecursive(SceneTreeNode node, bool isChecked)
        {
            foreach (var child in node.Nodes)
            {
                child.IsChecked = isChecked;
                SetCheckedRecursive(child, isChecked);
            }
        }

        private void AssetGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _lastSelectedItem = AssetGrid.SelectedItem as AssetItem;
            var count = AssetGrid.SelectedItems.Count;
            if (count > 1)
                UpdateStatus($"Selected {count} assets.");
            if (PreviewTabs.SelectedIndex == 1)
                ShowDump(_lastSelectedItem);
            else if (EnablePreviewMenu.IsChecked == true)
                PreviewAsset(_lastSelectedItem);
        }

        private void AssetGrid_DoubleTapped(object sender, TappedEventArgs e)
        {
            PreviewTabs.SelectedIndex = 0;
            PreviewAsset(_lastSelectedItem);
        }

        private void PreviewTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsInitialized)
                return;
            if (PreviewTabs.SelectedIndex == 1)
                ShowDump(_lastSelectedItem);
            else if (EnablePreviewMenu.IsChecked == true)
                PreviewAsset(_lastSelectedItem);
        }

        private void ShowDump(AssetItem assetItem)
        {
            DumpRoots.Clear();
            DumpBox.Text = "";
            if (assetItem == null)
                return;
            if (ShouldSkipHeavyPreview(assetItem, out var reason))
            {
                DumpBox.Text = reason;
                return;
            }
            if (UseDumpTreeMenu.IsChecked == true)
            {
                using var jsonDoc = DumpAssetToJsonDoc(assetItem.Asset);
                JsonDumpTree.Load(DumpRoots, jsonDoc, assetItem.Text);
            }
            else
            {
                DumpBox.Text = DumpAsset(assetItem.Asset);
            }
        }

        private void ClassList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ClassList.SelectedItem is TypeTreeItem item)
                ClassDumpBox.Text = item.ToString();
        }

        private async void CopyName_Click(object sender, RoutedEventArgs e)
        {
            if (_lastSelectedItem != null)
                await Clipboard.SetTextAsync(_lastSelectedItem.Text);
        }

        private void AssetGridContext_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            var selected = GetSelectedAssets();
            SetTransparentMenu.IsEnabled = selected.Exists(TextureDiskPatch.IsImageAsset);
        }

        private async void SetTransparent_Click(object sender, RoutedEventArgs e)
        {
            await ApplyTransparentAsync(GetSelectedAssets());
        }

        private void AddToBatchList_Click(object sender, RoutedEventArgs e)
        {
            var file = BatchTransparentFile.Load();
            var added = 0;
            foreach (var asset in GetSelectedAssets())
            {
                if (TextureDiskPatch.IsImageAsset(asset) && file.TryAdd(asset))
                    added++;
            }
            file.Save();
            UpdateStatus(added > 0 ? $"已加入批量处理列表 {added} 项。" : "没有可加入的图片资产（或已在列表中）。");
        }

        private async void ManageBatchList_Click(object sender, RoutedEventArgs e)
        {
            var window = new BatchListWindow(GetSelectedAssets());
            await window.ShowDialog(this);
        }

        private async void TimeRewind_Click(object sender, RoutedEventArgs e)
        {
            var window = new TimeRewindWindow();
            await window.ShowDialog(this);
        }

        private async void BatchTransparent_Click(object sender, RoutedEventArgs e)
        {
            var file = BatchTransparentFile.Load();
            if (file.Items.Count == 0)
            {
                UpdateStatus("批量处理列表为空。");
                return;
            }
            var matched = new List<AssetItem>();
            foreach (var item in file.Items)
            {
                var found = BatchTransparentFile.FindImageAssets(exportableAssets, item, out var warning);
                if (!string.IsNullOrEmpty(warning))
                    Logger.Warning(warning);
                matched.AddRange(found);
            }
            await ApplyTransparentAsync(matched);
        }

        /// <summary>
        /// 对图片资产写回全透明像素。Bundle 在临时目录解压、写回，不替换当前已导入的目录/文件列表。
        /// </summary>
        private async Task ApplyTransparentAsync(List<AssetItem> assets)
        {
            if (assets == null || assets.Count == 0)
            {
                UpdateStatus("没有可处理的图片资产。");
                return;
            }

            var guiAssets = assets;
            var bundlePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var asset in assets)
            {
                if (!TextureDiskPatch.IsImageAsset(asset))
                    continue;
                var texture = TextureDiskPatch.ResolveTexture(asset);
                if (texture != null && TextureDiskPatch.NeedsExtract(texture, out var bundlePath))
                    bundlePaths.Add(bundlePath);
            }

            var bundleOptions = assetsManager.Options.BundleOptions;
            var loadViaTypeTree = assetsManager.LoadViaTypeTree;
            UpdateStatus(bundlePaths.Count > 0 ? "正在解压并写回..." : "正在写回贴图...");
            var (ok, fail, packed) = await Task.Run(() =>
                PatchTransparentBackground(assets, bundlePaths, bundleOptions, loadViaTypeTree));

            // 回到 UI 线程刷新预览，避免在后台改界面绑定的对象时卡住 Dispatcher。
            foreach (var asset in guiAssets)
            {
                var texture = TextureDiskPatch.ResolveTexture(asset);
                if (texture != null)
                    TextureDiskPatch.TryRefreshInMemory(texture);
            }
            if (_lastSelectedItem != null && EnablePreviewMenu.IsChecked == true)
                PreviewAsset(_lastSelectedItem);

            var extra = packed > 0 ? $" 已写回 {packed} 个 Bundle。" : "";
            UpdateStatus($"透明化完成：成功 {ok}，失败 {fail}。{extra}");
        }

        /// <summary>
        /// 在后台线程完成解压、只读贴图、写回和打包，避免阻塞 UI。
        /// </summary>
        private static (int ok, int fail, int packed) PatchTransparentBackground(
            List<AssetItem> assets,
            HashSet<string> bundlePaths,
            AssetStudio.CustomOptions.CustomBundleOptions bundleOptions,
            bool loadViaTypeTree)
        {
            var prevProgress = Progress.Default;
            AssetsManager patchManager = null;
            try
            {
                // 后台加载不要把进度回调打到 UI SynchronizationContext。
                Progress.Default = new Progress<int>(_ => { });

                // 需要解压的只从临时目录匹配；其余仍用当前已导入的 AssetItem，避免 data.tj3d 拖垮其它图。
                var ok = 0;
                var fail = 0;
                var toPatch = new List<AssetItem>();
                var extractItems = new List<AssetItem>();
                foreach (var asset in assets)
                {
                    if (!TextureDiskPatch.IsImageAsset(asset))
                        continue;
                    var texture = TextureDiskPatch.ResolveTexture(asset);
                    if (texture != null && TextureDiskPatch.NeedsExtract(texture, out var bundlePath)
                        && bundlePaths.Contains(bundlePath))
                        extractItems.Add(asset);
                    else
                        toPatch.Add(asset);
                }

                if (extractItems.Count > 0)
                {
                    var unpackedDirs = new List<string>();
                    foreach (var bundlePath in bundlePaths)
                    {
                        DeleteLegacyUnpackedBeside(bundlePath);
                        var saveDir = SessionFileBackup.CreateTempUnpackRoot();
                        var count = ExtractFile(bundlePath, saveDir);
                        var unpacked = Path.Combine(saveDir, Path.GetFileName(bundlePath) + "_unpacked");
                        if (count == 0 || !Directory.Exists(unpacked))
                        {
                            Logger.Warning($"解压失败或不是 Bundle: {bundlePath}");
                            continue;
                        }
                        SessionFileBackup.RegisterUnpack(bundlePath, unpacked);
                        unpackedDirs.Add(unpacked);
                    }

                    if (unpackedDirs.Count > 0)
                    {
                        patchManager = new AssetsManager
                        {
                            LoadViaTypeTree = loadViaTypeTree,
                            MeshLazyLoad = true,
                            Options = new AssetStudio.CustomOptions.ImportOptions()
                        };
                        patchManager.Options.BundleOptions.CustomBlockCompression = bundleOptions.CustomBlockCompression;
                        patchManager.Options.BundleOptions.CustomBlockInfoCompression = bundleOptions.CustomBlockInfoCompression;
                        patchManager.SetAssetFilter(ClassIDType.Texture2D, ClassIDType.Sprite, ClassIDType.Texture2DArray);
                        patchManager.LoadFilesAndFolders(unpackedDirs.ToArray());
                        var sidePool = CollectImageAssets(patchManager);
                        foreach (var asset in extractItems)
                        {
                            var snap = new BatchTransparentItem
                            {
                                Name = asset.Text,
                                PathId = asset.m_PathID,
                                SourceFile = asset.SourceFile?.fileName,
                                Type = asset.TypeString
                            };
                            var found = BatchTransparentFile.FindImageAssets(sidePool, snap, out var warning);
                            if (!string.IsNullOrEmpty(warning))
                                Logger.Warning(warning);
                            if (found.Count == 0)
                                fail++;
                            toPatch.AddRange(found);
                        }
                    }
                    else
                    {
                        Logger.Warning("自动解压失败，跳过内存 Bundle 中的贴图。");
                        fail += extractItems.Count;
                    }
                }

                foreach (var asset in toPatch)
                {
                    if (!TextureDiskPatch.IsImageAsset(asset))
                        continue;
                    var texture = TextureDiskPatch.ResolveTexture(asset);
                    if (texture == null)
                    {
                        fail++;
                        Logger.Warning($"无法解析贴图: {asset.Text}");
                        continue;
                    }
                    if (TextureDiskPatch.TryMakeTransparent(texture, out var error))
                        ok++;
                    else
                    {
                        fail++;
                        Logger.Warning($"{asset.Text}: {error}");
                    }
                }

                var packed = 0;
                var packJobs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in SessionFileBackup.UnpackDirectories)
                {
                    if (Directory.Exists(kv.Value))
                        packJobs[kv.Key] = kv.Value;
                }
                foreach (var asset in toPatch)
                {
                    if (asset?.SourceFile != null
                        && TextureDiskPatch.TryFindBundleToRepack(asset.SourceFile, out var bundlePath, out var unpackedDir))
                        packJobs[bundlePath] = unpackedDir;
                }
                foreach (var job in packJobs)
                {
                    try
                    {
                        if (File.Exists(job.Key))
                            SessionFileBackup.Backup(job.Key);
                        BundleFile.PackDirectory(job.Value, job.Key, job.Key, bundleOptions);
                        packed++;
                    }
                    catch (Exception ex)
                    {
                        Logger.Warning($"回打包失败 {job.Key}: {ex.Message}");
                    }
                }

                return (ok, fail, packed);
            }
            finally
            {
                patchManager?.Clear();
                SessionFileBackup.DeleteTempDirectories();
                Progress.Default = prevProgress;
            }
        }

        /// <summary>
        /// 从独立加载的 AssetsManager 收集可写回的图片资产，不改动界面上的 exportableAssets。
        /// </summary>
        private static List<AssetItem> CollectImageAssets(AssetsManager manager)
        {
            var list = new List<AssetItem>();
            if (manager == null)
                return list;
            foreach (var file in manager.AssetsFileList)
            {
                var arrayItems = new List<AssetItem>();
                foreach (var obj in file.Objects)
                {
                    switch (obj)
                    {
                        case Texture2D tex:
                            list.Add(new AssetItem(tex) { Text = tex.m_Name });
                            break;
                        case Sprite sprite:
                            list.Add(new AssetItem(sprite) { Text = sprite.m_Name });
                            break;
                        case Texture2DArray array:
                            var arrayItem = new AssetItem(array) { Text = array.m_Name };
                            list.Add(arrayItem);
                            arrayItems.Add(arrayItem);
                            break;
                    }
                }
                foreach (var arrayItem in arrayItems)
                {
                    var array = (Texture2DArray)arrayItem.Asset;
                    for (var layer = 0; layer < array.m_Depth; layer++)
                    {
                        var fakeObj = new Texture2D(array, layer);
                        array.TextureList.Add(fakeObj);
                        list.Add(new AssetItem(fakeObj) { Text = fakeObj.m_Name });
                    }
                }
            }
            return list;
        }

        /// <summary>
        /// 删掉旧版本留在 Bundle 旁边的 *_unpacked，避免和临时目录混用。
        /// </summary>
        private static void DeleteLegacyUnpackedBeside(string bundlePath)
        {
            if (string.IsNullOrEmpty(bundlePath))
                return;
            var unpacked = Path.Combine(Path.GetDirectoryName(bundlePath) ?? "", Path.GetFileName(bundlePath) + "_unpacked");
            if (!Directory.Exists(unpacked))
                return;
            try
            {
                Directory.Delete(unpacked, recursive: true);
            }
            catch (Exception ex)
            {
                Logger.Warning($"删除旧解压目录失败: {unpacked} ({ex.Message})");
            }
        }

        private void GoToScene_Click(object sender, RoutedEventArgs e)
        {
            if (_lastSelectedItem?.TreeNode == null)
                return;
            LeftTabs.SelectedIndex = 0;
            ExpandAncestors(_lastSelectedItem.TreeNode);
            SceneTree.SelectedItem = _lastSelectedItem.TreeNode;
            _lastSelectedItem.TreeNode.IsSelected = true;
        }

        private void ShowOriginalFile_Click(object sender, RoutedEventArgs e)
        {
            var path = _lastSelectedItem?.SourceFile?.originalPath ?? _lastSelectedItem?.SourceFile?.fullName;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }

        private void ClearPreview()
        {
            FmodReset();
            AudioPanel.IsVisible = false;
            PreviewImage.IsVisible = false;
            PreviewTextBox.IsVisible = false;
            PreviewPlaceholder.IsVisible = true;
            PreviewTextBox.Text = "";
            AssetInfoText.Text = "";
            AssetInfoText.IsVisible = false;
            _previewBitmap?.Dispose();
            _previewBitmap = null;
            PreviewImage.Source = null;
        }

        /// <summary>
        /// 按资产类型切换图像、文本或信息预览。
        /// </summary>
        private void PreviewAsset(AssetItem assetItem)
        {
            ClearPreview();
            if (assetItem == null || EnablePreviewMenu.IsChecked != true)
                return;
            try
            {
                if (ShouldSkipHeavyPreview(assetItem, out var skipReason))
                {
                    ShowText(skipReason);
                    UpdateStatus(skipReason);
                    ShowAssetInfo(assetItem);
                    return;
                }
                switch (assetItem.Type)
                {
                    case ClassIDType.Texture2D:
                    case ClassIDType.Texture2DArrayImage:
                        PreviewTexture(assetItem, assetItem.Asset as Texture2D);
                        break;
                    case ClassIDType.Texture2DArray:
                        var arr = (Texture2DArray)assetItem.Asset;
                        assetItem.InfoText = $"Width: {arr.m_Width}\nHeight: {arr.m_Height}\nTexture count: {arr.m_Depth}";
                        ShowInfoOnly(assetItem);
                        break;
                    case ClassIDType.Sprite:
                        PreviewSprite(assetItem, (Sprite)assetItem.Asset);
                        break;
                    case ClassIDType.Shader:
                        ShowText(ShaderConverter.Convert((Shader)assetItem.Asset) ?? "Serialized Shader can't be read");
                        break;
                    case ClassIDType.TextAsset:
                        var text = Encoding.UTF8.GetString(((TextAsset)assetItem.Asset).m_Script).Replace("\0", "");
                        ShowText(text);
                        break;
                    case ClassIDType.MonoBehaviour:
                        PreviewMonoBehaviour(assetItem, (MonoBehaviour)assetItem.Asset);
                        break;
                    case ClassIDType.AudioClip:
                        PreviewAudioClip(assetItem, (AudioClip)assetItem.Asset);
                        break;
                    case ClassIDType.VideoClip:
                        PreviewVideoClip(assetItem, (VideoClip)assetItem.Asset);
                        break;
                    case ClassIDType.Mesh:
                        PreviewMesh(assetItem, (Mesh)assetItem.Asset);
                        break;
                    case ClassIDType.Font:
                        PreviewFont((Font)assetItem.Asset);
                        break;
                    case ClassIDType.Animator:
                        UpdateStatus("Can be exported to FBX file.");
                        ShowText("Can be exported to FBX file.");
                        break;
                    case ClassIDType.AnimationClip:
                        UpdateStatus("Can be exported with Animator or Objects");
                        ShowText("Can be exported with Animator or Objects");
                        break;
                    case ClassIDType.MovieTexture:
                        UpdateStatus("Only supported export.");
                        ShowText("Only supported export.");
                        break;
                    default:
                        var dump = assetItem.Asset.Dump();
                        if (dump != null)
                            ShowText(dump);
                        break;
                }

                ShowAssetInfo(assetItem);
            }
            catch (Exception ex)
            {
                ShowText($"Preview {assetItem.Type}:{assetItem.Text} error\n{ex.Message}");
                ShowAssetInfo(assetItem);
            }
        }

        private const long PreviewTextSizeLimit = 512 * 1024;

        /// <summary>
        /// 超大 TextAsset（如 .dll）解码进文本框会卡住 UI，直接跳过。
        /// </summary>
        private static bool ShouldSkipHeavyPreview(AssetItem assetItem, out string reason)
        {
            reason = null;
            if (assetItem?.Asset == null)
                return false;

            if (assetItem.Asset is TextAsset textAsset && textAsset.m_Script != null)
            {
                var data = textAsset.m_Script;
                if (IsBinaryAssetPayload(assetItem.Text, data))
                {
                    reason = $"二进制资源（{AssetItem.FormatByteSize(data.Length)}），已跳过预览。";
                    return true;
                }
                if (data.Length > PreviewTextSizeLimit)
                {
                    reason = $"文本过大（{AssetItem.FormatByteSize(data.Length)}），已跳过预览。";
                    return true;
                }
                return false;
            }

            if (assetItem.Type is ClassIDType.Texture2D or ClassIDType.Texture2DArrayImage
                or ClassIDType.Sprite or ClassIDType.AudioClip or ClassIDType.VideoClip
                or ClassIDType.Mesh or ClassIDType.Font)
                return false;

            if (assetItem.Asset is MonoBehaviour behaviour
                && behaviour.m_Script.TryGet(out var script)
                && script.m_ClassName == "CubismMoc")
                return false;

            if (assetItem.FullSize > PreviewTextSizeLimit)
            {
                reason = $"资源过大（{AssetItem.FormatByteSize(assetItem.FullSize)}），已跳过预览。";
                return true;
            }
            return false;
        }

        private static bool IsBinaryAssetPayload(string name, byte[] data)
        {
            var ext = Path.GetExtension(name ?? "");
            if (ext.Equals(".dll", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".so", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".dylib", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".a", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".lib", StringComparison.OrdinalIgnoreCase))
                return true;
            if (data == null || data.Length < 2)
                return false;
            // PE / ELF
            if (data[0] == (byte)'M' && data[1] == (byte)'Z')
                return true;
            if (data.Length >= 4 && data[0] == 0x7F && data[1] == (byte)'E' && data[2] == (byte)'L' && data[3] == (byte)'F')
                return true;
            if (data.Length >= 4)
            {
                var b0 = data[0];
                var b1 = data[1];
                var b2 = data[2];
                var b3 = data[3];
                // Mach-O / fat binary
                if ((b0 == 0xFE && b1 == 0xED && b2 == 0xFA && (b3 == 0xCE || b3 == 0xCF))
                    || (b0 == 0xCE && b1 == 0xFA && b2 == 0xED && b3 == 0xFE)
                    || (b0 == 0xCF && b1 == 0xFA && b2 == 0xED && b3 == 0xFE)
                    || (b0 == 0xCA && b1 == 0xFE && b2 == 0xBA && b3 == 0xBE))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 预览下方信息：原有 InfoText + 以字节为单位的文件大小。
        /// </summary>
        private void ShowAssetInfo(AssetItem assetItem)
        {
            if (DisplayInfoMenu.IsChecked != true || assetItem == null)
            {
                AssetInfoText.IsVisible = false;
                return;
            }
            var sizeLine = $"Size: {assetItem.FullSize} bytes";
            AssetInfoText.Text = string.IsNullOrEmpty(assetItem.InfoText)
                ? sizeLine
                : assetItem.InfoText.TrimEnd() + "\n" + sizeLine;
            AssetInfoText.IsVisible = true;
        }

        private void PreviewTexture(AssetItem assetItem, Texture2D texture)
        {
            if (texture == null)
                return;
            var image = texture.ConvertToImage(true);
            if (image == null)
            {
                UpdateStatus("Unsupported image for preview");
                return;
            }
            using (image)
            {
                var validChannel = 0;
                for (var i = 0; i < 4; i++)
                    if (_textureChannels[i]) validChannel++;
                if (validChannel != 4)
                {
                    image.ProcessPixelRows(accessor =>
                    {
                        for (var y = 0; y < accessor.Height; y++)
                        {
                            var row = accessor.GetRowSpan(y);
                            for (var x = 0; x < row.Length; x++)
                            {
                                var px = row[x];
                                var fill = validChannel == 1 && _textureChannels[3] ? byte.MaxValue : byte.MinValue;
                                if (!_textureChannels[0]) px.B = fill;
                                if (!_textureChannels[1]) px.G = fill;
                                if (!_textureChannels[2]) px.R = fill;
                                if (!_textureChannels[3]) px.A = byte.MaxValue;
                                row[x] = px;
                            }
                        }
                    });
                }
                using var ms = new MemoryStream();
                image.WriteToStream(ms, ImageFormat.Png);
                ms.Position = 0;
                _previewBitmap = new Bitmap(ms);
            }
            PreviewImage.Source = _previewBitmap;
            PreviewImage.IsVisible = true;
            PreviewPlaceholder.IsVisible = false;
            assetItem.InfoText = $"Width: {texture.m_Width}\nHeight: {texture.m_Height}\nFormat: {texture.m_TextureFormat}";
            UpdateStatus("'Ctrl'+'R'/'G'/'B'/'A' for Channel Toggle");
        }

        private void PreviewSprite(AssetItem assetItem, Sprite sprite)
        {
            var image = sprite.GetImage(spriteMaskMode: SpriteMaskMode.On);
            if (image == null)
            {
                UpdateStatus("Unsupported sprite for preview");
                return;
            }
            using (image)
            {
                using var ms = new MemoryStream();
                image.WriteToStream(ms, ImageFormat.Png);
                ms.Position = 0;
                _previewBitmap = new Bitmap(ms);
            }
            PreviewImage.Source = _previewBitmap;
            PreviewImage.IsVisible = true;
            PreviewPlaceholder.IsVisible = false;
            assetItem.InfoText = sprite.m_Name;
        }

        private void PreviewMonoBehaviour(AssetItem assetItem, MonoBehaviour behaviour)
        {
            if (behaviour.m_Script.TryGet(out var script) && script.m_ClassName == "CubismMoc")
            {
                using var cubismMoc = new CubismMoc(behaviour);
                var sb = new StringBuilder();
                if (l2dModelDict.TryGetValue(behaviour, out var model) && model != null)
                    sb.AppendLine($"Model Name: {model.Name}");
                sb.AppendLine($"SDK Version: {cubismMoc.VersionDescription}");
                if (cubismMoc.Version > 0)
                {
                    sb.AppendLine($"Canvas Width: {cubismMoc.CanvasWidth}");
                    sb.AppendLine($"Canvas Height: {cubismMoc.CanvasHeight}");
                    sb.AppendLine($"Parameter Count: {cubismMoc.ParamCount}");
                    sb.AppendLine($"Part Count: {cubismMoc.PartCount}");
                    sb.AppendLine($"Pre-linked AnimationClips: {model?.ClipMotionList.Count}");
                }
                assetItem.InfoText = sb.ToString();
                ShowInfoOnly(assetItem);
                UpdateStatus("Can be exported as Live2D Cubism model.");
                return;
            }
            var obj = behaviour.ToType();
            if (obj == null)
            {
                var type = MonoBehaviourToTypeTree(behaviour);
                obj = behaviour.ToType(type);
            }
            ShowText(JsonConvert.SerializeObject(obj, Formatting.Indented));
        }

        private void ShowInfoOnly(AssetItem assetItem)
        {
            ShowText(assetItem.InfoText ?? "");
        }

        private void ShowText(string text)
        {
            PreviewTextBox.Text = text;
            PreviewTextBox.IsVisible = true;
            PreviewPlaceholder.IsVisible = false;
        }

        private List<AssetItem> GetSelectedAssets()
            => AssetGrid.SelectedItems.OfType<AssetItem>().ToList();

        private async void ExportAllConvert_Click(object sender, RoutedEventArgs e) => await ExportAssetsAsync(ExportFilter.All, ExportType.Convert);
        private async void ExportSelectedConvert_Click(object sender, RoutedEventArgs e) => await ExportAssetsAsync(ExportFilter.Selected, ExportType.Convert);
        private async void ExportFilteredConvert_Click(object sender, RoutedEventArgs e) => await ExportAssetsAsync(ExportFilter.Filtered, ExportType.Convert);
        private async void ExportAllRaw_Click(object sender, RoutedEventArgs e) => await ExportAssetsAsync(ExportFilter.All, ExportType.Raw);
        private async void ExportSelectedRaw_Click(object sender, RoutedEventArgs e) => await ExportAssetsAsync(ExportFilter.Selected, ExportType.Raw);
        private async void ExportFilteredRaw_Click(object sender, RoutedEventArgs e) => await ExportAssetsAsync(ExportFilter.Filtered, ExportType.Raw);
        private async void ExportAllDump_Click(object sender, RoutedEventArgs e) => await ExportAssetsAsync(ExportFilter.All, ExportType.Dump);
        private async void ExportSelectedDump_Click(object sender, RoutedEventArgs e) => await ExportAssetsAsync(ExportFilter.Selected, ExportType.Dump);
        private async void ExportFilteredDump_Click(object sender, RoutedEventArgs e) => await ExportAssetsAsync(ExportFilter.Filtered, ExportType.Dump);
        private async void ExportListAll_Click(object sender, RoutedEventArgs e) => await ExportListAsync(ExportFilter.All);
        private async void ExportListSelected_Click(object sender, RoutedEventArgs e) => await ExportListAsync(ExportFilter.Selected);
        private async void ExportListFiltered_Click(object sender, RoutedEventArgs e) => await ExportListAsync(ExportFilter.Filtered);

        private async Task ExportAssetsAsync(ExportFilter type, ExportType exportType)
        {
            if (exportableAssets.Count == 0)
            {
                UpdateStatus("No exportable assets loaded");
                return;
            }
            var folder = await PickFolderAsync("Select the save folder");
            if (string.IsNullOrEmpty(folder))
                return;
            _saveDirectoryBackup = folder;
            var toExport = type switch
            {
                ExportFilter.All => exportableAssets,
                ExportFilter.Selected => GetSelectedAssets(),
                _ => visibleAssets
            };
            if (toExport != null)
            {
                var tex2dArrayImgPathIdSet = toExport.FindAll(x => x.Type == ClassIDType.Texture2DArrayImage).Select(x => x.m_PathID).ToHashSet();
                foreach (var pathId in tex2dArrayImgPathIdSet)
                {
                    toExport = toExport.Where(x =>
                        x.Type != ClassIDType.Texture2DArray
                        || x.m_PathID != pathId).ToList();
                }
            }
            Studio.ExportAssets(folder, toExport, exportType);
        }

        private async Task ExportListAsync(ExportFilter type)
        {
            if (exportableAssets.Count == 0)
                return;
            var folder = await PickFolderAsync("Select the save folder");
            if (string.IsNullOrEmpty(folder))
                return;
            var toExport = type switch
            {
                ExportFilter.All => exportableAssets,
                ExportFilter.Selected => GetSelectedAssets(),
                _ => visibleAssets
            };
            ExportAssetsList(folder, toExport, ExportListType.XML);
        }

        private async void ExportAllObjectsSplit_Click(object sender, RoutedEventArgs e)
        {
            if (SceneRoots.Count == 0)
            {
                UpdateStatus("No Objects available for export");
                return;
            }
            var folder = await PickFolderAsync("Select the save folder");
            if (string.IsNullOrEmpty(folder))
                return;
            ExportSplitObjects(folder + Path.DirectorySeparatorChar, SceneRoots);
        }

        private async void ExportSelectedObjects_Click(object sender, RoutedEventArgs e)
            => await ExportSelectedObjectsAsync(false);

        private async void ExportSelectedObjectsWithClip_Click(object sender, RoutedEventArgs e)
            => await ExportSelectedObjectsAsync(true);

        private async Task ExportSelectedObjectsAsync(bool withClip)
        {
            var folder = await PickFolderAsync("Select the save folder");
            if (string.IsNullOrEmpty(folder))
                return;
            var clips = withClip ? GetSelectedAssets().Where(x => x.Type == ClassIDType.AnimationClip).ToList() : null;
            ExportObjectsWithAnimationClip(folder + Path.DirectorySeparatorChar, SceneRoots.ToList(), clips);
        }

        private async void ExportSelectedObjectsMerge_Click(object sender, RoutedEventArgs e)
            => await ExportMergeAsync(false);

        private async void ExportSelectedObjectsMergeWithClip_Click(object sender, RoutedEventArgs e)
            => await ExportMergeAsync(true);

        private async Task ExportMergeAsync(bool withClip)
        {
            var folder = await PickFolderAsync("Select the save folder");
            if (string.IsNullOrEmpty(folder))
                return;
            var gameObjects = new List<GameObject>();
            GetSelectedParentNode(SceneRoots, gameObjects);
            if (gameObjects.Count == 0)
            {
                Logger.Info("No Object selected for export.");
                return;
            }
            var clips = withClip ? GetSelectedAssets().Where(x => x.Type == ClassIDType.AnimationClip).ToList() : null;
            var file = Path.Combine(folder, "Merged.fbx");
            ExportObjectsMergeWithAnimationClip(file, gameObjects, clips);
        }

        private async void ExportAnimatorWithClip_Click(object sender, RoutedEventArgs e)
        {
            var selected = GetSelectedAssets();
            var animator = selected.FirstOrDefault(x => x.Type == ClassIDType.Animator);
            var clips = selected.Where(x => x.Type == ClassIDType.AnimationClip).ToList();
            if (animator == null)
            {
                UpdateStatus("Select an Animator (and optional AnimationClips).");
                return;
            }
            var folder = await PickFolderAsync("Select the save folder");
            if (string.IsNullOrEmpty(folder))
                return;
            ExportAnimatorWithAnimationClip(animator, clips, folder);
        }

        private async void ExportL2DAll_Click(object sender, RoutedEventArgs e) => await ExportLive2DAsync();
        private async void ExportL2DSelected_Click(object sender, RoutedEventArgs e)
            => await ExportLive2DAsync(GetSelectedMocs());
        private async void ExportL2DClips_Click(object sender, RoutedEventArgs e)
            => await ExportLive2DAsync(GetSelectedMocs(), GetSelectedAssets().Where(x => x.Type == ClassIDType.AnimationClip).Select(x => (AnimationClip)x.Asset).ToList());
        private async void ExportL2DFade_Click(object sender, RoutedEventArgs e)
            => await ExportLive2DAsync(GetSelectedMocs(), selFadeMotions: GetSelectedMonoBehaviours());
        private async void ExportL2DFadeList_Click(object sender, RoutedEventArgs e)
            => await ExportLive2DAsync(GetSelectedMocs(), selFadeLst: GetSelectedMonoBehaviours().FirstOrDefault());

        private List<MonoBehaviour> GetSelectedMocs()
            => GetSelectedAssets().Select(x => x.Asset).OfType<MonoBehaviour>().Where(x => l2dModelDict.ContainsKey(x)).ToList();

        private List<MonoBehaviour> GetSelectedMonoBehaviours()
            => GetSelectedAssets().Select(x => x.Asset).OfType<MonoBehaviour>().ToList();

        private async Task ExportLive2DAsync(List<MonoBehaviour> mocs = null, List<AnimationClip> clips = null, List<MonoBehaviour> selFadeMotions = null, MonoBehaviour selFadeLst = null)
        {
            if (l2dModelDict.Count == 0)
            {
                UpdateStatus("No Live2D models loaded");
                return;
            }
            var folder = await PickFolderAsync("Select the save folder");
            if (string.IsNullOrEmpty(folder))
                return;
            ExportLive2D(folder, mocs, clips, selFadeMotions, selFadeLst);
        }

        private async void ExportClassStructures_Click(object sender, RoutedEventArgs e)
        {
            if (ClassItems.Count == 0)
                return;
            var folder = await PickFolderAsync("Select the save folder");
            if (string.IsNullOrEmpty(folder))
                return;
            foreach (var item in ClassItems)
            {
                var fileName = Path.Combine(folder, $"{item.Version.Replace('.', '_')} {item.Text.Replace('<', '(').Replace('>', ')')}.txt");
                File.WriteAllText(fileName, item.ToString());
            }
            Logger.Info($"Finished exporting {ClassItems.Count} class structures.");
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyModifiers != KeyModifiers.Control || _lastSelectedItem == null)
                return;
            if (_lastSelectedItem.Type != ClassIDType.Texture2D && _lastSelectedItem.Type != ClassIDType.Texture2DArrayImage)
                return;
            var changed = e.Key switch
            {
                Key.B => ToggleChannel(0),
                Key.G => ToggleChannel(1),
                Key.R => ToggleChannel(2),
                Key.A => ToggleChannel(3),
                _ => false
            };
            if (changed)
                PreviewAsset(_lastSelectedItem);
        }

        private bool ToggleChannel(int index)
        {
            _textureChannels[index] = !_textureChannels[index];
            return true;
        }

        /// <summary>
        /// 用与 WinForm 相同的旋转/缩放把网格投影成线框图。
        /// </summary>
        private void PreviewMesh(AssetItem assetItem, Mesh mesh)
        {
            mesh.ProcessData();
            var info = new StringBuilder();
            info.AppendLine($"Vertex count: {mesh.m_VertexCount}");
            info.AppendLine($"SubMesh count: {mesh.m_SubMeshes?.Count ?? 0}");
            info.AppendLine($"Index count: {mesh.m_Indices?.Count ?? 0}");
            info.AppendLine($"Has normals: {mesh.m_Normals?.Length > 0}");
            info.AppendLine($"Has UV0: {mesh.m_UV0?.Length > 0}");
            info.Append("Wireframe preview (software). Export to OBJ/FBX for the full mesh.");
            assetItem.InfoText = info.ToString();

            if (mesh.m_Vertices == null || mesh.m_Vertices.Length == 0 || mesh.m_VertexCount <= 0)
            {
                ShowText(info.ToString());
                UpdateStatus("Mesh can't be previewed.");
                return;
            }

            var bitmap = RenderMeshWireframe(mesh, 512, 512);
            if (bitmap == null)
            {
                ShowText(info.ToString());
                return;
            }

            _previewBitmap = bitmap;
            PreviewImage.Source = _previewBitmap;
            PreviewImage.IsVisible = true;
            PreviewPlaceholder.IsVisible = false;
            UpdateStatus("Mesh wireframe preview.");
        }

        /// <summary>
        /// 正交投影三角边到 BGRA 位图；三角形过多时按步长抽样。
        /// </summary>
        private static WriteableBitmap RenderMeshWireframe(Mesh mesh, int width, int height)
        {
            var stride = mesh.m_Vertices.Length == mesh.m_VertexCount * 4 ? 4 : 3;
            var minX = mesh.m_Vertices[0];
            var minY = mesh.m_Vertices[1];
            var minZ = mesh.m_Vertices[2];
            var maxX = minX;
            var maxY = minY;
            var maxZ = minZ;
            for (var v = 0; v < mesh.m_VertexCount; v++)
            {
                var x = mesh.m_Vertices[v * stride];
                var y = mesh.m_Vertices[v * stride + 1];
                var z = mesh.m_Vertices[v * stride + 2];
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                minZ = Math.Min(minZ, z);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
                maxZ = Math.Max(maxZ, z);
            }

            var ox = (maxX + minX) * 0.5f;
            var oy = (maxY + minY) * 0.5f;
            var oz = (maxZ + minZ) * 0.5f;
            var dx = maxX - minX;
            var dy = maxY - minY;
            var dz = maxZ - minZ;
            var scale = 2f / Math.Max(1e-5f, MathF.Sqrt(dx * dx + dy * dy + dz * dz));

            // 与 WinForm 一致：绕 Y -π/4 再绕 X -π/6。
            const float cosY = 0.70710677f;
            const float sinY = -0.70710677f;
            const float cosX = 0.8660254f;
            const float sinX = -0.5f;
            var projected = new System.Numerics.Vector2[mesh.m_VertexCount];
            for (var v = 0; v < mesh.m_VertexCount; v++)
            {
                var x = (mesh.m_Vertices[v * stride] - ox) * scale;
                var y = (mesh.m_Vertices[v * stride + 1] - oy) * scale;
                var z = (mesh.m_Vertices[v * stride + 2] - oz) * scale;
                var x1 = x * cosY + z * sinY;
                var z1 = -x * sinY + z * cosY;
                var y2 = y * cosX - z1 * sinX;
                projected[v] = new System.Numerics.Vector2(
                    width * 0.5f + x1 * width * 0.42f,
                    height * 0.5f - y2 * height * 0.42f);
            }

            var bmp = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var fb = bmp.Lock())
            {
                var buffer = new byte[fb.RowBytes * height];
                for (var i = 0; i < buffer.Length; i += 4)
                {
                    buffer[i] = 30;
                    buffer[i + 1] = 30;
                    buffer[i + 2] = 30;
                    buffer[i + 3] = 255;
                }

                var indices = mesh.m_Indices;
                if (indices != null && indices.Count >= 3)
                {
                    var triCount = indices.Count / 3;
                    var step = Math.Max(1, triCount / 20000);
                    for (var t = 0; t < triCount; t += step)
                    {
                        var i0 = (int)indices[t * 3];
                        var i1 = (int)indices[t * 3 + 1];
                        var i2 = (int)indices[t * 3 + 2];
                        if ((uint)i0 >= (uint)mesh.m_VertexCount || (uint)i1 >= (uint)mesh.m_VertexCount || (uint)i2 >= (uint)mesh.m_VertexCount)
                            continue;
                        DrawLine(buffer, fb.RowBytes, width, height, projected[i0], projected[i1], 210, 210, 210);
                        DrawLine(buffer, fb.RowBytes, width, height, projected[i1], projected[i2], 210, 210, 210);
                        DrawLine(buffer, fb.RowBytes, width, height, projected[i2], projected[i0], 210, 210, 210);
                    }
                }

                Marshal.Copy(buffer, 0, fb.Address, buffer.Length);
            }

            return bmp;
        }

        private static void DrawLine(byte[] buffer, int rowBytes, int width, int height, System.Numerics.Vector2 a, System.Numerics.Vector2 b, byte blue, byte green, byte red)
        {
            var x0 = (int)MathF.Round(a.X);
            var y0 = (int)MathF.Round(a.Y);
            var x1 = (int)MathF.Round(b.X);
            var y1 = (int)MathF.Round(b.Y);
            var dx = Math.Abs(x1 - x0);
            var dy = Math.Abs(y1 - y0);
            var sx = x0 < x1 ? 1 : -1;
            var sy = y0 < y1 ? 1 : -1;
            var err = dx - dy;
            while (true)
            {
                if ((uint)x0 < (uint)width && (uint)y0 < (uint)height)
                {
                    var i = y0 * rowBytes + x0 * 4;
                    buffer[i] = blue;
                    buffer[i + 1] = green;
                    buffer[i + 2] = red;
                    buffer[i + 3] = 255;
                }
                if (x0 == x1 && y0 == y1)
                    break;
                var e2 = 2 * err;
                if (e2 > -dy)
                {
                    err -= dy;
                    x0 += sx;
                }
                if (e2 < dx)
                {
                    err += dx;
                    y0 += sy;
                }
            }
        }

        private void PreviewVideoClip(AssetItem assetItem, VideoClip clip)
        {
            assetItem.InfoText =
                $"Width: {clip.Width}\nHeight: {clip.Height}\nFrame rate: {clip.m_FrameRate:.0##}\nSplit alpha: {clip.m_HasSplitAlpha}";
            ShowInfoOnly(assetItem);
            UpdateStatus("Only supported export.");
        }

        private void PreviewFont(AssetStudio.Font font)
        {
            if (font.m_FontData == null)
            {
                UpdateStatus("Unsupported font for preview. Try to export.");
                return;
            }
            var ext = font.m_FontData.Length > 3 && font.m_FontData[0] == 79 ? "OTF" : "TTF";
            ShowText($"Embedded {ext} font\nData size: {font.m_FontData.Length} bytes\nExport to view in a font editor.");
        }

        /// <summary>
        /// 用 FMOD 预览 AudioClip，失败时退回格式信息。
        /// </summary>
        private void PreviewAudioClip(AssetItem assetItem, AudioClip clip)
        {
            var info = new StringBuilder("Compression format: ");
            if (clip.version < 5)
                info.Append(clip.m_Type);
            else
                info.Append(clip.m_CompressionFormat);
            assetItem.InfoText = info.ToString();

            if (!_fmodReady)
            {
                ShowText(assetItem.InfoText + "\nFMOD preview is unavailable on this platform.");
                return;
            }

            FmodReset();
            _soundBuff = BigArrayPool<byte>.Shared.Rent(clip.m_AudioData.Size);
            var dataLen = clip.m_AudioData.GetData(_soundBuff);
            if (dataLen <= 0)
            {
                ShowText(assetItem.InfoText);
                return;
            }

            var exinfo = new FMOD.CREATESOUNDEXINFO();
            exinfo.cbsize = Marshal.SizeOf(exinfo);
            exinfo.length = (uint)clip.m_Size;
            var result = _fmodSystem.createStream(_soundBuff, FMOD.MODE.OPENMEMORY | FMOD.MODE.LOWMEM | FMOD.MODE.IGNORETAGS | FMOD.MODE.ACCURATETIME | _fmodLoopMode, ref exinfo, out _fmodSound);
            if (result != FMOD.RESULT.OK)
            {
                ShowText(assetItem.InfoText + $"\nPreview not available: {FMOD.Error.String(result)}");
                FmodReset();
                return;
            }

            _fmodSound.getNumSubSounds(out var numsubsounds);
            if (numsubsounds > 0 && _fmodSound.getSubSound(0, out var subsound) == FMOD.RESULT.OK)
                _fmodSound = subsound;
            _fmodSound.getLength(out _fmodLenMs, FMOD.TIMEUNIT.MS);
            _ = _fmodSystem.getMasterChannelGroup(out var channelGroup);
            var paused = AutoPlayAudioMenu.IsChecked != true;
            result = _fmodSystem.playSound(_fmodSound, channelGroup, paused, out _fmodChannel);
            if (FmodErr(result))
                return;

            AudioPanel.IsVisible = true;
            PreviewPlaceholder.IsVisible = false;
            AudioInfoLabel.Text = assetItem.InfoText;
            AudioStatusLabel.Text = paused ? "Paused" : "Playing";
            AudioTimerLabel.Text = $"00:00.00 / {_fmodLenMs / 1000 / 60:00}:{_fmodLenMs / 1000 % 60:00}.{_fmodLenMs / 10 % 100:00}";
            if (!paused)
                _audioTimer.Start();
            UpdateStatus("Audio preview");
        }

        private void FmodInit()
        {
            try
            {
                var result = FMOD.Factory.System_Create(out _fmodSystem);
                if (FmodErr(result))
                    return;
                result = _fmodSystem.init(2, FMOD.INITFLAGS.NORMAL, IntPtr.Zero);
                if (FmodErr(result))
                    return;
                _ = _fmodSystem.getMasterChannelGroup(out var channelGroup);
                channelGroup.setVolume(_fmodVolume);
                _fmodReady = true;
            }
            catch (Exception ex)
            {
                _fmodReady = false;
                Logger.Warning($"FMOD init failed: {ex.Message}");
            }
        }

        private void FmodReset()
        {
            _audioTimer?.Stop();
            if (AudioStatusLabel != null)
            {
                AudioStatusLabel.Text = "Stopped";
                AudioTimerLabel.Text = "00:00.00 / 00:00.00";
                AudioProgress.Value = 0;
            }
            if (_fmodSound.hasHandle())
            {
                _fmodSound.getSubSoundParent(out var parent);
                _fmodSound.release();
                _fmodSound.clearHandle();
                if (parent.hasHandle())
                {
                    parent.release();
                    parent.clearHandle();
                }
            }
            if (_soundBuff != null)
            {
                BigArrayPool<byte>.Shared.Return(_soundBuff, clearArray: true);
                _soundBuff = null;
            }
        }

        private bool FmodErr(FMOD.RESULT result)
        {
            if (result == FMOD.RESULT.OK)
                return false;
            Logger.Warning(FMOD.Error.String(result));
            return true;
        }

        private void AudioPlay_Click(object sender, RoutedEventArgs e)
        {
            if (!_fmodSound.hasHandle())
                return;
            _ = _fmodSystem.getMasterChannelGroup(out var group);
            _fmodSystem.playSound(_fmodSound, group, false, out _fmodChannel);
            AudioStatusLabel.Text = "Playing";
            _audioTimer.Start();
        }

        private void AudioPause_Click(object sender, RoutedEventArgs e)
        {
            if (!_fmodChannel.hasHandle())
                return;
            _fmodChannel.getPaused(out var paused);
            _fmodChannel.setPaused(!paused);
            AudioPauseButton.Content = paused ? "Pause" : "Resume";
            AudioStatusLabel.Text = paused ? "Playing" : "Paused";
            if (paused) _audioTimer.Start();
            else _audioTimer.Stop();
        }

        private void AudioStop_Click(object sender, RoutedEventArgs e)
        {
            if (_fmodChannel.hasHandle())
                _fmodChannel.stop();
            _audioTimer.Stop();
            AudioProgress.Value = 0;
            AudioStatusLabel.Text = "Stopped";
        }

        private void AudioLoop_Changed(object sender, RoutedEventArgs e)
        {
            if (AudioLoopBox == null)
                return;
            _fmodLoopMode = AudioLoopBox.IsChecked == true ? FMOD.MODE.LOOP_NORMAL : FMOD.MODE.LOOP_OFF;
            if (_fmodSound.hasHandle())
                _fmodSound.setMode(_fmodLoopMode);
        }

        private void AudioTimer_Tick(object sender, EventArgs e)
        {
            if (!_fmodChannel.hasHandle())
                return;
            _fmodChannel.getPosition(out var ms, FMOD.TIMEUNIT.MS);
            _fmodChannel.isPlaying(out var playing);
            if (!playing)
            {
                _audioTimer.Stop();
                ms = 0;
            }
            if (_fmodLenMs > 0)
                AudioProgress.Value = ms / (double)_fmodLenMs * 1000;
            AudioTimerLabel.Text = $"{ms / 1000 / 60:00}:{ms / 1000 % 60:00}.{ms / 10 % 100:00} / {_fmodLenMs / 1000 / 60:00}:{_fmodLenMs / 1000 % 60:00}.{_fmodLenMs / 10 % 100:00}";
            _fmodVolume = (float)(AudioVolume.Value / 10);
            _ = _fmodSystem.getMasterChannelGroup(out var group);
            group.setVolume(_fmodVolume);
        }

        private static async Task MessageBox(Window owner, string title, string message)
        {
            var ok = new Button { Content = "OK", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
            DockPanel.SetDock(ok, Dock.Bottom);
            var dialog = new Window
            {
                Title = title,
                Width = 480,
                Height = 220,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new DockPanel
                {
                    Margin = new Avalonia.Thickness(16),
                    Children =
                    {
                        ok,
                        new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap }
                    }
                }
            };
            ok.Click += (_, _) => dialog.Close();
            await dialog.ShowDialog(owner);
        }
    }
}

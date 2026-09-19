using AssetStudio;
using Avalonia.Controls;
using Avalonia.Interactivity;
using CubismLive2DExtractor;
using System;

namespace AssetStudioAvalonia
{
    public partial class ExportOptionsWindow : Window
    {
        public ExportOptionsWindow()
        {
            InitializeComponent();

            AssetGroupBox.ItemsSource = new[]
            {
                "type name",
                "container path",
                "container path full (with name)",
                "source file name",
                "scene hierarchy",
                "do not group"
            };
            FilenameFormatBox.ItemsSource = new[] { "assetName", "assetName@pathID", "pathID" };
            L2dGroupBox.ItemsSource = new[] { "container path", "source file name", "model name" };
            FbxVersionBox.ItemsSource = new[] { "6.1", "7.1", "7.2", "7.3", "7.4", "7.5" };
            FbxFormatBox.ItemsSource = new[] { "Binary", "ASCII" };

            var s = Settings.Default;
            AssetGroupBox.SelectedIndex = s.assetGroupOption;
            FilenameFormatBox.SelectedIndex = s.filenameFormat;
            OverwriteBox.IsChecked = s.overwriteExistingFiles;
            RestoreExtBox.IsChecked = s.restoreExtensionName;
            ConvertTextureBox.IsChecked = s.convertTexture;
            SpriteMaskBox.IsChecked = s.exportSpriteWithMask;
            ConvertAudioBox.IsChecked = s.convertAudio;
            OpenAfterBox.IsChecked = s.openAfterExport;
            ParallelBox.IsChecked = s.parallelExport;
            RawMonoBox.IsChecked = s.rawByteArrayFromMono;
            SetImageFormat(s.convertType);

            L2dGroupBox.SelectedIndex = (int)s.l2dModelGroupOption;
            L2dByFilenameBox.IsChecked = s.l2dAssetSearchByFilename;
            L2dBezierBox.IsChecked = s.l2dForceBezier;
            switch (s.l2dMotionMode)
            {
                case Live2DMotionMode.AnimationClipV1:
                    L2dClipV1Radio.IsChecked = true;
                    break;
                case Live2DMotionMode.AnimationClipV2:
                    L2dClipV2Radio.IsChecked = true;
                    break;
                default:
                    L2dMonoRadio.IsChecked = true;
                    break;
            }

            var max = Environment.ProcessorCount;
            ParallelCountBox.Maximum = max;
            ParallelCountBox.Value = s.parallelExportCount <= 0 ? max : Math.Min(s.parallelExportCount, max);
            ParallelCountBox.IsEnabled = s.parallelExport;

            LoadFbx(Studio.FbxSettings);
        }

        private void SetImageFormat(ImageFormat format)
        {
            PngRadio.IsChecked = format == ImageFormat.Png;
            JpegRadio.IsChecked = format == ImageFormat.Jpeg;
            BmpRadio.IsChecked = format == ImageFormat.Bmp;
            TgaRadio.IsChecked = format == ImageFormat.Tga;
            WebpRadio.IsChecked = format == ImageFormat.Webp;
        }

        private ImageFormat GetImageFormat()
        {
            if (JpegRadio.IsChecked == true) return ImageFormat.Jpeg;
            if (BmpRadio.IsChecked == true) return ImageFormat.Bmp;
            if (TgaRadio.IsChecked == true) return ImageFormat.Tga;
            if (WebpRadio.IsChecked == true) return ImageFormat.Webp;
            return ImageFormat.Png;
        }

        private Live2DMotionMode GetMotionMode()
        {
            if (L2dClipV1Radio.IsChecked == true) return Live2DMotionMode.AnimationClipV1;
            if (L2dClipV2Radio.IsChecked == true) return Live2DMotionMode.AnimationClipV2;
            return Live2DMotionMode.MonoBehaviour;
        }

        /// <summary>
        /// 把当前 FBX 设置填入控件。
        /// </summary>
        private void LoadFbx(Fbx.Settings fbx)
        {
            EulerFilterBox.IsChecked = fbx.EulerFilter;
            FilterPrecisionBox.Value = (decimal)fbx.FilterPrecision;
            ExportAllNodesBox.IsChecked = fbx.ExportAllNodes;
            ExportSkinsBox.IsChecked = fbx.ExportSkins;
            ExportAnimationsBox.IsChecked = fbx.ExportAnimations;
            ExportBlendShapeBox.IsChecked = fbx.ExportBlendShape;
            CastToBoneBox.IsChecked = fbx.CastToBone;
            ExportAllUvsBox.IsChecked = fbx.ExportAllUvsAsDiffuseMaps;
            BoneSizeBox.Value = (decimal)fbx.BoneSize;
            ScaleFactorBox.Value = (decimal)fbx.ScaleFactor;
            FbxVersionBox.SelectedIndex = fbx.FbxVersionIndex;
            FbxFormatBox.SelectedIndex = fbx.FbxFormat;
        }

        private void ParallelBox_Changed(object sender, RoutedEventArgs e)
        {
            if (ParallelCountBox != null)
                ParallelCountBox.IsEnabled = ParallelBox.IsChecked == true;
        }

        private void ResetFbx_Click(object sender, RoutedEventArgs e)
        {
            LoadFbx(new Fbx.Settings());
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            var s = Settings.Default;
            s.assetGroupOption = AssetGroupBox.SelectedIndex;
            s.filenameFormat = FilenameFormatBox.SelectedIndex;
            s.overwriteExistingFiles = OverwriteBox.IsChecked == true;
            s.restoreExtensionName = RestoreExtBox.IsChecked == true;
            s.convertTexture = ConvertTextureBox.IsChecked == true;
            s.exportSpriteWithMask = SpriteMaskBox.IsChecked == true;
            s.convertAudio = ConvertAudioBox.IsChecked == true;
            s.convertType = GetImageFormat();
            s.openAfterExport = OpenAfterBox.IsChecked == true;
            s.parallelExport = ParallelBox.IsChecked == true;
            s.parallelExportCount = (int)(ParallelCountBox.Value ?? Environment.ProcessorCount);
            s.rawByteArrayFromMono = RawMonoBox.IsChecked == true;
            s.l2dModelGroupOption = (Live2DModelGroupOption)L2dGroupBox.SelectedIndex;
            s.l2dAssetSearchByFilename = L2dByFilenameBox.IsChecked == true;
            s.l2dMotionMode = GetMotionMode();
            s.l2dForceBezier = L2dBezierBox.IsChecked == true;

            Studio.FbxSettings.EulerFilter = EulerFilterBox.IsChecked == true;
            Studio.FbxSettings.FilterPrecision = (float)(FilterPrecisionBox.Value ?? 0.25m);
            Studio.FbxSettings.ExportAllNodes = ExportAllNodesBox.IsChecked == true;
            Studio.FbxSettings.ExportSkins = ExportSkinsBox.IsChecked == true;
            Studio.FbxSettings.ExportAnimations = ExportAnimationsBox.IsChecked == true;
            Studio.FbxSettings.ExportBlendShape = ExportBlendShapeBox.IsChecked == true;
            Studio.FbxSettings.CastToBone = CastToBoneBox.IsChecked == true;
            Studio.FbxSettings.ExportAllUvsAsDiffuseMaps = ExportAllUvsBox.IsChecked == true;
            Studio.FbxSettings.BoneSize = (int)(BoneSizeBox.Value ?? 10);
            Studio.FbxSettings.ScaleFactor = (float)(ScaleFactorBox.Value ?? 1);
            Studio.FbxSettings.FbxVersionIndex = FbxVersionBox.SelectedIndex;
            Studio.FbxSettings.FbxFormat = FbxFormatBox.SelectedIndex;
            s.fbxSettings = Studio.FbxSettings.ToBase64();
            s.Save();
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}

using AssetStudio;
using CubismLive2DExtractor;
using System;
using System.IO;
using System.Text.Json;

namespace AssetStudioAvalonia
{
    /// <summary>
    /// 跨平台用户设置，字段与原 WinForm Properties.Settings 对齐。
    /// </summary>
    internal sealed class Settings
    {
        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AssetStudioModAvalonia",
            "settings.json");

        public static Settings Default { get; private set; } = Load();

        public bool displayAll { get; set; }
        public bool enablePreview { get; set; } = true;
        public bool displayInfo { get; set; } = true;
        public bool openAfterExport { get; set; } = true;
        public int assetGroupOption { get; set; }
        public bool convertTexture { get; set; } = true;
        public bool convertAudio { get; set; } = true;
        public ImageFormat convertType { get; set; } = ImageFormat.Png;
        public bool restoreExtensionName { get; set; } = true;
        public bool exportSpriteWithMask { get; set; } = true;
        public Live2DMotionMode l2dMotionMode { get; set; } = Live2DMotionMode.MonoBehaviour;
        public bool l2dForceBezier { get; set; }
        public bool showConsole { get; set; } = true;
        public bool useFileLogger { get; set; }
        public bool buildTreeStructure { get; set; } = true;
        public int filenameFormat { get; set; }
        public bool parallelExport { get; set; } = true;
        public int parallelExportCount { get; set; } = -1;
        public bool useTypetreeLoading { get; set; } = true;
        public GuiColorTheme guiColorTheme { get; set; } = GuiColorTheme.System;
        public Live2DModelGroupOption l2dModelGroupOption { get; set; } = Live2DModelGroupOption.ContainerPath;
        public bool l2dAssetSearchByFilename { get; set; }
        public bool useDumpTreeView { get; set; }
        public bool autoplayAudio { get; set; }
        public string fbxSettings { get; set; } = "";
        public bool decompressToDisk { get; set; }
        public bool overwriteExistingFiles { get; set; }
        public bool meshLazyLoad { get; set; } = true;
        public bool rawByteArrayFromMono { get; set; }

        public void Save()
        {
            var dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }

        private static Settings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath);
                    return JsonSerializer.Deserialize<Settings>(json) ?? new Settings();
                }
            }
            catch
            {
                // 损坏的配置回退到默认值
            }
            return new Settings();
        }
    }
}

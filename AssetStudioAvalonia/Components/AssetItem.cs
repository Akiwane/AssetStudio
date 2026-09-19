using AssetStudio;

namespace AssetStudioAvalonia
{
    /// <summary>
    /// 资产列表行。绑定字段必须是属性，Avalonia DataGrid 无法读取 public 字段。
    /// </summary>
    public class AssetItem
    {
        public Object Asset { get; set; }
        public SerializedFile SourceFile { get; set; }
        public string Container { get; set; } = string.Empty;
        public string TypeString { get; set; }
        public long m_PathID { get; set; }
        public long FullSize { get; set; }
        public string SizeText => FormatByteSize(FullSize);
        public ClassIDType Type { get; set; }
        public string InfoText { get; set; }
        public string UniqueID { get; set; }
        public string Text { get; set; }
        public GameObjectTreeNode TreeNode { get; set; }

        public AssetItem(Object asset)
        {
            Asset = asset;
            SourceFile = asset.assetsFile;
            Type = asset.type;
            TypeString = Type.ToString();
            m_PathID = asset.m_PathID;
            FullSize = asset.byteSize;
        }

        /// <summary>
        /// 按 1024 进位：B → KB → MB → GB → TB。
        /// </summary>
        public static string FormatByteSize(long bytes)
        {
            if (bytes < 1024)
                return $"{bytes} B";
            double value = bytes;
            var units = new[] { "B", "KB", "MB", "GB", "TB" };
            var unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }
            return $"{value:0.##} {units[unit]}";
        }

        public void SetSubItems()
        {
        }
    }
}

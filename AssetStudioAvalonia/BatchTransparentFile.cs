using System;
using System.Collections.Generic;
using System.IO;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace AssetStudioAvalonia
{
    public sealed class BatchTransparentItem
    {
        public string Name { get; set; }
        public long PathId { get; set; }
        public string SourceFile { get; set; }
        public string Type { get; set; }
    }

    public sealed class BatchTransparentFile
    {
        public List<BatchTransparentItem> Items { get; set; } = new List<BatchTransparentItem>();

        public static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AssetStudioModAvalonia",
            "batch-transparent.yaml");

        public static BatchTransparentFile Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                    return new BatchTransparentFile();
                var deserializer = new DeserializerBuilder()
                    .WithNamingConvention(CamelCaseNamingConvention.Instance)
                    .IgnoreUnmatchedProperties()
                    .Build();
                return deserializer.Deserialize<BatchTransparentFile>(File.ReadAllText(FilePath))
                       ?? new BatchTransparentFile();
            }
            catch
            {
                return new BatchTransparentFile();
            }
        }

        public void Save()
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var serializer = new SerializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .Build();
            File.WriteAllText(FilePath, serializer.Serialize(this));
        }

        public bool TryAdd(AssetItem asset)
        {
            if (asset == null || string.IsNullOrEmpty(asset.Text))
                return false;
            if (Items.Exists(x => x.PathId == asset.m_PathID
                                  && string.Equals(x.SourceFile, SourceName(asset), StringComparison.OrdinalIgnoreCase)
                                  && string.Equals(x.Name, asset.Text, StringComparison.Ordinal)))
                return false;
            Items.Add(new BatchTransparentItem
            {
                Name = asset.Text,
                PathId = asset.m_PathID,
                SourceFile = SourceName(asset),
                Type = asset.TypeString
            });
            return true;
        }

        /// <summary>
        /// 先按 name+pathId+source 精确匹配，再退回同名图片资产；多名则返回空并给出原因。
        /// </summary>
        public static List<AssetItem> FindImageAssets(IEnumerable<AssetItem> pool, BatchTransparentItem item, out string warning)
        {
            warning = null;
            var list = new List<AssetItem>();
            if (pool == null || item == null || string.IsNullOrEmpty(item.Name))
                return list;

            foreach (var asset in pool)
            {
                if (!TextureDiskPatch.IsImageAsset(asset))
                    continue;
                var exact = string.Equals(asset.Text, item.Name, StringComparison.Ordinal)
                            && asset.m_PathID == item.PathId
                            && (string.IsNullOrEmpty(item.SourceFile)
                                || string.Equals(SourceName(asset), item.SourceFile, StringComparison.OrdinalIgnoreCase));
                if (exact)
                {
                    list.Add(asset);
                    return list;
                }
            }

            foreach (var asset in pool)
            {
                if (TextureDiskPatch.IsImageAsset(asset) && string.Equals(asset.Text, item.Name, StringComparison.Ordinal))
                    list.Add(asset);
            }

            if (list.Count > 1)
            {
                warning = $"资产名 \"{item.Name}\" 匹配到 {list.Count} 项，已跳过。请在名单中保留 PathId。";
                list.Clear();
            }
            else if (list.Count == 0)
                warning = $"未找到名为 \"{item.Name}\" 的图片资产。";
            return list;
        }

        private static string SourceName(AssetItem asset)
            => asset.SourceFile?.fileName ?? Path.GetFileName(asset.SourceFile?.fullName ?? "");
    }
}

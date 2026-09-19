using System.Collections.ObjectModel;
using System.Text.Json;
using AssetStudio;

namespace AssetStudioAvalonia
{
    /// <summary>
    /// 把资产 Dump 的 JSON 转成可绑定树，对应原 WinForm JsonTreeView。
    /// </summary>
    internal static class JsonDumpTree
    {
        public static void Load(ObservableCollection<SceneTreeNode> roots, JsonDocument jsonDoc, string rootName)
        {
            roots.Clear();
            if (jsonDoc == null)
            {
                Logger.Info("Unable to build tree view of current object");
                return;
            }

            var rootNode = new SceneTreeNode(rootName) { IsExpanded = true };
            foreach (var property in jsonDoc.RootElement.EnumerateObject())
            {
                var childNode = new SceneTreeNode(property.Name);
                rootNode.Add(childNode);
                AddNodes(property.Value, childNode);
            }
            roots.Add(rootNode);
        }

        private static void AddNodes(JsonElement jsonElement, SceneTreeNode treeNode)
        {
            switch (jsonElement.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in jsonElement.EnumerateObject())
                    {
                        var childNode = new SceneTreeNode(property.Name);
                        treeNode.Add(childNode);
                        AddNodes(property.Value, childNode);
                    }
                    break;
                case JsonValueKind.Array:
                    const int arrayLenLimit = 500;
                    var arrayLen = jsonElement.GetArrayLength();
                    if (arrayLen == 0)
                    {
                        SetValue(jsonElement, treeNode);
                    }
                    else
                    {
                        var i = 0;
                        foreach (var jsonArrayElem in jsonElement.EnumerateArray())
                        {
                            if (jsonArrayElem.ValueKind == JsonValueKind.Number)
                            {
                                SetValue(jsonElement, treeNode);
                                break;
                            }

                            if (i > arrayLenLimit)
                            {
                                treeNode.Add(new SceneTreeNode($"[{i++}-{arrayLen - 1}] Skipped. Too many elements to display"));
                                break;
                            }

                            var childNode = new SceneTreeNode($"[{i++}]");
                            treeNode.Add(childNode);
                            AddNodes(jsonArrayElem, childNode);
                        }
                    }
                    break;
                default:
                    SetValue(jsonElement, treeNode);
                    break;
            }
        }

        private static void SetValue(JsonElement jsonElem, SceneTreeNode node)
        {
            const int maxStrLen = 128;
            var endStr = "...";
            var strValue = jsonElem.ToString();
            if (jsonElem.ValueKind == JsonValueKind.Array)
            {
                strValue = strValue.Replace("\r", "").Replace("\n", "").Replace(" ", "").Replace(",", ", ");
                endStr += "]";
            }
            if (jsonElem.ValueKind == JsonValueKind.Null)
                strValue = jsonElem.GetRawText();
            node.Text += strValue?.Length > maxStrLen
                ? $": {strValue.Substring(0, maxStrLen)}{endStr}"
                : $": {strValue}";
        }
    }
}

using System.Text;
using AssetStudio;

namespace AssetStudioAvalonia
{
    public class TypeTreeItem
    {
        private TypeTree m_Type;
        public string Text { get; }
        public int TypeID { get; }
        public string Version { get; }

        public TypeTreeItem(int typeID, TypeTree m_Type, string version)
        {
            this.m_Type = m_Type;
            TypeID = typeID;
            Version = version;
            Text = m_Type.m_Nodes[0].m_Type + " " + m_Type.m_Nodes[0].m_Name;
        }

        public override string ToString()
        {
            var sb = new StringBuilder();
            for (var i = 0; i < m_Type.m_Nodes.Count; i++)
            {
                var node = m_Type.m_Nodes[i];
                if (node.m_Type == "string" && i + 1 < m_Type.m_Nodes.Count && m_Type.m_Nodes[i + 1].m_Type != "Array")
                    node.m_Type = "CustomType";

                sb.AppendFormat("{0}{1} {2} {3} {4}\r\n",
                    new string('\t', node.m_Level), node.m_Type, node.m_Name, node.m_ByteSize, (node.m_MetaFlag & 0x4000) != 0);
            }
            return sb.ToString();
        }
    }
}

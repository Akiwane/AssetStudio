using AssetStudio;

namespace AssetStudioAvalonia
{
    public class GameObjectTreeNode : SceneTreeNode
    {
        public GameObject gameObject;

        public GameObjectTreeNode(GameObject gameObject) : base(gameObject.m_Name)
        {
            this.gameObject = gameObject;
        }
    }
}

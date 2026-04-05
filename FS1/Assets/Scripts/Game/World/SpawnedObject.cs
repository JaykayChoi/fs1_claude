namespace FS1.Game.World
{
    using UnityEngine;

    public sealed class SpawnedObject : MonoBehaviour
    {
        [Tooltip("Object type identifier, e.g. palm-tree, small-rock.")]
        public string ObjectType;

        [Tooltip("Maximum hit points before object is destroyed.")]
        public int MaxHp;

        [Tooltip("Current hit points.")]
        public int CurrentHp;

        [Tooltip("Tool required to harvest this object: axe, pickaxe, scythe.")]
        public string RequiredTool;

        [Tooltip("Resource names dropped when destroyed.")]
        public string[] Drops;
    }
}

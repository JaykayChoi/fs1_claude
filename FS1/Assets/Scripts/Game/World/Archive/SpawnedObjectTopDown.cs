using FS1.Game.World.Homestead;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Archive
{
    using UnityEngine;

    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public sealed class SpawnedObjectTopDown : MonoBehaviour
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

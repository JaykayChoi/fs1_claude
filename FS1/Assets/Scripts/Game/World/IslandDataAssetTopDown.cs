using UnityEngine;

namespace FS1.Game.World
{
    [CreateAssetMenu(
        fileName = "IslandDataTopDown",
        menuName = "FS1/World/Island Data")]
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public sealed class IslandDataAssetTopDown : ScriptableObject
    {
        [SerializeField]
        private IslandDataTopDown data;

        public IslandDataTopDown Data
        {
            get => data;
            set => data = value;
        }
    }
}

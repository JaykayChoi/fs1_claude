using UnityEngine;

namespace FS1.Game.World.Coords
{
    public static class SortingLayerUtil
    {
        public const string Ground = "Ground";

        // Cloud overlay (fog of war). Documented Y-sort exception: a flat Chunk-mode layer
        // that sits BELOW GameplayYSort, so facilities/player always draw above the cloud.
        // The approach-ship is rendered on this layer below the cloud's order to stay hidden
        // over clouded sea (see ShipApproachAnimator).
        public const string CloudOverlay = "CloudOverlay";

        public const string GameplayYSort = "GameplayYSort";
        public const string Foreground = "Foreground";
        public const string UI = "UI";

        public static bool Exists(string name)
        {
            SortingLayer[] layers = SortingLayer.layers;
            for (int i = 0; i < layers.Length; i++)
            {
                if (layers[i].name == name)
                {
                    return true;
                }
            }
            return false;
        }
    }
}

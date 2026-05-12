using UnityEngine;

namespace FS1.Game.World.Coords
{
    public static class SortingLayerUtil
    {
        public const string Ground = "Ground";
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

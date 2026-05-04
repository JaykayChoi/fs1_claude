using UnityEngine;

namespace FS1.Game.World
{
    [CreateAssetMenu(
        fileName = "HomesteadCloudOverlayProfile",
        menuName = "FS1/Homestead/Cloud Overlay Profile")]
    public sealed class HomesteadCloudOverlayProfile : ScriptableObject
    {
        [Header("Sea Reveal (앞바다)")]
        [Tooltip("초기 소유 영역 가장자리(xMin)에서 몇 번째 타일부터 바다가 보이기 시작하는지. 1이면 xMin+1(=91)부터 바다가 보임.")]
        [Range(0, 15)]
        public int SeaRevealStartOffset = 1;

        [Tooltip("몇 Y행마다 가시 바다 너비가 양쪽 각 1타일씩 줄어드는지 (계단 깊이). 1=매 행, 2=두 행마다.")]
        [Range(1, 100)]
        public int SeaStepDepth = 2;
    }
}

using UnityEngine;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    [CreateAssetMenu(
        fileName = "HomesteadCloudOverlayProfile",
        menuName = "FS1/Homestead/Cloud Overlay Profile")]
    public sealed class HomesteadCloudOverlayProfile : ScriptableObject
    {
        [Header("Sea Reveal (앞바다)")]
        [Tooltip("초기 소유 영역 가장자리 기준으로 바다 구름이 걷히기 시작하는 오프셋. 양수: 안쪽으로 밀림(좁아짐), 음수: 바깥으로 확장(넓어짐). 예) 0=20x20, -1=22x22 기준.")]
        [Range(-80, 20)]
        public int SeaRevealStartOffset = 1;

        [Tooltip("몇 Y행마다 가시 바다 너비가 양쪽 각 1타일씩 줄어드는지 (계단 깊이). 1=매 행, 2=두 행마다.")]
        [Range(1, 100)]
        public int SeaStepDepth = 2;
    }
}

using UnityEngine;

namespace FS1.Core.Config
{
    // Tutorial-presentation tuning asset (Assets/Content/Shared/Config/TutorialConfig.asset),
    // grouped per main quest. Exposed to runtime ONLY as ITutorialConfig (the GameConfig
    // convention — consumers never reference the concrete asset); registered in
    // ProjectLifetimeScope with a CreateInstance fallback so an unwired slot still carries the
    // serialized defaults. Add a new [Header("MainQuestN")] block as more scripted main-quest
    // presentations are added.
    [CreateAssetMenu(fileName = "TutorialConfig", menuName = "FS1/Config/Tutorial Config")]
    public sealed class TutorialConfig : ScriptableObject, ITutorialConfig
    {
        [Header("MainQuest1")]
        [Tooltip("MQ1 함대 도착 시네마틱 슬라이드 길이(초). 부두 순항 속도(HomesteadConfig.ShipSpeed)와 동일 감속을 쓰며, 이 값은 순항 거리만 바꾼다(속도는 안 바뀜). 기본 3.")]
        [Range(0.5f, 30f)]
        [SerializeField] private float mainQuest1ShipArrivalSeconds = 3f;

        [Tooltip("MQ1 함대 도착 시네마틱 재생 중 스킵 버튼 노출 여부(프롤로그 스킵 버튼과 동일 외형/위치). 클릭 시 즉시 정박 + 성공 경로(시작 대화 오픈). 기본 true.")]
        [SerializeField] private bool mainQuest1SkipButtonVisibility = true;

        float ITutorialConfig.MainQuest1ShipArrivalSeconds => mainQuest1ShipArrivalSeconds;
        bool ITutorialConfig.MainQuest1SkipButtonVisibility => mainQuest1SkipButtonVisibility;
    }
}

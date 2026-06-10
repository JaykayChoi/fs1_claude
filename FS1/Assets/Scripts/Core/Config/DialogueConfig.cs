using UnityEngine;

namespace FS1.Core.Config
{
    // Dialogue-overlay presentation tuning asset
    // (Assets/Content/Shared/Config/DialogueConfig.asset). Exposed to runtime ONLY as
    // IDialogueConfig (the GameConfig convention — consumers never reference the concrete
    // asset); registered in ProjectLifetimeScope with a CreateInstance fallback so an unwired
    // slot still carries the serialized defaults. Tick rates are NOT here on purpose — they
    // are implementation details of the View's scheduler (see DialogueOverlayView), not
    // designer-facing tuning.
    [CreateAssetMenu(fileName = "DialogueConfig", menuName = "FS1/Config/Dialogue Config")]
    public sealed class DialogueConfig : ScriptableObject, IDialogueConfig
    {
        [Header("Typewriter")]
        [Tooltip("대사 한 글자씩 출력 속도(글자/초). 한글 음절·영어 알파벳 동일 적용. 기본 60.")]
        [Range(5f, 200f)]
        [SerializeField] private float typewriterCharsPerSecond = 60f;

        [Header("Portrait Shake")]
        [Tooltip("대사 시작(타이핑 시작) 후 흔들림이 시작되기까지의 딜레이(초). 텍스트가 먼저 나오고 흔들림이 따라온다. 기본 0.2.")]
        [Range(0f, 2f)]
        [SerializeField] private float shakeStartDelaySeconds = 0.2f;

        [Tooltip("초상화 흔들림 전체 길이(초, 딜레이 이후부터). 시작이 가장 강하고 이 시간에 걸쳐 감쇠 후 정지. 기본 0.4.")]
        [Range(0.05f, 2f)]
        [SerializeField] private float shakeDurationSeconds = 0.4f;

        [Tooltip("가로 흔들림 진폭(px, 1920x1080 패널 기준). 기본 12.")]
        [Range(1f, 60f)]
        [SerializeField] private float shakeAmplitudePixels = 12f;

        [Tooltip("흔들림 진동수(Hz). 기본 13 — 0.4초 동안 약 5회 왕복.")]
        [Range(1f, 40f)]
        [SerializeField] private float shakeFrequencyHz = 13f;

        [Tooltip("세로 보조 진동 비율(가로 진폭 대비). 0 = 가로만. 기본 0.3.")]
        [Range(0f, 1f)]
        [SerializeField] private float shakeVerticalFactor = 0.3f;

        float IDialogueConfig.TypewriterCharsPerSecond => typewriterCharsPerSecond;
        float IDialogueConfig.ShakeStartDelaySeconds => shakeStartDelaySeconds;
        float IDialogueConfig.ShakeDurationSeconds => shakeDurationSeconds;
        float IDialogueConfig.ShakeAmplitudePixels => shakeAmplitudePixels;
        float IDialogueConfig.ShakeFrequencyHz => shakeFrequencyHz;
        float IDialogueConfig.ShakeVerticalFactor => shakeVerticalFactor;
    }
}

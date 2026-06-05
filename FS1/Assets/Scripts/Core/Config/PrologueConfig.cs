using System.Collections.Generic;
using UnityEngine;

namespace FS1.Core.Config
{
    // ─────────────────────────────────────────────────────────────────────────
    // PrologueConfig — ScriptableObject backing every designer-tunable value of
    // the prologue cutscene (PRD reference/ai_img/prologue/prd.md §5/§6/§7).
    // Lives at Content/Shared/Config/PrologueConfig.asset (Addressables address
    // "PrologueConfig" via the Config group rule; DI hands it to the overlay as
    // IPrologueConfig from a ProjectLifetimeScope inspector slot, the GameConfig
    // pattern).
    //
    // Same convention as GameConfig (see its header for the full rationale):
    // every value is exposed ONLY through the narrow IPrologueConfig interface —
    // no public fields, no public properties on this class. The serialized
    // DEFAULTS below ARE the PRD values, so a missing/unwired asset still plays
    // the authored sequence (the CreateInstance fallback in ProjectLifetimeScope).
    // ─────────────────────────────────────────────────────────────────────────
    [CreateAssetMenu(fileName = "PrologueConfig", menuName = "FS1/PrologueConfig")]
    public sealed class PrologueConfig : ScriptableObject, IPrologueConfig
    {
        // ── Localization ────────────────────────────────────────────────────
        [Header("Localization")]
        [Tooltip("모든 LocalizationKey 가 조회되는 StringTable 이름.")]
        [SerializeField] private string localizationTable = "Prologue";

        // ── Timeline (PRD §5 title cards + §7 image cuts, unified) ──────────
        // 빈 ImageAddress = 검은 화면 타이틀 카드, 채우면 이미지 컷.
        // 엔트리의 -1 / Inherit 값은 entryDefaults 의 공용 기본값으로 해석되므로
        // 아래 기본 타임라인은 기본값과 다른 필드만 명시한다 (sparse authoring).
        // 카드 0-A: fadeIn 0.25 / hold 1.1 / fadeOut 0.25 (총 1.6s)
        // 카드 0-B: fadeIn 0.25 / hold 2.1 / fadeOut 0.25 (총 2.6s — 원안
        //           0-B/0-C 를 한 문장으로 병합, hold 1.3+0.8 합산)
        // 씬 1: 지연 0.25 / 유지 2.0 / 전환 0.15 컷           (총 2.4s)
        // 씬 2: 지연 0.25 / 유지 2.2 / 전환 0.15 컷           (총 2.6s)
        // 씬 3: 지연 0.3  / 유지 2.1 / 전환 0.2  컷           (총 2.6s)
        // 씬 4: 지연 0.25 / 유지 2.0 / 전환 0.7  크로스페이드  (총 3.0s)
        // 씬 5: 지연 0.4  / 유지 2.3 / 이미지 유지 0.5 / 종료 페이드 0.5 (총 3.7s)
        [Header("Timeline (PRD §5 + §7)")]
        [Tooltip("엔트리 필드가 -1(또는 Inherit)일 때 적용되는 공용 기본 타이밍.")]
        [SerializeField] private PrologueEntryDefaults entryDefaults = new PrologueEntryDefaults
        {
            TextDelaySeconds = 0.25f,
            TextFadeInSeconds = 0f,
            TextHoldSeconds = 2.0f,
            TextFadeOutSeconds = 0f,
            PostTextHoldSeconds = 0f,
            TransitionSeconds = 0.15f,
            TransitionType = PrologueTransitionType.Cut,
        };

        [Tooltip("재생 타임라인 (앞에서부터 순서대로). ImageAddress 를 비우면 검은 화면 타이틀 카드. "
            + "-1 / Inherit 필드는 위 공용 기본값을 사용.")]
        [SerializeField] private List<PrologueEntry> entries = new List<PrologueEntry>
        {
            new PrologueEntry
            {
                ImageAddress = "", LocalizationKey = "prologue_title_001",
                TextDelaySeconds = 0f, TextFadeInSeconds = 0.25f,
                TextHoldSeconds = 1.1f, TextFadeOutSeconds = 0.25f,
                TransitionSeconds = 0f,
            },
            new PrologueEntry
            {
                ImageAddress = "", LocalizationKey = "prologue_title_002",
                TextDelaySeconds = 0f, TextFadeInSeconds = 0.25f,
                TextHoldSeconds = 2.1f, TextFadeOutSeconds = 0.25f,
                TransitionSeconds = 0f,
            },
            new PrologueEntry
            {
                ImageAddress = "prologue-1", LocalizationKey = "prologue_dialogue_001",
            },
            new PrologueEntry
            {
                ImageAddress = "prologue-2", LocalizationKey = "prologue_dialogue_002",
                TextHoldSeconds = 2.2f,
            },
            new PrologueEntry
            {
                ImageAddress = "prologue-3", LocalizationKey = "prologue_dialogue_003",
                TextDelaySeconds = 0.3f, TextHoldSeconds = 2.1f,
                TransitionSeconds = 0.2f,
            },
            new PrologueEntry
            {
                ImageAddress = "prologue-4", LocalizationKey = "prologue_dialogue_004",
                TransitionSeconds = 0.7f, TransitionType = PrologueTransitionType.Crossfade,
            },
            new PrologueEntry
            {
                ImageAddress = "prologue-5", LocalizationKey = "prologue_dialogue_005",
                TextDelaySeconds = 0.4f, TextHoldSeconds = 2.3f,
                PostTextHoldSeconds = 0.5f,
                TransitionSeconds = 0.5f, TransitionType = PrologueTransitionType.EndFade,
            },
        };

        [Tooltip("실제로 재생할 엔트리 개수 (앞에서부터, 타이틀 카드 포함). 0 이하 = 전부 재생. "
            + "예: 엔트리가 7개여도 6 이면 6번째까지만 보여주고 종료 (마지막 엔트리는 항상 검은 화면으로 페이드).")]
        [SerializeField] private int playLength;

        // ── Text styling (PRD §5/§6) ────────────────────────────────────────
        [Header("Text Styling (PRD §5/§6)")]
        [Tooltip("타이틀 카드 폰트 크기 (px). PRD §5: 48.")]
        [SerializeField] private float titleFontSize = 48f;

        [Tooltip("대사 자막 폰트 크기 (px). PRD §6: 46.")]
        [SerializeField] private float subtitleFontSize = 46f;

        [Tooltip("대사 자막 Stroke 두께 (px). PRD §6: 3.")]
        [SerializeField] private float subtitleStrokeWidth = 3f;

        [Tooltip("텍스트 기준 좌표 X (1920×1080 패널 기준). PRD §6: 960 (중앙).")]
        [SerializeField] private float subtitleReferenceX = 960f;

        [Tooltip("텍스트 기준 좌표 Y (1920×1080 패널 기준). PRD §6 원안 940 — 오너 결정으로 990 (더 아래).")]
        [SerializeField] private float subtitleReferenceY = 990f;

        // ── Interface implementations ───────────────────────────────────────
        // Explicit on purpose — the only way to read a value is via the interface
        // DI hands out (the GameConfig convention).
        string IPrologueConfig.LocalizationTable => localizationTable;
        PrologueEntryDefaults IPrologueConfig.EntryDefaults => entryDefaults;
        IReadOnlyList<PrologueEntry> IPrologueConfig.Entries => entries;
        int IPrologueConfig.PlayLength => playLength;
        float IPrologueConfig.TitleFontSize => titleFontSize;
        float IPrologueConfig.SubtitleFontSize => subtitleFontSize;
        float IPrologueConfig.SubtitleStrokeWidth => subtitleStrokeWidth;
        float IPrologueConfig.SubtitleReferenceX => subtitleReferenceX;
        float IPrologueConfig.SubtitleReferenceY => subtitleReferenceY;
    }
}

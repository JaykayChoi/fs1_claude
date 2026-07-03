using System.Collections.Generic;
using UnityEngine;

namespace FS1.Core.Config
{
    // ─────────────────────────────────────────────────────────────────────────
    // PrologueConfig — ScriptableObject backing every designer-tunable value of
    // the prologue cutscene (PRD reference/ai_img/prologue/backup/new_world/prd.md §5/§6/§7).
    // Lives at Content/Prologue/Config/PrologueConfig.asset (Addressables address
    // "PrologueConfig" via the Config group rule; DI hands it to the overlay as
    // IPrologueConfig from a ProjectLifetimeScope inspector slot, the GameConfig
    // pattern).
    //
    // Same convention as GameConfig (see its header for the full rationale):
    // every value is exposed ONLY through the narrow IPrologueConfig interface —
    // no public fields, no public properties on this class. Each timeline entry is
    // fully self-contained (no shared defaults / inheritance) — the serialized
    // values below ARE the authored sequence, so a missing/unwired asset still
    // plays something (the CreateInstance fallback in ProjectLifetimeScope).
    // ─────────────────────────────────────────────────────────────────────────
    [CreateAssetMenu(fileName = "PrologueConfig", menuName = "FS1/PrologueConfig")]
    public sealed class PrologueConfig : ScriptableObject, IPrologueConfig
    {
        // ── Localization ────────────────────────────────────────────────────
        [Header("Localization")]
        [Tooltip("모든 SubtitlesLocalizationKeys 가 조회되는 StringTable 이름.")]
        [SerializeField] private string localizationTable = "Prologue";

        // ── Timeline (PRD §5 title cards + §7 image cuts + dialogue) ────────
        // 빈 ImageAddress = 검은 화면. Type=Subtitles 는 자막/타이틀 카드,
        // Type=Dialogue 는 CMS 대화 UI 를 연다. 각 엔트리는 모든 값을 명시한다.
        [Header("Timeline (PRD §5 + §7)")]
        [Tooltip("재생 타임라인 (앞에서부터 순서대로). ImageAddress 를 비우면 검은 화면. "
            + "Type 으로 자막/대화를 선택.")]
        [SerializeField] private List<PrologueEntry> entries = new List<PrologueEntry>
        {
            new PrologueEntry
            {
                Type = PrologueEntryType.Subtitles,
                ImageAddress = "",
                SubtitlesLocalizationKeys = new List<string> { "prologue_1_1" },
                SubtitlesDelaySeconds = 0f, SubtitlesFadeInSeconds = 0.25f,
                SubtitlesHoldSeconds = 1.1f, SubtitlesFadeOutSeconds = 0.25f,
                TransitionSeconds = 0f, TransitionType = PrologueTransitionType.Cut,
            },
            new PrologueEntry
            {
                Type = PrologueEntryType.Subtitles,
                ImageAddress = "prologue-1",
                SubtitlesLocalizationKeys = new List<string> { "prologue_1_2" },
                SubtitlesDelaySeconds = 0.25f, SubtitlesHoldSeconds = 2.0f,
                TransitionSeconds = 0.15f, TransitionType = PrologueTransitionType.Cut,
            },
        };

        [Tooltip("실제로 재생할 엔트리 개수 (앞에서부터). 0 이하 = 전부 재생. "
            + "예: 엔트리가 7개여도 6 이면 6번째까지만 보여주고 종료 (마지막 엔트리는 항상 검은 화면으로 페이드).")]
        [SerializeField] private int playLength;

        // ── Skip button ─────────────────────────────────────────────────────
        [Header("Skip Button")]
        [Tooltip("재생 중 스킵 버튼 노출 여부. 기본 true (노출).")]
        [SerializeField] private bool skipButtonVisibility = true;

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
        IReadOnlyList<PrologueEntry> IPrologueConfig.Entries => entries;
        int IPrologueConfig.PlayLength => playLength;
        bool IPrologueConfig.SkipButtonVisibility => skipButtonVisibility;
        float IPrologueConfig.TitleFontSize => titleFontSize;
        float IPrologueConfig.SubtitleFontSize => subtitleFontSize;
        float IPrologueConfig.SubtitleStrokeWidth => subtitleStrokeWidth;
        float IPrologueConfig.SubtitleReferenceX => subtitleReferenceX;
        float IPrologueConfig.SubtitleReferenceY => subtitleReferenceY;
    }
}

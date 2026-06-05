using System.Collections.Generic;
using UnityEngine;

namespace FS1.Core.Config
{
    // How a prologue entry hands over to the NEXT entry (PRD §7 "전환 방식").
    public enum PrologueTransitionType
    {
        // Use the timeline-level default (PrologueEntryDefaults.TransitionType).
        // The enum counterpart of the -1 sentinel on the timing floats.
        Inherit = -1,

        // Hard cut: the next entry's image replaces this one instantly after
        // TransitionSeconds elapses as a plain delay.
        Cut = 0,

        // Crossfade: the next entry's image fades in over this one for
        // TransitionSeconds. Fading FROM a black entry is a plain fade-in.
        Crossfade = 1,

        // End fade: this entry's image fades to black for TransitionSeconds
        // before the next entry (or the end of the sequence).
        EndFade = 2,
    }

    // Timeline-level shared timing values. Any PrologueEntry field left at -1
    // (or TransitionType.Inherit) resolves to the matching value here, so the
    // common case is authored ONCE and entries only override what differs.
    [System.Serializable]
    public sealed class PrologueEntryDefaults
    {
        [Tooltip("공용 기본: 엔트리 시작 후 텍스트가 나오기까지의 지연 (초).")]
        public float TextDelaySeconds = 0.25f;

        [Tooltip("공용 기본: 텍스트 페이드 인 시간 (초). 0 이면 즉시 표시.")]
        public float TextFadeInSeconds;

        [Tooltip("공용 기본: 텍스트 유지 시간 (초).")]
        public float TextHoldSeconds = 2f;

        [Tooltip("공용 기본: 텍스트 페이드 아웃 시간 (초). 0 이면 즉시 숨김.")]
        public float TextFadeOutSeconds;

        [Tooltip("공용 기본: 텍스트가 사라진 뒤 전환 시작 전까지의 유지 시간 (초).")]
        public float PostTextHoldSeconds;

        [Tooltip("공용 기본: 다음 엔트리로의 전환 시간 (초).")]
        public float TransitionSeconds = 0.15f;

        [Tooltip("공용 기본: 다음 엔트리로의 전환 방식 (Inherit 제외).")]
        public PrologueTransitionType TransitionType = PrologueTransitionType.Cut;
    }

    // One prologue timeline entry. The single unified shape for BOTH kinds:
    // an EMPTY ImageAddress means a black-screen title card (the PRD §5 cards);
    // a non-empty one means a fullscreen image cut (PRD §7).
    //
    // Every timing field defaults to -1 = "inherit the timeline-level default"
    // (PrologueEntryDefaults); set a non-negative value to override just that
    // field. TransitionType uses Inherit the same way. Resolution happens once
    // at playback start (PrologueOverlay), so authoring stays sparse.
    [System.Serializable]
    public sealed class PrologueEntry
    {
        // FIRST serialized string field on purpose: Unity's Inspector uses it as
        // the list-element header, and every entry has a LocalizationKey (an
        // ImageAddress-first order would leave title-card headers blank).
        [Tooltip("Prologue StringTable 의 텍스트 키 (예: prologue_title_001 / prologue_dialogue_001). "
            + "인스펙터 리스트의 요소 이름으로도 표시됨.")]
        public string LocalizationKey;

        [Tooltip("전체 화면 이미지의 Addressables 주소 (예: prologue-1). "
            + "비워두면 검은 화면(타이틀 카드)으로 재생.")]
        public string ImageAddress;

        [Tooltip("엔트리 시작(이미지 표시) 후 텍스트가 나오기까지의 지연 (초). -1 = 공용 기본값 사용.")]
        public float TextDelaySeconds = -1f;

        [Tooltip("텍스트 페이드 인 시간 (초). 0 이면 즉시 표시. -1 = 공용 기본값 사용.")]
        public float TextFadeInSeconds = -1f;

        [Tooltip("텍스트 유지 시간 (초). -1 = 공용 기본값 사용.")]
        public float TextHoldSeconds = -1f;

        [Tooltip("텍스트 페이드 아웃 시간 (초). 0 이면 즉시 숨김. -1 = 공용 기본값 사용.")]
        public float TextFadeOutSeconds = -1f;

        [Tooltip("텍스트가 사라진 뒤 전환 시작 전까지 화면을 유지하는 시간 (초). -1 = 공용 기본값 사용.")]
        public float PostTextHoldSeconds = -1f;

        [Tooltip("다음 엔트리로의 전환 시간 (초). -1 = 공용 기본값 사용.")]
        public float TransitionSeconds = -1f;

        [Tooltip("다음 엔트리로의 전환 방식. Inherit = 공용 기본값 사용. "
            + "Cut=즉시 교체 / Crossfade=겹쳐 페이드 / EndFade=검은 화면으로 페이드.")]
        public PrologueTransitionType TransitionType = PrologueTransitionType.Inherit;

        // Black-screen title card vs fullscreen image cut — the ONE switch the
        // unified shape branches on (text label/font choice, layer handling).
        public bool IsTitleCard => string.IsNullOrEmpty(ImageAddress);
    }

    /// <summary>
    /// Narrow read-only view of <see cref="PrologueConfig"/> for the prologue overlay
    /// (the GameConfig interface convention — consumers never reference the concrete SO).
    /// Every PRD §5/§7 timing/size/address lives here; nothing is hardcoded in playback code.
    /// </summary>
    public interface IPrologueConfig
    {
        // The `Prologue` StringTable name all LocalizationKeys resolve against.
        string LocalizationTable { get; }

        // Timeline-level shared timing defaults — entry fields at -1/Inherit
        // resolve to these.
        PrologueEntryDefaults EntryDefaults { get; }

        // The full cutscene timeline, played front-to-back. Black title cards
        // and image cuts interleave freely (empty ImageAddress = title card).
        IReadOnlyList<PrologueEntry> Entries { get; }

        // How many of Entries actually play, front-to-back. <= 0 means "all".
        // The last played entry always exits into the retained black frame.
        int PlayLength { get; }

        // Title card text: 48px (PRD §5). Applied when an entry IsTitleCard.
        float TitleFontSize { get; }

        // Subtitle text: 46px, stroke 3px (PRD §6). Applied on image entries.
        // Both kinds share the same bottom-center reference point below.
        float SubtitleFontSize { get; }
        float SubtitleStrokeWidth { get; }
        float SubtitleReferenceX { get; }
        float SubtitleReferenceY { get; }
    }
}

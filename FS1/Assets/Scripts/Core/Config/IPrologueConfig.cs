using System.Collections.Generic;
using UnityEngine;

namespace FS1.Core.Config
{
    // What a prologue entry plays. The ONE switch the playback loop branches on
    // for content (separate from the IsTitleCard image-vs-black switch, which only
    // affects the Subtitles path).
    public enum PrologueEntryType
    {
        // Classic title-card / subtitle behavior: shows the SubtitlesLocalizationKeys
        // text(s) over the entry's image (or a black title card when ImageAddress is
        // empty), driven by the Subtitles* timing fields. Multiple keys play in
        // sequence (each gets the full timing cycle) and the entry ends after the last.
        Subtitles = 0,

        // Opens the CMS two-character dialogue overlay (IDialogueService) for the
        // DialogueStartNo..DialogueEndNo range INSTEAD of a subtitle. The entry ends
        // when the dialogue UI closes; the Subtitles* timing fields are ignored.
        Dialogue = 1,
    }

    // How a prologue entry hands over to the NEXT entry (PRD §7 "전환 방식").
    // Applies to BOTH entry types — the exit transition runs after the subtitle
    // timeline finishes (Subtitles) or after the dialogue UI closes (Dialogue).
    public enum PrologueTransitionType
    {
        // Hard cut: the next entry's image replaces this one instantly after
        // TransitionSeconds elapses as a plain delay.
        Cut = 0,

        // Crossfade: the next entry's image fades in over this one for
        // TransitionSeconds. Fading FROM a black entry is a plain fade-in.
        Crossfade = 1,

        // End fade: this entry's image fades to black for TransitionSeconds
        // before the next entry (or the end of the sequence). The next entry then
        // appears INSTANTLY at full brightness — a hard cut up from black (so it
        // looks like an abrupt brighten when the next entry is an image/dialogue).
        EndFade = 2,

        // Fade through black (dip to black): like EndFade, this entry's image fades
        // to black over TransitionSeconds — then OPTIONALLY holds on full black for
        // TransitionBlackHoldSeconds — then the NEXT entry fades IN from black over
        // that same TransitionSeconds, instead of popping in at full brightness. A
        // dip used to bridge two entries (or an entry and a dialogue) smoothly,
        // without the abrupt brighten EndFade leaves on hand-over. The black hold
        // (TransitionBlackHoldSeconds, 0 = no hold) is the pause at the dip's bottom.
        // Edge cases: fading INTO a black title card just stays black (no fade-in
        // needed); fading OUT of one is already black (only the hold + next entry's
        // fade-in run); on the LAST played entry it behaves exactly like EndFade
        // (fade to the retained black frame — no hold, no next entry to fade in).
        FadeThroughBlack = 3,
    }

    // One prologue timeline entry — fully self-contained (no shared defaults /
    // inheritance). Every field carries an explicit authored value. Field order
    // matches the desired Inspector order (Type first per the authoring request);
    // with Type as the first field, Unity's default list header shows "Element N"
    // (the entry's index).
    //
    // Two content kinds, selected by Type:
    //  • Subtitles — an EMPTY ImageAddress means a black-screen title card (PRD §5);
    //    a non-empty one means a fullscreen image cut (PRD §7). The
    //    SubtitlesLocalizationKeys text(s) are shown over it, one after another (each
    //    runs the full Subtitles* timing cycle); the entry ends after the last key.
    //    An EMPTY list shows no subtitle but the entry still dwells for its timing.
    //  • Dialogue — opens the CMS dialogue UI for DialogueStartNo..DialogueEndNo and
    //    advances when it closes. If ImageAddress is non-empty that image shows
    //    behind the dialogue UI; otherwise the black background shows (as before).
    [System.Serializable]
    public sealed class PrologueEntry
    {
        [Tooltip("엔트리 종류. Subtitles = 자막/타이틀 카드(기존 규칙). "
            + "Dialogue = 자막 대신 CMS 대화 UI 출력.")]
        public PrologueEntryType Type = PrologueEntryType.Subtitles;

        [Tooltip("전체 화면 이미지의 Addressables 주소 (예: prologue-1). "
            + "비워두면 검은 화면. Dialogue 타입도 값이 있으면 대화 UI 뒤에 이미지가 깔림.")]
        public string ImageAddress;

        [Tooltip("Prologue StringTable 의 자막 텍스트 키 목록 (예: prologue_title_001). "
            + "여러 개면 순차로 출력하며 각 텍스트가 아래 Subtitles 타이밍을 그대로 받는다. "
            + "비우면 자막 없음. Dialogue 타입에서는 사용하지 않음.")]
        public List<string> SubtitlesLocalizationKeys = new List<string>();

        [Tooltip("엔트리 시작(이미지 표시) 후 자막이 나오기까지의 지연 (초). Subtitles 타입 전용.")]
        public float SubtitlesDelaySeconds;

        [Tooltip("자막 페이드 인 시간 (초). 0 이면 즉시 표시. Subtitles 타입 전용.")]
        public float SubtitlesFadeInSeconds;

        [Tooltip("자막 유지 시간 (초). Subtitles 타입 전용.")]
        public float SubtitlesHoldSeconds;

        [Tooltip("자막 페이드 아웃 시간 (초). 0 이면 즉시 숨김. Subtitles 타입 전용.")]
        public float SubtitlesFadeOutSeconds;

        [Tooltip("자막이 사라진 뒤 전환 시작 전까지 화면을 유지하는 시간 (초). Subtitles 타입 전용.")]
        public float PostSubtitlesHoldSeconds;

        [Tooltip("Dialogue 타입: 표시할 첫 CMS Dialogue.No.")]
        public int DialogueStartNo;

        [Tooltip("Dialogue 타입: 표시할 마지막 CMS Dialogue.No (포함).")]
        public int DialogueEndNo;

        [Tooltip("다음 엔트리로의 전환 시간 (초). 두 타입 모두 동작.")]
        public float TransitionSeconds;

        [Tooltip("다음 엔트리로의 전환 방식 (두 타입 모두 동작). "
            + "Cut=즉시 교체 / Crossfade=겹쳐 페이드 / EndFade=검은 화면으로 페이드(다음은 즉시 밝아짐) / "
            + "FadeThroughBlack=검은 화면으로 페이드 후 다음을 서서히 다시 밝힘(딥 투 블랙).")]
        public PrologueTransitionType TransitionType = PrologueTransitionType.Cut;

        [Tooltip("FadeThroughBlack 전용: 검은 화면으로 페이드 아웃한 뒤 다음 엔트리를 다시 밝히기 "
            + "전까지 '완전한 검은 화면'을 유지하는 시간 (초). 0 이면 유지 없이 바로 다시 밝아짐. "
            + "다른 전환 방식에서는 무시됨.")]
        public float TransitionBlackHoldSeconds;

        // Black-screen title card vs fullscreen image cut — selects the Subtitles
        // path's font/label and the playback loop's image-layer hand-over. An empty
        // ImageAddress is a black background for BOTH entry types.
        public bool IsTitleCard => string.IsNullOrEmpty(ImageAddress);
    }

    /// <summary>
    /// Narrow read-only view of <see cref="PrologueConfig"/> for the prologue overlay
    /// (the GameConfig interface convention — consumers never reference the concrete SO).
    /// Every PRD §5/§7 timing/size/address lives here; nothing is hardcoded in playback code.
    /// </summary>
    public interface IPrologueConfig
    {
        // The `Prologue` StringTable name all SubtitlesLocalizationKeys resolve against.
        string LocalizationTable { get; }

        // The full cutscene timeline, played front-to-back. Each entry is
        // self-contained (Subtitles or Dialogue); an empty ImageAddress = black.
        IReadOnlyList<PrologueEntry> Entries { get; }

        // How many of Entries actually play, front-to-back. <= 0 means "all".
        // The last played entry always exits into the retained black frame.
        int PlayLength { get; }

        // Whether the skip button is shown during playback. Default false.
        bool SkipButtonVisibility { get; }

        // Title card text: 48px (PRD §5). Applied when a Subtitles entry IsTitleCard.
        float TitleFontSize { get; }

        // Subtitle text: 46px, stroke 3px (PRD §6). Applied on image entries.
        // Both kinds share the same bottom-center reference point below.
        float SubtitleFontSize { get; }
        float SubtitleStrokeWidth { get; }
        float SubtitleReferenceX { get; }
        float SubtitleReferenceY { get; }
    }
}

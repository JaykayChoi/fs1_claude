namespace FS1.Core.Config
{
    // Narrow runtime view of DialogueConfig (the ScriptableObject holding dialogue-overlay
    // presentation tuning). Consumers inject this interface, never the concrete asset — the
    // same convention as GameConfig's narrow config interfaces (see GameConfig.cs header).
    // Sole consumer today: DialogueOverlayView (typewriter reveal + portrait shake).
    public interface IDialogueConfig
    {
        // Typewriter reveal speed in characters per second. Precomposed Hangul syllables and
        // Latin letters are both exactly one UTF-16 char, so one value covers KR and EN
        // identically (per-letter reveal for EN is the genre standard). Default 60.
        float TypewriterCharsPerSecond { get; }

        // Delay (seconds) between line start (typewriter begins) and the shake kicking in,
        // so the text visibly starts first and the shake lands as a follow-up beat. The
        // shake plays even if the player completes the line during the delay. Default 0.2.
        float ShakeStartDelaySeconds { get; }

        // Portrait "shock" shake: total duration in seconds (measured from the end of
        // ShakeStartDelaySeconds). The decay envelope is quadratic ease-out over this
        // window, so the shake starts violent and settles to a stop exactly at the end.
        // Default 0.4.
        float ShakeDurationSeconds { get; }

        // Horizontal shake amplitude in px under the 1920x1080 panel reference resolution
        // (peak offset at t=0, before decay). Default 12.
        float ShakeAmplitudePixels { get; }

        // Shake oscillation frequency in Hz (full left-right cycles per second); with the
        // defaults (~13 Hz over 0.4 s) the portrait crosses center ~5 times. Default 13.
        float ShakeFrequencyHz { get; }

        // Vertical wobble as a fraction of the horizontal amplitude (0 = pure horizontal).
        // The vertical sine runs at an incommensurate frequency multiple so the combined
        // path never visibly repeats. Default 0.3.
        float ShakeVerticalFactor { get; }
    }
}

namespace FS1.ViewModels.Dialogue
{
    /// <summary>
    /// Per-row presentation <b>DTO</b> for the dialogue overlay — NOT a reactive ViewModel.
    /// A dialogue row is shown all-at-once (no typewriter, no streaming), so there is nothing
    /// to bind reactively: <c>DialogueService</c> computes a fresh immutable instance per row
    /// from one <c>CmsDialogueRow</c> + crew lookups, and the View renders it imperatively.
    ///
    /// Its anemic shape is intentional — it isolates the CMS→render mapping out of the render
    /// code (SRP + testability), it is not a missing-binding smell. The name keeps the
    /// <c>...ViewModel</c> convention for familiarity.
    /// </summary>
    public sealed class DialogueViewModel
    {
        /// <summary>True → left crew is the active speaker (right dimmed); false → reversed.</summary>
        public bool IsSpeakerLeft { get; }

        /// <summary>
        /// Active speaker's display name (<c>crew.ItemNoRow.Name</c>). Null/empty when the
        /// active side has no crew → the View shows an empty name tab.
        /// </summary>
        public string ActiveName { get; }

        /// <summary>Localized dialogue body text (<c>CmsDialogueRow.Content</c>).</summary>
        public string Content { get; }

        /// <summary>
        /// Addressables address for the left portrait (<c>crew.Sprite</c>), or null when the
        /// left side has no crew (crew 0 / missing) → the View renders no left portrait.
        /// </summary>
        public string LeftPortraitAddress { get; }

        /// <summary>Right-portrait address, or null for no right portrait. See
        /// <see cref="LeftPortraitAddress"/>.</summary>
        public string RightPortraitAddress { get; }

        /// <summary>Raw left CrewNo (0 = none) so the View knows which side renders nothing.</summary>
        public int LeftCrewNo { get; }

        /// <summary>Raw right CrewNo (0 = none).</summary>
        public int RightCrewNo { get; }

        public DialogueViewModel(
            bool isSpeakerLeft,
            string activeName,
            string content,
            string leftPortraitAddress,
            string rightPortraitAddress,
            int leftCrewNo,
            int rightCrewNo)
        {
            IsSpeakerLeft = isSpeakerLeft;
            ActiveName = activeName;
            Content = content;
            LeftPortraitAddress = leftPortraitAddress;
            RightPortraitAddress = rightPortraitAddress;
            LeftCrewNo = leftCrewNo;
            RightCrewNo = rightCrewNo;
        }
    }
}

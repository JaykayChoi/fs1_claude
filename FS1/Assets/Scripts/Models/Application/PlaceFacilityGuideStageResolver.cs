using FS1.Cms;

namespace FS1.Models.Application
{
    // Shared, pure, enum-agnostic derivation of the PlaceFacility guide's three catalog stages
    // (construct button → category tab → facility card) from live BottomTray state. Extracted so
    // the MQ1/MQ8 guided-build tutorial (MqPlaceFacilityPresentationStep) and the non-blocking
    // MainQuestGuideController drive the SAME logic and cannot drift — a divergence between them
    // would let the two flows highlight different steps for identical tray state.
    //
    // The result is deliberately enum-agnostic (its own Step enum, not TutorialGuideStage or
    // MainQuestGuideStage) because the two callers name the middle stage differently
    // (TutorialGuideStage.BuildCategoryTab vs MainQuestGuideStage.CategoryTab); each caller maps
    // Step → its own stage enum. Inputs are primitives (never a state interface) so the function
    // stays pure and trivially testable, and so the tutorial's byte-identical behavior is a
    // mechanical 1:1 translation of its former inline branches.
    public static class PlaceFacilityGuideStageResolver
    {
        // The three pre-purchase catalog steps, in chain order. Terminal stages the callers own
        // OUTSIDE this helper (the tutorial's edit-confirm / close-tray / claim-reward, or the
        // guide's FacilityCard terminal) are NOT modeled here — this function only answers "which
        // of the three catalog steps does the current tray state map to".
        public enum Step
        {
            ConstructButton,
            CategoryTab,
            FacilityCard,
        }

        // buildTrayOpen: the tray is open AND in Build mode (tray.IsOpen && tray.Mode == Build).
        // selectedCategory: the tray's currently-selected build category tab.
        // targetCategory: the CMS-derived category tab for the target facility (normal-buy path).
        // reconnect: the target facility was already in Inventory at chain start — the tray's
        //   ApplyDefaultSelection auto-selects the Storage/보관 tab, so the category step is
        //   already satisfied and the chain goes construct → card directly (CategoryTab skipped).
        //   The branch order here (reconnect first) mirrors the tutorial's former inline
        //   ResolveStage exactly, so its observable behavior is unchanged.
        public static Step Resolve(
            bool buildTrayOpen,
            EConstructCategory selectedCategory,
            EConstructCategory targetCategory,
            bool reconnect)
        {
            // Reconnect: there is no category tab to click (Storage is auto-selected). The chain
            // stays on the construct button until the tray opens, then jumps to the facility card.
            if (reconnect)
            {
                return buildTrayOpen ? Step.FacilityCard : Step.ConstructButton;
            }
            // Normal buy: the target category tab must be selected before the card is reachable.
            if (buildTrayOpen && selectedCategory == targetCategory)
            {
                return Step.FacilityCard;
            }
            if (buildTrayOpen)
            {
                return Step.CategoryTab;
            }
            return Step.ConstructButton;
        }
    }
}

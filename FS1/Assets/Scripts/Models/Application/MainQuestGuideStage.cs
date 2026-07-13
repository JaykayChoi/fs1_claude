namespace FS1.Models.Application
{
    // Which MainQuestGuide highlight is currently active. None = no guide running (the
    // overlay hides). SEMANTIC stages only (what the player must click next) — like
    // TutorialGuideStage, the Stage → element-name mapping lives in the overlay, not here,
    // keeping this App State UI-agnostic.
    public enum MainQuestGuideStage
    {
        None = 0,

        // Homestead — the construct button (main-hud__construct-button) that opens the
        // build tray. First stage of the PlaceFacility chain when already in Homestead.
        ConstructButton,

        // Homestead — the build tray's category tab matching TargetBuildCategory
        // (bottom-tray-tab-{category}, or bottom-tray-tab-storage when the reconnect path
        // targets the Storage/보관 sentinel). Second stage of the PlaceFacility chain.
        CategoryTab,

        // Homestead — the target facility's card in the selected category tab
        // (bottom-tray-card-{TargetFacilityNo}). Terminal stage of the PlaceFacility
        // chain: the guide ends the instant this card is tapped, before the
        // purchase/edit preview opens.
        FacilityCard,

        // Ocean/Port — the homestead button (main-hud__homestead-button) that loads the
        // player back to Homestead. First stage of the PlaceFacility chain when the
        // player is outside Homestead; tapping it arms the cross-scene resume that
        // continues at ConstructButton once Homestead's scene-ready seam fires.
        HomesteadButton,

        // Any scene — the auction button (main-hud__auction-button). Single-step stage
        // for the EnterAuction GuideType; the guide ends once the auction HUD opens.
        AuctionButton,

        // Homestead — the 모두 획득(harvest-all) button (main-hud__harvest-all-button).
        // Single-step stage for the HarvestAllButton GuideType; the guide ends when the
        // quest leaves its window (the harvest satisfies the GetItem tracking).
        HarvestAllButton,

        // Homestead — the 창고(storage) button (main-hud__storage-button). First stage of the
        // UnloadAllButton chain: opening the storage popup advances to UnloadAllButton.
        StorageButton,

        // Homestead — the storage popup's 모두 하역(unload-all) button
        // (storage-popup__sh-moveall). Terminal visual of the UnloadAllButton chain (the guide
        // ends when the quest leaves its window once the unload satisfies the GetItem tracking).
        UnloadAllButton,

        // Homestead — the placed target facility IN THE WORLD (no UXML element — the overlay
        // projects its world sprite bounds to panel space via the facility locator, keyed by
        // TargetFacilityNo). First stage of the Production chain: the player taps the facility
        // to open its production popup.
        ProductionFacility,

        // Homestead — the target recipe's 생산(produce) button inside the production popup
        // (produce-btn-{TargetProductionNo}). Production-chain stage shown while the popup is
        // open and no/other recipe is running.
        ProduceButton,

        // Homestead — the production popup's 동료 배치(crew-assign) category tab
        // (production-popup__tab-companions). Terminal stage of the Production chain: the guide
        // stops at the category and does NOT point at a specific crew (per the guide spec).
        CrewCategory,
    }
}

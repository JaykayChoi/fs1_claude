namespace FS1.Models.Application
{
    // Single home for main-quest "No" constants used by the quest-presentation pipeline and
    // its steps. MainQuestNo is a CMS typed-int struct (no enum members), so without this
    // class every step would compare against a bare magic literal (q.No.Value == 1). Naming
    // the quest here keeps the intercept rules reviewable at a glance and prevents the
    // "what is quest 1?" drift as more tutorials are added.
    public static class MainQuestNos
    {
        // Fast-travel fleet speed (tiles/second) used while an MQ3/7 tutorial leg is the
        // active main quest. The normal ocean fleet speed is OceanConstants.OceanFleetSpeed
        // (== 1). During the MQ3 (sail-to-port) and MQ7 tutorials the fleet sails at this
        // higher speed so the player is not made to wait through a full-speed-1 voyage on a
        // guided tutorial leg — the tutorial reads better when the ship reaches the target
        // quickly.
        //
        // This "3" is the SINGLE client-side home of the fast-travel speed. It is consumed
        // by OceanSceneManager.ApplyFleetMovement (the ship-movement consumer) — it is NOT
        // pushed into FleetMovementCalculator, which stays pure deterministic math taking
        // speed as a parameter (shared with the offline LocalFleetBackend). Because the
        // server still emits fleet.Speed == 1 and computes EtaArrivalUs at speed 1, the
        // consumer also SKIPS the eta-divergence /fleet/path fallback while this speed is
        // active (an intentional speed mismatch is not an A* corridor disagreement), and the
        // arrive-too-early validation is SKIPPED for these quests on BOTH the server
        // (go fleet.go handleArrive) and the offline mirror (LocalFleetBackend.ArriveAsync)
        // so the faster arrival is not rejected. See IsFastTravelQuest below.
        public const float FastTravelFleetSpeed = 3f;

        // The fleet-arrival cinematic quest. Its Ready state triggers the MQ1 arrival
        // cinematic before the start dialogue. See Mq1FleetArrivalPresentationStep.
        public const int FleetArrival = 1;

        // The first-production guided quest (MQ2). Its start dialogue closing fires the
        // guided-produce tutorial: highlight the facility built during MQ1, then its
        // produce button. See Mq2GuidedProducePresentationStep. Named for the player-facing
        // goal (produce something for the first time); ConditionValue1 of this CMS row is the
        // target ProductionNo, while the target FACILITY is read cross-quest from MQ1's
        // ConditionValue1 (the facility the player just built).
        public const int FirstProduction = 2;

        // The sail-to-port guided quest (MQ3). Its start dialogue closing fires a CROSS-SCENE
        // guided chain that spans Homestead→Ocean: highlight the sail/ocean button (Homestead),
        // then after the player sails — port-list button → target-port card → 이동 button (Ocean).
        // See Mq3SailPresentationStep (Homestead half) + Mq3PortSelectPresentationStep (Ocean half).
        // ConditionValue1 of this CMS row is the target port No (where the fleet must sail);
        // never hardcoded — both steps read it from CMS.
        public const int SailToPort = 3;

        // The enter-inn guided quest (MQ4). After MQ3's arrival reward is claimed at the foreign
        // port, MQ4 becomes Ready in PortScene; its start dialogue (CMS PrevStartDialogueNo=400)
        // opens there, and on close the guide highlights the 여관(inn) button
        // (port-hud__building--inn). MQ4 is IsAutoFinishOnComplete with no reward — opening the Inn
        // view satisfies the EnterInn tracking, so MainQuestAutoFinishService completes it the moment
        // the player enters the inn. See Mq4EnterInnPresentationStep (Port) +
        // the shared InnQuestReturnToPortPresentationStep (Homestead login recovery, shared with MQ5).
        // NOT a fast-travel quest, so it is intentionally absent from IsFastTravelQuest below.
        public const int EnterInn = 4;

        // The hire-crew guided quest (MQ5). After MQ4 (여관 입장) auto-finishes, MQ5 becomes Ready in
        // PortScene; its start dialogue (CMS PrevStartDialogueNo=500) opens over the inn popup, and on
        // close the guide funnels: 고용하기(hire) button → inn 닫기(close) button → quest section
        // (claim the reward). MQ5 is NOT auto-finish and HAS a reward (HasItem ConditionValue1 = the
        // tutorial crew item), so the player claims it at the quest section. See
        // Mq5HireCrewPresentationStep (Port) + the shared InnQuestReturnToPortPresentationStep
        // (Homestead login recovery, shared with MQ4). NOT a fast-travel quest.
        public const int HireCrew = 5;

        // The second fast-travel tutorial quest (MQ7) — a future guided sail leg that also
        // travels at FastTravelFleetSpeed. Named here so the client matches the go server's
        // wtrack.MainQuestNoFastTravel7 instead of a bare literal that would silently miss a
        // future MQ7 renumber.
        public const int FastTravelMq7 = 7;

        // True when questNo is a fast-travel tutorial quest — the fleet sails at
        // FastTravelFleetSpeed (instead of OceanConstants.OceanFleetSpeed) and the
        // arrive-too-early validation is skipped for it (server + offline). These are MQ3
        // (SailToPort, the first guided sail) and MQ7 (a future tutorial that also fast-
        // travels). The go server mirrors this set in wtrack.IsFastTravelQuest
        // (go/lobbyd/world/wtrack/main_quest_nos.go); keep the two in sync.
        public static bool IsFastTravelQuest(int questNo)
        {
            return questNo == SailToPort || questNo == FastTravelMq7;
        }
    }
}

namespace FS1.Models.Application
{
    // Single home for main-quest "No" constants used by the quest-presentation pipeline and
    // its steps. MainQuestNo is a CMS typed-int struct (no enum members), so without this
    // class every step would compare against a bare magic literal (q.No.Value == 1). Naming
    // the quest here keeps the intercept rules reviewable at a glance and prevents the
    // "what is quest 1?" drift as more tutorials are added.
    public static class MainQuestNos
    {
        // The fleet-arrival cinematic quest. Its Ready state triggers the MQ1 arrival
        // cinematic before the start dialogue. See Mq1FleetArrivalPresentationStep.
        public const int FleetArrival = 1;
    }
}

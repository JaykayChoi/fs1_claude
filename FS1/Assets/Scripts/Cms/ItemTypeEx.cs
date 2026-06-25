namespace FS1.Cms
{
    // Hand-written item-type predicates over the generated EItemType enum.
    //
    // This mirrors go/cms/support_item.go (IsVaultType / IsFacilityType /
    // IsCrewType / IsUniqueType) so the localbackend can route a CMS
    // item to the right storage exactly as lobbyd does. It is NOT generated
    // output — EItemType lives in the generated Enum.cs, but classification logic
    // is project-authored and therefore belongs here, never in a Cms*.cs file.
    //
    // The class is intentionally ungated (no #if FS1_INCLUDE_LOCALBACKEND): it
    // only reads the generated enum and is harmless in any build. Phase-2
    // Facility/Mail backends reuse it as the durable type-routing seam.
    //
    // CRITICAL — enum values are taken by NAME, never by the integer literals in
    // the go comments. The go support_item.go comments say Maseki=7..SeasonPass=12,
    // but the client enum (Enum.cs) is Maseki=9..SeasonPass=14. Always classify by
    // member name so the two stay in sync regardless of integer drift.
    public static class ItemTypeEx
    {
        // Money/Exp are stored go-server-side in the separate `vaults` table. In the localbackend
        // there is no separate vault table — vault items live in the one `items`
        // table — but the predicate is kept for parity and for the
        // BelongsInItemsTable definition.
        public static bool IsVaultType(EItemType t)
        {
            return t == EItemType.Money || t == EItemType.Exp;
        }

        // Facility-type items are persisted in the facilities domain, not `items`.
        public static bool IsFacilityType(EItemType t)
        {
            return t == EItemType.Facility;
        }

        // Crew-type items are persisted in the crew domain, not `items`.
        public static bool IsCrewType(EItemType t)
        {
            return t == EItemType.Crew;
        }

        // Unique-instance items: one DB row per instance (each its own item_id),
        // as opposed to stack items that fold into a single amount-bearing row.
        // Range is Maseki..SeasonPass by NAME (Enum.cs: 9..14). EItemType.Max is a
        // sentinel above SeasonPass and is correctly excluded by the <= bound.
        public static bool IsUniqueType(EItemType t)
        {
            return t >= EItemType.Maseki && t <= EItemType.SeasonPass;
        }

        // The localbackend `items` table folds the go server's merged inventory
        // (items + vaults) into one table: it holds everything EXCEPT facility-type
        // and crew-type. Vault items (Money/Exp, e.g. Gold) MUST be included — a New
        // Game would otherwise start with no gold. Do NOT reuse the go saveItemsBatch
        // predicate, which additionally skips vault-type for the server's separate
        // vaults table.
        public static bool BelongsInItemsTable(EItemType t)
        {
            return !IsFacilityType(t) && !IsCrewType(t);
        }
    }
}

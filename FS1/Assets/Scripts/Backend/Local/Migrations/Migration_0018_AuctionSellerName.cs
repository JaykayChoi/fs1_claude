#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #18 — `auctions.seller_name` (localbackend mirror of the go MySQL
    // `auctions.seller_name VARCHAR(24) NOT NULL DEFAULT ''`): the seller's display name
    // DENORMALIZED at register time so browse rows can show it without a users join. In
    // single-player the value is always the save's own `users.character_name` (fallback
    // "Player" — the LocalAuthBackend nickname rule), but the column keeps schema parity with
    // the go server. `auction_sales` intentionally has NO such column on either runtime (the
    // archive holds only the viewer's own sales; the buy-time row move is column-explicit).
    // Additive ALTER, DEFAULT '', no backfill (pre-column listings show an empty seller —
    // display-only).
    public sealed class Migration_0018_AuctionSellerName : ISaveMigration
    {
        public string Id => "20260708130000-auctions_seller_name";

        public string Up =>
            @"ALTER TABLE auctions ADD COLUMN seller_name TEXT NOT NULL DEFAULT '';";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"ALTER TABLE auctions DROP COLUMN seller_name;";
    }
}
#endif

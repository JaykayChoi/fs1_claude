#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #17 — the localbackend auction (거래소) tables, mirroring the go server's
    // uwo-style hot/cold split (go migrations/20260707201800-create-auctions-table.sql):
    //   - auctions: ACTIVE listings only (row existence == listed; expired-uncollected rows
    //     stay until cancel/reregister). A buy MOVES the row into auction_sales inside the buy
    //     transaction, so the hot table is structurally bounded.
    //   - auction_sales: the sale archive (state 1=sold → 2=done after receiveProceeds).
    //
    // Schema-parity columns kept INERT on the localbackend (single-player: one implicit world,
    // one user per save):
    //   - server_id: always 1 (the users.server_id default) — the go side scopes the shared
    //     marketplace per server; here it never branches.
    //   - seller_user_id / buyer_user_id: always the save's own user_id (self-trade is the
    //     ONLY trade — self-purchase is ALLOWED on the localbackend, the sanctioned divergence).
    //   - bidder_user_id: the go side's reserved purchase-claim lock; never set here (no
    //     external payment flow exists in single-player), kept for row-shape parity.
    //
    // user_id is ALSO the partition key (FK → users CASCADE, the localbackend invariant) —
    // unlike go where the tables are global, each save's board is its own world.
    // extra: unique-listing state (lv/opt JSON) — NULL for stackable listings.
    // *_unix_sec columns are unix SECONDS verbatim (never *1e6).
    // create_unix_sec is the ACTIVATION (buyable-from) instant = register time + the random
    // AuctionActivationCooltimeSec delay, NOT the row-insert time (go create_dt parity).
    public sealed class Migration_0017_Auctions : ISaveMigration
    {
        public string Id => "20260707220000-auctions";

        public string Up =>
            @"CREATE TABLE auctions (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    seller_user_id INTEGER NOT NULL,
    bidder_user_id INTEGER NOT NULL DEFAULT 0,
    product_category INTEGER NOT NULL DEFAULT 0,
    product_no INTEGER NOT NULL,
    price INTEGER NOT NULL,
    count INTEGER NOT NULL DEFAULT 1,
    extra TEXT,
    create_unix_sec INTEGER NOT NULL DEFAULT 0,
    expiration_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, id)
);
CREATE INDEX idx_auctions_user_id ON auctions(user_id);
CREATE TABLE auction_sales (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    seller_user_id INTEGER NOT NULL,
    buyer_user_id INTEGER NOT NULL,
    state INTEGER NOT NULL DEFAULT 1,
    product_category INTEGER NOT NULL DEFAULT 0,
    product_no INTEGER NOT NULL,
    price INTEGER NOT NULL,
    count INTEGER NOT NULL DEFAULT 1,
    extra TEXT,
    create_unix_sec INTEGER NOT NULL DEFAULT 0,
    expiration_unix_sec INTEGER NOT NULL DEFAULT 0,
    transaction_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, id)
);
CREATE INDEX idx_auction_sales_user_id ON auction_sales(user_id);";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"DROP TABLE auction_sales;
DROP TABLE auctions;";
    }
}
#endif

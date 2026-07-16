#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #20 — the localbackend friend (친구) tables, mirroring the go server's friend schema
    // (go migrations create-friends-tables.sql): friends / friend_requests / friend_blocks /
    // guestbooks / friend_give_daily / friend_daily / facility_help_boosts, plus the profile columns
    // on users. The go tables are GLOBAL (server_id-scoped); the localbackend tables are per-save, so
    // — the localbackend invariant — every table adds a user_id partition key with FK -> users(user_id)
    // ON DELETE CASCADE, and user_id is part of every PK.
    //
    // 64-bit width: guestbooks.entry_id and facility_help_boosts.facility_id are INTEGER (SQLite
    // 64-bit) to match the go BIGINT / uint64. friend_user_id / target_user_id / blocked_user_id /
    // author_user_id mirror the 32-bit go user id, stored as INTEGER.
    //
    // *_unix_sec columns are unix SECONDS verbatim (never *1e6), matching the go *_dt DATETIMEs
    // surfaced on the wire as *_unix_sec.
    //
    // Single-player shape: Friend is fundamentally an online feature. In the localbackend the friend
    // graph is DEV-ONLY procedural bots (release = empty), and bots are PASSIVE — they never send
    // requests (friend_requests stays empty) and never help the player's facilities, so
    // facility_help_boosts stays empty too (the boost is receiver-side; player facilities never carry
    // one — see the plan R3). guestbooks is the working table (the player writes on a bot's book).
    // All tables are still created for go schema-parity + forward-consistency.
    //
    // Profile (#5/#7): the go server stores the profile image + intro on `nicknames`
    // (chat_profile_image_no / intro), but the localbackend has NO nicknames table (the name lives on
    // users.character_name), so the two profile fields are ADDED to the localbackend `users` table:
    // profile_image_no (the owned-crew icon; go nicknames.chat_profile_image_no) + intro (go
    // nicknames.intro).
    public sealed class Migration_0020_Friend : ISaveMigration
    {
        public string Id => "20260716000000-friend";

        public string Up =>
            @"CREATE TABLE friends (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    friend_user_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    intimacy INTEGER NOT NULL DEFAULT 0,
    created_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, friend_user_id)
);
CREATE INDEX idx_friends_user_id ON friends(user_id);
CREATE TABLE friend_requests (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    target_user_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    status INTEGER NOT NULL DEFAULT 0,
    created_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, target_user_id)
);
CREATE INDEX idx_friend_requests_user_id ON friend_requests(user_id);
CREATE TABLE friend_blocks (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    blocked_user_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    created_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, blocked_user_id)
);
CREATE INDEX idx_friend_blocks_user_id ON friend_blocks(user_id);
CREATE TABLE guestbooks (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    entry_id INTEGER NOT NULL,
    owner_user_id INTEGER NOT NULL,
    author_user_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    text TEXT NOT NULL,
    created_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, entry_id)
);
CREATE INDEX idx_guestbooks_user_id ON guestbooks(user_id);
CREATE TABLE friend_give_daily (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    friend_user_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    cnt INTEGER NOT NULL DEFAULT 0,
    reset_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, friend_user_id)
);
CREATE INDEX idx_friend_give_daily_user_id ON friend_give_daily(user_id);
CREATE TABLE friend_daily (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    server_id INTEGER NOT NULL DEFAULT 1,
    give_total INTEGER NOT NULL DEFAULT 0,
    receive_total INTEGER NOT NULL DEFAULT 0,
    reset_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id)
);
CREATE TABLE facility_help_boosts (
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    facility_id INTEGER NOT NULL,
    server_id INTEGER NOT NULL DEFAULT 1,
    boost_start_unix_sec INTEGER NOT NULL DEFAULT 0,
    expire_unix_sec INTEGER NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, facility_id)
);
CREATE INDEX idx_facility_help_boosts_user_id ON facility_help_boosts(user_id);
ALTER TABLE users ADD COLUMN profile_image_no INTEGER NOT NULL DEFAULT 0;
ALTER TABLE users ADD COLUMN intro TEXT NOT NULL DEFAULT '';";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"DROP TABLE facility_help_boosts;
DROP TABLE friend_daily;
DROP TABLE friend_give_daily;
DROP TABLE guestbooks;
DROP TABLE friend_blocks;
DROP TABLE friend_requests;
DROP TABLE friends;";
    }
}
#endif

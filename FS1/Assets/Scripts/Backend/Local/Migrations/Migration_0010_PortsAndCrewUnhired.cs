#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #10 — the ports + crew_unhired_records tables (여관/inn crew-hire), the localbackend
    // mirror of the server RDB tables (MYSQL_SCHEMA.md § ports / § crew_unhired_records). Additive
    // CREATE TABLE + INDEX, no rebuild, no backfill — fresh saves start with no port rows (inn
    // snapshots are created lazily by crew/port_status).
    //
    // ports.inn_updated_us is UNIX SECONDS (the localbackend `_us` convention — the server's
    // inn_updated_dt DATETIME is converted to/from unix seconds at its wdb boundary, so both
    // sides store seconds). inn_crew_no_1/2/3 DEFAULT 0 is the reserved "no crew" sentinel, so an
    // all-zero row is the intended empty-inn state. crew_unhired_records mirrors the server table
    // (intimacy DEFAULT 0); nothing writes it yet, so the hire-time DELETE is a no-op until the
    // friendship/intimacy system lands.
    public sealed class Migration_0010_PortsAndCrewUnhired : ISaveMigration
    {
        public string Id => "20260620120000-ports_and_crew_unhired";

        // Four ;-separated statements (the runner's naive splitter runs them one at a time; no
        // ';' appears inside any statement).
        public string Up =>
            @"CREATE TABLE ports (
                user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
                port_no INTEGER NOT NULL,
                inn_updated_us INTEGER NOT NULL DEFAULT 0,
                inn_crew_no_1 INTEGER NOT NULL DEFAULT 0,
                inn_crew_no_2 INTEGER NOT NULL DEFAULT 0,
                inn_crew_no_3 INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (user_id, port_no)
            );
            CREATE INDEX idx_ports_user_id ON ports(user_id);
            CREATE TABLE crew_unhired_records (
                user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
                crew_no INTEGER NOT NULL,
                intimacy INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (user_id, crew_no)
            );
            CREATE INDEX idx_crew_unhired_user_id ON crew_unhired_records(user_id);";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"DROP TABLE crew_unhired_records; DROP TABLE ports;";
    }
}
#endif

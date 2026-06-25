#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #11 — the ports.inn_hired_flags bitmask column, the localbackend mirror of the server
    // RDB column (MYSQL_SCHEMA.md § ports). A set bit (bit i = inn_crew_no slot i) means that
    // slot's crew was hire-ATTEMPTED-and-FAILED here: it left the inn (hidden from the client via
    // the crew/port_status owned+flag filter) but still occupies this port for cross-port dedup
    // until the inn resets. A SUCCESSFUL hire sets no bit (the crew becomes owned, filtered by
    // ownership). Cleared to 0 when the inn (re)generates. Additive ALTER, DEFAULT 0, no backfill.
    public sealed class Migration_0011_PortInnHiredFlags : ISaveMigration
    {
        public string Id => "20260620130000-port_inn_hired_flags";

        public string Up =>
            @"ALTER TABLE ports ADD COLUMN inn_hired_flags INTEGER NOT NULL DEFAULT 0;";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"ALTER TABLE ports DROP COLUMN inn_hired_flags;";
    }
}
#endif

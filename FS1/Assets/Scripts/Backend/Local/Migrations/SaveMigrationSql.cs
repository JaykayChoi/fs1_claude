#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;

namespace FS1.Backend.Local
{
    // Splits a migration's multi-statement Up/Down SQL into individual statements.
    //
    // WHY this exists: this com.gilzoide.sqlite-net build's Execute/ExecuteScalar
    // prepare and run only the FIRST statement of a SQL string (one sqlite3_prepare).
    // A migration written as one multi-statement string would therefore SILENTLY run
    // only its first statement and record the migration id as fully applied — a
    // permanent, never-retried corruption. The runner MUST execute each statement
    // separately, and this is the single place that turns an Up/Down string into that
    // per-statement list.
    //
    // CONSTRAINT (documented limitation): this is a naive ';' splitter. It is correct
    // for plain DDL (CREATE TABLE / CREATE INDEX / ALTER / INSERT...SELECT) which is
    // all current migrations use. It would MIS-SPLIT a statement containing a ';'
    // inside a trigger body or a string literal. If a future migration needs one,
    // replace this with a statement-aware splitter — do not embed a ';' in a literal.
    public static class SaveMigrationSql
    {
        // Returns the non-empty, comment-only-stripped statements of `sql`, in order.
        // A trailing ';' and blank/`--`-comment-only fragments are tolerated and
        // dropped. The returned statements carry no trailing ';' (sqlite-net's Execute
        // does not need one).
        public static List<string> Split(string sql)
        {
            var statements = new List<string>();
            if (string.IsNullOrEmpty(sql))
            {
                return statements;
            }

            foreach (string fragment in sql.Split(';'))
            {
                string statement = fragment.Trim();
                if (statement.Length == 0)
                {
                    continue;
                }

                // Drop fragments that are only line comments / whitespace (e.g. a
                // trailing comment after the last ';'). A fragment with ANY real SQL
                // line is kept verbatim (comments inside it are fine for SQLite).
                if (!HasRealSql(statement))
                {
                    continue;
                }

                statements.Add(statement);
            }

            return statements;
        }

        // True if `statement` has at least one line that is not blank and not a
        // `--` line comment.
        private static bool HasRealSql(string statement)
        {
            foreach (string line in statement.Split('\n'))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }
                if (trimmed.StartsWith("--"))
                {
                    continue;
                }
                return true;
            }
            return false;
        }
    }
}
#endif

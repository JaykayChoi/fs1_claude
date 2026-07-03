Update `.claude/rules/MYSQL_SCHEMA.md` by applying all migration Up sections in filename-ascending order.

**Scope: MySQL only** (`go/mig`). The SQLite schema (`.claude/rules/SQLITE_SCHEMA.md`) is hand-maintained per the `LOCALBACKEND.md` workflow and is NOT covered by this command.

## Steps

1. List all files in `go/mig/migrations/` sorted by filename ascending
2. Read each `.sql` file in order
3. Extract only the `-- +migrate Up` section (stop before `-- +migrate Down`)
4. Rebuild `.claude/rules/MYSQL_SCHEMA.md` from scratch based on the final table state after all Up migrations

## Output format for MYSQL_SCHEMA.md

```
---
paths:
  - "go/mig/migrations/**"
  - "go/lobbyd/**/*.go"
  - "go/common/wdb/**"
---

# MySQL Schema

> This file represents the final schema result from `go/mig/migrations/` migration files.
> Regenerate with `/db-schema-update` after editing any migration.

## <table_name>

\`\`\`sql
<CREATE TABLE statement, verbatim from migration>
\`\`\`

...repeated for each table...
```

## Rules

- Preserve the existing YAML frontmatter (`paths:` block) verbatim at the top
- If a later migration uses `DROP TABLE IF EXISTS` + `CREATE TABLE` for the same table, the later version wins
- Use the exact SQL from the migration file (do not reformat)
- Pure schema snapshot only: no table prose descriptions, no relationships section, no "last applied migration" line, no dates or history

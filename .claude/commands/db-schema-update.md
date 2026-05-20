Update `go/mysql_schema.md` by applying all migration Up sections in filename-ascending order.

## Steps

1. List all files in `go/mig/migrations/` sorted by filename ascending
2. Read each `.sql` file in order
3. Extract only the `-- +migrate Up` section (stop before `-- +migrate Down`)
4. Rebuild `go/mysql_schema.md` from scratch based on the final table state after all Up migrations

## Output format for mysql_schema.md

```
# MySQL Schema

> This file represents the final schema result from `go/mig/migrations/` migration files.

## <table_name>

\`\`\`sql
<CREATE TABLE statement, verbatim from migration>
\`\`\`

...repeated for each table...
```

## Rules

- If a later migration uses `DROP TABLE IF EXISTS` + `CREATE TABLE` for the same table, the later version wins
- Use the exact SQL from the migration file (do not reformat)
- Pure schema snapshot only: no table prose descriptions, no relationships section, no "last applied migration" line, no dates or history
- Do not touch `mysql_schema.kr.md` (maintained by the user)

Update `go/mysql_schema.md` by applying all migration Up sections in filename-ascending order.

## Steps

1. List all files in `go/mig/migrations/` sorted by filename ascending
2. Read each `.sql` file in order
3. Extract only the `-- +migrate Up` section (stop before `-- +migrate Down`)
4. Rebuild `go/mysql_schema.md` from scratch based on the final table state after all Up migrations
5. Set the header to reflect the last migration filename

## Output format for mysql_schema.md

```
# MySQL Schema

> This file represents the final schema result from `go/mig/migrations/` migration files.
> Last applied migration: `<last-filename>`

## <table_name>

<one-line description of what the table stores>

\`\`\`sql
<CREATE TABLE statement, verbatim from migration>
\`\`\`

...repeated for each table...

## Relationships

- <foreign key relationships between tables>
```

## Rules

- If a later migration uses `DROP TABLE IF EXISTS` + `CREATE TABLE` for the same table, the later version wins
- Use the exact SQL from the migration file (do not reformat)
- Write descriptions in English
- After updating `mysql_schema.md`, also update `mysql_schema.kr.md` with Korean descriptions

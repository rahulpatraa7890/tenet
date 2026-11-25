---
name: tenet-add-table
description: Use when adding or changing a database table, column, migration or store (repository) for Tenet's SQLite database .tenet/tenet.db.
---

# S-5 Add or change a database table

Run inside `tenet-implement-task`. Rule ids refer to `docs/requirements/RULES.md`.

1. Update the table in `docs/requirements/ARCHITECTURE.md` §5 first. A table the documents do not list needs the owner's approval (`tenet-blocked`).
2. Add a **new** numbered migration script. Never edit a migration that has been committed.
3. Add or extend one store interface in `Tenet.Core` (one per aggregate, R-SOLID-I) and its `Sqlite<Name>Store`, also in `Tenet.Core` beside the other stores (R-PAT-4).
4. SQL appears only inside the store. Parameters are always bound, never string-built. Plain `SqliteCommand` and a hand-written mapper (R-AOT-4).
5. Write methods accept only `Redacted<T>` (R-SEC-1). Each write is one short transaction (R-PERF-5).
6. Test against a real temp-file SQLite database, including a migration-from-previous-version test.

-- Migration 006 (T3.1; numbered in merge order after T2.6's 005, DECISIONS P3-1 k): the `rules` index of ARCHITECTURE.md §5, rebuilt from
-- the rule files that load (`.tenet/rules/*.yml` are the source of truth). Never edit this file once committed; add a
-- new numbered migration instead. `approved_at` is the rule file's plain date (yyyy-MM-dd), not a timestamp.
-- `summary` and `approved_by` are redacted (R-SEC-1).
CREATE TABLE rules (
    id           TEXT NOT NULL PRIMARY KEY,
    summary      TEXT NOT NULL,
    check_path   TEXT NOT NULL,
    created_from TEXT NOT NULL,
    approved_by  TEXT NOT NULL,
    approved_at  TEXT NOT NULL,
    mode         TEXT NOT NULL CHECK (mode IN ('off', 'shadow', 'warn', 'block'))
);

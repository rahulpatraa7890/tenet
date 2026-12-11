-- Migration 007 (T2.8; numbered in merge order after T3.1's 006, DECISIONS P2-1, P2-22, P2-32 g): the leases of
-- ARCHITECTURE.md §5, which keep one `tenet learn` running at a time (SPEC.md §9). Never edit this file once
-- committed; add a new numbered migration instead. Every timestamp is ISO 8601 text in UTC, "O" format
-- (SPEC.md §5.7), so text order is time order.

-- One row per lease held; only `learn` in v1. A lease past expires_at is stale and may be taken over.
CREATE TABLE leases (
    name       TEXT NOT NULL PRIMARY KEY,
    holder     TEXT NOT NULL,
    expires_at TEXT NOT NULL
);

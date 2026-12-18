-- Migration 009 (T5.3; numbered in merge order, DECISIONS P2-1, P5-3): the handoffs table of ARCHITECTURE.md §5. Never
-- edit this file once committed; add a new numbered migration instead. Every timestamp is ISO 8601 text in UTC, "O"
-- format (SPEC.md §5.7).

-- The latest handoff state of a session (SPEC.md §7.10): one row per session, replaced on each save. task and next_step
-- are NULL when there is no data; the JSON columns are arrays of strings. Every text is stored redacted (R-SEC-1).
CREATE TABLE handoffs (
    id             INTEGER NOT NULL PRIMARY KEY,
    session_id     TEXT    NOT NULL UNIQUE REFERENCES sessions (id),
    task           TEXT,
    done_json      TEXT    NOT NULL,
    next_step      TEXT,
    half_done_json TEXT    NOT NULL,
    rejected_json  TEXT    NOT NULL,
    updated_at     TEXT    NOT NULL
);

-- Serves the handoffs updated within the 7-day window of HANDOFF.md (SPEC.md §5.6).
CREATE INDEX handoffs_updated_at ON handoffs (updated_at);

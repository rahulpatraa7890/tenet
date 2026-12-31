-- Migration 010 (T4.1; numbered in merge order, DECISIONS P2-1; T5.3's handoffs took 009): the
-- violations and rule_local_demotions tables of ARCHITECTURE.md §5 (DECISIONS W4-d). Never edit this file once
-- committed; add a new numbered migration instead. Every timestamp is ISO 8601 text in UTC, "O" format (SPEC.md §5.7),
-- so text order is time order.

-- One check failure recorded at an enforcement point (SPEC.md §7.8). model, file and reason are redacted; rule_id,
-- session_id and content_hash are plain keys the store checks by format. No foreign key from rule_id to rules, whose
-- rows IRuleIndex replaces. No foreign key from session_id to sessions either: a hook may record a violation before
-- the session row exists, and an enforced foreign key would then lose the violation (owner decision 2026-12-14).
-- mode is never off: off rules are not run.
-- content_hash is the SHA-256 of the hit's line text (trailing whitespace trimmed, LF).
-- occurrence is the 0-based index of that content hash among the rule's hits in the file, in line order, so identical
-- lines stay apart. line is not part of the key: it is the hit's latest position (DECISIONS T4.3-1).
CREATE TABLE violations (
    id           INTEGER NOT NULL PRIMARY KEY,
    rule_id      TEXT    NOT NULL,
    mode         TEXT    NOT NULL CHECK (mode IN ('shadow', 'warn', 'block')),
    model        TEXT    NOT NULL,
    tool         TEXT    CHECK (tool IN ('claude-code', 'cursor')),
    source       TEXT    NOT NULL CHECK (source IN ('hook', 'pre-commit', 'ci', 'check')),
    session_id   TEXT,
    file         TEXT    NOT NULL,
    line         INTEGER NOT NULL CHECK (line >= 1),
    content_hash TEXT    NOT NULL,
    occurrence   INTEGER NOT NULL CHECK (occurrence >= 0),
    ts           TEXT    NOT NULL,
    status       TEXT    NOT NULL CHECK (status IN ('open', 'fixed', 'wrong', 'not_wanted', 'suppressed', 'bypassed')),
    reason       TEXT
);

-- A violation is unique per rule, file, session, source, content hash and occurrence (SPEC.md §7.8 step 6; DECISIONS
-- T4.3-1), so a line moved by an edit above it keeps its row; a missing session counts as one value, so sessionless
-- runs also deduplicate (DECISIONS W4-d).
CREATE UNIQUE INDEX violations_key
    ON violations (rule_id, file, coalesce(session_id, ''), source, content_hash, occurrence);

-- Serves the open violations of one file that a later check can mark fixed (SPEC.md §7.8 step 7).
CREATE INDEX violations_file_status ON violations (file, status);

-- Serves the rule health query (SPEC.md §7.12): a covering index read in rule order, so GROUP BY needs no sort. An
-- index on (ts) alone was left unused by the planner (EXPLAIN QUERY PLAN).
CREATE INDEX violations_health ON violations (rule_id, ts, mode, status);

-- A demotion applied on this machine only (SPEC.md §7.12): one row per rule, never above warn.
CREATE TABLE rule_local_demotions (
    rule_id          TEXT    NOT NULL PRIMARY KEY,
    demoted_to       TEXT    NOT NULL CHECK (demoted_to IN ('warn', 'shadow')),
    false_alarm_rate REAL    NOT NULL CHECK (false_alarm_rate >= 0 AND false_alarm_rate <= 1),
    sample           INTEGER NOT NULL CHECK (sample >= 1),
    at               TEXT    NOT NULL
);

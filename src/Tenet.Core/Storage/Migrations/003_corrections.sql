-- Migration 003 (T2.1; owner decisions 2026-12-10, DECISIONS P2-1, P2-3, P2-15, P2-20): the clusters and corrections
-- tables of ARCHITECTURE.md §5, and the bookkeeping of silent-correction detection (SPEC.md §7.2). Never edit this file
-- once committed; add a new numbered migration instead. Every timestamp is ISO 8601 text in UTC, "O" format (§5.7).

-- NULL until the commit has been processed for silent corrections.
ALTER TABLE commits ADD COLUMN corrections_scanned_at TEXT;

-- NULL until the AI edit has been matched to a commit.
ALTER TABLE ai_edits ADD COLUMN matched_commit_sha TEXT REFERENCES commits (sha);

-- independent_size counts the distinct sessions of the cluster's corrections (SPEC.md §7.4); C2 sees open and proposed
-- clusters newest first by created_at.
CREATE TABLE clusters (
    id               INTEGER NOT NULL PRIMARY KEY,
    rule_statement   TEXT    NOT NULL,
    language         TEXT    NOT NULL,
    status           TEXT    NOT NULL DEFAULT 'open' CHECK (status IN ('open', 'proposed', 'closed')),
    close_reason     TEXT,
    independent_size INTEGER NOT NULL DEFAULT 0 CHECK (independent_size >= 0),
    created_at       TEXT    NOT NULL
);

-- source allows only the v1 kinds (review and bugfix are v2). A silent correction has its commit and its committed
-- text ("after"); a chat correction has no commit, and no "after" when the AI never edited the region again (§7.3).
-- (source, evidence_ref) is unique, so a resumed learn never stores a correction twice; evidence_ref's format is in
-- ARCHITECTURE.md §5.
CREATE TABLE corrections (
    id             INTEGER NOT NULL PRIMARY KEY,
    source         TEXT    NOT NULL CHECK (source IN ('chat', 'silent_git')),
    session_id     TEXT    NOT NULL REFERENCES sessions (id),
    model          TEXT    NOT NULL,
    commit_sha     TEXT    REFERENCES commits (sha),
    file           TEXT    NOT NULL,
    language       TEXT    NOT NULL,
    ts             TEXT    NOT NULL,
    "before"       TEXT    NOT NULL,
    "after"        TEXT,
    rule_statement TEXT,
    cluster_id     INTEGER REFERENCES clusters (id),
    evidence_ref   TEXT    NOT NULL,
    UNIQUE (source, evidence_ref),
    CHECK ((source = 'silent_git') = (commit_sha IS NOT NULL)),
    CHECK (source = 'chat' OR "after" IS NOT NULL)
);

-- Serves the independent-size count and the corrections of a cluster.
CREATE INDEX corrections_cluster_id ON corrections (cluster_id);

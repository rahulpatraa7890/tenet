-- Migration 001 (T1.5): the capture tables of ARCHITECTURE.md §5. Never edit this file once committed; add a new
-- numbered migration instead. Every timestamp is ISO 8601 text in UTC, "O" format (SPEC.md §5.7).

CREATE TABLE sessions (
    id              TEXT    NOT NULL PRIMARY KEY,
    tool            TEXT    NOT NULL CHECK (tool IN ('claude-code', 'cursor')),
    model           TEXT    NOT NULL,
    transcript_path TEXT,
    read_offset     INTEGER NOT NULL DEFAULT 0 CHECK (read_offset >= 0),
    started_at      TEXT    NOT NULL,
    ended_at        TEXT,
    status          TEXT    NOT NULL DEFAULT 'active' CHECK (status IN ('active', 'ended'))
);

CREATE TABLE events (
    id           INTEGER NOT NULL PRIMARY KEY,
    session_id   TEXT    NOT NULL REFERENCES sessions (id),
    ts           TEXT    NOT NULL,
    kind         TEXT    NOT NULL CHECK (kind IN ('user_msg', 'ai_msg', 'tool_call', 'edit')),
    file         TEXT,
    payload_json TEXT    NOT NULL
);

CREATE INDEX events_session_id ON events (session_id);

CREATE TABLE ai_edits (
    id          INTEGER NOT NULL PRIMARY KEY,
    session_id  TEXT    NOT NULL REFERENCES sessions (id),
    model       TEXT    NOT NULL,
    file        TEXT    NOT NULL,
    before_hash TEXT,
    after_text  TEXT    NOT NULL,
    ts          TEXT    NOT NULL,
    source      TEXT    NOT NULL DEFAULT 'live' CHECK (source IN ('live', 'history'))
);

CREATE INDEX ai_edits_session_id ON ai_edits (session_id);

CREATE TABLE commits (
    sha        TEXT NOT NULL PRIMARY KEY,
    patch_id   TEXT NOT NULL,
    ts         TEXT NOT NULL,
    author     TEXT NOT NULL,
    message    TEXT NOT NULL,
    files_json TEXT NOT NULL
);

-- Not unique: de-duplication by patch_id is decided when commits are captured (T1.10); this index makes the lookup fast.
CREATE INDEX commits_patch_id ON commits (patch_id);

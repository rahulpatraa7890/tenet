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

-- line_offset is the byte position of the transcript line, seq the item within it: together with the session they
-- identify an event, so a re-read line is skipped instead of stored twice (SPEC.md §7.1 step 4). The unique key's
-- index also serves lookups by session.
CREATE TABLE events (
    id           INTEGER NOT NULL PRIMARY KEY,
    session_id   TEXT    NOT NULL REFERENCES sessions (id),
    line_offset  INTEGER NOT NULL CHECK (line_offset >= 0),
    seq          INTEGER NOT NULL CHECK (seq >= 0),
    ts           TEXT    NOT NULL,
    kind         TEXT    NOT NULL CHECK (kind IN ('user_msg', 'ai_msg', 'tool_call', 'edit')),
    file         TEXT,
    payload_json TEXT    NOT NULL,
    UNIQUE (session_id, line_offset, seq)
);

CREATE TABLE ai_edits (
    id          INTEGER NOT NULL PRIMARY KEY,
    session_id  TEXT    NOT NULL REFERENCES sessions (id),
    line_offset INTEGER NOT NULL CHECK (line_offset >= 0),
    seq         INTEGER NOT NULL CHECK (seq >= 0),
    model       TEXT    NOT NULL,
    file        TEXT    NOT NULL,
    before_hash TEXT,
    after_text  TEXT    NOT NULL,
    ts          TEXT    NOT NULL,
    source      TEXT    NOT NULL DEFAULT 'live' CHECK (source IN ('live', 'history')),
    UNIQUE (session_id, line_offset, seq)
);

-- patch_id is NULL for merge and empty commits, which have no patch.
CREATE TABLE commits (
    sha        TEXT NOT NULL PRIMARY KEY,
    patch_id   TEXT,
    ts         TEXT NOT NULL,
    author     TEXT NOT NULL,
    message    TEXT NOT NULL,
    files_json TEXT NOT NULL
);

-- Not unique: de-duplication by patch_id is decided when commits are captured (T1.10); this index makes the lookup fast.
CREATE INDEX commits_patch_id ON commits (patch_id);

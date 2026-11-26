-- Migration 002 (T1.8 review, owner decision 2026-11-26): a session remembers that its missing transcript was already
-- logged, so the warning is written once per session, not on every hook call (SPEC.md §7.1 step 3). Never edit this
-- file once committed; add a new numbered migration instead.

ALTER TABLE sessions
    ADD COLUMN transcript_missing_noted INTEGER NOT NULL DEFAULT 0 CHECK (transcript_missing_noted IN (0, 1));

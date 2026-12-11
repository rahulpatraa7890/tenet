-- Migration 005 (T2.6; numbered in merge order, DECISIONS P2-1, P2-30): the bookkeeping of chat corrections (SPEC.md
-- §7.3). Never edit this file once committed; add a new numbered migration instead. Every timestamp is ISO 8601 text in
-- UTC, "O" format (SPEC.md §5.7).

-- NULL until the user message has been judged for chat corrections (pre-filtered, answered by C1, or refused).
ALTER TABLE events ADD COLUMN chat_scanned_at TEXT;

-- Serves the unjudged user messages of a session.
CREATE INDEX events_chat_unjudged ON events (session_id, line_offset, seq) WHERE kind = 'user_msg' AND chat_scanned_at IS NULL;

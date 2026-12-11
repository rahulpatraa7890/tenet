-- Migration 004 (T2.5; numbered in merge order, DECISIONS P2-1): the LLM result cache and the usage record of
-- ARCHITECTURE.md §5 and SPEC.md §9.1. Never edit this file once committed; add a new numbered migration instead.
-- Every timestamp is ISO 8601 text in UTC, "O" format (SPEC.md §5.7).

-- One validated output per call id, prompt file version (the SHA-256 of the prompt file, DECISIONS P2-13), model and
-- SHA-256 of the redacted input (SPEC.md §9.1 item 2). The output is redacted JSON (R-SEC-1).
CREATE TABLE llm_results (
    call_id        TEXT NOT NULL,
    prompt_version TEXT NOT NULL,
    model          TEXT NOT NULL,
    input_hash     TEXT NOT NULL,
    output_json    TEXT NOT NULL,
    created_at     TEXT NOT NULL,
    PRIMARY KEY (call_id, prompt_version, model, input_hash)
);

-- One row per LLM call made or answered from the cache (SPEC.md §9.1 item 3). A cache hit has from_cache = 1, no
-- tokens and the outcome 'valid'.
CREATE TABLE llm_usage (
    id                 INTEGER NOT NULL PRIMARY KEY,
    call_id            TEXT    NOT NULL,
    model              TEXT    NOT NULL,
    input_tokens       INTEGER NOT NULL DEFAULT 0 CHECK (input_tokens >= 0),
    cache_read_tokens  INTEGER NOT NULL DEFAULT 0 CHECK (cache_read_tokens >= 0),
    cache_write_tokens INTEGER NOT NULL DEFAULT 0 CHECK (cache_write_tokens >= 0),
    output_tokens      INTEGER NOT NULL DEFAULT 0 CHECK (output_tokens >= 0),
    latency_ms         INTEGER NOT NULL DEFAULT 0 CHECK (latency_ms >= 0),
    outcome            TEXT    NOT NULL CHECK (outcome IN ('valid', 'invalid', 'timeout', 'failed')),
    from_cache         INTEGER NOT NULL DEFAULT 0 CHECK (from_cache IN (0, 1)),
    at                 TEXT    NOT NULL
);

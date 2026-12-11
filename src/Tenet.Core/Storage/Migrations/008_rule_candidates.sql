-- Migration 008 (T3.4; numbered in merge order after T2.8's 007, DECISIONS P2-1, P3-4): the rule_candidates table of
-- ARCHITECTURE.md §5. Never edit this file once committed; add a new numbered migration instead.
-- Text, globs (files_json), the ast-grep rule object (check_body, JSON text), the fix, the examples and the backtest
-- evidence are stored redacted (R-SEC-1). rule_id, source_pack and source_rule are slugs, checked by the store.

-- A learned candidate has its cluster and takes its examples from the cluster's corrections; a words or imported one
-- has its own examples; only an imported one has its pack and source rule (SPEC.md §7.5, §7.17, §7.20). A dropped fix
-- keeps only its reason (SPEC.md §7.19). At most one candidate per cluster, ever (cluster_id UNIQUE).
CREATE TABLE rule_candidates (
    id                  INTEGER NOT NULL PRIMARY KEY,
    origin              TEXT    NOT NULL CHECK (origin IN ('learned', 'words', 'imported')),
    cluster_id          INTEGER UNIQUE REFERENCES clusters (id),
    rule_id             TEXT    NOT NULL,
    summary             TEXT    NOT NULL,
    rationale           TEXT    NOT NULL,
    language            TEXT    NOT NULL,
    files_json          TEXT    NOT NULL,
    check_kind          TEXT    NOT NULL CHECK (check_kind = 'ast-grep'),
    check_body          TEXT    NOT NULL,
    fix                 TEXT,
    fix_rejected_reason TEXT,
    message             TEXT    NOT NULL,
    examples_json       TEXT,
    source_pack         TEXT,
    source_rule         TEXT,
    backtest_json       TEXT    NOT NULL,
    status              TEXT    NOT NULL DEFAULT 'proposed' CHECK (status IN ('proposed', 'approved', 'rejected')),
    CHECK ((origin = 'learned') = (cluster_id IS NOT NULL)),
    CHECK ((origin = 'learned') = (examples_json IS NULL)),
    CHECK ((origin = 'imported') = (source_pack IS NOT NULL)),
    CHECK ((origin = 'imported') = (source_rule IS NOT NULL)),
    CHECK (fix IS NULL OR fix_rejected_reason IS NULL)
);

-- A rule id is held by one proposed candidate at a time; decided candidates may repeat it (DECISIONS P3-4 b).
CREATE UNIQUE INDEX rule_candidates_proposed_rule_id ON rule_candidates (rule_id) WHERE status = 'proposed';

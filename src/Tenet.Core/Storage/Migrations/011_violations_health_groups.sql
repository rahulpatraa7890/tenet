-- Migration 011 (T4.10 review follow-up; numbered in merge order, DECISIONS P2-1; DECISIONS T4.10-r1): an index that
-- serves the rule health query of SPEC.md §7.12. Never edit this file once committed; add a new numbered migration
-- instead.

-- The health query counts distinct breaks, one group per (rule_id, file, content_hash), within a ts window, among warn
-- and block rows, and takes each group's newest marked status (DECISIONS W4-f T4.10-2). This index holds every column
-- the query reads, in group order, so the groups come without a sort of the table and no row is looked up.
CREATE INDEX violations_health_groups ON violations (rule_id, file, content_hash, ts, mode, status);

-- violations_health (rule_id, ts, mode, status) of migration 010 served the earlier per-rule count; the grouped query
-- cannot use it and nothing else reads it, so it is dropped. The comment above it in 010, "Serves the rule health
-- query", is stale from here on; 010 is not edited.
DROP INDEX violations_health;

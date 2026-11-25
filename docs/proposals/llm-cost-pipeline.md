# Proposal — LLM cost pipeline for `tenet learn`

Status: **minimum set approved by the owner on 2026-11-25** (C1 pre-filter, result cache, usage table, stable-prefix prompts, effort escalation), now in SPEC.md §9.1. Batch mode, multi-item requests, the duplicate-correction gate and the monthly budget are not approved. Nothing here changes SPEC.md or PLAN.md until
approved (R-DOC-1). Items marked *(in spec)* are already required; items marked *(new)* need approval because they add
a table, a config key or a behaviour.

## Where money can be spent

Only `tenet learn` calls a model (R-ARCH-5, R-SEC-14). Checks, hooks, handoff and profiles cost nothing. The calls are
SPEC.md §9:

| Call | Tier | How often | Rough size (tokens in / out) |
|---|---|---|---|
| C1 is this message a correction? | small | every user message after an AI edit | ~600 / ~80 |
| C2 state and cluster a correction | small | every correction that survives the filters | ~800 + open clusters / ~80 |
| C3 infer the rule | strong | once per cluster that reaches 3 independent corrections | ~3,000 / ~400 |
| C4 write the ast-grep rule | strong | 1–3 attempts per C3 | ~3,500 / ~500 |
| C5 judge a borderline backtest hit | small | a few per candidate | ~500 / ~60 |

Rough cost at today's list prices (Claude Haiku 5.5 as small model, $0.10 / $0.50 per million tokens; Claude Opus 5.5 as
strong model, $4 / $20; confirm on the pricing page before relying on them): C1 ≈ $0.0001, C3 + three C4 attempts ≈
$0.13. A busy developer (1,000 C1 calls, 100 C2, 5 clusters a month) is **under $1 a month** before any optimisation.
The pipeline below keeps it there and stops it growing with usage.

## The pipeline — cheapest step first

Each candidate passes through these stages in order; a stage that can decide without a model stops the item there.

```
transcript lines / commits
  │
  ├─ 1. Deterministic gates (no model)                 ← removes most items, cost 0
  ├─ 2. Result cache (no model)                        ← never ask the same question twice, cost 0
  ├─ 3. Budget gate (no model)                         ← stop before overspending, resume next run
  ├─ 4. Request shaping (cheap prompt)                 ← small inputs, cacheable prefix, small max_tokens
  ├─ 5. Small model, low effort, batched when idle      ← C1, C2, C5
  ├─ 6. Strong model only at the cluster threshold      ← C3, C4; retry at higher effort only on failure
  └─ 7. Measure and report                             ← usage per call, cost per run, per rule
```

### 1. Deterministic gates — the biggest lever

- *(in spec)* Silent corrections pass the noise filter chain (§7.2: identical, formatting-only, AI-authored, oversized,
  duplicate patch) before anything is sent. Most commits stop here.
- *(in spec)* Rule generation (C3/C4) starts only when a cluster reaches `learning.cluster_threshold` (3) independent
  corrections. Three edits in one sitting count once.
- *(in spec)* C5 only for borderline current hits, never for every hit.
- *(new)* **C1 pre-filter.** Before asking "is this a correction?", plain code drops user messages that cannot be one:
  the message does not follow an AI edit in the same session; it is a slash command or tool output; it is a bare
  approval ("ok", "thanks", "continue", "yes"); it is very long pasted content. The filter is tuned for recall: when in
  doubt, keep the message. Expected effect: most C1 calls disappear, because most user messages are new requests or
  approvals.
- *(new)* **Duplicate-correction gate.** A silent correction whose normalised before/after pair equals one already
  stored is attached to the same cluster without C2.

### 2. Result cache *(new: table `llm_results`)*

Key = call id + prompt file version + model + hash of the redacted input. Value = the validated output record.
`tenet sync` re-reading a transcript, a re-run after a crash, or the same diff in two branches never pays twice. A
changed prompt file or model gives a new key, so stale answers are never reused.

### 3. Budget gate

- *(in spec)* `llm.call_budget` per `tenet learn` run (R-LLM-6); when used up, the run stops cleanly and resumes next
  time.
- *(new: user config `llm.monthly_token_budget`, default unset)* An optional ceiling on tokens per calendar month, kept
  in the user config (never the repo config, FR-19). When reached, `learn` reports "learning paused: monthly budget
  reached" and exits 0. Enforcement is never affected.

### 4. Request shaping

- *(in spec)* Send only what §9 lists, redacted: one message and one edit for C1; correction diffs for C2–C4; the rule
  and ±5 lines for C5. Never whole files or transcripts. `learning.max_correction_lines` (40) caps each diff.
- *(new)* **Stable prefix first.** Each prompt file is laid out as: fixed instructions and output schema first
  (identical across calls, so the provider's prompt cache can reprice it), then the slowly changing part (the open
  clusters' statements for C2), then the per-item data last. On Anthropic this uses an explicit cache breakpoint on the
  fixed part; OpenAI-compatible providers cache prefixes automatically. Whether a prompt is long enough to be cached is
  model-dependent; the T2.5 tests record `cache_read_input_tokens` to check it.
- *(new)* **Small `max_tokens` per call** (output records are tiny), with `stop_reason: max_tokens` treated as a failed
  call, not silently truncated.

### 5. Small model, low effort, batched when nobody is waiting

- *(in spec)* C1, C2 and C5 use `llm.small_model` (R-LLM-4: names come from config, never code).
- *(new)* `low` effort for small-model calls where the provider supports effort.
- *(new)* **Several items per request.** C2 can state and cluster up to N corrections in one request (the open-cluster
  list is then sent once, not N times). C1 likewise for the messages of one session.
- *(new, optional, Anthropic only)* **Batch mode.** `tenet learn --detach` runs unattended, so it may submit C1/C2/C5
  as a Message Batch (50% off every token) and collect the results on the next run. Needs a small table for pending
  batches. Interactive `tenet learn` stays synchronous.

### 6. Strong model only where it earns its price

- *(in spec)* C3/C4 use `llm.strong_model`, at most `learning.max_generation_attempts` (3) attempts, and "no rule" is
  a normal result.
- *(new)* **Escalate effort only on failure.** The first C4 attempt runs at a lower effort; a retry after a validation
  failure (§7.5) runs higher. The validation ladder is the free checker that makes this safe.
- *(in spec)* **Ollama** (local) costs nothing per call; with `llm.provider: ollama` the whole pipeline is free and
  nothing leaves the machine.

### 7. Measure *(new: table `llm_usage`, one row per call)*

Call id, model, input / cache-read / cache-write / output tokens, latency, outcome. `tenet learn` ends with one line
("12 calls, 9 from cache, ~$0.004") and `tenet doctor` shows the month's total. Without this, none of the levers above
can be checked.

## What needs the owner's decision

1. Approve the *(new)* items as a set, or pick which ones. Suggested minimum: **C1 pre-filter, result cache, usage
   table, stable-prefix prompts, effort escalation**. Batch mode and the monthly budget can wait.
2. Where they go in PLAN.md. Suggested: fold the plumbing (cache, usage, budget, prompt layout) into **T2.5** (LLM
   plumbing), the C1 pre-filter into **T2.6**, multi-item C2 into **T2.7**, effort escalation into **T3.5**, and the
   cost line in `learn` / `doctor` into **T2.8** and **T1.16**.
3. New tables `llm_results`, `llm_usage` (and `llm_batches` if batch mode is approved) and the user-config key
   `llm.monthly_token_budget` must be added to ARCHITECTURE.md §5 and SPEC.md §5.1 first.

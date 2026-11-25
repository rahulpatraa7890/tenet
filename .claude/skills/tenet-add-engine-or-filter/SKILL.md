---
name: tenet-add-engine-or-filter
description: Use when adding or changing a check engine (ICheckEngine, e.g. ast-grep), a silent-correction noise filter (INoiseFilter) or a check hit filter (IHitFilter, e.g. changed lines or tenet-ignore suppression) in Tenet.
---

# S-7 Add a check engine, noise filter or hit filter

Run inside `tenet-implement-task`. Rule ids refer to `docs/requirements/RULES.md`.

1. Create a **new** class implementing `ICheckEngine`, `INoiseFilter` or `IHitFilter`. Do not edit existing ones (R-SOLID-O).
2. For an engine:
   - pass `ICheckEngineContractTests` unchanged;
   - start the external tool once per check run with all applicable rules, not once per rule (R-PERF-3);
   - run it through `IProcessRunner` with an argument list and a timeout (R-AOT-5, R-PERF-4);
   - map its output to `CheckHit` through an adapter (R-PAT-2);
   - no LLM reference of any kind (R-ARCH-2).
3. For a filter: one filter, one reason to drop. Add a fixture test for a dropped case and for a kept case.
4. Register it in the composition root at the right place in the chain, and add a test that fixes the chain order (R-PAT-6).

Behaviour reference: `docs/requirements/SPEC.md` §7.2 (noise filters) and §7.8 (check run).

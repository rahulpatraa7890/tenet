---
name: tenet-close-phase
description: Use when the last task of a phase in docs/requirements/PLAN.md is ticked, or when asked whether a Tenet phase is finished or its gate passes.
---

# S-10 Close a phase

1. Confirm every task in the phase is ticked in `docs/requirements/PLAN.md`.
2. Confirm every acceptance row in `docs/requirements/SPEC.md` §10 for the phase's FRs passes.
3. Confirm every task in the phase was reviewed by someone other than its author and is merged into `main`, and that security-sensitive tasks had the owner's review (R-REV).
4. Run the `tenet-verify` skill in full, including the AOT publish.
5. Check the phase's **Gate** in `docs/requirements/PLAN.md` item by item, with evidence: test names, command output, measurements.
6. Write a short phase report:
   - what was built;
   - gate evidence, item by item;
   - open problems;
   - anything that differs from the documents.
7. **Stop.** Do not start the next phase until the owner says so.

A gate item without evidence is not passed. Say which items are not met rather than rounding up.

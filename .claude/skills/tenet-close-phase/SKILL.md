---
name: tenet-close-phase
description: Use when the last task of a phase in req-doc/PLAN.md is ticked, or when asked whether a Tenet phase is finished or its gate passes.
---

# S-10 Close a phase

1. Confirm every task in the phase is ticked in `req-doc/PLAN.md`.
2. Confirm every acceptance row in `req-doc/SPEC.md` §10 for the phase's FRs passes.
3. Run the `tenet-verify` skill in full, including the AOT publish.
4. Check the phase's **Gate** in `req-doc/PLAN.md` item by item, with evidence: test names, command output, measurements.
5. Write a short phase report:
   - what was built;
   - gate evidence, item by item;
   - open problems;
   - anything that differs from the documents.
6. **Stop.** Do not start the next phase until the owner says so.

A gate item without evidence is not passed. Say which items are not met rather than rounding up.

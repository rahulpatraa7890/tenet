---
name: tenet-add-llm-call
description: Use when adding or changing an LLM call, prompt file or structured-output record in Tenet.Agent (correction detection, clustering, rule inference, rule writing, backtest judging).
---

# S-6 Add an LLM call

Run inside `tenet-implement-task`. Rule ids refer to `docs/requirements/RULES.md`.

1. The call must be in the table in `docs/requirements/SPEC.md` §9: id, tier, exact input, output record. Check the input against the privacy row in `docs/requirements/REQUIREMENTS.md` §5. If the call is not listed or would send anything new, stop and use `tenet-blocked`.
2. The call lives in `Tenet.Agent` and nowhere else (R-LLM-1).
3. Write the prompt as a file in `src/Tenet.Agent/Prompts/`, embedded as a resource (R-LLM-3). Transcript, commit and code text goes in a delimited data section, never as instructions (R-SEC-8).
4. Define the output as a typed record with a source-generated JSON context and a validator (R-LLM-2).
5. Call through the injected `IChatClient` only. The tier (small or strong) and the model name come from the **user** config, never the repo config (R-LLM-4, R-SEC-9). The request offers the model no tools or functions (R-SEC-13).
6. Tests use the scripted fake `IChatClient`:
   - valid output;
   - invalid output (retried twice, then recorded as a failure);
   - timeout;
   - call budget used up (R-LLM-6);
   - provider `none`.
7. Confirm by test that the request contains no unredacted secret and nothing beyond the listed input (R-SEC-4).

# Config fixtures

Hand-written config files for the config loader tests (SPEC.md §5.1, §5.2). They hold no secrets: model names,
hosts and variable names are made up.

| File | What it is |
|---|---|
| `repo-config-full.yml` | A repo config that sets every key of SPEC.md §5.2 to a value other than its default |
| `repo-config-llm-endpoint.yml` | Hostile (R-TEST-11): a repo config with an `llm` section that names an endpoint and a key variable; it must be rejected (FR-19) |
| `user-config-full.yml` | A user config that sets every key of SPEC.md §5.1 |

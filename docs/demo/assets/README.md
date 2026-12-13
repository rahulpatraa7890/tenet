# Tenet demo video: assets

Everything the demo video ([`../STORYBOARD.md`](../STORYBOARD.md)) needs, who makes it, and where it lives. No asset
in this list is committed to this repository except this file: recordings, the demo repository, transcripts and
images live outside it or in the git-ignored `artifacts/demo/` folder (R-GIT-3).

## Tools for recording (not part of the Tenet build)

| Tool | Used for | Note |
|---|---|---|
| [VHS](https://github.com/charmbracelet/vhs) (charmbracelet) | The terminal scenes in [`../tapes/`](../tapes) | Installed by whoever records, on their own machine. Not added to the build, CI or any project file |
| A screen recorder | Scenes 3 and 7 (Claude Code in a terminal) | Any recorder; 1920×1080, 30 fps to match the tapes |
| A video editor | Cutting, narration, cards | Cut waiting time only; never change what a command printed |

Run each tape from the root of this repository: `vhs docs/demo/tapes/01-init.tape`. Before that, set
`TENET_DEMO_REPO` to the demo repository's absolute path and put the folder of the `tenet` build being recorded
first on `PATH` (with the ast-grep binary and its config beside `tenet`, as a build or release places them). The git
hooks that `tenet init` writes call `tenet` from `PATH` too.

## 1. The demo repository

A small, **fictional** TypeScript project made only for the video, outside this repository (for example a fresh
folder `tenet-demo-shop`). No code, names or history from a real project.

| Path | Content |
|---|---|
| `src/db.ts` | A tiny database client (`db.query(...)`); it does not need to connect to anything |
| `src/repositories/orders.ts` | Repository functions that call `db` |
| `src/routes/orders.ts` | Route handlers that call the repository functions |
| `demo-files/refunds.bad.ts` | A refunds route that calls `db.query(...)` directly (scene 8) |
| `demo-files/refunds.good.ts` | The same route calling a repository function (scene 8) |
| `.tenet/config.yml` | Written by `tenet init` in scene 2; then `learning.auto: false` set before scene 3, so `tenet learn` runs on camera (SPEC §5.2) |

- A few ordinary commits before scene 2, so `git log` and the backtest have history.
- The user config (outside the repository, SPEC §5.1) names the LLM provider and models chosen by the person
  recording. The key is in an environment variable set before recording; it is never typed or shown.

## 2. The three corrections (before scene 4)

Scene 4 needs three silent corrections of the same kind from **three separate Claude Code sessions** (SPEC §7.4:
three edits in one session count as one). In each session:

1. Ask Claude Code for a small new route in `src/routes/` (orders by id, order status, customer orders, …).
2. If the AI calls `db` in the route, fix it **by hand** in the editor: move the query into `src/repositories/`
   and call that from the route. Do not ask the AI to make the fix: lines the AI writes itself are not a silent
   correction (SPEC §7.2 `AiAuthoredFilter`). Keep the change small (`learning.max_correction_lines`, default 40).
3. Commit. The post-commit hook records the commit (SPEC §3.1).

If the AI already uses the repository, ask for the route again in a new session or phrase the request so that the
route is the obvious place; do not edit the AI's text before the commit in any other way, and do not script it. The
first of the three sessions is the one filmed for scene 3.

The Claude Code transcripts of these sessions stay in the recording machine's Claude folder and the demo
repository's `.tenet/tenet.db`. Neither is copied into this repository.

## 3. Screen recordings

| Scene | Shows | Needs |
|---|---|---|
| 3 | Claude Code writes a route with `db` in it; the developer moves the query by hand; commit | The demo repository after scene 2 |
| 7 | A new Claude Code session repeats the mistake; the PostToolUse hook's failure message reaches the model; the model fixes it | The rule approved in scene 5; T4.1–T4.4 and T4.6 merged |
| 8 (optional) | The violation as an annotation on a GitHub pull request | T4.11 merged; the demo repository pushed to GitHub, which is outward-facing and needs the owner's go-ahead (AGENTS.md §6) |

Hide anything personal before recording: the terminal prompt shows no user or machine name, no notifications, no
other windows. The model name may be shown.

## 4. Cards and audio

| Asset | Content | Source |
|---|---|---|
| Title card | "Tenet" and the one-line description from `README.md` | Made by the editor |
| Problem card | One sentence: the AI repeats a mistake the team corrected before | Made by the editor |
| Diagram card | The "How it works" Mermaid diagram in `README.md`, rendered as an image | Rendered from `README.md` at recording time |
| Repository card | The repository URL | Supplied by the owner |
| Narration | [`../SCRIPT.md`](../SCRIPT.md), read by the owner or a voice chosen by the owner | Owner's choice |
| Music (optional) | Quiet background track under the cards only | A track whose licence allows this use |

No logo or brand of another company is used on the cards, apart from naming the tools Tenet works with (Claude
Code, Cursor, git, GitHub) in the narration.

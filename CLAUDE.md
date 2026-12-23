# Onshape design assistant — FRC 1690

This repo lets Claude review and improve the team's **design** documents in Onshape:
design reviews, plate lightening, material assignment, weight checks and FeatureScript.

It is **not** part of the manufacturing/BOM workflow. Do not use the OrbitParts tools
from this project, and do not touch manufacture documents.

## How Claude talks to Onshape

```
Claude ──► onshape MCP server (onshape_kit/mcp_server.py) ──► Onshape REST API
Claude ──► scripts/onshape_cli.py (same code, for batch jobs) ─┘
Claude ──► in-app browser (Onshape web UI, signed in as the user) — no API calls
```

- **FeatureScript goes in through the browser.** Write the file in `featurescript/`, then paste
  it once into the Feature Studio in the in-app browser and read compile errors there
  (`new-feature` skill). `push_feature_studio` is the fallback.
- **Use the browser to check results by eye** (a screenshot of the part studio) instead of
  `render`, and for UI-only steps. Use the API for data: masses, feature lists, FS queries,
  materials, batch jobs, and selecting geometry exactly.

- All Onshape access goes through `onshape_kit/client.py`. Never call the API with curl,
  `requests` or ad-hoc code — the client holds the rate limiter, cache and write guard.
- Keys come from Windows user environment variables (see `.env.example`). Never read,
  print or ask for key values.
- `scripts/step_analyze.py` measures exported STEP files locally (no API calls) — prefer it for
  studying past or other teams' designs. Setup: `standards/patterns/README.md`.
- `onshape.config.json` lists the robot's systems, their design documents and weight budgets.
- **Team design rules, joint patterns and lessons are in the Orbit1690Claude repo**, folder `design/`:
  `plates.md`, `joints.md`, `lessons.md`, `process.md`, `examples.md`. On Harel's PC that is
  `C:/Users/harel/Orbit1690Claude/design/`; anywhere else, clone
  https://github.com/harelKor/Orbit1690Claude. Pull it before reading, and follow its `CLAUDE.md` when
  writing to it. Skills below call this folder `<design>`. If you can't open it, say so and stop: don't
  review or lighten from memory.
- Never copy those rules or any season design into this repo. `standards/` here holds only
  `materials.json`, which the scripts read.

## Hard rules

1. **Writes only in `claude/` branch workspaces.** The client refuses any write to a workspace
   whose name doesn't start with `claude/` (except documents listed in
   `guard.unguardedDocuments`). Never work around this. If no branch exists, ask the user to
   create one in Onshape (Branch from the latest version, name it `claude/<task>`) and paste its URL.
   **The browser has no guard**: before any change in the browser, check the workspace name
   Onshape shows starts with `claude/` (or the document is unguarded), and stop if it doesn't.
2. **Change CAD by adding features**, never by editing a student's sketches or features.
   Every change must be something a student can see, tweak, suppress or delete.
3. **Ask before every write** (materials, features, Feature Studio pastes or pushes, versions,
   in the API or the browser), stating
   the document, workspace and exactly what will change.
4. **Rate limit: 10 API calls per rolling minute** (enforced in the client, shared by the MCP
   server and scripts). Onshape also has a yearly per-plan API quota, so:
   - Prefer one FeatureScript query (`run_fs_query`) over many small calls.
   - Don't re-fetch what you already have this session; the cache handles unchanged documents.
   - Don't trigger rebuilds or renders you don't need. For a visual check, prefer a browser
     screenshot over `render`.
   - Batch work (whole-robot weight checks, many part studios) goes through `scripts/onshape_cli.py`.

## Skills

Use the skill for each workflow — they hold the step-by-step procedures:

| Skill | When |
|---|---|
| `design-review` | Review a part studio or assembly against `<design>/plates.md`, `joints.md` and `lessons.md` |
| `lighten` | Suggest or apply plate lightening |
| `materials` | Find parts without materials and assign team materials |
| `weight-check` | Total system / robot weight against budgets |
| `new-feature` | Write or change FeatureScript in `featurescript/` and paste it into Onshape through the browser |
| `design-suggest` | Suggest lightening shapes, joints and hardware from `<design>` |
| `learn-patterns` | Study team designs the user shares and record their habits in `<design>` |

## FeatureScript conventions (`featurescript/`)

- One feature per file, `camelCase` feature names, `Feature Type Name` in Title Case.
- Every numeric input is a parameter with a `LengthBoundSpec`/`AngleBoundSpec`; no magic numbers.
- Use `op*` functions on `id + "subId"` and clean up helper bodies (sketches, tools) before returning.
- Throw `regenError` with the parameter name when inputs can't work, so the user sees which field.
- Keep the `FeatureScript NNNN;` header and std import versions as-is locally. The paste copy
  in `.cache/paste/` (or `push_feature_studio`) takes the target Feature Studio's versions.
- Read-only analysis snippets for `run_fs_query` live in `featurescript/queries/` as a single
  `function(context is Context, queries is map) { ... }` lambda.

## Output

- Review reports go to `reviews/<system>-<YYYY-MM-DD>.md` (committed).
- Renders and API cache go to `.cache/` (ignored). Exports go to `exports/` (ignored).
- Units in reports: millimetres and kilograms.

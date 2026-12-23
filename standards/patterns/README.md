# Learning from existing designs

The patterns and rules moved to the `design/` folder of the Orbit1690Claude repo on 2026-12-23 (see
`CLAUDE.md`). This page keeps only the sources and the STEP analysis setup.

## Sources Claude can learn from

| Source | Onshape API calls | Good for |
|---|---|---|
| STEP files + `scripts/step_analyze.py` | **none** | Real numbers: pocket shapes/webs/margins, hole sizes, fasteners per joint — ours and other teams' published CAD |
| Screenshots / photos pasted in chat | none | What a mechanism does, broken parts (→ `lessons.md` in `design/`) |
| Web: FRCDesign.org, team binders, Chief Delphi / Open Alliance | none | Generic patterns and the reasoning behind them (summarised, linked, marked *generic*) |
| Interview: Claude asks, students answer | none | Team habits and the open questions in `design/` |
| Onshape links (`plate_report`, `part_contacts`) | ~3 per part studio | Live work on this season's robot |

## Local STEP analysis

Export in Onshape: right-click a part studio or assembly tab → **Export** → STEP, and save it to
`exports/` (ignored by git). Exporting from the Onshape UI doesn't use API calls.

One-time setup — CadQuery lives in its own venv **outside OneDrive** (it's ~1 GB):

```
python -m venv %LOCALAPPDATA%\frc1690-cad\venv
%LOCALAPPDATA%\frc1690-cad\venv\Scripts\python.exe -m pip install cadquery
```

Run:

```
%LOCALAPPDATA%\frc1690-cad\venv\Scripts\python.exe scripts\step_analyze.py exports\
```

It prints a summary across all files and writes per-file details to `.cache/learn/`.
STEP has geometry and part names only — no feature history and no materials. Pockets are only
seen when they cut through the plate.

# PKNAIL 1.0 reference cases on Revit 2026

PKNAIL 1.0 was delivered with 116 reference cases (`code/PKNailProForRevit-2026/PKNailForRevit.TestRunner`):
a start project, a script of user actions, and the model state PKNAIL 1.0 produced on Revit 2017.
This page records which of them have been replayed on Revit 2026 and what came out (Phase 2 decision
P10 in `PKNAIL_2.0_JiraPlan.md`).

**A reference result is never edited to make a case pass.** A case that gives a different model on
Revit 2026 is listed under "Differences" with the evidence and with how it is treated, for PointKnown
to confirm.

## Status on 2026-11-30

| | Cases |
| --- | --- |
| Delivered | 116 |
| Replayed on Revit 2026 | 13 |
| Same model as on Revit 2017 | 13 (one of them with the naming difference RD-001 set aside) |
| Different | 0 |
| Not replayed yet | 103 |

| Case | Start project | What it does | Result on Revit 2026 |
| --- | --- | --- | --- |
| 0139-01 | testEmpty | 4 walls: measured width, width from the list, unknown width, closing wall | Same |
| 0243-01 | testEmpty | 6 walls | Same |
| 0249-01 | testEmpty | 6 walls | Same |
| 0249-02 | testEmpty | 6 walls | Same |
| 0302-01 | testEmpty | 3 walls | Same |
| 0404-01 | testEmpty | 7 walls with feet-and-inches lengths | Same |
| 0281-01 | test0281-01 | 1 wall added to an existing model | Same |
| 0284-01 | test0284-01 | 1 unknown-width wall added to an existing model | Same, apart from RD-001 |
| 0287-01 | test0287-01 | 3 walls added to an existing model | Same |
| 0200-01 | test0200-01 | 1 wall, 3 windows | Same |
| 0212-01 | testEmpty | 4 walls closing a room, 1 door, 1 window | Same (after engine fix EF-002) |
| 0276-01 | testEmpty | 1 wall, 3 doors | Same |
| 0344-01 | testEmpty | 1 wall, 2 windows, fractional inches | Same (after engine fix EF-002) |

"Same" means the plugin's own comparison of walls, detail lines and family instances
(`ModelState.Compare`, tolerance 0.0001 ft) reports no difference from the Revit 2017 result.

## How a case is replayed

The original screen-driving scripts (AutoIt, Revit 2017) are not run. Instead
`PKNail.RevitTests/ReferenceCases` reads the original script file and performs each step inside
Revit 2026:

- the start project is upgraded from Revit 2017 to Revit 2026 format once, into a folder outside
  the repository (`%LOCALAPPDATA%/PKNail/reference-case-projects`), and each case works on its own
  copy of that. The delivered file is not touched. Only the first run after a fresh checkout shows
  Revit's upgrade message;
- each step runs the same engine calls as the ribbon command, and opens the real PKNAIL dialog;
- the dialog's boxes are filled in by sending it the same text and key presses the script sent, so
  the dialog's own rounding and validation run;
- the model state is exported with the plugin's own export and compared with the delivered
  reference result.

Not reproduced, because they do not change the model: window placement, the auto-save setting, usage
metering, re-zooming the view. Steps that need a mouse click in the drawing (Activate Wall, Set
Coordinate System) are not replayed yet; 92 of the 116 cases contain one.

Run them with `powershell -File code/PKNailProForRevit-2026/scripts/run-revit-tests.ps1` (needs a
licensed Revit 2026). A case that differs prints the settings its project started with and the path
of the model state exported from Revit 2026.

## Plugin defects found by the replay

| Found by | Defect | Fix |
| --- | --- | --- |
| 0212-01, 0344-01 | The settings a project carries (rounding, tolerance) were ignored | EF-002 in `PKNAIL_1.0_Engine_Changes.md` |

## Differences

### RD-001: line style name of detail lines (case 0284-01)

- **Status:** treated in the comparison since 2026-11-30; PointKnown not yet informed.
- **What differs:** the start project contains 61 detail lines. Revit 2026 reports their line style
  as `<Thin Lines>`; the Revit 2017 reference result says `Thin Lines`. All 61 lines have the same
  end points in both.
- **Classification (ours):** Revit naming change. The lines belong to the start project and the
  case's script does not create or modify any.
- **Treatment:** line style names are compared without surrounding angle brackets
  (`ReferenceCaseRunner.WithoutLineStyleBrackets`). The reference result file stays as delivered.
  With that, the case's 38 walls, 61 detail lines and 18 family instances all compare equal.
- **To confirm with PointKnown:** that the two names mean the same line style to them.
- **Evidence:** `PKNailForRevit.TestRunner/tests/PKNailModelState0284-01.txt` (Revit 2017) against
  the model state the case exports on Revit 2026; the path is printed when a case differs.

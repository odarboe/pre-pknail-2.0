# PKNAIL 1.0 engine: register of changes

The PKNAIL 1.0 engine (`PKNailForRevit/RevitDocument.cs` and the code it drives) is kept as it was
delivered. It changes only through small, named fixes (Phase 2 decision P11 in
`PKNAIL_2.0_JiraPlan.md`). Every such fix is recorded here, so that anyone comparing PKNAIL 2.0 with
PKNAIL 1.0 can see exactly what behaves differently, why, and how it was proven.

A change belongs in this register when it alters what a PKNAIL 1.0 tool does, or alters 1.0 code that
the AI Import also runs. Changes to code written for PKNAIL 2.0 only are not listed here.

## Summary

| ID | Date | Area | What changed for the user | Status |
| --- | --- | --- | --- | --- |
| EF-001 | 2026-11-29 | Levels (metric projects) | A new level is created at the elevation asked for, not a few millimetres above zero | Fixed 2026-11-29; proven by automated tests inside Revit 2026 |

## How to add an entry

Copy the EF-001 block, give it the next number, and fill in every heading. Write "not checked" where
something was not verified. Add the row to the summary table.

---

## EF-001: new levels in a metric project were created at the wrong elevation

- **Date found and fixed:** 2026-11-29
- **Plan reference:** Q24, decision P11
- **Status:** fixed (commit `fix(pknail-2.0/levels)` of 2026-11-29); proven by automated tests inside Revit 2026
- **PointKnown informed:** not yet

### What the user saw

In a project whose length units are metric, a level that PKNAIL had to create was placed a few
millimetres above elevation zero, whatever elevation was asked for. A level planned at 2.75 m was
created at 0.009 m. Projects in imperial units were not affected.

### Who was affected

- **PKNAIL 2.0 AI Import:** any Floor-Plan JSON with a level the project does not already have, when
  imported into a metric project. The sample files delivered so far only use a level at elevation 0,
  which every project already has, so this never showed in Phase 1.
- **PKNAIL 1.0 Capture Levels:** adding a level in a metric project goes through the same code.
  Whether PKNAIL 1.0 on Revit 2017 behaved the same way was not checked.

### Cause

`updateDocFromLevelsData` created the level with `Level.Create(doc, elevation)`, which takes Revit's
internal unit (feet) and is correct. It then set the elevation a second time through the level's
`LEVEL_ELEV` parameter using `SetValueString(elevation.ToString())`. `SetValueString` reads the number
in the project's display units: 9.02 (feet) was read as 9.02 mm in a metric project. In an imperial
project the number was read as feet, so the second write happened to agree with the first.

### The change

- **File:** `code/PKNailProForRevit-2026/PKNailForRevit/RevitDocument.cs`, `updateDocFromLevelsData`
  (near line 3696)
- **Change:** removed the two lines that read the `LEVEL_ELEV` parameter and called `SetValueString`.
  `Level.Create` alone now sets the elevation, which is also how the same method already updates an
  existing level (`Level.Elevation = ...`).
- **Behaviour that changes:** new levels in metric projects now land at the requested elevation.
- **Behaviour that does not change:** imperial projects; levels that already exist; level names; the
  floor-plan view created for a new level.

### How it was proven

- **Automated, inside Revit 2026:** `PKNail.RevitTests/LevelElevationInRevitTests.cs` imports a plan
  with a second level at 2.75 m into four new projects (default imperial, default metric, PKNAIL
  imperial template, PKNAIL metric template) and checks the created level's elevation.
  Before the fix: both metric cases failed with "on level 'AI Upper' at 0.009 m, planned 2.75 m".
  After the fix: all four pass.
- **Regression check:** the other in-Revit import tests, the 231 unit tests and the 72 integration
  tests pass with the fix in place.
- **PKNAIL 1.0 reference cases:** none of the 116 reference cases covers creating levels (the 1.0
  suite starts from projects whose levels already exist), so there was no 1.0 case to run.
- **By hand in Revit:** not done at the time of writing.

### Open points

- Imperial projects whose display unit is not feet (for example inches only) were probably affected
  in the same way before the fix. Not checked.

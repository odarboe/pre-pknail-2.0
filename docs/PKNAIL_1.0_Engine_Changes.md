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
| EF-002 | 2026-11-30 | Project settings | The plugin uses the settings a project already carries (rounding, tolerance, keypad maps) instead of its built-in defaults | Fixed 2026-11-30; proven by automated tests and two PKNAIL 1.0 reference cases inside Revit 2026 |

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

---

## EF-002: the settings a project carries were ignored

- **Date found and fixed:** 2026-11-30
- **Plan reference:** decisions P10 and P11; found by replaying PKNAIL 1.0 reference cases 0212-01 and 0344-01
- **Status:** fixed; proven by automated tests and two reference cases inside Revit 2026
- **PointKnown informed:** not yet

### What the user saw

In a project that had its own PKNAIL settings, the plugin behaved as if the settings had never been
changed. Measurements were rounded to the built-in default (1/4 inch, or 10 mm) and walls were closed
within the built-in tolerance, whatever the project said. Example from reference case 0344-01, whose
project is set to round to 1 inch: a wall captured at 15' 9 1/4" was drawn 15' 9 1/4" long where
PKNAIL 1.0 drew 15' 9", and a window captured 3' 3 3/16" wide became 39 1/4" where PKNAIL 1.0 made
it 39". In case 0212-01 (tolerance 1 inch) the last wall of a room stopped short of the first wall
where PKNAIL 1.0 closed the room.

### Who was affected

- **Projects made with PKNAIL 1.0** whose settings differ from the defaults: every tool that rounds
  or uses the tolerance (Capture Wall, Door, Window, Object, Line, Activate Wall, Convert Walls).
- **Projects made from the PKNAIL 2026 templates:** the same code path, but no visible effect until
  someone changes a setting, because the templates carry the same rounding and tolerance values as
  the built-in defaults. Settings changed through the Settings dialog in a 2.0 build were saved and
  read back, in a second parameter (see Cause).
- **Projects on a stock Revit template:** not affected.
- **PKNAIL 2.0 AI Import:** the recorded import results for all sample files are identical before
  and after the fix. The 1.0 tools used on an imported model afterwards were affected as above.

### Cause

PKNAIL stores the project settings as text in a parameter on Project Information. PKNAIL 1.0
projects and the PKNAIL templates name it `PKNail DocumentSettings`. The Revit 2026 code base read
and wrote `PKNail Settings` instead (a name mapping in `RevitDocument.cs`; the shared parameter file
lists `PKNail Settings` and not `PKNail DocumentSettings`). In a project that has
`PKNail DocumentSettings`, the plugin did not find `PKNail Settings`, added it empty from the shared
parameter file, and fell back to the built-in defaults.

### The change

- **File:** `code/PKNailProForRevit-2026/PKNailForRevit/RevitDocument.cs`, `storageParameter`
  (replaces `GetStoredParamName`), used by `fetchObjOfType` and `storeObject`
- **Change:** the settings are read from and written to `PKNail DocumentSettings`. `PKNail Settings`
  is used only when the project has no `PKNail DocumentSettings` parameter, or when that one is
  empty and `PKNail Settings` is not.
- **Behaviour that changes:** a project that carries settings in `PKNail DocumentSettings` now gets
  those settings.
- **Behaviour that does not change:** projects on a stock template (they have only
  `PKNail Settings`); all other stored data (levels, wall state, version info); the Settings dialog.

### How it was proven

- **PKNAIL 1.0 reference cases, inside Revit 2026:** cases 0212-01 and 0344-01 differed from their
  Revit 2017 reference results before the fix and equal them after it. The other replayed cases are
  not affected by the fix.
- **Automated, inside Revit 2026:** `PKNail.RevitTests/ProjectSettingsInRevitTests.cs` writes a
  1 inch rounding and a 3/4 inch tolerance into `PKNail DocumentSettings` of a project made from
  each PKNAIL template and checks that the plugin reads them. Before the fix both tests failed
  (the plugin returned its defaults); after the fix both pass. A third test checks that a project
  on the stock imperial template still saves and reads back its settings.
- **Regression check:** the in-Revit import and level tests, the 231 unit tests and the 72
  integration tests pass with the fix in place.
- **By hand in Revit:** not done at the time of writing.

### Open points

- A project made from a PKNAIL template whose settings were changed with a 2.0 build before this
  fix has those changes in `PKNail Settings`; the plugin now reads `PKNail DocumentSettings`, so
  such a project goes back to the template's values. Only proof-of-concept projects can be in this
  state. Not migrated.
- The shared parameter file still lists `PKNail Settings` and has no `PKNail DocumentSettings` or
  `PKNail PKNailVersionInfo`. Whether to bring it in line with the templates is not decided.
- Which name PKNAIL 1.0 customer projects in the field carry was inferred from the reference-case
  projects and the templates, not checked on a customer project.

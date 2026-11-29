# CLAUDE.md — PKNAIL 2.0 agent quick-start

This repo is **PKNAIL 2.0**: a Revit 2026 / .NET 8 plugin that imports a **Floor-Plan JSON file produced
by an external AI engine** and draws its levels, walls and openings in Revit. PKNAIL 1.0's **Leica Disto
rangefinder** input is replaced by this JSON; the rangefinder code remains as **frozen legacy** (don't
delete without sign-off; not tested or promised for the beta).

**The plugin never imports point clouds.** The scan is uploaded into a **separate, independent AI-engine
repository** which produces the Floor-Plan JSON. **That JSON is this plugin's only input.** The `.las`
files in this repo are AI-engine sample inputs kept for reference only — the plugin does not parse them.

## Where the project stands

- **Phase 1 (proof of concept) is delivered.** Epics 0–13b are committed and were verified in Revit 2026
  on 2026-11-07, on the default imperial template and the PKNAIL metric template.
- **Phase 2 (beta) is planned**: 14 weeks, milestones at weeks 4, 8 and 12, pilot in weeks 13–14. See the
  Phase 2 section of the Jira plan.

## Read before doing anything

1. **`docs/PKNAIL_2.0_JiraPlan.md`** — the master plan: epics, status, the commit-gate process,
   discrepancies, open questions, and the Phase 2 plan. **This is the authoritative source when unclear.**
2. `docs/ai_engine_pknail_schema_v2.1.md` — the current JSON contract (v2.0 is in
   `docs/ai_engine_pknail_schema_v2.md`).
3. `docs/PKNAIL_Fields.md` — the original field contract (v1; kept for the mapping to PKNAIL parameters).
4. `docs/PKNAIL_2.0_UserGuide.md` — what the import does today and its known limits.
5. `code/PKNailProForRevit-2026/.github/copilot-instructions.md` — full plugin architecture & data model.

## How an import runs today

- Ribbon command: `ImportAiModelCommand` (`PKNailForRevit/AiImport/`).
- **Direct Build** is the path for every file that gives wall `StartMeters` / `EndMeters` (contract v2.0
  and v2.1): `DirectBuildPlanner` (Revit-free, in `PKNail.AiImport`) → `DirectBuildImporter` →
  `RevitDocument.DirectBuild.cs` (`Wall.Create`, family placement, plain-opening fallback). It does **not**
  call the 1.0 survey engine, the `*Prep` methods, Activate Wall, `Disto` or any `DrivableForm` dialog.
- Direct Build still uses these 1.0 pieces: level creation through `LevelsData`, wall-type lookup, the
  `WallState` marker on each wall, the PKNail shared parameters, the survey-family metadata, and usage
  metering.
- Two older paths still exist and are **scheduled for removal in Phase 2**: the v1 survey-chain import in
  `AiModelImporter` (files without wall coordinates) and `ImportAbsolute` (not reachable from the ribbon;
  used only by integration tests). Port the tests that guard behaviour Direct Build needs before deleting.

## Architecture decisions (confirmed)

- **Deserializer:** **System.Text.Json** for the `Detected*` DTOs (LitJson only for internal
  `JsonSerializable` persistence).
- **Structure:** DTOs, validation, mapping and the Direct Build planner live in the **Revit-free
  `PKNail.AiImport` net8.0 library**; Revit-touching code stays in `PKNailForRevit`.
- **Import = atomic rollback** on failure (one undo entry); auto-save suppressed until the project has a
  path; the import warns and stops if PKNAIL walls already exist.
- `PKNailParameter` uses Revit shared/project params (`LookupParameter`), **not** extensible storage.
- **Family selection:** `OpeningType` chooses the PKNAIL family; `FamilyDefIdx` is a deprecated fallback.

## Phase 2 rules (decided 2026-11-29)

- **Direct Build is the only supported import path**; contract v2.0+ is required.
- **The 1.0 engine (`RevitDocument.cs`) is fenced, not rewritten.** Change it only through small, named
  fixes, and only after the 1.0 reference cases covering that area are running on Revit 2026. Whether to
  restructure further is decided at the end of week 2 of Phase 2.
- **1.0 reference cases** (`PKNailForRevit.TestRunner/tests`, 116 cases): the goal is all of them running
  on Revit 2026. **Never change a reference result on your own judgement** — log the difference with
  evidence and get PointKnown's confirmation first.
- **Selecting an imported wall must never change its geometry** (Activate Wall and keypad navigation).
- **Imported elements carry the AI engine's ID in a dedicated PKNAIL parameter**, not only in Mark.
- **One floor per file**; straight walls at any angle; curved walls are reported as unsupported.
- **Pilot build:** Revit 2026 only, time-limited, licensing and metering off.

## Code location

- Solution: `code/PKNailProForRevit-2026/PKNailForRevit.sln`
- Target: `net8.0-windows`, x64, Revit 2026.
- Modern tests: `PKNail.AiImport.Tests` (net8.0, no Revit) and `PKNail.AiImport.IntegrationTests`
  (net8.0-windows, runs against the `RecordingProjectModel` fake, needs the Revit DLLs).
- **Legacy test projects are not modernized**: they target .NET Framework 4.6 and the AutoIt harness
  drives Revit 2017. They do not build today.

## Working agreement (MANDATORY)

Proceed **one epic at a time** per the Jira plan. For each epic:
1. Implement the stories.
2. Write **full automated tests**.
3. Give **step-by-step manual test instructions** so the user can verify in Revit.
4. **Wait for the user to confirm it works.**
5. **Only then `git commit`** (one focused commit per epic; format in the Jira plan §2). Branch off
   `main`; don't commit to `main` without sign-off.
6. **If anything is unclear or conflicting, STOP and ask.** Log it in the plan's Open Questions.

Do **not** skip tests, do **not** batch epics into one commit, do **not** proceed past an unconfirmed gate.

## Coding conventions (from the plugin)

- All measurements use the `Distance` type — **never raw `double`**; `Distance.NoValue` is the "unset" sentinel.
- Revit internal units are **decimal feet**; the JSON is in **meters/radians** — convert at the import
  boundary only: `new Distance(meters, Distance.Units.MetricMeter)`.
- `Prep` methods use trial transactions; execution happens in a committed `TransactionGroup`.
- The import path must **not** instantiate `DrivableForm` dialogs, touch `Disto`, or parse point clouds.
- **Reuse the existing PKNAIL parameters and enums** (`LevelDataItem`, `WallSurveyParams`,
  `SurveyFamilyDef`, `HingeSide`, `SwingDirection`, …). Don't re-define them.

## Known issues to respect (details in the Jira plan)

- 1.0 Activate Wall splits an imported wall at a T-junction and can mirror a re-created door (Q21).
- Copy Level-to-Level cannot copy from a single imported floor and gives copied windows one typical height.
- `Floor2CeilingElev` lacks the `Meters` suffix other fields have (parse tolerantly); it's still meters.
- The plugin build has about 1,400 warnings in legacy code.

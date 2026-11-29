using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.DB;

using PKNail.AiImport.DirectBuild;

namespace PKNail.RevitTests
{
    /// <summary>
    /// Compares what Revit holds after an import with what the Direct Build plan asked for, in meters:
    /// wall centreline endpoints, the elevation of each wall's level, and the plan position of each
    /// door and window. Elements are matched by the label the import writes to Revit's Mark.
    /// </summary>
    internal static class PlanGeometry
    {
        private const double FeetToMeters = 0.3048;

        /// <summary>Walls and openings must be within this distance (1 mm) of the planned position.</summary>
        internal const double PositionToleranceMeters = 0.001;

        /// <summary>A planned level may be matched to an existing level this close (the importer's own rule).</summary>
        internal const double LevelToleranceMeters = 0.005 + 1e-6;

        internal static List<string> Differences(Document doc, DirectBuildPlan plan)
        {
            var problems = new List<string>();

            List<Wall> walls = new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>().ToList();
            List<FamilyInstance> hosted = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                .Where(i => i.Host is Wall).ToList();

            if (walls.Count != plan.WallCount) { problems.Add("walls in the model " + walls.Count + ", planned " + plan.WallCount); }

            var claimedWalls = new HashSet<ElementId>();
            var claimedOpenings = new HashSet<ElementId>();
            int plainOpenings = 0;

            foreach (PlannedLevel level in plan.Levels)
            {
                foreach (PlannedWall pw in level.Walls)
                {
                    Wall? wall = walls
                        .Where(w => !claimedWalls.Contains(w.Id) && Mark(w) == pw.Label && w.Location is LocationCurve)
                        .OrderBy(w => EndpointError(w, pw))
                        .FirstOrDefault();
                    if (wall == null) { problems.Add("wall " + pw.Label + ": no wall with that Mark"); continue; }
                    claimedWalls.Add(wall.Id);

                    double err = EndpointError(wall, pw);
                    if (err > PositionToleranceMeters)
                    {
                        problems.Add("wall " + pw.Label + ": endpoints off by " + Mm(err) + " (planned "
                            + Pt(pw.Start) + " to " + Pt(pw.End) + ")");
                    }

                    if (doc.GetElement(wall.LevelId) is Level revitLevel)
                    {
                        double dz = Math.Abs((revitLevel.Elevation * FeetToMeters) - level.ElevationMeters);
                        if (dz > LevelToleranceMeters)
                        {
                            problems.Add("wall " + pw.Label + ": on level '" + revitLevel.Name + "' at "
                                + (revitLevel.Elevation * FeetToMeters).ToString("0.####") + " m, planned "
                                + level.ElevationMeters.ToString("0.####") + " m");
                        }
                    }
                    else { problems.Add("wall " + pw.Label + ": has no level"); }

                    PlanPoint dir = (pw.End - pw.Start).Normalized();
                    foreach (PlannedOpening po in pw.Openings)
                    {
                        PlanPoint centre = pw.Start + (dir * po.CentreFromStartMeters);
                        FamilyInstance? inst = hosted
                            .Where(i => !claimedOpenings.Contains(i.Id) && i.Host.Id == wall.Id && Mark(i) == po.Label && i.Location is LocationPoint)
                            .OrderBy(i => PlanDistance(i, centre))
                            .FirstOrDefault();
                        if (inst == null) { plainOpenings++; continue; }   // drawn as a plain opening (the documented fallback)
                        claimedOpenings.Add(inst.Id);

                        double d = PlanDistance(inst, centre);
                        if (d > PositionToleranceMeters)
                        {
                            problems.Add("opening " + po.Label + " on " + pw.Label + ": centre off by " + Mm(d)
                                + " (planned " + Pt(centre) + ")");
                        }
                    }
                }
            }

            int cut = new FilteredElementCollector(doc).OfClass(typeof(Opening)).GetElementCount();
            if (plainOpenings > cut)
            {
                problems.Add(plainOpenings + " planned opening(s) have no door/window with their Mark, but the model has only "
                    + cut + " plain opening(s)");
            }

            return problems;
        }

        private static string Mark(Element e) =>
            e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? string.Empty;

        // Largest endpoint distance, in meters, taking the wall in the planned direction.
        private static double EndpointError(Wall w, PlannedWall pw)
        {
            Curve c = ((LocationCurve)w.Location).Curve;
            return Math.Max(Distance(c.GetEndPoint(0), pw.Start), Distance(c.GetEndPoint(1), pw.End));
        }

        private static double PlanDistance(FamilyInstance i, PlanPoint p) => Distance(((LocationPoint)i.Location).Point, p);

        private static double Distance(XYZ feet, PlanPoint meters)
        {
            double dx = (feet.X * FeetToMeters) - meters.X;
            double dy = (feet.Y * FeetToMeters) - meters.Y;
            return Math.Sqrt((dx * dx) + (dy * dy));
        }

        private static string Mm(double meters) => (meters * 1000.0).ToString("0.###") + " mm";

        private static string Pt(PlanPoint p) => "(" + p.X.ToString("0.###") + ", " + p.Y.ToString("0.###") + ")";
    }
}

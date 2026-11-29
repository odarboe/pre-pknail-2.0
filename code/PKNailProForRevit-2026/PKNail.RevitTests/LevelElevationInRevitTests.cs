using System;
using System.Collections.Generic;
using System.Linq;

using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;

using NUnit.Framework;

using PKNail.AiImport.DirectBuild;
using PKNailForRevit;
using PKNailForRevit.AiImport;

namespace PKNail.RevitTests
{
    /// <summary>
    /// A level the import has to CREATE must land at the planned elevation whatever the project's
    /// display units are (plan question Q24: the level's elevation is set through a text value). The
    /// sample files only use a level at 0, which every project already has, so this builds a plan with
    /// a second level at an elevation no template level uses.
    /// </summary>
    [TestFixture]
    public class LevelElevationInRevitTests
    {
        private const double FeetToMeters = 0.3048;
        private const double UpperElevationMeters = 2.75;

        [Test]
        public void NewLevelLandsAtPlannedElevation_DefaultImperial(Application app) =>
            Check(app, () => app.NewProjectDocument(Autodesk.Revit.DB.UnitSystem.Imperial));

        [Test]
        public void NewLevelLandsAtPlannedElevation_DefaultMetric(Application app) =>
            Check(app, () => app.NewProjectDocument(Autodesk.Revit.DB.UnitSystem.Metric));

        [Test]
        public void NewLevelLandsAtPlannedElevation_PKNailImperialTemplate(Application app) =>
            Check(app, () => app.NewProjectDocument(DirectBuildInRevitTests.TemplatePath("Imperial")));

        [Test]
        public void NewLevelLandsAtPlannedElevation_PKNailMetricTemplate(Application app) =>
            Check(app, () => app.NewProjectDocument(DirectBuildInRevitTests.TemplatePath("Metric")));

        private static void Check(Application app, Func<Document> newProject)
        {
            DirectBuildPlan plan = TwoLevelPlan();
            Document doc = newProject();
            try
            {
                RevitDocument proj = new RevitDocument(app, doc);
                string msg = string.Empty;
                Assert.That(proj.EnsureDocumentParameters(ref msg), Is.EqualTo(CommandResult.Succeeded), msg);

                ImportReport report = new DirectBuildImporter().Import(proj, plan, () => true);
                Assert.That(report.Committed, Is.True, report.ToString());

                List<string> problems = PlanGeometry.Differences(doc, plan);
                Assert.That(problems, Is.Empty, string.Join(Environment.NewLine, problems));

                Wall upper = new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>()
                    .Single(w => w.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() == "UPPER");
                Level level = (Level)doc.GetElement(upper.LevelId);
                Assert.That(level.Elevation * FeetToMeters, Is.EqualTo(UpperElevationMeters).Within(0.0005),
                    "elevation in meters of the created level '" + level.Name + "'");
            }
            finally
            {
                doc.Close(false);
            }
        }

        private static DirectBuildPlan TwoLevelPlan()
        {
            PlannedWall Wall(string label, double y) => new PlannedWall(
                SourceIndex: 0, Label: label,
                Start: new PlanPoint(0.0, y), End: new PlanPoint(4.0, y),
                ThicknessMeters: 0.15, HeightMeters: 2.5, BaseOffsetMeters: 0.0,
                InteriorNormal: new PlanPoint(0.0, 1.0), Comment: null,
                Openings: Array.Empty<PlannedOpening>());

            PlannedLevel Level(int index, string name, double elevation, PlannedWall wall) => new PlannedLevel(
                SourceIndex: index, Name: name, ElevationMeters: elevation,
                Floor2FloorMeters: 2.75, Floor2CeilingMeters: 2.5,
                HasDropCeiling: false, DropCeilingHeightMeters: 0.0,
                TypicalWindowSillMeters: 0.9, TypicalWindowHeadMeters: 2.1,
                Walls: new[] { wall });

            return new DirectBuildPlan(
                Levels: new[]
                {
                    Level(0, "AI Lower", 0.0, Wall("LOWER", 0.0)),
                    Level(1, "AI Upper", UpperElevationMeters, Wall("UPPER", 0.0)),
                },
                RebaseXMeters: 0.0, RebaseYMeters: 0.0, RebaseZMeters: 0.0,
                Adjustments: Array.Empty<string>(), Warnings: Array.Empty<string>(), Skipped: Array.Empty<string>());
        }
    }
}

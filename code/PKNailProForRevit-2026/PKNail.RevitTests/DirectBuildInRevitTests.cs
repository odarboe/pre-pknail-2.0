using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;

using NUnit.Framework;

using PKNail.AiImport.DirectBuild;
using PKNail.AiImport.Model;
using PKNailForRevit;
using PKNailForRevit.AiImport;

namespace PKNail.RevitTests
{
    /// <summary>
    /// Runs the Direct Build import inside Revit 2026, on a new project made from each supported
    /// starting point, for every AI-engine sample file. It follows the steps of the ribbon command
    /// (<see cref="ImportAiModelCommand"/>) without its file picker and message boxes.
    /// </summary>
    /// <remarks>
    /// ricaun.RevitTest supplies the Revit <see cref="Application"/> as a test-method argument and does
    /// not expand NUnit's own parameter sources (TestCase / ValueSource), so there is one test per
    /// starting point and each loops over the sample files, reporting every file that fails.
    /// </remarks>
    [TestFixture]
    public class DirectBuildInRevitTests
    {
        // Inside Revit the NUnit test directory is not the build output, so files that travel with the
        // tests are found next to this assembly.
        private static string BaseDir => Path.GetDirectoryName(typeof(DirectBuildInRevitTests).Assembly.Location)!;

        private static IReadOnlyList<string> SampleFiles()
        {
            string dir = Path.Combine(BaseDir, "Fixtures");
            if (!Directory.Exists(dir)) { return Array.Empty<string>(); }
            return Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        [Test]
        public void SampleFilesAreFound()
        {
            Assert.That(SampleFiles().Count, Is.GreaterThan(0), "no sample files under " + BaseDir);
        }

        [Test]
        public void ImportsEverySample_DefaultImperial(Application app) =>
            ImportEverySample(app, "default imperial", () => app.NewProjectDocument(Autodesk.Revit.DB.UnitSystem.Imperial));

        [Test]
        public void ImportsEverySample_DefaultMetric(Application app) =>
            ImportEverySample(app, "default metric", () => app.NewProjectDocument(Autodesk.Revit.DB.UnitSystem.Metric));

        [Test]
        public void ImportsEverySample_PKNailImperialTemplate(Application app) =>
            ImportEverySample(app, "PKNAIL imperial template", () => app.NewProjectDocument(TemplatePath("Imperial")));

        [Test]
        public void ImportsEverySample_PKNailMetricTemplate(Application app) =>
            ImportEverySample(app, "PKNAIL metric template", () => app.NewProjectDocument(TemplatePath("Metric")));

        private static string TemplatePath(string unitsFolder) =>
            Path.Combine(BaseDir, "RevitFiles", unitsFolder, "PKNailProForRevit.rte");

        private static void ImportEverySample(Application app, string startingPoint, Func<Document> newProject)
        {
            IReadOnlyList<string> files = SampleFiles();
            Assert.That(files.Count, Is.GreaterThan(0), "no sample files under " + BaseDir);

            var problems = new List<string>();
            foreach (string path in files)
            {
                string name = Path.GetFileName(path);
                try
                {
                    string? problem = ImportOne(app, newProject, path);
                    TestContext.Out.WriteLine((problem == null ? "ok    " : "FAIL  ") + name + (problem == null ? "" : "  " + problem));
                    if (problem != null) { problems.Add(name + ": " + problem); }
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine("FAIL  " + name + "  " + ex.GetType().Name + ": " + ex.Message);
                    problems.Add(name + ": " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            Assert.That(problems, Is.Empty,
                startingPoint + ": " + problems.Count + " of " + files.Count + " sample files did not import as planned:"
                + Environment.NewLine + string.Join(Environment.NewLine, problems));
        }

        // Returns null when the file imported exactly as planned, otherwise what differed.
        private static string? ImportOne(Application app, Func<Document> newProject, string path)
        {
            DetectedBuilding building = AiModelReader.Load(path);
            if (!AiModelValidator.Validate(building, elementIssuesAreWarnings: true).IsValid) { return "file-level validation failed"; }
            DirectBuildPlan plan = DirectBuildPlanner.Plan(building);

            Document doc = newProject();
            try
            {
                RevitDocument proj = new RevitDocument(app, doc);

                string msg = string.Empty;
                if (proj.EnsureDocumentParameters(ref msg) != CommandResult.Succeeded) { return "PKNail parameters: " + msg; }

                string familyMsg = string.Empty;
                if (proj.EnsureSurveyFamilies(out string _, ref familyMsg) != CommandResult.Succeeded) { return "shipped families: " + familyMsg; }

                string viewMsg = string.Empty;
                proj.EnsureDefault3DView(ref viewMsg);

                ImportReport report = new DirectBuildImporter().Import(proj, plan, () => true);

                if (!report.Committed) { return "not committed: " + OneLine(report); }
                if (report.HasFailures) { return "failures: " + string.Join(" | ", report.Failures); }
                if (report.WallsPlaced != plan.WallCount) { return "walls placed " + report.WallsPlaced + " of " + plan.WallCount; }
                if (report.OpeningsPlaced != plan.OpeningCount) { return "openings placed " + report.OpeningsPlaced + " of " + plan.OpeningCount; }

                int wallsInModel = new FilteredElementCollector(doc).OfClass(typeof(Wall)).GetElementCount();
                if (wallsInModel != plan.WallCount) { return "walls in the model " + wallsInModel + ", planned " + plan.WallCount; }

                return null;
            }
            finally
            {
                doc.Close(false);
            }
        }

        private static string OneLine(ImportReport report) =>
            report.ToString().Replace(Environment.NewLine, " | ");
    }
}

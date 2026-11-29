using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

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
    /// (<see cref="ImportAiModelCommand"/>) without its file picker and message boxes, then checks the
    /// model three ways:
    /// <list type="number">
    /// <item>every planned wall and opening was placed;</item>
    /// <item>each wall and opening sits where the plan says (<see cref="PlanGeometry"/>);</item>
    /// <item>the whole model state equals the recorded one in <c>Goldens/</c>, so a change in wall
    /// type, level, flip, family or size shows up even where the plan does not dictate it.</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// ricaun.RevitTest supplies the Revit <see cref="Application"/> as a test-method argument and does
    /// not expand NUnit's own parameter sources (TestCase / ValueSource), so there is one test per
    /// starting point and each loops over the sample files, reporting every file that fails.
    /// <para>Recorded model states are written only when <c>Goldens/.record</c> exists, which
    /// <c>scripts/run-revit-tests.ps1 -RecordGoldens</c> creates for the duration of one run.</para>
    /// </remarks>
    [TestFixture]
    public class DirectBuildInRevitTests
    {
        // Inside Revit the NUnit test directory is not the build output, so files that travel with the
        // tests are found next to this assembly.
        internal static string BaseDir => Path.GetDirectoryName(typeof(DirectBuildInRevitTests).Assembly.Location)!;

        // Recorded model states live in the source tree (they are reviewed and committed), not in the
        // build output.
        private static string GoldensDir([CallerFilePath] string thisFile = "") =>
            Path.Combine(Path.GetDirectoryName(thisFile)!, "Goldens");

        private static bool Recording => File.Exists(Path.Combine(GoldensDir(), ".record"));

        private static IReadOnlyList<string> SampleFiles()
        {
            string dir = Path.Combine(BaseDir, "Fixtures");
            if (!Directory.Exists(dir)) { return Array.Empty<string>(); }
            return Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// The tests must exercise the plugin that was just built with them, not the add-in copy Revit
        /// loaded at start-up from the deployed manifest, and not a copy left in memory by an earlier run.
        /// </summary>
        [Test]
        public void PluginUnderTestIsTheOneBuiltWithTheTests()
        {
            string loadedFrom = typeof(RevitDocument).Assembly.Location;
            string expected = Path.Combine(BaseDir, "PKNailForRevit.dll");
            TestContext.Out.WriteLine("PKNailForRevit loaded from: " + loadedFrom);
            Assert.That(Path.GetFullPath(loadedFrom), Is.EqualTo(Path.GetFullPath(expected)).IgnoreCase,
                "The tests are running against a different copy of the plugin than the one just built.");
            Assert.That(File.GetLastWriteTimeUtc(loadedFrom), Is.EqualTo(File.GetLastWriteTimeUtc(expected)));
        }

        [Test]
        public void SampleFilesAreFound()
        {
            Assert.That(SampleFiles().Count, Is.GreaterThan(0), "no sample files under " + BaseDir);
        }

        [Test]
        public void ImportsEverySample_DefaultImperial(Application app) =>
            ImportEverySample(app, "default-imperial", () => app.NewProjectDocument(Autodesk.Revit.DB.UnitSystem.Imperial));

        [Test]
        public void ImportsEverySample_DefaultMetric(Application app) =>
            ImportEverySample(app, "default-metric", () => app.NewProjectDocument(Autodesk.Revit.DB.UnitSystem.Metric));

        [Test]
        public void ImportsEverySample_PKNailImperialTemplate(Application app) =>
            ImportEverySample(app, "pknail-imperial-template", () => app.NewProjectDocument(TemplatePath("Imperial")));

        [Test]
        public void ImportsEverySample_PKNailMetricTemplate(Application app) =>
            ImportEverySample(app, "pknail-metric-template", () => app.NewProjectDocument(TemplatePath("Metric")));

        internal static string TemplatePath(string unitsFolder) =>
            Path.Combine(BaseDir, "RevitFiles", unitsFolder, "PKNailProForRevit.rte");

        private static void ImportEverySample(Application app, string startingPoint, Func<Document> newProject)
        {
            IReadOnlyList<string> files = SampleFiles();
            Assert.That(files.Count, Is.GreaterThan(0), "no sample files under " + BaseDir);

            string fixtures = Path.Combine(BaseDir, "Fixtures");
            var problems = new List<string>();
            int recorded = 0;
            foreach (string path in files)
            {
                string name = Path.GetRelativePath(fixtures, path).Replace(Path.DirectorySeparatorChar, '/');
                string golden = Path.Combine(GoldensDir(), startingPoint,
                    Path.ChangeExtension(name.Replace('/', '_'), ".modelstate.json"));
                try
                {
                    List<string> found = ImportOne(app, newProject, path, golden, ref recorded);
                    foreach (string p in found) { problems.Add(name + ": " + p); }
                }
                catch (Exception ex)
                {
                    problems.Add(name + ": " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            if (recorded > 0) { TestContext.Out.WriteLine(startingPoint + ": recorded " + recorded + " model states."); }

            Assert.That(problems, Is.Empty,
                startingPoint + ": " + problems.Count + " problem(s) across " + files.Count + " sample files:"
                + Environment.NewLine + string.Join(Environment.NewLine, problems));
        }

        // Returns what differed for this file; empty when it imported exactly as planned and recorded.
        private static List<string> ImportOne(Application app, Func<Document> newProject, string path, string goldenPath, ref int recorded)
        {
            var problems = new List<string>();

            DetectedBuilding building = AiModelReader.Load(path);
            if (!AiModelValidator.Validate(building, elementIssuesAreWarnings: true).IsValid)
            {
                problems.Add("file-level validation failed");
                return problems;
            }
            DirectBuildPlan plan = DirectBuildPlanner.Plan(building);

            Document doc = newProject();
            try
            {
                RevitDocument proj = new RevitDocument(app, doc);

                string msg = string.Empty;
                if (proj.EnsureDocumentParameters(ref msg) != CommandResult.Succeeded) { problems.Add("PKNail parameters: " + msg); return problems; }

                string familyMsg = string.Empty;
                if (proj.EnsureSurveyFamilies(out string _, ref familyMsg) != CommandResult.Succeeded) { problems.Add("shipped families: " + familyMsg); return problems; }

                string viewMsg = string.Empty;
                proj.EnsureDefault3DView(ref viewMsg);

                ImportReport report = new DirectBuildImporter().Import(proj, plan, () => true);

                // 1. Everything planned was placed.
                if (!report.Committed) { problems.Add("not committed: " + report.ToString().Replace(Environment.NewLine, " | ")); return problems; }
                if (report.HasFailures) { problems.Add("failures: " + string.Join(" | ", report.Failures)); }
                if (report.WallsPlaced != plan.WallCount) { problems.Add("walls placed " + report.WallsPlaced + " of " + plan.WallCount); }
                if (report.OpeningsPlaced != plan.OpeningCount) { problems.Add("openings placed " + report.OpeningsPlaced + " of " + plan.OpeningCount); }

                // 2. Everything sits where the plan says.
                problems.AddRange(PlanGeometry.Differences(doc, plan));

                // 3. The whole model state equals the recorded one.
                // Same sequence as the 1.0 "Export Model" test command: GetModelState runs inside the
                // plugin's own transaction group.
                string txMsg = string.Empty;
                proj.InitializeTransaction(ref txMsg);
                proj.SetTransactionName("Export Model State", ref txMsg);
                proj.StartTransaction(ref txMsg);
                proj.GetModelState(out ModelState state);
                proj.CommitTransaction(ref txMsg);

                if (Recording)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(goldenPath)!);
                    RevitModelStateFactory.ExportRevitModelState(state, goldenPath);
                    recorded++;
                }
                else if (!File.Exists(goldenPath))
                {
                    problems.Add("no recorded model state (" + Path.GetFileName(goldenPath) + "); record with run-revit-tests.ps1 -RecordGoldens");
                }
                else
                {
                    ModelState expected = RevitModelStateFactory.ImportRevitModelState(goldenPath);
                    if (!state.Compare(expected, out string diff))
                    {
                        problems.Add("model state differs from the recorded one: " + diff.Replace(Environment.NewLine, " | "));
                    }
                }

                return problems;
            }
            finally
            {
                doc.Close(false);
            }
        }
    }
}

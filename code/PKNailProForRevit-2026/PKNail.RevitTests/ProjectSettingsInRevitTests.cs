using System;
using System.Text.Json.Nodes;

using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;

using NUnit.Framework;

using PKNailForRevit;

namespace PKNail.RevitTests
{
    /// <summary>
    /// The plugin must use the project settings a project already carries (engine change EF-002).
    /// PKNAIL 1.0 projects and the PKNAIL templates keep them in the parameter "PKNail DocumentSettings";
    /// a project without it gets "PKNail Settings" from the shared parameter file.
    /// </summary>
    [TestFixture]
    public class ProjectSettingsInRevitTests
    {
        private const string TemplateParameter = "PKNail DocumentSettings";
        private const string FallbackParameter = "PKNail Settings";

        [Test]
        public void SettingsCarriedByTheProjectAreUsed_PKNailImperialTemplate(Application app) => SettingsCarriedByTheProjectAreUsed(app, "Imperial");

        [Test]
        public void SettingsCarriedByTheProjectAreUsed_PKNailMetricTemplate(Application app) => SettingsCarriedByTheProjectAreUsed(app, "Metric");

        // The templates' own rounding values equal the plugin defaults, so the project is given values
        // no default has, written the way a PKNAIL 1.0 project carries them.
        private static void SettingsCarriedByTheProjectAreUsed(Application app, string unitsFolder)
        {
            const double RoundingFeet = 1.0 / 12.0;        // 1 inch
            const double ToleranceFeet = 0.75 / 12.0;      // 3/4 inch

            Document doc = app.NewProjectDocument(DirectBuildInRevitTests.TemplatePath(unitsFolder));
            try
            {
                Parameter? carried = doc.ProjectInformation.LookupParameter(TemplateParameter);
                Assert.That(carried?.AsString(), Is.Not.Null.And.Not.Empty, "the PKNAIL template no longer carries " + TemplateParameter);

                JsonNode json = JsonNode.Parse(carried!.AsString())!;
                json["LocationRounding"] = RoundingFeet;
                json["MeasurementTolerance"] = ToleranceFeet;
                using (Transaction t = new Transaction(doc, "Project settings as a PKNAIL 1.0 project carries them"))
                {
                    t.Start();
                    carried.Set(json.ToJsonString());
                    t.Commit();
                }

                DocumentSettings settings = Read(app, doc);
                Assert.That(settings.LocationRounding.ValueRevitInternal, Is.EqualTo(RoundingFeet).Within(1e-9), "location rounding");
                Assert.That(settings.MeasurementTolerance.ValueRevitInternal, Is.EqualTo(ToleranceFeet).Within(1e-9), "tolerance");
            }
            finally { doc.Close(false); }
        }

        [Test]
        public void ProjectWithoutTemplateSettings_StoresAndReadsBack(Application app)
        {
            Document doc = app.NewProjectDocument(Autodesk.Revit.DB.UnitSystem.Imperial);
            try
            {
                DocumentSettings settings = Read(app, doc);
                Assert.That(doc.ProjectInformation.LookupParameter(TemplateParameter), Is.Null,
                    "the stock template is expected not to carry " + TemplateParameter);

                settings.LocationRounding = new Distance(1.0 / 12.0, Distance.Units.Imperial);   // 1 inch
                RevitDocument proj = new RevitDocument(app, doc);
                string msg = string.Empty;
                proj.InitializeTransaction(ref msg);
                proj.SetTransactionName("Modify Document Settings", ref msg);
                proj.StartTransaction(ref msg);
                proj.DocumentSettings = settings;
                Assert.That(proj.CommitTransaction(ref msg), Is.EqualTo(CommandResult.Succeeded), msg);

                Assert.That(doc.ProjectInformation.LookupParameter(FallbackParameter)?.AsString(), Is.Not.Null.And.Not.Empty);
                Assert.That(Read(app, doc).LocationRounding.ValueRevitInternal, Is.EqualTo(1.0 / 12.0).Within(1e-9));
            }
            finally { doc.Close(false); }
        }

        private static DocumentSettings Read(Application app, Document doc)
        {
            RevitDocument proj = new RevitDocument(app, doc);
            string msg = string.Empty;
            Assert.That(proj.EnsureDocumentParameters(ref msg), Is.EqualTo(CommandResult.Succeeded), msg);
            return proj.DocumentSettings;
        }
    }
}

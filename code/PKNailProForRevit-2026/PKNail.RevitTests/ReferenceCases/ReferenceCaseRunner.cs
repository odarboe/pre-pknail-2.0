using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

using PKNailForRevit;

namespace PKNail.RevitTests.ReferenceCases
{
    /// <summary>What a replay produced, for the test to judge and report.</summary>
    internal sealed class ReferenceCaseResult
    {
        public bool Matches;
        public string Difference = string.Empty;
        public string ActualStatePath = string.Empty;
        public List<string> Log = new List<string>();
    }

    /// <summary>
    /// Replays one PKNAIL 1.0 reference case inside Revit 2026: opens the case's start project, runs
    /// the steps of its original script against the plugin's engine and real dialogs, exports the
    /// model state and compares it with the result recorded on Revit 2017.
    /// </summary>
    /// <remarks>
    /// The case list, the scripts, the start projects and the reference results are read from
    /// <c>PKNailForRevit.TestRunner</c> exactly as delivered; nothing there is modified (the start
    /// project is upgraded to the running Revit version once, into a folder outside the repository,
    /// and each case works on its own temporary copy of that).
    /// <para>Each step repeats what the ribbon command does in <c>PKNailForRevitApp</c>
    /// (transaction, Prep, dialog, execute, commit or roll back). Left out, because they do not change
    /// the model: usage metering, auto-save and re-zooming the view.</para>
    /// <para>Steps that are not replayed yet throw <see cref="NotSupportedException"/>.</para>
    /// </remarks>
    internal sealed class ReferenceCaseRunner
    {
        private readonly UIApplication m_uiapp;
        private readonly Document m_doc;
        private readonly AutoResetEvent m_txnErrorSignal = new AutoResetEvent(false);
        private readonly ReferenceCaseResult m_result = new ReferenceCaseResult();

        // State the AutoIt scripts kept in globals (tests/globals.au3).
        private bool m_isSurveyFirstWallChecked;
        private bool m_isSurveyFirstWallLegacyOrientation;

        private ModelState? m_exported;

        private ReferenceCaseRunner(UIApplication uiapp, Document doc)
        {
            m_uiapp = uiapp;
            m_doc = doc;
        }

        private static string SolutionDir([CallerFilePath] string thisFile = "") =>
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

        public static ReferenceCaseResult Run(UIApplication uiapp, string caseName)
        {
            string solutionDir = SolutionDir();
            XElement def = XDocument.Load(Path.Combine(solutionDir, "PKNailForRevit.TestRunner", "FunctionalTests.xml"))
                .Descendants("Test").SingleOrDefault(t => (string?)t.Attribute("name") == caseName)
                ?? throw new ArgumentException("no reference case named " + caseName);
            string File(string element) =>
                Path.Combine(solutionDir, def.Element(element)!.Value.Trim().Replace('\\', Path.DirectorySeparatorChar));

            // Read the script first: a case with a step that cannot be replayed never touches Revit.
            IReadOnlyList<Au3Statement> script = Au3Script.Load(File("AutomationScriptFile"));

            string workDir = Path.Combine(Path.GetTempPath(), "pknail-reference-cases", caseName);
            if (Directory.Exists(workDir)) { Directory.Delete(workDir, true); }
            Directory.CreateDirectory(workDir);
            string project = Path.Combine(workDir, Path.GetFileName(File("RevitProjectFile")));

            var dialogs = new List<string>();
            EventHandler<DialogBoxShowingEventArgs> onDialog = (sender, e) =>
            {
                string text = e is TaskDialogShowingEventArgs td ? td.Message : string.Empty;
                dialogs.Add("Revit dialog dismissed: " + e.DialogId + " " + text.Replace(Environment.NewLine, " "));
                if (!e.OverrideResult((int)TaskDialogResult.Close)) { e.OverrideResult((int)TaskDialogResult.Ok); }
            };

            uiapp.DialogBoxShowing += onDialog;
            try
            {
                System.IO.File.Copy(UpgradedStartProject(uiapp, File("RevitProjectFile")), project);
                Document doc = uiapp.OpenAndActivateDocument(project).Document;

                // Only the case's own project stays open.
                foreach (Document other in uiapp.Application.Documents.Cast<Document>().ToList())
                {
                    if (!other.Equals(doc) && !other.IsLinked) { other.Close(false); }
                }

                var runner = new ReferenceCaseRunner(uiapp, doc);
                runner.m_result.Log.AddRange(dialogs);
                dialogs.Clear();

                runner.InitializeProject();
                runner.LogStartSettings();
                foreach (Au3Statement statement in script) { runner.Execute(statement); }
                runner.m_result.Log.AddRange(dialogs);

                if (runner.m_exported == null) { throw new ReplayException("the script never exported the model state"); }

                runner.m_result.ActualStatePath = Path.Combine(workDir, "PKNailModelState.actual.txt");
                RevitModelStateFactory.ExportRevitModelState(runner.m_exported, runner.m_result.ActualStatePath);

                ModelState reference = RevitModelStateFactory.ImportRevitModelState(File("ReferenceModelStateFile"));
                WithoutLineStyleBrackets(runner.m_exported);
                WithoutLineStyleBrackets(reference);
                runner.m_result.Matches = runner.m_exported.Compare(reference, out string diff);
                runner.m_result.Difference = diff ?? string.Empty;
                return runner.m_result;
            }
            finally
            {
                uiapp.DialogBoxShowing -= onDialog;
            }
        }

        /// <summary>
        /// The delivered start projects are in Revit 2017 format, and Revit upgrades such a file every
        /// time it opens it. Each one is therefore upgraded once, untouched by the plugin, and kept
        /// outside the repository; later runs start from that copy. The delivered file is never
        /// written to, and a changed delivered file (or another Revit version) gets a new copy.
        /// </summary>
        private static string UpgradedStartProject(UIApplication uiapp, string delivered)
        {
            FileInfo source = new FileInfo(delivered);
            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PKNail", "reference-case-projects", "revit-" + uiapp.Application.VersionNumber);
            string cached = Path.Combine(cacheDir,
                Path.GetFileNameWithoutExtension(source.Name) + "." + source.Length + "." + source.LastWriteTimeUtc.Ticks + ".rvt");
            if (System.IO.File.Exists(cached)) { return cached; }

            Directory.CreateDirectory(cacheDir);
            string scratch = Path.Combine(Path.GetTempPath(), "pknail-reference-cases", "upgrade-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            string copy = Path.Combine(scratch, source.Name);
            System.IO.File.Copy(delivered, copy);

            Document doc = uiapp.Application.OpenDocumentFile(copy);
            try { doc.SaveAs(cached, new SaveAsOptions { OverwriteExistingFile = true }); }
            finally { doc.Close(false); }
            return cached;
        }

        /// <summary>
        /// Known difference RD-001: Revit 2026 reports a built-in line style as "&lt;Thin Lines&gt;" where
        /// Revit 2017 reported "Thin Lines". Both sides are compared without the angle brackets; the
        /// reference result file itself stays as delivered.
        /// </summary>
        private static void WithoutLineStyleBrackets(ModelState state)
        {
            if (!(state is RevitModelState revitState) || revitState.DetailCurves == null) { return; }
            foreach (RevitDetailCurveModelState curve in revitState.DetailCurves)
            {
                string name = curve.LineStyleName;
                if (name != null && name.Length > 2 && name[0] == '<' && name[name.Length - 1] == '>')
                { curve.LineStyleName = name.Substring(1, name.Length - 2); }
            }
        }

        // What PKNailForRevitApp does when a document is opened.
        private void InitializeProject()
        {
            IProjectModel proj = NewProjectModel();
            string msg = string.Empty;
            if (proj.InitializeTransaction(ref msg) != CommandResult.Succeeded)
            { throw new ReplayException("could not initialise the project: " + msg); }
            proj.SetTransactionName("Initialize Document", ref msg);
            proj.StartTransaction(ref msg);
            if (proj.Initialize(ref msg) != CommandResult.Failed) { proj.CommitTransaction(ref msg); }
            else { proj.RollBackTransaction(ref msg); throw new ReplayException("project initialisation failed: " + msg); }
        }

        // Rounding and tolerance decide many results, so the values a case starts from are on record.
        private void LogStartSettings()
        {
            var stored = new List<string>();
            foreach (Parameter p in m_doc.ProjectInformation.Parameters)
            {
                if (p.Definition == null || !p.Definition.Name.StartsWith("PKNail", StringComparison.Ordinal)) { continue; }
                string value = p.StorageType == StorageType.String ? (p.AsString() ?? string.Empty) : p.AsValueString() ?? string.Empty;
                if (value.Length > 160) { value = value.Substring(0, 160) + "... (" + value.Length + " characters)"; }
                stored.Add(p.Definition.Name + "=" + (value.Length == 0 ? "(empty)" : value));
            }
            string raw = stored.Count == 0 ? "no PKNail parameters on Project Information" : string.Join("; ", stored);
            m_result.Log.Add("As opened, before the plugin adds anything: " + raw);

            // The ribbon commands add missing PKNAIL parameters before they run; reading the settings needs them.
            IProjectModel ensure = NewProjectModel();
            string ignored = string.Empty;
            ensure.EnsureDocumentParameters(ref ignored);
            DocumentSettings ds = NewProjectModel().DocumentSettings;
            m_result.Log.Add("Project settings at start (inches): location rounding " + Inches(ds.LocationRounding)
                + ", feature rounding " + Inches(ds.FeatureDimensionRounding)
                + ", wall width rounding " + Inches(ds.WallWidthRounding)
                + ", tolerance " + Inches(ds.MeasurementTolerance));
        }

        private static string Inches(Distance d) =>
            d.IsNoValue ? "none" : (d.ValueRevitInternal * 12.0).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

        private IProjectModel NewProjectModel()
        {
            IProjectModel proj = new RevitDocument(m_uiapp.Application, m_doc);
            proj.TransactionErrorSignal = m_txnErrorSignal;
            return proj;
        }

        private void Execute(Au3Statement s)
        {
            if (s.IsAssignment)
            {
                if (s.Name != "g_isSurveyFirstWallLegacyOrientation")
                { throw new NotSupportedException("line " + s.Line + ": variable $" + s.Name + " is not replayed yet"); }
                m_isSurveyFirstWallLegacyOrientation = string.Equals(s.Args[0], "True", StringComparison.OrdinalIgnoreCase);
                return;
            }

            switch (s.Name)
            {
                // Window placement, thin lines and the auto-save setting: no effect on the model.
                case "_InitRevitWindow":
                case "_KillRevit":
                    return;

                case "_SurveyWall":
                    Expect(s, 7);
                    SurveyWall(s, s.Args[0], s.Args[1], s.Args[2], s.Args[3], s.Args[4], s.Args[5], s.Args[6], "", "");
                    return;

                case "_SurveyWallWithLevelOffset":
                    Expect(s, 9);
                    SurveyWall(s, s.Args[0], s.Args[1], s.Args[2], s.Args[3], s.Args[4], s.Args[5], s.Args[6], s.Args[7], s.Args[8]);
                    return;

                case "_SurveyDoor":
                    Expect(s, 11);
                    SurveyHostedObject(s, FamilyCategory.Doors, "SurveyDoorDlg", s.Args, s.Args[9], s.Args[10]);
                    return;

                case "_SurveyWindow":
                    Expect(s, 10);
                    SurveyHostedObject(s, FamilyCategory.Windows, "SurveyWindowDlg", s.Args, null, s.Args[9]);
                    return;

                case "_ExportModel":
                    ExportModel();
                    return;

                default:
                    throw new NotSupportedException("line " + s.Line + ": " + s.Name + " is not replayed yet");
            }
        }

        private static void Expect(Au3Statement s, int argumentCount)
        {
            if (s.Args.Count != argumentCount)
            { throw new ReplayException("line " + s.Line + ": " + s.Name + " takes " + argumentCount + " arguments, found " + s.Args.Count); }
        }

        /// <summary>
        /// Runs one command the way <c>executeInTxn</c> in PKNailForRevitApp does. A command that
        /// fails or is cancelled is rolled back and the script goes on, as it did in PKNAIL 1.0; the
        /// final model state decides the case.
        /// </summary>
        private void Command(Au3Statement s, string transactionName, Func<IProjectModel, CommandResult> body)
        {
            IProjectModel proj = NewProjectModel();
            string ignored = string.Empty;
            proj.EnsureDocumentParameters(ref ignored);
            proj.EnsureDefault3DView(ref ignored);

            string msg = string.Empty;
            if (proj.InitializeTransaction(ref msg) != CommandResult.Succeeded)
            { m_result.Log.Add("line " + s.Line + " " + s + ": transaction not initialised: " + msg); return; }
            proj.SetTransactionName(transactionName, ref msg);
            if (proj.StartTransaction(ref msg) != CommandResult.Succeeded)
            { m_result.Log.Add("line " + s.Line + " " + s + ": transaction not started: " + msg); return; }

            try
            {
                CommandResult result = body(proj);
                if (result == CommandResult.Succeeded)
                {
                    if (proj.CommitTransaction(ref msg) != CommandResult.Succeeded)
                    { m_result.Log.Add("line " + s.Line + " " + s + ": commit failed: " + msg); }
                }
                else
                {
                    proj.RollBackTransaction(ref msg);
                    m_result.Log.Add("line " + s.Line + " " + s + ": command " + result + " and rolled back");
                }
            }
            catch (SoftException)
            {
                proj.RollBackTransaction(ref msg);
                m_result.Log.Add("line " + s.Line + " " + s + ": command refused (SoftException) and rolled back");
            }
            catch (HardException e)
            {
                proj.RollBackTransaction(ref msg);
                m_result.Log.Add("line " + s.Line + " " + s + ": command failed (" + e.Message + ") and rolled back");
            }
            catch
            {
                proj.RollBackTransaction(ref msg);
                throw;
            }
        }

        // tests/functions.au3 _SurveyWallWorker, on top of surveyWallCommand_Execute / _Finish.
        private void SurveyWall(Au3Statement s, string lengthFeet, string lengthInches, string cornerAngle,
                                string widthFeet, string widthInches, string heightFeet, string heightInches,
                                string levelOffsetFeet, string levelOffsetInches)
        {
            Command(s, "Wall", proj =>
            {
                string msg = string.Empty;
                CommandResult result = proj.SurveyWallPrep(SurveyDirection.FromModel, out CommandContext ctx, out WallSurveyParams ws, ref msg);
                if (result != CommandResult.Succeeded)
                {
                    if (msg.Length > 0) { m_result.Log.Add("line " + s.Line + ": " + msg); }
                    return result;
                }

                if (ws.IsFirstWall)
                {
                    if (m_isSurveyFirstWallChecked)
                    { throw new ReplayException("line " + s.Line + ": the Orient First Wall dialog came up after the script had stopped looking for it"); }

                    DialogResult first = DialogDriver.Show("FirstWallDlg", new object[] { ctx, ws }, dlg =>
                    {
                        if (m_isSurveyFirstWallLegacyOrientation) { DialogDriver.SetComboIndex(dlg, "PerspectiveCB", "1"); }
                        DialogDriver.ClickOK(dlg);   // the script pressed Enter
                    });
                    if (first != DialogResult.OK) { return CommandResult.Cancelled; }
                }
                m_isSurveyFirstWallChecked = true;

                if (!ws.IsSurveyRequired)
                { throw new ReplayException("line " + s.Line + ": the script fills in the Capture Wall dialog, but the command did not open it"); }

                DialogResult captured = DialogDriver.Show("SurveyWallDlg", new object[] { ctx, ws }, dlg =>
                {
                    // Length
                    if (lengthFeet == "Close") { DialogDriver.Check(dlg, "CloseCheck"); }
                    else { DialogDriver.SetDistance(dlg, "LengthDC", lengthFeet, lengthInches); }

                    // Corner angle
                    if (cornerAngle.Length > 0)
                    {
                        if (cornerAngle.StartsWith("Idx:", StringComparison.Ordinal))
                        { DialogDriver.SetComboIndex(dlg, "CornerAngleCB", cornerAngle.Substring(4)); }
                        else
                        {
                            System.Windows.Forms.Control angle = DialogDriver.Get(dlg, "CornerAngleCB");
                            DialogDriver.Focus(angle);
                            DialogDriver.SetText(angle, "");
                            DialogDriver.Send(angle, cornerAngle);
                        }
                    }

                    // Width
                    System.Windows.Forms.Control unknownWidth = DialogDriver.Get(dlg, "UnknownWidthCheck");
                    if (widthFeet == "Unknown")
                    {
                        DialogDriver.Focus(unknownWidth);
                        DialogDriver.Send(unknownWidth, "+");
                    }
                    else if (widthFeet.StartsWith("Idx:", StringComparison.Ordinal))
                    {
                        DialogDriver.Focus(unknownWidth);
                        DialogDriver.Send(unknownWidth, "-");
                        DialogDriver.SetComboIndex(dlg, "WidthCB", widthFeet.Substring(4));
                    }
                    else if (widthFeet.Length > 0 || widthInches.Length > 0)
                    {
                        DialogDriver.Focus(unknownWidth);
                        DialogDriver.Send(unknownWidth, "-");
                        DialogDriver.SetDistance(dlg, "WidthDC", widthFeet, widthInches);
                    }

                    // Height
                    if (heightFeet.StartsWith("Idx:", StringComparison.Ordinal))
                    { DialogDriver.SetComboIndex(dlg, "ConnectedLevelCB", heightFeet.Substring(4)); }
                    else
                    { DialogDriver.SetDistance(dlg, "HeightDC", heightFeet, heightInches); }

                    // Level offset
                    DialogDriver.SetDistance(dlg, "LevelOffsetDC", levelOffsetFeet, levelOffsetInches);

                    DialogDriver.ClickOK(dlg);
                });
                if (captured != DialogResult.OK) { return CommandResult.Cancelled; }

                result = proj.SurveyWall(ctx, ws, ref msg);
                if (result != CommandResult.Succeeded && msg.Length > 0) { m_result.Log.Add("line " + s.Line + ": " + msg); }
                return result;
            });
        }

        // tests/functions.au3 _SurveyDoor / _SurveyWindow (with _SurveyObjectCommon), on top of
        // surveyDoorCommand_Execute / surveyWindowCommand_Execute and surveyWallHostedObjectCommand_Finish.
        // args: location feet, inches, type index, width feet, inches, height feet, inches, sill feet, inches.
        private void SurveyHostedObject(Au3Statement s, string familyCategory, string dialogType, IReadOnlyList<string> a,
                                        string? lateralOrientationIdx, string facingOrientationIdx)
        {
            string transactionName = familyCategory == FamilyCategory.Doors ? "Door" : "Window";
            Command(s, transactionName, proj =>
            {
                string msg = string.Empty;
                CommandResult result = proj.SurveyWallHostedObjectPrep(SurveyDirection.FromModel, familyCategory,
                    out CommandContext ctx, out WallHostedObjectSurveyParams whos, ref msg);
                if (result != CommandResult.Succeeded)
                {
                    if (msg.Length > 0) { m_result.Log.Add("line " + s.Line + ": " + msg); }
                    return result;
                }

                DialogResult captured = DialogDriver.Show(dialogType, new object[] { ctx, whos }, dlg =>
                {
                    // Location
                    if (a[0] == "Center") { DialogDriver.Check(dlg, "CenterChkBx"); }
                    else { DialogDriver.SetDistance(dlg, "LocationDC", a[0], a[1]); }

                    // Family
                    DialogDriver.SetComboIndex(dlg, "TypeCB", a[2]);

                    // Width
                    DialogDriver.SetDistance(dlg, "WidthDC", a[3], a[4]);

                    // Height and sill height. "Typical" relies on the dialog's own default, as the
                    // original helper did; "Stacked" clicks the stack-windows box.
                    if (a[5] == "Typical") { }
                    else if (a[5] == "Stacked") { DialogDriver.Click(dlg, "StackWindowsChkBx"); }
                    else
                    {
                        DialogDriver.SetDistance(dlg, "HeightDC", a[5], a[6]);
                        DialogDriver.SetDistance(dlg, "SillHeightDC", a[7], a[8]);
                    }

                    if (lateralOrientationIdx != null) { DialogDriver.SetComboIndex(dlg, "LateralOrientationCB", lateralOrientationIdx); }
                    DialogDriver.SetComboIndex(dlg, "FacingOrientationCB", facingOrientationIdx);

                    DialogDriver.ClickOK(dlg);
                });
                if (captured != DialogResult.OK) { return CommandResult.Cancelled; }

                result = proj.SurveyWallHostedObject(ctx, whos, ref msg);
                if (result != CommandResult.Succeeded && msg.Length > 0) { m_result.Log.Add("line " + s.Line + ": " + msg); }
                return result;
            });
        }

        // PKNailForRevit.TestCore ExportModelStateCommand.
        private void ExportModel()
        {
            IProjectModel proj = NewProjectModel();
            string msg = string.Empty;
            proj.InitializeTransaction(ref msg);
            proj.SetTransactionName("Export Model State", ref msg);
            proj.StartTransaction(ref msg);
            proj.GetModelState(out ModelState state);
            proj.CommitTransaction(ref msg);
            m_exported = state;
        }
    }
}

using System;

using Autodesk.Revit.UI;

using NUnit.Framework;

using PKNail.RevitTests.ReferenceCases;

namespace PKNail.RevitTests
{
    /// <summary>
    /// PKNAIL 1.0 reference cases replayed inside Revit 2026 (see <see cref="ReferenceCaseRunner"/>).
    /// Each test is one case from <c>PKNailForRevit.TestRunner/FunctionalTests.xml</c>: its original
    /// script is run against the engine and the real dialogs, and the resulting model state must equal
    /// the result recorded on Revit 2017.
    /// </summary>
    /// <remarks>
    /// A reference result is never edited to make a case pass. When Revit 2026 gives a different model
    /// the test fails and prints the difference and the path of the exported model state, which is the
    /// evidence sent to PointKnown.
    /// <para>ricaun.RevitTest does not expand NUnit parameter sources, so each case is its own test
    /// method. A case appears here once every step of its script can be replayed.</para>
    /// </remarks>
    [TestFixture]
    public class ReferenceCasesInRevitTests
    {
        // Capture Wall only, starting from the empty imperial project.
        [Test] public void Case_0139_01(UIApplication uiapp) => Replay(uiapp, "0139_01");
        [Test] public void Case_0243_01(UIApplication uiapp) => Replay(uiapp, "0243_01");
        [Test] public void Case_0249_01(UIApplication uiapp) => Replay(uiapp, "0249_01");
        [Test] public void Case_0249_02(UIApplication uiapp) => Replay(uiapp, "0249_02");
        [Test] public void Case_0302_01(UIApplication uiapp) => Replay(uiapp, "0302_01");
        [Test] public void Case_0404_01(UIApplication uiapp) => Replay(uiapp, "0404_01");

        // Capture Wall only, starting from the case's own project.
        [Test] public void Case_0281_01(UIApplication uiapp) => Replay(uiapp, "0281_01");
        [Test] public void Case_0284_01(UIApplication uiapp) => Replay(uiapp, "0284_01");

        [Test] public void Case_0287_01(UIApplication uiapp) => Replay(uiapp, "0287_01");

        // Capture Wall, Capture Door and Capture Window.
        [Test] public void Case_0200_01(UIApplication uiapp) => Replay(uiapp, "0200_01");
        [Test] public void Case_0212_01(UIApplication uiapp) => Replay(uiapp, "0212_01");
        [Test] public void Case_0276_01(UIApplication uiapp) => Replay(uiapp, "0276_01");
        [Test] public void Case_0344_01(UIApplication uiapp) => Replay(uiapp, "0344_01");

        private static void Replay(UIApplication uiapp, string caseName)
        {
            ReferenceCaseResult result = ReferenceCaseRunner.Run(uiapp, caseName);

            foreach (string line in result.Log) { TestContext.Out.WriteLine(line); }
            TestContext.Out.WriteLine("Model state from Revit 2026: " + result.ActualStatePath);

            Assert.That(result.Matches, Is.True,
                "Case " + caseName + ": the model differs from the PKNAIL 1.0 reference result." + Environment.NewLine
                + result.Difference + Environment.NewLine
                + string.Join(Environment.NewLine, result.Log) + Environment.NewLine
                + "Model state from Revit 2026: " + result.ActualStatePath);
        }
    }
}

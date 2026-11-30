using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

using PKNailForRevit;

namespace PKNail.RevitTests.ReferenceCases
{
    /// <summary>A replay could not follow the original script (as opposed to a wrong model at the end).</summary>
    internal sealed class ReplayException : Exception
    {
        public ReplayException(string message, Exception? inner = null) : base(message, inner) { }
    }

    /// <summary>
    /// Opens a real PKNAIL dialog and operates its controls the way the PKNAIL 1.0 AutoIt helpers did
    /// (<c>tests/functions.au3</c>): text and keystrokes go to the control as window messages, so the
    /// dialog's own key filtering, change tracking, rounding and validation all run. Nothing is written
    /// into the dialog's result directly.
    /// </summary>
    /// <remarks>
    /// The dialogs are internal to the plugin and are created by reflection, so the plugin needs no
    /// test-only change. Controls are found by the same names the AutoIt scripts used.
    /// </remarks>
    internal static class DialogDriver
    {
        private const int WM_SETTEXT = 0x000C;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_CHAR = 0x0102;
        private const int BM_CLICK = 0x00F5;
        private const int CB_SETCURSEL = 0x014E;
        private const int VK_UP = 0x26;
        private const int VK_DOWN = 0x28;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        /// <summary>
        /// Shows the plugin dialog <paramref name="typeName"/> modally, runs <paramref name="script"/>
        /// against it once it is on screen, and returns how the dialog closed. The script must close
        /// the dialog (normally with <see cref="ClickOK"/>); if it does not, the dialog is cancelled
        /// and the replay fails.
        /// </summary>
        public static DialogResult Show(string typeName, object[] constructorArgs, Action<Form> script)
        {
            Type type = typeof(RevitDocument).Assembly.GetType("PKNailForRevit." + typeName, throwOnError: true)!;
            using (Form dlg = (Form)Activator.CreateInstance(
                type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, constructorArgs, null)!)
            {
                Exception? failure = null;
                dlg.Shown += (sender, e) =>
                {
                    try
                    {
                        dlg.Activate();
                        script(dlg);
                        if (dlg.DialogResult == DialogResult.None)
                        { failure = new ReplayException("the dialog was still open after the script's last step (OK not available?)"); }
                    }
                    catch (Exception ex) { failure = ex; }
                    finally
                    {
                        if (dlg.DialogResult == DialogResult.None) { dlg.DialogResult = DialogResult.Cancel; }
                    }
                };

                DialogResult result = dlg.ShowDialog();
                if (failure != null) { throw new ReplayException(typeName + ": " + failure.Message, failure); }
                return result;
            }
        }

        /// <summary>The control the AutoIt scripts addressed as <c>[NAME:name]</c>, or null.</summary>
        public static Control? Find(Form dlg, string name)
        {
            Control[] found = dlg.Controls.Find(name, searchAllChildren: true);
            return found.Length > 0 ? found[0] : null;
        }

        public static Control Get(Form dlg, string name) =>
            Find(dlg, name) ?? throw new ReplayException("no control named " + name);

        /// <summary>AutoIt ControlFocus: moving on from a control runs its validation (rounding).</summary>
        public static void Focus(Control ctl)
        {
            ctl.Select();
        }

        /// <summary>AutoIt ControlSetText.</summary>
        public static void SetText(Control ctl, string text)
        {
            SendMessage(ctl.Handle, WM_SETTEXT, IntPtr.Zero, text);
        }

        /// <summary>AutoIt ControlSend with plain characters: each one arrives as a key press.</summary>
        public static void Send(Control ctl, string text)
        {
            foreach (char c in text) { SendMessage(ctl.Handle, WM_CHAR, (IntPtr)c, IntPtr.Zero); }
        }

        /// <summary>
        /// AutoIt <c>_SetCBSelIndex</c>: reset the list to its first entry without telling the dialog,
        /// then arrow down to the entry, so the dialog reacts as it does to a user choosing it.
        /// An empty index leaves the list alone.
        /// </summary>
        public static void SetComboIndex(Form dlg, string name, string index)
        {
            if (index.Length == 0) { return; }
            Control combo = Get(dlg, name);
            Focus(combo);
            SendMessage(combo.Handle, CB_SETCURSEL, IntPtr.Zero, IntPtr.Zero);
            if (index == "0")
            {
                Key(combo, VK_DOWN);
                Key(combo, VK_UP);
            }
            else
            {
                int count = int.Parse(index);
                for (int i = 0; i < count; i++) { Key(combo, VK_DOWN); }
            }
        }

        /// <summary>AutoIt ControlCommand "Check".</summary>
        public static void Check(Form dlg, string name)
        {
            CheckBox box = (CheckBox)Get(dlg, name);
            Focus(box);
            if (!box.Checked) { SendMessage(box.Handle, BM_CLICK, IntPtr.Zero, IntPtr.Zero); }
        }

        /// <summary>AutoIt ControlClick on a check box: toggles it, if it is enabled.</summary>
        public static void Click(Form dlg, string name)
        {
            Control box = Get(dlg, name);
            if (box.Enabled) { SendMessage(box.Handle, BM_CLICK, IntPtr.Zero, IntPtr.Zero); }
        }

        /// <summary>
        /// AutoIt <c>_SetDC</c>: type a distance into a PKNAIL distance control. In imperial display
        /// the control has a feet box and an inches box; in metric display it has one box and the
        /// "feet" value is typed into it. Empty values leave the control untouched (and "clean").
        /// </summary>
        public static void SetDistance(Form dlg, string distanceControlName, string feet, string inches)
        {
            Control? feetTB = Find(dlg, distanceControlName + ":FeetTB");
            if (feetTB == null || !feetTB.Visible)
            {
                if (feet.Length > 0)
                {
                    Control metricTB = Get(dlg, distanceControlName + ":MetricTB");
                    Focus(metricTB);
                    Send(metricTB, feet);
                }
                return;
            }

            Control inchesTB = Get(dlg, distanceControlName + ":InchesTB");
            Focus(feetTB);
            if (feet.Length > 0 || inches.Length > 0)
            {
                Focus(feetTB);
                SetText(feetTB, "");
                Focus(inchesTB);
                SetText(inchesTB, "");
            }
            if (feet.Length > 0)
            {
                Focus(feetTB);
                Send(feetTB, feet);
            }
            if (inches.Length > 0)
            {
                Focus(inchesTB);
                Send(inchesTB, inches);
            }
        }

        /// <summary>
        /// AutoIt ControlClick on the OK button, or Enter in a dialog whose default button is OK. The
        /// control being edited is validated first, exactly as when a user clicks OK; if validation
        /// refuses, or OK is disabled, the dialog stays open and the replay fails.
        /// </summary>
        public static void ClickOK(Form dlg)
        {
            Button ok = (Button)Get(dlg, "OKBtn");
            if (!ok.Enabled) { throw new ReplayException("the OK button is disabled"); }
            ok.PerformClick();
        }

        private static void Key(Control ctl, int virtualKey)
        {
            SendMessage(ctl.Handle, WM_KEYDOWN, (IntPtr)virtualKey, IntPtr.Zero);
            SendMessage(ctl.Handle, WM_KEYUP, (IntPtr)virtualKey, IntPtr.Zero);
        }
    }
}

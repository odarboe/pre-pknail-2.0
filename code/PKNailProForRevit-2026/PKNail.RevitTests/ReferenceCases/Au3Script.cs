using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace PKNail.RevitTests.ReferenceCases
{
    /// <summary>One statement of a PKNAIL 1.0 reference-case script.</summary>
    internal sealed class Au3Statement
    {
        public Au3Statement(int line, string name, IReadOnlyList<string> args, bool isAssignment)
        {
            Line = line; Name = name; Args = args; IsAssignment = isAssignment;
        }

        /// <summary>Line number in the script file (1-based).</summary>
        public int Line { get; }

        /// <summary>Function name (<c>_SurveyWall</c>) or, for an assignment, the variable name.</summary>
        public string Name { get; }

        /// <summary>Call arguments, or the single assigned value. String quotes are removed.</summary>
        public IReadOnlyList<string> Args { get; }

        public bool IsAssignment { get; }

        public override string ToString() =>
            IsAssignment ? "$" + Name + " = " + Args[0] : Name + "(" + string.Join(", ", Args) + ")";
    }

    /// <summary>
    /// Reads a PKNAIL 1.0 reference-case script (AutoIt, <c>PKNailForRevit.TestRunner/tests/*.au3</c>) as
    /// it was delivered, so a replay inside Revit 2026 follows the original steps and not a hand-made
    /// copy of them.
    /// </summary>
    /// <remarks>
    /// Only the plain form the case files use is understood: one helper call per line with literal
    /// arguments, and <c>$variable = True|False</c>. Any other line makes the whole script unreadable
    /// (<see cref="NotSupportedException"/>): a line that is skipped would silently change the case.
    /// </remarks>
    internal static class Au3Script
    {
        private static readonly Regex Assignment = new Regex(@"^\$(\w+)\s*=\s*(True|False)$", RegexOptions.IgnoreCase);
        private static readonly Regex Call = new Regex(@"^(_\w+)\s*\((.*)\)$");
        private static readonly Regex Argument = new Regex(@"\G\s*(?:""([^""]*)""|(-?\d+(?:\.\d+)?)|(True|False))\s*(?:,|$)", RegexOptions.IgnoreCase);

        public static IReadOnlyList<Au3Statement> Load(string path)
        {
            var statements = new List<Au3Statement>();
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == ';' || line.StartsWith("#include", StringComparison.OrdinalIgnoreCase))
                { continue; }

                Match m = Assignment.Match(line);
                if (m.Success)
                {
                    statements.Add(new Au3Statement(i + 1, m.Groups[1].Value, new[] { m.Groups[2].Value }, true));
                    continue;
                }

                m = Call.Match(line);
                if (m.Success)
                {
                    statements.Add(new Au3Statement(i + 1, m.Groups[1].Value, ParseArguments(m.Groups[2].Value, path, i + 1), false));
                    continue;
                }

                throw new NotSupportedException(
                    Path.GetFileName(path) + " line " + (i + 1) + ": this kind of statement is not replayed yet: " + line);
            }
            return statements;
        }

        private static IReadOnlyList<string> ParseArguments(string text, string path, int line)
        {
            var args = new List<string>();
            if (text.Trim().Length == 0) { return args; }

            int pos = 0;
            while (pos < text.Length)
            {
                Match m = Argument.Match(text, pos);
                if (!m.Success)
                {
                    throw new NotSupportedException(
                        Path.GetFileName(path) + " line " + line + ": argument is not a literal: " + text.Substring(pos));
                }
                args.Add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value);
                pos = m.Index + m.Length;
            }
            return args;
        }
    }
}

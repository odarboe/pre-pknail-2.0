using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using NUnit.Framework;

namespace PKNail.AiImport.Tests;

/// <summary>
/// Every family and template the plugin ships must already be saved in the Revit version the plugin
/// targets. A file saved by an older Revit is upgraded each time it is loaded, which shows the
/// "Your model is being upgraded" progress window once per family during an AI import.
/// </summary>
[TestFixture]
public class ShippedRevitFilesTests
{
    private const int TargetRevitYear = 2026;

    private static string RevitFilesDir([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "PKNailForRevit", "RevitFiles"));

    private static IEnumerable<string> ShippedFiles()
    {
        string dir = RevitFilesDir();
        if (!Directory.Exists(dir))
            return Array.Empty<string>();
        return Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
            .Where(p => p.EndsWith(".rfa", StringComparison.OrdinalIgnoreCase)
                     || p.EndsWith(".rte", StringComparison.OrdinalIgnoreCase))
            .Select(p => Path.GetRelativePath(dir, p))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
    }

    [Test]
    public void ShippedFilesFolderIsFound()
    {
        Assert.That(ShippedFiles().Count(), Is.GreaterThan(0),
            $"No .rfa/.rte files found under {RevitFilesDir()}");
    }

    [TestCaseSource(nameof(ShippedFiles))]
    public void FileIsSavedInTargetRevitFormat(string relativePath)
    {
        int? year = SavedFormatYear(Path.Combine(RevitFilesDir(), relativePath));

        Assert.That(year, Is.Not.Null,
            $"{relativePath}: no 'Format:' entry in the file's BasicFileInfo. Files saved before Revit 2019 " +
            $"have none, so this file needs opening and saving in Revit {TargetRevitYear}.");
        Assert.That(year, Is.EqualTo(TargetRevitYear),
            $"{relativePath} is saved in Revit {year} format; open and save it in Revit {TargetRevitYear}.");
    }

    /// <summary>
    /// Reads the "Format: yyyy" entry Revit (2019 and later) writes, as UTF-16 text, into the file's
    /// BasicFileInfo stream. Returns null when the entry is absent.
    /// </summary>
    internal static int? SavedFormatYear(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        byte[] marker = Encoding.Unicode.GetBytes("Format: ");
        for (int i = 0; i <= bytes.Length - marker.Length - 8; i++)
        {
            int j = 0;
            while (j < marker.Length && bytes[i + j] == marker[j]) j++;
            if (j < marker.Length) continue;

            string digits = Encoding.Unicode.GetString(bytes, i + marker.Length, 8);
            if (digits.All(char.IsDigit) && int.TryParse(digits, out int year))
                return year;
        }
        return null;
    }
}

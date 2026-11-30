using System.Diagnostics;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Writes "TIMING &lt;test&gt; &lt;step&gt; &lt;ms&gt;" lines; tools/run-tests.ps1 compares them with tests/budgets.json.</summary>
public static class Timing
{
    public static T Measure<T>(string test, string step, Func<T> work)
    {
        var sw = Stopwatch.StartNew();
        var result = work();
        sw.Stop();
        var line = $"TIMING {test} {step} {sw.ElapsedMilliseconds}";
        TestContext.Out.WriteLine(line);
        // ricaun.RevitTest does not forward test output to the .trx, so the runner also reads this file.
        try { File.AppendAllText(FilePath, line + Environment.NewLine); } catch { /* timing is best effort */ }
        return result;
    }

    /// <summary>%LocalAppData%\DocumentLink\TestTimings\R&lt;ver&gt;.txt — emptied by tools/run-tests.ps1 before each L2 run.</summary>
    public static string FilePath
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DocumentLink", "TestTimings");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, $"R{Infrastructure.AddinInfo.RevitVersion}.txt");
        }
    }
}

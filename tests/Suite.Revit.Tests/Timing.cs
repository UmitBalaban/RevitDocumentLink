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
        TestContext.Out.WriteLine($"TIMING {test} {step} {sw.ElapsedMilliseconds}");
        return result;
    }
}

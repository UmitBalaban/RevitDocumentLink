using System.Text.RegularExpressions;

namespace DocumentLink.Core.Naming;

/// <summary>Numbers for new sheets: the last digit run of the source number counts up, keeping its width ("A-099" → "A-100").</summary>
public static class SheetNumbers
{
    private static readonly Regex LastDigits = new(@"(\d+)(?!.*\d)", RegexOptions.Compiled);

    /// <summary>The next <paramref name="count"/> free numbers after <paramref name="source"/>; adds them to <paramref name="taken"/>.</summary>
    public static List<string> Next(string source, int count, ISet<string> taken)
    {
        var result = new List<string>();
        var m = LastDigits.Match(source);
        string prefix, suffix;
        int width;
        long n;
        if (m.Success)
        {
            prefix = source.Substring(0, m.Index);
            suffix = source.Substring(m.Index + m.Length);
            width = m.Length;
            n = long.Parse(m.Value);
        }
        else
        {
            prefix = source.Length > 0 ? source + "-" : "";
            suffix = "";
            width = 1;
            n = 0;
        }
        while (result.Count < count)
        {
            var candidate = prefix + (++n).ToString().PadLeft(width, '0') + suffix;
            if (taken.Add(candidate)) result.Add(candidate);
        }
        return result;
    }
}

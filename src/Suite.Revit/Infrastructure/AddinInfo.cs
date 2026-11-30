namespace DocumentLink.Infrastructure;

/// <summary>Version facts shown in window titles, tooltips and the log. All suite assemblies share one &lt;Version&gt;.</summary>
public static class AddinInfo
{
    public const string ProductName = "DocumentLink";

    /// <summary>Add-in version (from &lt;Version&gt; in src/Directory.Build.props), e.g. "0.7.0".</summary>
    public static string Version { get; } = typeof(AddinInfo).Assembly.GetName().Version?.ToString(3) ?? "?";

    /// <summary>Revit version this build targets, e.g. "2025".</summary>
    public const string RevitVersion =
#if REVIT2023
        "2023";
#elif REVIT2024
        "2024";
#elif REVIT2025
        "2025";
#else
        "2026";
#endif
}

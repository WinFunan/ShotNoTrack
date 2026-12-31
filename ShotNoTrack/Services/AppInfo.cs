// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Reflection;

namespace ShotNoTrack.Services;

public static class AppInfo
{
    private const string VersionMetadataKey = "ShotNoTrackDisplayVersion";

    public const string DisplayName = "Shot No Track";
    public const string DefaultVersion = "0.1.0";

    /// <summary>
    /// Version shown in the app UI. CI may override it at build time via
    /// -p:ShotNoTrackDisplayVersion=... without changing repository files.
    /// </summary>
    public static string Version { get; } = ResolveVersion();

    public const string RepositoryUrl = "https://github.com/WinFunan/ShotNoTrack";
    public const string PrivacyPolicyUrlZh = "https://winfunan.github.io/ShotNoTrack/privacy.html";
    public const string PrivacyPolicyUrlEn = "https://winfunan.github.io/ShotNoTrack/privacy.en.html";

    private static string ResolveVersion()
    {
        foreach (var attribute in typeof(AppInfo).Assembly.GetCustomAttributes(
                     typeof(AssemblyMetadataAttribute),
                     inherit: false))
        {
            if (attribute is AssemblyMetadataAttribute metadata &&
                string.Equals(metadata.Key, VersionMetadataKey, StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(metadata.Value))
            {
                return metadata.Value.Trim();
            }
        }

        return DefaultVersion;
    }
}

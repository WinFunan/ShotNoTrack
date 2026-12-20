// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Services;

/// <summary>
/// Raw bytes read from a user-selected file. The caller owns <see cref="Data"/>
/// and must zero it after use. Display names/paths are intentionally not kept.
/// </summary>
public sealed record PickedImportFile(byte[]? Data, bool TooLarge);

public interface IFileImportLauncher
{
    bool IsSupported { get; }

    /// <summary>
    /// Opens the platform file picker and reads at most <paramref name="maxBytes"/>.
    /// Returns null when cancelled, or TooLarge when the selected file exceeds
    /// the limit; selected bytes stay in memory and are never copied to a temp file.
    /// </summary>
    Task<PickedImportFile?> PickFileAsync(int maxBytes);
}

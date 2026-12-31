// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
namespace ShotNoTrack.Services;

public sealed record AudioCaptureOptions(
    int BaseCount,
    int SlotsPerBase,
    int SlotBodySize,
    int InitialBaseIndex,
    int InitialSlotIndex,
    int MaxSlots,
    bool HideTargetSelectors = false);

public sealed record AudioCaptureResult(
    byte[] Data,
    int BaseIndex,
    int SlotIndex,
    int MaxSlots);

public interface IAudioCaptureLauncher
{
    bool IsSupported { get; }

    /// <summary>
    /// Opens the platform audio recorder and returns the recorded audio bytes
    /// in memory together with the base/slot target and slot budget selected
    /// by the caller. Implementations must overwrite and delete any plaintext
    /// temporary recording before returning the result. The caller is
    /// responsible for encrypting/sharding and zeroing the buffer.
    /// </summary>
    Task<AudioCaptureResult?> CaptureAsync(AudioCaptureOptions options);
}

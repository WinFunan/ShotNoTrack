// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
namespace ShotNoTrack.Core;

/// <summary>
/// Vault-wide Argon2id parameters used when a Base password derives its KEK.
/// Standard preserves the original defaults. Hardened raises memory and passes
/// for new vaults; it is creation-only and noticeably slower on unlock.
/// </summary>
public sealed record Argon2Parameters(int MemoryKib, int Iterations, int Parallelism)
{
    /// <summary>Original default: 32 MiB, 3 iterations, 4 lanes.</summary>
    public static Argon2Parameters Standard { get; } = new(
        VaultLayout.DefaultArgonMemoryKib,
        VaultLayout.DefaultArgonIterations,
        VaultLayout.DefaultArgonParallelism);

    /// <summary>Hardened option: 64 MiB, 4 iterations, 4 lanes.</summary>
    public static Argon2Parameters Hardened { get; } = new(
        64 * 1024,
        4,
        4);

    public bool IsStandard => this == Standard;

    public void Validate()
    {
        if (MemoryKib < VaultLayout.MinArgonMemoryKib ||
            MemoryKib > VaultLayout.MaxArgonMemoryKib)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MemoryKib),
                $"Argon2 memory must be between {VaultLayout.MinArgonMemoryKib} and {VaultLayout.MaxArgonMemoryKib} KiB.");
        }

        if (Iterations < VaultLayout.MinArgonIterations ||
            Iterations > VaultLayout.MaxArgonIterations)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Iterations),
                $"Argon2 iterations must be between {VaultLayout.MinArgonIterations} and {VaultLayout.MaxArgonIterations}.");
        }

        if (Parallelism < VaultLayout.MinArgonParallelism ||
            Parallelism > VaultLayout.MaxArgonParallelism)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Parallelism),
                $"Argon2 parallelism must be between {VaultLayout.MinArgonParallelism} and {VaultLayout.MaxArgonParallelism}.");
        }
    }
}

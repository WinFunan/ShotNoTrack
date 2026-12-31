// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using ShotNoTrack.Core;

namespace ShotNoTrack.Services;

/// <summary>
/// Ownership hand-off for an unlocked base while its operations screen is active.
/// Disposing this object locks the session and closes the vault file.
/// </summary>
public sealed class BaseOperationsContext : IDisposable
{
    private bool _disposed;

    public BaseOperationsContext(
        Vault vault,
        VaultSession session,
        string? simpleModeDisplayName = null,
        string? simpleModeSubtitle = null)
    {
        Vault = vault;
        Session = session;
        SimpleModeDisplayName = simpleModeDisplayName;
        SimpleModeSubtitle = simpleModeSubtitle;
    }

    public Vault Vault { get; }

    public VaultSession Session { get; }

    public int BaseIndex => Session.BaseIndex;

    public string? SimpleModeDisplayName { get; }

    public string? SimpleModeSubtitle { get; }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Session.Dispose();
        Vault.Dispose();
    }
}

public interface IBaseOperationsLauncher
{
    bool IsSupported { get; }

    /// <summary>
    /// Transfers ownership of the unlocked vault/session to the platform's
    /// child Activity. The implementation must dispose the context if launch fails.
    /// </summary>
    void Open(BaseOperationsContext context);
}

public static class BaseOperationsEvents
{
    public static event Action? Closed;

    public static void RaiseClosed() => Closed?.Invoke();
}

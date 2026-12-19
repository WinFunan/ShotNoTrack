// SPDX-License-Identifier: GPL-3.0-or-later
using Xunit;

// Core tests touch process-wide test hooks (Vault.FaultHook) and the in-memory
// VaultHeaderSession cache/clock, so run test classes sequentially.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

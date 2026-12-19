// SPDX-License-Identifier: LGPL-3.0-or-later
// LGPL/GPLv3 additional permission for Google Play distribution: see GPL-ADDITIONAL-PERMISSIONS.md.
using Xunit;

// Core tests touch process-wide test hooks (Vault.FaultHook) and the in-memory
// VaultHeaderSession cache/clock, so run test classes sequentially.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

using System.Text;
using ShotNoTrack.Core;

namespace ShotNoTrack.Core.Tests;

public sealed class VaultTests : IDisposable
{
    private readonly string _path = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(),
        $"shotnotrack-{Guid.NewGuid():N}.vault");

    [Fact]
    public void SaveAndRead_RoundTrips()
    {
        using (var vault = Vault.Create(_path, "correct horse", activatedBaseIndex: 0))
        {
            var payload = Encoding.UTF8.GetBytes("hello from shot no track");
            vault.SaveSlot(0, 3, payload, SlotMediaType.Text);
            vault.SaveSlot(0, 7, Encoding.UTF8.GetBytes("second payload"), SlotMediaType.Text);
        }

        using (var vault = Vault.Open(_path))
        using (var session = vault.UnlockBase(0, "correct horse"))
        {
            var slots = session.ScanSlots();
            Assert.Equal(2, slots.Count);
            Assert.Contains(slots, s => s.Index == 3 && s.Type == SlotMediaType.Text);
            Assert.Contains(slots, s => s.Index == 7 && s.Type == SlotMediaType.Text);

            var read = session.ReadSlot(3);
            Assert.Equal("hello from shot no track", Encoding.UTF8.GetString(read));
        }
    }

    [Fact]
    public void WrongPassword_Fails()
    {
        using var vault = Vault.Create(_path, "correct horse", activatedBaseIndex: 0);
        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(0, "wrong horse"));
    }

    [Fact]
    public void UnactivatedBase_CannotBeUnlocked()
    {
        using var vault = Vault.Create(_path, "correct horse", activatedBaseIndex: 0);
        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "correct horse"));
        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "anything else"));
    }

    [Fact]
    public void SaveToUnactivatedBase_IsSilentlyLost()
    {
        using var vault = Vault.Create(_path, "correct horse", activatedBaseIndex: 0);
        vault.SaveSlot(1, 0, Encoding.UTF8.GetBytes("this should be lost"), SlotMediaType.Text);

        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "correct horse"));
        Assert.Throws<InvalidPasswordException>(() => vault.UnlockBase(1, "anything else"));
    }

    [Fact]
    public void ActivateBase_ReKeysAndWipesSlots()
    {
        using var vault = Vault.Create(_path, "correct horse", activatedBaseIndex: 0);
        vault.SaveSlot(1, 2, Encoding.UTF8.GetBytes("old content"), SlotMediaType.Text);

        vault.ActivateBase(1, "new password");

        using var session = vault.UnlockBase(1, "new password");
        Assert.Empty(session.ScanSlots());
    }

    [Fact]
    public void UnusedBase_ScansEmpty()
    {
        using var vault = Vault.Create(_path, "correct horse", activatedBaseIndex: 0);
        using var session = vault.UnlockBase(0, "correct horse");
        Assert.Empty(session.ScanSlots());
    }

    public void Dispose()
    {
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }
}

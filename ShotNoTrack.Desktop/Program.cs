// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using GitHub.secile.Avi;
using ShotNoTrack.Core;
using ShotNoTrack.Services;

namespace ShotNoTrack.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--self-test-cng", StringComparer.Ordinal))
        {
            return RunCngSelfTest();
        }

        if (args.Contains("--self-test-camera", StringComparer.Ordinal))
        {
            return RunCameraSelfTest();
        }

        using var singleInstance = SingleInstanceGuard.TryAcquire();
        if (singleInstance is null)
        {
            ShowAlreadyRunningMessage();
            return 1;
        }

        PlatformServices.IsDesktopPlatform = true;
        PlatformServices.PlatformDisplayName = "Windows";

        using var runtime = new DesktopRuntime();
        runtime.RegisterServices();
        App.DesktopMainWindowFactory = runtime.CreateMainWindow;

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            runtime.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static void ShowAlreadyRunningMessage()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var loc = Localization.Current;
                MessageBoxW(
                    IntPtr.Zero,
                    loc.DesktopAlreadyRunningBody,
                    loc.DesktopAlreadyRunningTitle,
                    MbOk | MbIconInformation | MbSetForeground);
            }
        }
        catch
        {
            // Nothing else can safely be shown before Avalonia is initialized.
        }
    }

    private const uint MbOk = 0x00000000;
    private const uint MbIconInformation = 0x00000040;
    private const uint MbSetForeground = 0x00010000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    /// <summary>
    /// Non-GUI CNG integration self-test used by Windows Desktop CI. It uses
    /// an isolated key name and a temporary .sntw vault so it never touches the
    /// user's vault or CNG key. Exit code 0 means wrap/unwrap/inline-slot
    /// tamper rejection/cleanup all succeeded; 2 means no CNG provider is
    /// available on this machine.
    /// </summary>
    private static int RunCngSelfTest()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var keyName = "ShotNoTrack_SelfTest_" + suffix;
        var vaultPath = Path.Combine(Path.GetTempPath(), "snt-cng-selftest-" + suffix + ".sntw");
        var protector = new WindowsCngHeaderKeyProtector(
            keyName,
            windowHandleProvider: null,
            requireUserPresence: false,
            allowSoftwareFallback: true);
        Vault? vault = null;
        byte[]? headerKey = null;
        byte[]? slot = null;
        byte[]? slotFromVault = null;
        byte[]? unwrapped = null;
        byte[]? badSlot = null;
        try
        {
            if (!protector.IsAvailable)
            {
                Console.Error.WriteLine("CNG self-test skipped: no usable CNG key storage provider.");
                return 2;
            }

            var config = new VaultConfig(1, 1, VaultLayout.MinSlotBodySize);
            vault = Vault.Create(
                vaultPath,
                "cng-self-test-password",
                0,
                config,
                VaultEnvelopeProfile.Windows);
            protector.SetActiveVaultPath(vaultPath);

            if (vault.EnvelopeProfile != VaultEnvelopeProfile.Windows ||
                vault.KeystoreWrapSize != VaultLayout.WindowsEnvelopeCngWrapSize ||
                protector.HasKeystoreKey)
            {
                Console.Error.WriteLine("CNG self-test failed: .sntw profile or clean slot state is invalid.");
                return 3;
            }

            headerKey = RandomNumberGenerator.GetBytes(VaultLayout.HeaderKeySize);
            slot = protector.WrapHeaderKeyAsync(headerKey).GetAwaiter().GetResult();
            if (slot.Length != VaultLayout.WindowsEnvelopeCngWrapSize)
            {
                Console.Error.WriteLine($"CNG self-test failed: unexpected wrap slot length {slot.Length}.");
                return 4;
            }

            vault.SetKeystoreWrap(slot);
            slotFromVault = vault.ReadKeystoreWrap();
            protector.SetActiveKeystoreSlot(slotFromVault);
            if (!protector.HasKeystoreKey ||
                slotFromVault is null ||
                slotFromVault.Length != VaultLayout.WindowsEnvelopeCngWrapSize)
            {
                Console.Error.WriteLine("CNG self-test failed: persisted key or inline wrap slot missing.");
                return 5;
            }

            Console.WriteLine($"CNG self-test provider: {protector.ActiveProviderName ?? "unknown"}");
            unwrapped = protector.UnwrapHeaderKeyAsync(slotFromVault).GetAwaiter().GetResult();
            if (unwrapped is null ||
                !CryptographicOperations.FixedTimeEquals(headerKey, unwrapped))
            {
                Console.Error.WriteLine("CNG self-test failed: unwrapped header key did not match.");
                return 6;
            }

            badSlot = (byte[])slotFromVault.Clone();
            badSlot[VaultLayout.WindowsCngWrapTokenOffset] ^= 0x01;
            if (protector.UnwrapHeaderKeyAsync(badSlot).GetAwaiter().GetResult() is not null)
            {
                Console.Error.WriteLine("CNG self-test failed: mismatched token was accepted.");
                return 7;
            }

            badSlot = (byte[])slotFromVault.Clone();
            badSlot[VaultLayout.WindowsCngWrapCiphertextOffset + VaultLayout.WindowsCngWrapCiphertextSize - 1] ^= 0x01;
            if (protector.UnwrapHeaderKeyAsync(badSlot).GetAwaiter().GetResult() is not null)
            {
                Console.Error.WriteLine("CNG self-test failed: tampered wrap ciphertext was accepted.");
                return 8;
            }

            badSlot = (byte[])slotFromVault.Clone();
            badSlot[VaultLayout.WindowsCngWrapProviderOffset] ^= 0x01;
            if (protector.UnwrapHeaderKeyAsync(badSlot).GetAwaiter().GetResult() is not null)
            {
                Console.Error.WriteLine("CNG self-test failed: tampered provider metadata was accepted.");
                return 12;
            }

            protector.DeleteKeystoreKey();
            vault.ClearKeystoreWrap();
            protector.SetActiveKeystoreSlot(null);
            if (protector.HasKeystoreKey)
            {
                Console.Error.WriteLine("CNG self-test failed: key or inline wrap remained after delete.");
                return 9;
            }

            Console.WriteLine("CNG self-test passed: .sntw inline-slot wrap, unwrap, tamper rejection and cleanup succeeded.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("CNG self-test threw: " + ex);
            return 10;
        }
        finally
        {
            protector.DeleteKeystoreKey();
            vault?.Dispose();
            if (headerKey is not null) CryptographicOperations.ZeroMemory(headerKey);
            if (slot is not null) CryptographicOperations.ZeroMemory(slot);
            if (slotFromVault is not null) CryptographicOperations.ZeroMemory(slotFromVault);
            if (unwrapped is not null) CryptographicOperations.ZeroMemory(unwrapped);
            if (badSlot is not null) CryptographicOperations.ZeroMemory(badSlot);
            try
            {
                if (File.Exists(vaultPath))
                {
                    File.Delete(vaultPath);
                }
            }
            catch
            {
                // Best-effort cleanup of the isolated test vault.
            }
        }
    }

    /// <summary>
    /// Hardware-free self-test for the desktop camera pipeline: synthetic
    /// BGR24 frame -> SkiaSharp JPEG -> JpegSanitizer and MJPEG AVI container.
    /// DirectShow hardware capture itself still needs a physical webcam.
    /// </summary>
    private static int RunCameraSelfTest()
    {
        const int width = 160;
        const int height = 120;
        byte[]? frame = null;
        byte[]? jpeg = null;
        byte[]? sanitized = null;
        byte[]? avi = null;
        NonClosingMemoryStream? stream = null;
        AviWriter? writer = null;
        try
        {
            frame = new byte[width * height * 3];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var offset = y * width * 3 + x * 3;
                    frame[offset + 0] = (byte)(x % 256);
                    frame[offset + 1] = (byte)(y % 256);
                    frame[offset + 2] = (byte)((x + y) % 256);
                }
            }

            if (!CameraFrameCodec.IsValidDimensions(width, height) ||
                CameraFrameCodec.IsValidDimensions(0, 120) ||
                CameraFrameCodec.IsValidDimensions(CameraFrameCodec.MaxWidth + 1, CameraFrameCodec.MaxHeight) ||
                CameraFrameCodec.HasExpectedLength(frame, CameraFrameCodec.MaxWidth + 1, CameraFrameCodec.MaxHeight) ||
                !CameraFrameCodec.HasExpectedLength(frame, width, height))
            {
                Console.Error.WriteLine("Camera self-test failed: frame dimension bounds are invalid.");
                return 2;
            }

            jpeg = CameraFrameCodec.EncodeJpeg(frame, width, height, 85);
            if (jpeg is null || jpeg.Length < 4 ||
                jpeg[0] != 0xFF || jpeg[1] != 0xD8 || jpeg[2] != 0xFF)
            {
                Console.Error.WriteLine("Camera self-test failed: JPEG encoding did not produce JPEG data.");
                return 3;
            }

            sanitized = JpegSanitizer.Sanitize(jpeg);
            if (sanitized.Length < 4 ||
                sanitized[0] != 0xFF || sanitized[1] != 0xD8 || sanitized[2] != 0xFF ||
                sanitized[^2] != 0xFF || sanitized[^1] != 0xD9)
            {
                Console.Error.WriteLine("Camera self-test failed: sanitized JPEG markers are invalid.");
                return 4;
            }

            stream = new NonClosingMemoryStream();
            writer = new AviWriter(stream, "MJPG", width, height, 10f);
            for (var i = 0; i < 3; i++)
            {
                frame[0] = (byte)(0x20 + i);
                var videoFrame = CameraFrameCodec.EncodeJpeg(frame, width, height, 70);
                if (videoFrame is null || videoFrame.Length == 0)
                {
                    Console.Error.WriteLine("Camera self-test failed: video frame JPEG encoding failed.");
                    return 5;
                }

                var sanitizedVideoFrame = JpegSanitizer.Sanitize(videoFrame);
                CryptographicOperations.ZeroMemory(videoFrame);
                writer.AddImage(sanitizedVideoFrame);
                CryptographicOperations.ZeroMemory(sanitizedVideoFrame);
            }

            writer.Close();
            writer = null;
            avi = stream.ToArray();
            if (avi.Length < 1024 ||
                !avi.AsSpan(0, 4).SequenceEqual("RIFF"u8) ||
                !avi.AsSpan(8, 4).SequenceEqual("AVI "u8) ||
                !ContainsAscii(avi, "movi") ||
                !ContainsAscii(avi, "idx1"))
            {
                Console.Error.WriteLine("Camera self-test failed: generated AVI container is invalid.");
                return 6;
            }

            Console.WriteLine("Camera self-test passed: JPEG encode/sanitize and MJPEG AVI container succeeded.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Camera self-test threw: " + ex);
            return 10;
        }
        finally
        {
            if (writer is not null)
            {
                try { writer.Close(); } catch { }
            }

            stream?.CloseUnderlying();
            if (frame is not null) CryptographicOperations.ZeroMemory(frame);
            if (jpeg is not null) CryptographicOperations.ZeroMemory(jpeg);
            if (sanitized is not null) CryptographicOperations.ZeroMemory(sanitized);
            if (avi is not null) CryptographicOperations.ZeroMemory(avi);
        }
    }

    private static bool ContainsAscii(byte[] data, string needle)
    {
        var pattern = Encoding.ASCII.GetBytes(needle);
        return data.AsSpan().IndexOf(pattern) >= 0;
    }
}

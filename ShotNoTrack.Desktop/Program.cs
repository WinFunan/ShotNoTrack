// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Security.Cryptography;
using Avalonia;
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

    /// <summary>
    /// Non-GUI CNG integration self-test used by Windows Desktop CI. It uses
    /// an isolated key name and temporary wrap file so it never touches the
    /// user's vault, CNG key, or production wrap file. Exit code 0 means
    /// wrap/unwrap/tamper rejection/cleanup all succeeded; 2 means no CNG
    /// provider is available on this machine.
    /// </summary>
    private static int RunCngSelfTest()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var keyName = "ShotNoTrack_SelfTest_" + suffix;
        var wrapPath = Path.Combine(Path.GetTempPath(), "snt-cng-selftest-" + suffix + ".cngwrap");
        var protector = new WindowsCngHeaderKeyProtector(keyName, wrapPath);
        byte[]? headerKey = null;
        byte[]? token = null;
        byte[]? unwrapped = null;
        byte[]? badToken = null;
        byte[]? originalWrap = null;
        byte[]? tamperedWrap = null;
        try
        {
            if (!protector.IsAvailable)
            {
                Console.Error.WriteLine("CNG self-test skipped: no usable CNG key storage provider.");
                return 2;
            }

            if (protector.HasKeystoreKey)
            {
                Console.Error.WriteLine("CNG self-test failed: fresh test key unexpectedly exists.");
                return 3;
            }

            headerKey = RandomNumberGenerator.GetBytes(VaultLayout.HeaderKeySize);
            token = protector.WrapHeaderKeyAsync(headerKey).GetAwaiter().GetResult();
            if (token.Length != VaultLayout.EnvelopeKeystoreWrapSize)
            {
                Console.Error.WriteLine($"CNG self-test failed: unexpected token length {token.Length}.");
                return 4;
            }

            if (!protector.HasKeystoreKey || !File.Exists(wrapPath))
            {
                Console.Error.WriteLine("CNG self-test failed: persisted key or wrap file missing.");
                return 5;
            }

            unwrapped = protector.UnwrapHeaderKeyAsync(token).GetAwaiter().GetResult();
            if (unwrapped is null ||
                !CryptographicOperations.FixedTimeEquals(headerKey, unwrapped))
            {
                Console.Error.WriteLine("CNG self-test failed: unwrapped header key did not match.");
                return 6;
            }

            badToken = (byte[])token.Clone();
            badToken[0] ^= 0x01;
            if (protector.UnwrapHeaderKeyAsync(badToken).GetAwaiter().GetResult() is not null)
            {
                Console.Error.WriteLine("CNG self-test failed: mismatched token was accepted.");
                return 7;
            }

            originalWrap = File.ReadAllBytes(wrapPath);
            tamperedWrap = (byte[])originalWrap.Clone();
            tamperedWrap[^1] ^= 0x01;
            File.WriteAllBytes(wrapPath, tamperedWrap);
            if (protector.UnwrapHeaderKeyAsync(token).GetAwaiter().GetResult() is not null)
            {
                Console.Error.WriteLine("CNG self-test failed: tampered wrap ciphertext was accepted.");
                return 8;
            }

            File.WriteAllBytes(wrapPath, originalWrap);
            protector.DeleteKeystoreKey();
            if (protector.HasKeystoreKey || File.Exists(wrapPath))
            {
                Console.Error.WriteLine("CNG self-test failed: key or wrap file remained after delete.");
                return 9;
            }

            Console.WriteLine("CNG self-test passed: wrap, unwrap, tamper rejection and cleanup succeeded.");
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
            if (headerKey is not null) CryptographicOperations.ZeroMemory(headerKey);
            if (token is not null) CryptographicOperations.ZeroMemory(token);
            if (unwrapped is not null) CryptographicOperations.ZeroMemory(unwrapped);
            if (badToken is not null) CryptographicOperations.ZeroMemory(badToken);
            if (originalWrap is not null) CryptographicOperations.ZeroMemory(originalWrap);
            if (tamperedWrap is not null) CryptographicOperations.ZeroMemory(tamperedWrap);
            try
            {
                if (File.Exists(wrapPath))
                {
                    File.Delete(wrapPath);
                }
            }
            catch
            {
                // Best-effort cleanup of the isolated test wrap file.
            }
        }
    }
}

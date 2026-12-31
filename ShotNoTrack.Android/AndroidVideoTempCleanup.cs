// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using Android.Content;

namespace ShotNoTrack.Android;

/// <summary>
/// Best-effort cleanup for plaintext media files temporarily written by the
/// CameraX Recorder or the audio recorder. Active recordings are stopped and
/// cleaned by their activities; startup sweeps remove leftovers from crashes
/// or force-stops.
/// </summary>
internal static class AndroidVideoTempCleanup
{
    public const string TempFilePrefix = "snt-rec-";
    public const string AudioTempFilePrefix = "snt-audio-";

    public static void SweepOrphanedFiles(Context? context)
    {
        if (context is null)
        {
            return;
        }

        try
        {
            var directories = new[]
            {
                context.CacheDir?.AbsolutePath,
                context.FilesDir?.AbsolutePath,
            };
            foreach (var directory in directories)
            {
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                {
                    continue;
                }

                try
                {
                    foreach (var pattern in new[]
                    {
                        TempFilePrefix + "*.mp4",
                        AudioTempFilePrefix + "*.m4a",
                    })
                    {
                        foreach (var path in Directory.EnumerateFiles(
                            directory,
                            pattern,
                            SearchOption.TopDirectoryOnly))
                        {
                            OverwriteAndDeleteFile(path);
                        }
                    }
                }
                catch
                {
                    // Best-effort startup cleanup; never block app startup.
                }
            }
        }
        catch
        {
            // Best-effort startup cleanup; never block app startup.
        }
    }

    public static void OverwriteAndDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var length = new FileInfo(path).Length;
                using var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Write,
                    FileShare.None);
                var zeros = new byte[64 * 1024];
                long remaining = length;
                while (remaining > 0)
                {
                    var count = (int)Math.Min(zeros.Length, remaining);
                    stream.Write(zeros, 0, count);
                    remaining -= count;
                }

                stream.Flush(true);
            }
        }
        catch
        {
            // Best-effort overwrite; deletion below still runs.
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup; startup sweep retries on the next launch.
        }
    }
}

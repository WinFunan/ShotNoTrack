# Vendored MIT camera components (secile)

These files are vendored third-party source and remain under the MIT License
(see `UsbCamera.LICENSE.txt` and `MotionJPEGWriter.LICENSE.txt`). They are not
covered by the WinFunan Partial Licence.

## UsbCamera.cs

- Source: https://github.com/secile/UsbCamera
- Pinned commit: `19bce50340ee4efa498cb0a205a87c6eb19a9c6f`
- Copyright (c) 2019 secile
- Local changes:
  - compiled with `USBCAMERA_BYTEARRAY` so captured frames are raw RGB24
    bottom-up `byte[]` values instead of `System.Drawing.Bitmap`;
  - the unused `System.Drawing.Bitmap` helper branches are excluded when
    `USBCAMERA_BYTEARRAY` is defined;
  - nullable/platform analyzer warnings are suppressed for this upstream file.

Shot No Track Desktop opens the capture graph on the Avalonia UI thread and
polls `GetBitmap()` for preview/photo/video frames. Frame bytes are converted
with SkiaSharp (MIT); photos pass through `JpegSanitizer` before being returned
to the vault writer. No temporary files are written for capture.

## AviWriter.cs / RiffFile.cs

- Source: https://github.com/secile/MotionJPEGWriter
- Pinned commit: `230abae142c8b3b4a2f9669f0f2025e6ec52d052`
- Copyright (c) 2017 secile
- Local changes:
  - provenance comment and `#nullable disable` added;
  - used with a non-closing `MemoryStream` so silent MJPEG AVI recordings stay
    entirely in memory until returned to the vault writer.

The AVI container is only used as the desktop video capture result; the shared
`SlotMediaType.Video` storage path treats it as opaque bytes and the desktop
exporter detects `RIFF....AVI ` to export with the `.avi` extension.

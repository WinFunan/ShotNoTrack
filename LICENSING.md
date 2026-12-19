# Licensing / 许可说明

Shot No Track uses **split licensing**. The licence of a file depends on its
location in the repository.

## Scope / 适用范围

| Path | Licence | SPDX identifier |
|---|---|---|
| `ShotNoTrack.Core/` | GNU General Public License v3.0 or later | `GPL-3.0-or-later` |
| `ShotNoTrack.Core.Tests/` | GNU General Public License v3.0 or later | `GPL-3.0-or-later` |
| `ShotNoTrack/` (Avalonia shared UI) | WinFunan Partial Licence v1.1 | `LicenseRef-WinFunan-Partial-1.1` |
| `ShotNoTrack.Android/` (Android host, camera activity, platform glue) | WinFunan Partial Licence v1.1 | `LicenseRef-WinFunan-Partial-1.1` |
| Documentation, README, NOTICE, LICENSING, project and CI configuration | WinFunan Partial Licence v1.1, unless a third-party licence applies | `LicenseRef-WinFunan-Partial-1.1` |
| "Shot No Track", "WinFunan", logos, icons, trade dress | Reserved by WinFunan; no trademark licence is granted | — |
| Third-party packages and components | Their own licences; see `NOTICE` | various |

Full texts:

- GNU GPL v3.0: [`COPYING`](COPYING)
- GNU GPL v3.0 additional permission for Google Play distribution:
  [`GPL-ADDITIONAL-PERMISSIONS.md`](GPL-ADDITIONAL-PERMISSIONS.md)
- WinFunan Partial Licence v1.1: [`LICENSE`](LICENSE)
- Third-party notices: [`NOTICE`](NOTICE)

`LicenseRef-WinFunan-Partial-1.1` is a custom SPDX licence reference pointing to
the `LICENSE` file.

## Core: GPL-3.0-or-later

`ShotNoTrack.Core` is free software: you can redistribute it and/or modify it
under the terms of the GNU General Public License as published by the Free
Software Foundation, either version 3 of the License, or (at your option) any
later version.

It is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY;
without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR
PURPOSE. See `COPYING` for the full text.

### Additional permission: Google Play distribution

Under section 7 of GPLv3, WinFunan grants an additional permission allowing the
GPL-covered Core (and a combined package containing it, such as an Android APK
or AAB) to be distributed through Google Play while accepting Google Play's
distribution terms, provided all other GPLv3-or-later obligations for the Core
are met. This permission does not waive source/notice requirements, does not
apply to third-party GPL code, and does not change the WFPL terms for the shell
or grant trademark rights. See
[`GPL-ADDITIONAL-PERMISSIONS.md`](GPL-ADDITIONAL-PERMISSIONS.md) for the full
bilingual text.

### 附加许可：Google Play 分发

依据 GPLv3 第 7 条，WinFunan 授予附加许可：在遵守 GPLv3-or-later 对核心的
其余义务（包括提供对应源代码与保留许可声明）的前提下，可通过 Google Play
分发 GPL 许可的核心及包含该核心的组合软件包（例如 Android APK/AAB），并
接受 Google Play 的相关分发条款。该许可不适用于第三方 GPL 代码，也不改变
外壳/UI 的 WFPL 条款或授予商标权。完整中英文文本见
[`GPL-ADDITIONAL-PERMISSIONS.md`](GPL-ADDITIONAL-PERMISSIONS.md)。

## Shell / UI: WinFunan Partial Licence v1.1

The Avalonia UI (`ShotNoTrack/`) and the Android host (`ShotNoTrack.Android/`)
are source-available under the WinFunan Partial Licence v1.1, not an
OSI-approved open-source licence. Commercial use, modification, and distribution
of modified versions require prior written explicit permission; see `LICENSE`.

## Copyleft note (important)

GPL-3.0 is a strong copyleft licence. The UI projects reference the core
project (`ShotNoTrack -> ShotNoTrack.Core`, `ShotNoTrack.Android ->
ShotNoTrack.Core`), so a binary that combines them is a combined work. Anyone
distributing such a combined work must comply with GPL-3.0-or-later for the
core, including source availability and licence notices.

WinFunan, as the copyright holder of its core contributions, may license its
official app builds under separate terms. That separate grant is not available
to third parties. Unless you are WinFunan or have separate written permission,
do not assume you can distribute the WinFunan UI together with the GPL core
under the WinFunan Partial Licence; treat the combination as GPL-3.0-or-later
for the core. If in doubt, consult legal counsel.

Contributions to the GPL core require acceptance of the
[WinFunan Contributor License Agreement (CLA)](CLA.md). The CLA lets
contributors retain copyright while granting WinFunan a sublicensable licence
to use the contribution in the GPL core, in WFPL-licensed non-core parts of
Shot No Track, and (with prior public notice) under other licence types.
Contributions to the UI remain subject to the contribution clause in the
WinFunan Partial Licence.

See [`CLA.md`](CLA.md) for the full text and the notice requirements.

## Trademarks

The names "Shot No Track" and "WinFunan", logos, icons and other brand features
are trademarks or trade dress of WinFunan. Neither the GPL nor the WinFunan
Partial Licence grants trademark rights; see section 5 of `LICENSE`.

## Third-party components

Third-party components are not relicensed by either project licence and remain
under their own terms. See `NOTICE` and the licence metadata of each NuGet
package.

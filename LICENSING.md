# Licensing / 许可说明

Shot No Track uses **split licensing**. The licence of a file depends on its
location in the repository.

## Scope / 适用范围

| Path | Licence | SPDX identifier |
|---|---|---|
| `ShotNoTrack.Core/` | GNU Lesser General Public License v3.0 or later | `LGPL-3.0-or-later` |
| `ShotNoTrack.Core.Tests/` | GNU Lesser General Public License v3.0 or later | `LGPL-3.0-or-later` |
| `ShotNoTrack/` (Avalonia shared UI) | WinFunan Partial Licence v1.1 | `LicenseRef-WinFunan-Partial-1.1` |
| `ShotNoTrack.Android/` (Android host, camera activity, platform glue) | WinFunan Partial Licence v1.1 | `LicenseRef-WinFunan-Partial-1.1` |
| `ShotNoTrack.Desktop/` (Windows host, desktop platform glue, MSIX assets) | WinFunan Partial Licence v1.1 | `LicenseRef-WinFunan-Partial-1.1` |
| Documentation, README, NOTICE, LICENSING, project and CI configuration | WinFunan Partial Licence v1.1, unless a third-party licence applies | `LicenseRef-WinFunan-Partial-1.1` |
| "Shot No Track", "WinFunan", logos, icons, trade dress | Reserved by WinFunan; no trademark licence is granted | — |
| Third-party packages and components, including vendored files under `ShotNoTrack.Desktop/ThirdParty/secile/` | Their own licences; see `NOTICE` and the license files in that directory (UsbCamera and MotionJPEGWriter are MIT) | various |

Full texts:

- GNU LGPL v3.0: [`COPYING.LESSER`](COPYING.LESSER)
- GNU GPL v3.0 (incorporated by LGPLv3): [`COPYING`](COPYING)
- LGPL/GPLv3 additional permission for Google Play distribution:
  [`GPL-ADDITIONAL-PERMISSIONS.md`](GPL-ADDITIONAL-PERMISSIONS.md)
- WinFunan Partial Licence v1.1: [`LICENSE`](LICENSE)
- Third-party notices: [`NOTICE`](NOTICE)

`LicenseRef-WinFunan-Partial-1.1` is a custom SPDX licence reference pointing to
the `LICENSE` file.

The NuGet package `ShotNoTrack.Core` contains only `ShotNoTrack.Core/` and the
bundled licence/notice files under `licenses/`; it does not include the
Avalonia UI or Android host. Its package metadata uses the
`LGPL-3.0-or-later` expression, and the Google Play additional permission is
not needed when distributing the library through NuGet.

NuGet 包 `ShotNoTrack.Core` 仅包含 `ShotNoTrack.Core/` 及 `licenses/` 下的完整
许可/声明文件，不包含 Avalonia UI 或 Android 宿主；其 NuGet 元数据使用
`LGPL-3.0-or-later`。通过 NuGet 分发该库不需要 Google Play 附加许可。

## Core: LGPL-3.0-or-later

`ShotNoTrack.Core` and `ShotNoTrack.Core.Tests` are free software: you can
redistribute them and/or modify them under the terms of the GNU Lesser General
Public License as published by the Free Software Foundation, either version 3
of the License, or (at your option) any later version.

The LGPLv3 incorporates the terms of GNU GPLv3 by reference and supplements
them with additional permissions. You should have received the licence texts;
see `COPYING.LESSER` and `COPYING`. They are distributed in the hope that they
will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.

**License transition:** New versions of the core from 2026-12-19 are licensed
under `LGPL-3.0-or-later`. Copies/versions previously distributed under
`GPL-3.0-or-later` remain under those terms; that grant is not revoked. As of
this change the core was authored solely by WinFunan with no external
contributors.

**中文：** 自 2026-12-19 起，核心的新版本改为以 **LGPL-3.0-or-later** 许可。
此前已以 `GPL-3.0-or-later` 分发/提供的副本仍保留原许可，已授予的权利不追溯撤销。
本次变更时核心代码均由 WinFunan 自行完成，没有外部贡献者。

### Additional permission: Google Play distribution

WinFunan grants an additional permission under section 7 of GPLv3 (as
incorporated by LGPLv3) allowing the LGPL/GPL-covered Core (and a combined
package containing it, such as an Android APK or AAB) to be distributed through
Google Play while accepting Google Play's distribution terms, provided all
other LGPLv3-or-later/GPLv3-or-later obligations for the Core are met. This
permission does not waive source/notice or relinking obligations, does not apply
to third-party GPL/LGPL code, and does not change the WFPL terms for the shell
or grant trademark rights. See
[`GPL-ADDITIONAL-PERMISSIONS.md`](GPL-ADDITIONAL-PERMISSIONS.md) for the full
bilingual text.

### 附加许可：Google Play 分发

WinFunan 依据 GPLv3 第 7 条（经 LGPLv3 并入）授予附加许可：在遵守
LGPLv3-or-later/GPLv3-or-later 对核心的其余义务（包括提供对应源代码、保留
许可声明及满足可重新链接等要求）的前提下，可通过 Google Play 分发 LGPL/GPL
许可的核心及包含该核心的组合软件包（例如 Android APK/AAB），并接受
Google Play 的相关分发条款。该许可不适用于第三方 GPL/LGPL 代码，也不改变
外壳/UI 的 WFPL 条款或授予商标权。完整中英文文本见
[`GPL-ADDITIONAL-PERMISSIONS.md`](GPL-ADDITIONAL-PERMISSIONS.md)。

## Shell / UI: WinFunan Partial Licence v1.1

The Avalonia UI (`ShotNoTrack/`), the Android host (`ShotNoTrack.Android/`) and
the Windows desktop host (`ShotNoTrack.Desktop/`) are source-available under the
WinFunan Partial Licence v1.1, not an OSI-approved open-source licence.
Commercial use, modification, and distribution of modified versions require
prior written explicit permission; see `LICENSE`.

## Copyleft note (important)

LGPL-3.0 is a weak/lesser copyleft licence for libraries: it permits combining
the library with proprietary works under its conditions (notices, access to the
library source, ability to replace/relink the library, reverse engineering for
debugging, etc.). The UI/host projects reference the core project
(`ShotNoTrack -> ShotNoTrack.Core`, `ShotNoTrack.Android -> ShotNoTrack.Core`,
`ShotNoTrack.Desktop -> ShotNoTrack.Core`), so a binary that combines them is a
combined work. Anyone distributing such a combined work (Android APK/AAB or
Windows MSIX/self-contained desktop publish) must comply with LGPL-3.0-or-later
for the core, including source/notice and relinkability obligations; the
shell/UI remains under WFPL. The Windows MSIX packaging script bundles license
texts and `licenses/SOURCE-OFFER.txt` (repository/commit/source-archive
pointers for the corresponding source); third-party distributors remain
responsible for meeting all LGPL source and relinking obligations themselves.

WinFunan, as the copyright holder of its core contributions, may license its
official app builds under separate terms. That separate grant is not available
to third parties. Unless you are WinFunan or have separate written permission,
do not assume you can distribute the WinFunan UI together with the core under
the WinFunan Partial Licence; treat the core as LGPL-3.0-or-later (or GPL for
pre-2026-12-19 versions) and ensure the shell/UI use is permitted. Android APK
embedding, trimming, single-file publishing and NuGet packaging can raise
LGPL relinking-compliance questions; consult legal counsel if unsure.

Contributions to the core require acceptance of the
[WinFunan Contributor License Agreement (CLA)](CLA.md). The CLA lets
contributors retain copyright while granting WinFunan a sublicensable licence
to use the contribution in the LGPL core (and historical GPL versions), in
WFPL-licensed non-core parts of Shot No Track, and (with prior public notice)
under other licence types. Contributions to the UI remain subject to the
contribution clause in the WinFunan Partial Licence.

See [`CLA.md`](CLA.md) for the full text and the notice requirements.

## Trademarks

The names "Shot No Track" and "WinFunan", logos, icons and other brand features
are trademarks or trade dress of WinFunan. Neither the LGPL/GPL nor the WinFunan
Partial Licence grants trademark rights; see section 5 of `LICENSE`.

## Third-party components

Third-party components are not relicensed by either project licence and remain
under their own terms. See `NOTICE` and the licence metadata of each NuGet
package.

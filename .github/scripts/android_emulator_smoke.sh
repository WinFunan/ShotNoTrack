#!/usr/bin/env bash
set -euo pipefail

log_failure() {
  local rc=$?
  if [ "$rc" -ne 0 ]; then
    echo "::group::Emulator logcat (last 200 lines)"
    adb logcat -d -t 200 || true
    echo "::endgroup::"
  fi
  exit "$rc"
}
trap log_failure EXIT

APK=$(find ShotNoTrack.Android/bin/Debug/net10.0-android -maxdepth 1 -name '*-Signed.apk' | head -n 1)
if [ -z "$APK" ]; then
  echo "::error::No signed debug APK was produced."
  exit 1
fi

echo "Installing $APK"
adb install -r "$APK"
adb shell pm clear com.shotnotrack.app >/dev/null
adb logcat -c || true

echo "Launching com.shotnotrack.app"
adb shell input keyevent KEYCODE_WAKEUP || true
adb shell wm dismiss-keyguard || true
adb shell monkey -p com.shotnotrack.app -c android.intent.category.LAUNCHER 1 >/dev/null

python3 .github/scripts/android_emulator_smoke.py

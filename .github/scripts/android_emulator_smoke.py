#!/usr/bin/env python3
"""Emulator UI smoke test for Shot No Track.

Runs against the debug APK installed by android_emulator_smoke.sh and verifies
the first-run onboarding flow using only read-only ADB UI automation
(uiautomator dumps + key events): the legal-use warning, privacy gate, Vault
layout page, Base initialization page, and additional options page.
"""

import re
import subprocess
import sys
import time
import xml.etree.ElementTree as ET

PACKAGE = "com.shotnotrack.app"
BOUNDS_RE = re.compile(r"\[(\d+),(\d+)\]\[(\d+),(\d+)\]")

OOBE_TITLE = "SHOT NO TRACK"
LEGAL_TITLES = {"合法使用警告", "Legal use warning"}
LEGAL_BODY_MARKERS = (
    "违反您所在国家或地区法律法规",
    "violates the laws or regulations",
)
PRIVACY_LABELS = {
    "我已阅读并同意隐私政策",
    "I have read and agree to the privacy policy",
}
START_LABELS = {"开始使用", "Get started"}
CONTINUE_LABELS = {"下一步", "Continue"}
VAULT_LAYOUT_TITLES = {"选择 Vault 参数", "Vault layout"}
BASE_PAGE_TITLES = {"初始化 Base 00", "Initialize Base 00"}
BASE_PASSWORD_DESCS = {"Base 密码", "Base password"}
OPTIONS_TITLES = {"附加选项", "Additional options"}
TEST_PASSWORD = "SmokeTest1234"


def adb(*args, check=True, timeout=60):
    result = subprocess.run(
        ["adb", *args],
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=timeout,
    )
    if check and result.returncode != 0:
        raise RuntimeError(
            f"adb {' '.join(args)} failed ({result.returncode}): "
            f"{result.stderr.strip() or result.stdout.strip()}"
        )
    return result.stdout


def parse_nodes(xml_text):
    root = ET.fromstring(xml_text)
    nodes = []
    for node in root.iter("node"):
        match = BOUNDS_RE.match(node.attrib.get("bounds", ""))
        bounds = tuple(int(x) for x in match.groups()) if match else None
        nodes.append(
            {
                "text": node.attrib.get("text", ""),
                "desc": node.attrib.get("content-desc", ""),
                "cls": node.attrib.get("class", ""),
                "checked": node.attrib.get("checked", "false") == "true",
                "enabled": node.attrib.get("enabled", "false") == "true",
                "focused": node.attrib.get("focused", "false") == "true",
                "bounds": bounds,
            }
        )
    return nodes


def dump_nodes(timeout=20):
    deadline = time.time() + timeout
    last_error = None
    while time.time() < deadline:
        try:
            adb("shell", "uiautomator", "dump", "/sdcard/window.xml", timeout=30)
            xml_text = adb("exec-out", "cat", "/sdcard/window.xml", timeout=30)
            return parse_nodes(xml_text)
        except Exception as exc:  # noqa: BLE001 - retry transient uiautomator errors
            last_error = exc
            time.sleep(1)
    raise RuntimeError(f"uiautomator dump did not become available: {last_error}")


def wait_for(predicate, description, timeout=20):
    deadline = time.time() + timeout
    nodes = []
    while time.time() < deadline:
        nodes = dump_nodes()
        if predicate(nodes):
            return nodes
        time.sleep(0.5)
    visible = [n["text"] or n["desc"] for n in nodes if n["text"] or n["desc"]]
    raise AssertionError(
        f"Timed out waiting for {description}. Visible text: {visible[:25]}"
    )


def by_text(nodes, labels):
    return [n for n in nodes if n["text"] in labels]


def focused_text(nodes):
    return [n["text"] or n["desc"] for n in nodes if n["focused"] and n["cls"] != "android.widget.FrameLayout"]


def keyevent(code):
    adb("shell", "input", "keyevent", code)
    time.sleep(0.25)


def wait_for_focus(labels, description, max_tabs=24):
    focused = []
    for _ in range(max_tabs):
        keyevent("KEYCODE_TAB")
        nodes = dump_nodes()
        focused = focused_text(nodes)
        if any(text in labels for text in focused):
            return nodes
    raise AssertionError(f"Could not focus {description} via Tab; focused={focused}")


def count_layout_inputs(nodes):
    # Base count has content-desc "8"; slots/base "16"; slot size "2048-10240".
    return sum(
        1
        for n in nodes
        if n["cls"] == "android.widget.EditText"
        and n["desc"] in {"8", "16", "2048-10240"}
    )


def main():
    nodes = wait_for(
        lambda ns: any(n["text"] == OOBE_TITLE for n in ns),
        "OOBE title",
        timeout=30,
    )

    legal_title = by_text(nodes, LEGAL_TITLES)
    assert legal_title, "OOBE legal-use warning title is missing"
    legal_body = [
        n["text"]
        for n in nodes
        if any(marker in n["text"] for marker in LEGAL_BODY_MARKERS)
    ]
    assert legal_body, "OOBE legal-use warning body is missing"

    privacy = [n for n in nodes if n["cls"] == "android.widget.CheckBox" and n["text"] in PRIVACY_LABELS]
    assert privacy, "OOBE privacy checkbox is missing"
    assert not privacy[0]["checked"], "privacy checkbox should start unchecked"

    start = [n for n in nodes if n["cls"] == "android.widget.Button" and n["text"] in START_LABELS]
    if start:
        assert not start[0]["enabled"], "start button should be disabled before accepting privacy"
    print("OOBE warning/privacy gate OK")

    wait_for_focus(PRIVACY_LABELS, "privacy checkbox")
    keyevent("KEYCODE_ENTER")
    wait_for(
        lambda ns: any(
            n["cls"] == "android.widget.CheckBox" and n["text"] in PRIVACY_LABELS and n["checked"]
            for n in ns
        ),
        "privacy checkbox to become checked",
    )

    nodes = wait_for_focus(START_LABELS, "start button after privacy acceptance")
    start = by_text(nodes, START_LABELS)
    assert start and start[0]["enabled"], "start button should be enabled after accepting privacy"
    keyevent("KEYCODE_ENTER")

    wait_for(
        lambda ns: any(n["text"] in VAULT_LAYOUT_TITLES for n in ns),
        "Vault layout page",
    )
    nodes = dump_nodes()
    assert count_layout_inputs(nodes) == 3, "Vault layout page should show 3 layout inputs"
    print("OOBE Vault layout page OK")

    wait_for_focus(CONTINUE_LABELS, "Vault layout Continue button")
    keyevent("KEYCODE_ENTER")

    nodes = wait_for(
        lambda ns: any(n["text"] in BASE_PAGE_TITLES for n in ns),
        "Base initialization page",
    )
    wait_for_focus(BASE_PASSWORD_DESCS, "Base password field")
    adb("shell", "input", "text", TEST_PASSWORD)
    time.sleep(0.5)

    nodes = wait_for_focus(CONTINUE_LABELS, "Base initialization Continue button")
    continue_button = by_text(nodes, CONTINUE_LABELS)
    assert continue_button and continue_button[0]["enabled"], "Base Continue button should be enabled"
    keyevent("KEYCODE_ENTER")

    wait_for(
        lambda ns: any(n["text"] in OPTIONS_TITLES for n in ns),
        "Additional options page",
    )
    print("OOBE Base initialization and Additional options pages OK")

    print("EMULATOR SMOKE OK")


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:  # noqa: BLE001 - surface a clear CI failure
        print(f"EMULATOR SMOKE FAILED: {exc}", file=sys.stderr)
        sys.exit(1)

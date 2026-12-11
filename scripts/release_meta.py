#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""发布裁决：这次 CI 是「只构建」还是「发布新版本」，发布哪个通道，产物叫什么。

只看 tag 名，不依赖网页上勾选任何东西：

    v1.1.39                       正式版 -> 只构建 Release 通道，发布为正式 Release
    v1.1.39-snapshot              快照版 -> 只构建 Snapshot 通道，发布为 pre-release
    v1.1.39-beta / -preview / -rc / -alpha / -dev / -nightly
                                  同样算快照版（都是预览性质）
    push main                     预构建：只编译 Snapshot 通道，版本号加 -build<run_number>，
                                  产物发到 GitHub 的 snapshot 预发布（pre-release），不推下载站
    workflow_dispatch / PR        只构建（不上传、不发布）

手动触发时可以用 channel 输入（auto / release / snapshot / both）指定只构建哪个通道，
但手动触发没有 tag，所以永远只构建、不发布。

用法（workflow 的 plan job 里）：

    python3 scripts/release_meta.py --platform windows
    python3 scripts/release_meta.py --platform android --channel snapshot

输出到 $GITHUB_OUTPUT（也在 stdout 打一份摘要）：

    publish     true / false（是否发 GitHub Release 并推下载站，只有 tag 为 true）
    preview     true / false（是否作为「预构建版本」发到 GitHub 的 snapshot 预发布）
    version     x.y.z；预构建为 x.y.z-build<run_number>，tag 优先且去掉 -snapshot 之类的后缀
    channel     release / snapshot / both
    channels    空格分隔的构建通道名：Release、Snapshot、Release Snapshot
    prerelease  true / false（发布时是否标记为 pre-release）
    tag         触发用的 tag 名（不是 tag 时为空）
    artifact_suffix  artifact 名字后缀：预构建为 -x.y.z-build<sha>，其它情况为空
    matrix      Windows / Android 的动态构建矩阵 JSON
"""

import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# tag 后缀里出现这些词就当作预览/快照版
PREVIEW_HINTS = ("snapshot", "beta", "preview", "rc", "alpha", "dev", "nightly", "test")
CHANNEL_NAMES = {"release": "Release", "snapshot": "Snapshot"}

# 文件名规则：
#   tag 发布（正式版 / 快照版）用稳定的固定名，下载站按文件名识别平台与通道，不能改；
#   预构建（push main）不是正式版本，文件名里带上 -build<提交短哈希>，
#   下载下来一眼就能看出是哪个提交编的。
def windows_matrix(version, preview):
    """Windows 每个通道都出 x64 + x86 两个包。

    - x86：默认包，文件名不带架构字样（TYW Launcher.exe），给绝大多数用户用；
    - x64：带 " x64" 后缀（TYW Launcher x64.exe），给需要纯 64 位进程的机器用。

    两个包都不限定 CPU：x64 在 Windows 11 on ARM 上走 x64 模拟，
    x86 在 ARM / x64 上走 WOW64 模拟，所以一份 x86 + 一份 x64
    就能覆盖 ARM64 设备，不需要单独编 arm64 包。

    文件名必须能区分架构：下载站上传脚本靠名字判 arch，服务端也靠名字分发。
    """
    rows = {}
    # 架构后缀：x86 是默认包不带后缀，x64 带 " x64"（和客户端 LauncherExeFile 一致）；
    # 预构建用连字符（文件名里带 -build<sha>，空格会让上传脚本判错）。
    suffix = {"x86": "", "x64": " x64"}
    preview_suffix = {"x86": "", "x64": "-x64"}
    for arch in ("x64", "x86"):
        # 预构建带版本号；正式 / 快照用固定名，服务端 Notice.cfg 按固定名分发。
        ps = preview_suffix[arch]
        snap_preview = "TYW.Launcher%s-%s.exe" % (ps, version)
        snap_fixed = "TYW Launcher Snapshot%s.exe" % suffix[arch]
        rows["Release_" + arch] = {
            "configuration": "Release",
            "arch": arch,
            "binary": "TYW Launcher%s.exe" % suffix[arch],
            "artifact": "TYWLauncher-windows-%s" % arch,
        }
        rows["Snapshot_" + arch] = {
            "configuration": "Snapshot",
            "arch": arch,
            "binary": snap_preview if preview else snap_fixed,
            "artifact": "TYWLauncher-windows-%s-snapshot" % arch,
        }
    return rows


def android_matrix(version, preview):
    snapshot = ("TYWLauncher-android-snapshot-%s.apk" % version) if (preview and version) \
        else "TYWLauncher-android-snapshot.apk"
    return {
        "Release": {
            "channel": "release",
            "task": "assembleRelease",
            "dir": "release",
            "file": "TYWLauncher-android.apk",
            "output": "TYWLauncher-android.apk",
        },
        "Snapshot": {
            "channel": "snapshot",
            "task": "assembleSnapshot",
            "dir": "snapshot",
            "file": "TYWLauncher-android-snapshot.apk",
            "output": snapshot,
        },
    }


def read_source_version(platform):
    """没打 tag 时用源码里的版本号（发版时一律以 tag 为准）。

    Linux / macOS 源码里的版本号长期落后于 Windows（1.1.36 / 1.1.37），
    预构建时统一以 Windows 的 ModBase.vb 为唯一真源，保证四个平台同一提交版本号一致。
    """
    if platform in ("linux", "macos"):
        win_version = read_source_version("windows")
        if win_version:
            return win_version

    if platform == "windows":
        path = os.path.join(ROOT, "TYW Launcher", "Modules", "Base", "ModBase.vb")
        pattern = r'VersionBaseName\s+As\s+String\s*=\s*"([0-9]+(?:\.[0-9]+)+)"'
    elif platform == "linux":
        path = os.path.join(ROOT, "TYWLauncher-Linux", "src", "TYW.Core", "Base", "ModApp.vb")
        pattern = r'Case Else\s*:\s*Return\s+"([0-9]+(?:\.[0-9]+)+)"'
    elif platform == "macos":
        path = os.path.join(ROOT, "TYWLauncher-macOS", "src", "TYW.Core", "Base", "ModApp.vb")
        pattern = r'Case Else\s*:\s*Return\s+"([0-9]+(?:\.[0-9]+)+)"'
    elif platform == "android":
        path = os.path.join(ROOT, "TYWLauncher-Android", "app", "build.gradle.kts")
        pattern = r'baseVersionName\s*=.*?\?\:\s*"([0-9]+(?:\.[0-9]+)+)"'
    else:
        return ""

    try:
        with open(path, "r", encoding="utf-8-sig", errors="replace") as fh:
            text = fh.read()
    except OSError:
        return ""
    m = re.search(pattern, text)
    return m.group(1) if m else ""


def parse_tag(tag_name):
    """v1.1.39 / v1.1.39-snapshot -> (version, is_preview)。认不出来就返回 ('', False)。"""
    m = re.match(r"^v?([0-9]+(?:\.[0-9]+)+)(?:-(.+))?$", tag_name or "")
    if not m:
        return "", False
    version, suffix = m.group(1), (m.group(2) or "").lower()
    preview = any(h in suffix for h in PREVIEW_HINTS) if suffix else False
    return version, preview


def build_matrix(platform, channel_keys, version="", preview=False):
    if platform == "windows":
        table = windows_matrix(version, preview)
        # 每个通道要出 x64 + x86 两行，按前缀取而不是按确切键取
        rows = []
        for ch in channel_keys:
            for arch in ("x64", "x86"):
                key = "%s_%s" % (ch, arch)
                if key in table:
                    rows.append(table[key])
        return rows
    if platform == "android":
        table = android_matrix(version, preview)
        return [table[k] for k in channel_keys if k in table]
    return []


def main(argv):
    platform = "windows"
    requested = "auto"
    for i, arg in enumerate(argv):
        if arg == "--platform" and i + 1 < len(argv):
            platform = argv[i + 1].strip().lower()
        elif arg.startswith("--platform="):
            platform = arg.split("=", 1)[1].strip().lower()
        elif arg == "--channel" and i + 1 < len(argv):
            requested = argv[i + 1].strip().lower()
        elif arg.startswith("--channel="):
            requested = arg.split("=", 1)[1].strip().lower()

    if requested not in ("auto", "release", "snapshot", "both", ""):
        print("::warning::未知的 channel 输入 %r，按 auto 处理" % requested)
        requested = "auto"

    ref = os.environ.get("GITHUB_REF", "")
    tag_name = os.environ.get("GITHUB_REF_NAME", "") if ref.startswith("refs/tags/") else ""
    is_tag = bool(tag_name)
    event = (os.environ.get("GITHUB_EVENT_NAME") or "").strip()
    run_number = (os.environ.get("GITHUB_RUN_NUMBER") or "").strip()
    # 预构建编号用提交短哈希：四个平台的 workflow 各自独立计 run_number，
    # 用 run_number 会出现同一提交 Windows 是 build146、Linux 是 build103 的怪现象。
    short_sha = (os.environ.get("GITHUB_SHA") or "").strip()[:7]

    source_version = read_source_version(platform)
    tag_version, tag_preview = parse_tag(tag_name) if is_tag else ("", False)

    # 预构建：push main 触发的普通构建。它不发正式版本、不占版本号，
    # 版本号后面挂 -build<提交短哈希>，只作为「预构建版本」发到 GitHub 的 snapshot 预发布。
    # workflow_dispatch / PR 仍然只编译，不发布任何东西。
    preview = (not is_tag) and event == "push" and (bool(short_sha) or run_number.isdigit())

    if is_tag:
        # 发布：tag 决定通道，只构建该通道
        version = tag_version or source_version
        if not tag_version:
            print("::warning::tag %r 认不出版本号，改用源码版本 %s" % (tag_name, source_version))
        channel = "snapshot" if tag_preview else "release"
        publish = True
        prerelease = tag_preview
    elif preview:
        # 预构建：只编译快照通道，产物发 GitHub 预发布，不推下载站
        version = "%s-build%s" % (source_version, short_sha or run_number)
        channel = "snapshot"
        publish = False
        prerelease = True
    else:
        # 只构建：不产出 artifact、不发布
        version = source_version
        publish = False
        prerelease = False
        if requested in ("release", "snapshot"):
            channel = requested
        else:
            channel = "both"

    if channel == "both":
        channel_keys = ["Release", "Snapshot"]
    else:
        channel_keys = [CHANNEL_NAMES[channel]]

    channels = " ".join(channel_keys)
    rows = build_matrix(platform, channel_keys, version, preview)
    # GitHub 的 strategy.matrix 必须是对象，动态矩阵统一包成 {"include": [...]}
    matrix = {"include": rows} if rows else {"include": []}

    out = {
        "publish": "true" if publish else "false",
        "preview": "true" if preview else "false",
        "version": version,
        "channel": channel,
        "channels": channels,
        "prerelease": "true" if prerelease else "false",
        "tag": tag_name,
        # Actions 页面上的 artifact 名字也带上 -build：不然一堆 TYWLauncher-linux-x64
        # 分不清是哪次提交编的，只能点进去看。
        "artifact_suffix": ("-" + version) if preview and version else "",
        "matrix": json.dumps(matrix, separators=(",", ":")),
    }

    print("平台 %s｜触发 %s" % (platform, tag_name or ref or "手动"))
    print("版本 %s｜通道 %s｜发布 %s｜预构建 %s｜pre-release %s"
          % (version or "(未读到)", channels, "是" if publish else "否（只构建）",
             "是" if preview else "否", "是" if prerelease else "否"))
    if matrix:
        print("矩阵 %s" % out["matrix"])

    gh_out = os.environ.get("GITHUB_OUTPUT")
    if gh_out:
        with open(gh_out, "a", encoding="utf-8") as fh:
            for k, v in out.items():
                fh.write("%s=%s\n" % (k, v))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把工作区里的版本名改成「预构建版本」，只在 CI 的临时工作区执行，绝对不要提交。

平时 push main 的构建不是正式发布，不能占用 x.y.z 这个版本号，所以版本名统一变成：

    1.1.38-build120

客户端看到版本名里带 -build 就知道这是预构建版，首次运行会弹一次说明。
tag 发布不调用本脚本，版本号以 tag 为准。

用法（编译之前）：

    python3 scripts/stamp_build.py --platform windows --build 120
    python3 scripts/stamp_build.py --platform linux   --build 120
    python3 scripts/stamp_build.py --platform macos   --build 120

Android 不需要：build.gradle.kts 已经用 TYW_VERSION 环境变量控制 versionName。
"""

import argparse
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# 各平台版本号的唯一来源
VERSION_FILES = {
    "windows": os.path.join(ROOT, "TYW Launcher", "Modules", "Base", "ModBase.vb"),
    "linux": os.path.join(ROOT, "TYWLauncher-Linux", "src", "TYW.Core", "Base", "ModApp.vb"),
    "macos": os.path.join(ROOT, "TYWLauncher-macOS", "src", "TYW.Core", "Base", "ModApp.vb"),
}

WINDOWS_CONST = re.compile(
    r'(Public\s+Const\s+VersionBaseName\s+As\s+String\s*=\s*")[0-9]+(?:\.[0-9]+)+(")'
)

# 源码里第一个形如 1.1.38 / 1.1.36-snapshot 的版本字符串
BASE_VERSION = re.compile(r'"([0-9]+(?:\.[0-9]+)+)(?:-[a-z]+)?"')

# Avalonia 版是一个只读属性，里面按通道返回三个字符串；整块替换成同一个预构建版本名
AVALONIA_PROP = re.compile(
    r"(Public\s+ReadOnly\s+Property\s+VersionBaseName\s+As\s+String.*?End\s+Property)",
    re.S,
)


def read(path):
    """返回 (文本, 是否有 BOM)；newline='' 保留原来的 CRLF/LF。"""
    with open(path, "rb") as fh:
        bom = fh.read(3) == b"\xef\xbb\xbf"
    with open(path, "r", encoding="utf-8-sig", errors="replace", newline="") as fh:
        return fh.read(), bom


def write(path, text, bom):
    with open(path, "w", encoding="utf-8-sig" if bom else "utf-8", newline="") as fh:
        fh.write(text)


def read_base_version():
    """基础版本号：优先 Windows 的 ModBase.vb（唯一真源），读不到再退回各平台源码。"""
    for platform in ["windows", "linux", "macos"]:
        path = VERSION_FILES.get(platform)
        if not path or not os.path.exists(path):
            continue
        text, _ = read(path)
        m = BASE_VERSION.search(text)
        if m:
            return m.group(1)
    return ""


def stamp_windows(version):
    path = VERSION_FILES["windows"]
    text, bom = read(path)
    new, n = WINDOWS_CONST.subn(lambda m: m.group(1) + version + m.group(2), text, count=1)
    if n != 1:
        raise SystemExit("::error::在 %s 里找不到 VersionBaseName 常量" % path)
    write(path, new, bom)
    return path


def stamp_avalonia(platform, version):
    path = VERSION_FILES[platform]
    text, bom = read(path)

    m = AVALONIA_PROP.search(text)
    if not m:
        raise SystemExit("::error::在 %s 里找不到 VersionBaseName 属性" % path)

    block = m.group(1)
    # 属性里所有 Return "..." 都换成预构建版本名（IsMac 与 Linux 两个分支都覆盖）
    new_block, n = re.subn(r'Return\s+"[^"]*"', 'Return "%s"' % version, block)
    if n == 0:
        raise SystemExit("::error::%s 的 VersionBaseName 属性里没有 Return 字符串" % path)

    write(path, text[: m.start(1)] + new_block + text[m.end(1):], bom)
    return path


def main(argv):
    ap = argparse.ArgumentParser(description="把工作区版本名改成预构建版本")
    ap.add_argument("--platform", required=True, choices=["windows", "linux", "macos", "android"])
    ap.add_argument("--build", required=True, help="构建编号（一般用 GitHub run_number）")
    ap.add_argument("--base", default="", help="基础版本号；留空时从源码读取")
    args = ap.parse_args(argv)

    build = str(args.build).strip()
    # CI 传的是完整 commit sha（四平台统一），这里取前 7 位当 build 编号
    if re.fullmatch(r"[0-9a-fA-F]{40}", build):
        build = build[:7]
    if not re.fullmatch(r"[0-9A-Za-z._-]{1,20}", build):
        print("::error::--build 只能是数字或十六进制编号，收到 %r" % build)
        return 2

    if args.platform == "android":
        # Android 走 TYW_VERSION 环境变量，不用改文件
        base = args.base or "unknown"
        print("Android 跳过源码替换，构建时设置 TYW_VERSION=%s-build%s" % (base, build))
        print("::notice::android version = %s-build%s" % (base, build))
        return 0

    # 基础版本：四平台统一用 Windows 的 ModBase.vb 作唯一真源（Linux/macOS 源码里的
    # 版本号长期落后），保证同一提交的预构建版本名一致
    base = args.base.strip()
    if not base:
        base = read_base_version()
        if not base:
            print("::error::读不到基础版本号，请用 --base 指定")
            return 2

    version = "%s-build%s" % (base, build)
    if args.platform == "windows":
        path = stamp_windows(version)
    else:
        path = stamp_avalonia(args.platform, version)

    print("已改写 %s" % os.path.relpath(path, ROOT))
    print("预构建版本名：%s" % version)
    print("::notice::version = %s" % version)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

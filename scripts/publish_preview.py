#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""把预构建产物发到 GitHub 的 snapshot 预发布（pre-release），不碰下载站。

平时 push main 构建出来的东西不是正式版本，所以统一挂在一个固定的 `snapshot`
预发布里：四个平台各自上传自己的文件，上传前先删掉本平台上一轮的旧文件，
这样 release 里永远只有每个平台最新的一份。

用法（在 release job 里，四个平台各跑一次）：

    python3 scripts/publish_preview.py --platform windows --dir assets \
        --version 1.1.38-build120 --run-url https://github.com/.../runs/123

需要的环境变量（GitHub Actions 自带）：

    GITHUB_TOKEN       有 contents:write 即可
    GITHUB_REPOSITORY  owner/repo
    GITHUB_SHA         当前提交
"""

import argparse
import json
import os
import sys
import urllib.error
import urllib.parse
import urllib.request

API = "https://api.github.com"
TAG = "snapshot"
TITLE = "Pre-build (snapshot)"

BODY = """\
This is a **pre-build produced automatically by GitHub Actions on every commit**, for testing the latest changes.

- This is not a stable release and does not consume an `x.y.z` version number;
- **Both the file name and the internal version name carry `-build<short commit hash>`**, e.g.
  `TYW.Launcher-1.1.38-buildc2389c4.exe` (x86) or `TYW.Launcher-x64-1.1.38-buildc2389c4.exe` (x64),
  so you can tell at a glance which commit a build came from;
- Pre-builds **do not connect to any self-hosted server**: announcements, auto-update, the extension store,
  and anonymous telemetry are all disabled. They run fully offline (PCL upstream features such as downloading
  games and logging in are unaffected);
- Builds may be unstable and are replaced by the next build at any time — do not use them for a production
  server or as a daily driver;
- The client shows a one-time popup on first launch saying "this is a pre-build";
- For stable builds, look for the `v*` tagged releases (Release / Snapshot) in Releases.

Files for all four platforms live under this single release; each build replaces the previous files for its platform.
Downloading here **does not require signing in to GitHub**; artifacts on the Actions page do require login — pick either one.
"""


def token():
    t = os.environ.get("GITHUB_TOKEN") or os.environ.get("GH_TOKEN") or ""
    if not t:
        print("::error::缺少 GITHUB_TOKEN")
        sys.exit(2)
    return t


def repo():
    r = os.environ.get("GITHUB_REPOSITORY", "")
    if "/" not in r:
        print("::error::缺少 GITHUB_REPOSITORY（owner/repo）")
        sys.exit(2)
    return r


def call(method, path, payload=None, raw=None, content_type=None, ok=(200, 201, 204)):
    url = path if path.startswith("http") else API + path
    headers = {
        "Authorization": "Bearer " + token(),
        "Accept": "application/vnd.github+json",
        "X-GitHub-Api-Version": "2022-11-28",
        "User-Agent": "tyw-preview-publisher",
    }
    data = None
    if payload is not None:
        data = json.dumps(payload).encode("utf-8")
        headers["Content-Type"] = "application/json"
    elif raw is not None:
        data = raw
        headers["Content-Type"] = content_type or "application/octet-stream"

    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(req, timeout=180) as resp:
            body = resp.read()
            return resp.status, (json.loads(body) if body else None)
    except urllib.error.HTTPError as ex:
        detail = ex.read().decode("utf-8", "replace")[:400]
        if ex.code in ok:
            return ex.code, None
        print("::error::GitHub API %s %s -> %s %s" % (method, path, ex.code, detail))
        return ex.code, None


def belongs(platform, name):
    """这个文件名是不是本平台的（用来清理上一轮的同平台旧文件）。"""
    n = (name or "").lower()
    if platform == "windows":
        return n.endswith(".exe")
    if platform == "linux":
        # 五种包的前缀各不相同：TYWLauncher-linux-x64-snapshot.tar.gz、
        # tyw-launcher_1.1.38.build146_amd64.deb、TYW_Launcher-…-x86_64.AppImage 等。
        # 只认这些前缀，不能写成 tywlauncher 泛匹配——那会把 Android 的
        # TYWLauncher-android-*.apk 和 macOS 的 TYWLauncher-macos-* 一起删掉。
        return (n.startswith("tywlauncher-linux") or n.startswith("tyw-launcher")
                or n.startswith("tyw_launcher") or "sha256sums-linux" in n)
    if platform == "macos":
        return n.startswith("tywlauncher-macos") or "sha256sums-macos" in n
    if platform == "android":
        return n.endswith(".apk") or n.endswith(".apk.sha256")
    return False


def ensure_release(r):
    status, rel = call("GET", "/repos/%s/releases/tags/%s" % (r, TAG))
    if status == 200 and rel:
        if not rel.get("prerelease"):
            call("PATCH", "/repos/%s/releases/%d" % (r, rel["id"]), {"prerelease": True})
        return rel

    payload = {
        "tag_name": TAG,
        "target_commitish": os.environ.get("GITHUB_SHA") or "main",
        "name": TITLE,
        "body": BODY,
        "prerelease": True,
        "draft": False,
    }
    status, rel = call("POST", "/repos/%s/releases" % r, payload, ok=(200, 201, 422))
    if status == 422:
        # 四个平台并行跑，可能别人刚好先建好了：重新取一次就行
        status, rel = call("GET", "/repos/%s/releases/tags/%s" % (r, TAG))
    if status not in (200, 201) or not rel:
        print("::error::创建 snapshot 预发布失败（%s）" % status)
        sys.exit(1)
    print("已创建 snapshot 预发布")
    return rel


def move_tag(r):
    """让 snapshot 标签指向最新提交；只更新 ref，不触发 v* 构建。"""
    sha = os.environ.get("GITHUB_SHA", "")
    if not sha:
        return
    call("PATCH", "/repos/%s/git/refs/tags/%s" % (r, TAG), {"sha": sha, "force": True})


def upload(rel, files):
    upload_url = (rel.get("upload_url") or "").split("{", 1)[0]
    if not upload_url:
        print("::error::release 没有 upload_url")
        sys.exit(1)

    for path in files:
        name = os.path.basename(path)
        size = os.path.getsize(path)
        with open(path, "rb") as fh:
            data = fh.read()
        status, _ = call(
            "POST",
            "%s?name=%s" % (upload_url, urllib.parse.quote(name)),
            raw=data,
            content_type="application/octet-stream",
            ok=(200, 201),
        )
        if status in (200, 201):
            print("  上传 %s（%s）" % (name, human(size)))
        else:
            print("::error::上传 %s 失败（%s）" % (name, status))
            sys.exit(1)


def human(n):
    for unit in ("B", "KB", "MB", "GB"):
        if n < 1024 or unit == "GB":
            return "%.1f %s" % (n, unit) if unit != "B" else "%d B" % n
        n /= 1024.0
    return "%d B" % n


def main(argv):
    ap = argparse.ArgumentParser(description="发布预构建版本到 GitHub snapshot 预发布")
    ap.add_argument("--platform", required=True, choices=["windows", "linux", "macos", "android"])
    ap.add_argument("--dir", default="assets", help="产物目录")
    ap.add_argument("--version", default="", help="预构建版本名，仅用于日志")
    ap.add_argument("--run-url", default="", help="本次 CI 运行链接，仅用于日志")
    args = ap.parse_args(argv)

    if not os.path.isdir(args.dir):
        print("::error::产物目录不存在：%s" % args.dir)
        return 2

    files = [os.path.join(args.dir, f) for f in sorted(os.listdir(args.dir))
             if os.path.isfile(os.path.join(args.dir, f))]
    if not files:
        print("::error::%s 里没有文件" % args.dir)
        return 2

    r = repo()
    rel = ensure_release(r)
    move_tag(r)

    # 先删本平台上一轮的旧文件：Linux 包名带版本号，不删会一直堆
    removed = 0
    for asset in rel.get("assets") or []:
        if belongs(args.platform, asset.get("name")):
            status, _ = call("DELETE", "/repos/%s/releases/assets/%d" % (r, asset["id"]))
            if status in (200, 204):
                removed += 1
    print("清理 %s 旧文件 %d 个" % (args.platform, removed))

    # 清完重新取一次，避免上传到已删除的 asset 上
    status, rel = call("GET", "/repos/%s/releases/tags/%s" % (r, TAG))
    upload(rel, files)

    print("")
    print("预构建发布完成：%s｜版本 %s｜%d 个文件" % (args.platform, args.version or "?", len(files)))
    if args.run_url:
        print("运行记录：%s" % args.run_url)

    out = os.environ.get("GITHUB_STEP_SUMMARY")
    if out:
        with open(out, "a", encoding="utf-8") as fh:
            fh.write("### Pre-build (%s)\n\n" % args.platform)
            fh.write("- Version: `%s`\n" % (args.version or "?"))
            fh.write("- Published to the GitHub `snapshot` pre-release (not uploaded to the download site)\n")
            fh.write("- **Download (no sign-in required)**: https://github.com/%s/releases/tag/%s\n" % (r, TAG))
            if args.run_url:
                fh.write("- Build: [run log](%s)\n" % args.run_url)
            fh.write("\n| File | Size |\n| --- | --- |\n")
            for path in files:
                fh.write("| `%s` | %.1f MB |\n" % (os.path.basename(path),
                                                   os.path.getsize(path) / 1048576.0))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

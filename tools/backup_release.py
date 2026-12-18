# -*- coding: utf-8 -*-
"""TaskbarFolders（任务栏文件夹）双盘备份与归档脚本。

按版本号归档至：
  1. 主目录：E:\\QQYGJX\\任务栏文件夹\\v<version>\\
       - 任务栏文件夹_Windows版_v<version>.zip
       - 源码包.zip
       - 使用说明.txt
       - SHA256SUMS.txt
       - 发布说明.txt
  2. 镜像目录：D:\\WENJIAN\\ZX\\RJGJX\\
       - 任务栏文件夹_Windows版_v<version>.zip
       - 任务栏文件夹_源码包_v<version>.zip
     （目标若已存在则跳过，绝不覆盖旧版本。）

用法：
    python tools\\backup_release.py [版本号，默认 1.0.0]
"""

import hashlib
import os
import shutil
import subprocess
import sys
import time
import zipfile

PROJ = r"D:\WENJIAN\AI\FZL\TaskbarFolders"
DOC = os.path.join(PROJ, "使用说明.txt")
README = os.path.join(PROJ, "README.md")
LICENSE_FILE = os.path.join(PROJ, "LICENSE")
PACKAGE_PS1 = os.path.join(PROJ, "package.ps1")
DIST_ZIP = os.path.join(PROJ, "dist", "TaskbarFolders-Portable-x64.zip")
DIST_SHA = os.path.join(PROJ, "dist", "SHA256SUMS.txt")

BASE = r"E:\QQYGJX\任务栏文件夹"
MIRROR = r"D:\WENJIAN\ZX\RJGJX"
PKG_NAME = "任务栏文件夹"
REPO = "L1ngYueSheng/TaskbarFolders"
DEFAULT_VERSION = "1.0.0"

EXCLUDE_DIRS = {".git", "build", "dist", "bin", "obj", ".vs", "__pycache__"}
EXCLUDE_EXTS = {".zip", ".pdb", ".log", ".user", ".suo", ".pyc"}


def sha256(path: str) -> str:
    """Compute hex SHA-256 digest for a file."""
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def ensure_dist_package(skip_build: bool = False) -> None:
    """Build portable ZIP and SHA256SUMS.txt via package.ps1 unless skipped."""
    if skip_build and os.path.isfile(DIST_ZIP) and os.path.isfile(DIST_SHA):
        return
    print("正在运行 package.ps1 生成最新便携包...")
    res = subprocess.run(
        ["powershell", "-ExecutionPolicy", "Bypass", "-File", PACKAGE_PS1],
        cwd=PROJ,
    )
    if res.returncode != 0 or not os.path.isfile(DIST_ZIP) or not os.path.isfile(DIST_SHA):
        raise SystemExit("!! 执行 package.ps1 失败")


def create_source_zip(src_zip: str) -> int:
    """Pack TaskbarFolders source tree excluding .git, build outputs, dist, and logs."""
    count = 0
    with zipfile.ZipFile(src_zip, "w", zipfile.ZIP_DEFLATED) as z:
        for root, dirs, files in os.walk(PROJ):
            dirs[:] = sorted(d for d in dirs if d not in EXCLUDE_DIRS)
            for fname in sorted(files):
                lower = fname.lower()
                _, ext = os.path.splitext(lower)
                if ext in EXCLUDE_EXTS:
                    continue
                full_path = os.path.join(root, fname)
                rel_path = os.path.relpath(full_path, PROJ).replace("\\", "/")
                z.write(full_path, rel_path)
                count += 1
    return count


def main(argv=None) -> int:
    argv = list(sys.argv[1:] if argv is None else argv)
    skip_build = "--skip-build" in argv
    pos_args = [a for a in argv if a != "--skip-build"]
    ver = pos_args[0].lstrip("vV") if pos_args else DEFAULT_VERSION
    if not ver or "/" in ver or "\\" in ver or ".." in ver:
        raise SystemExit(f"!! 非法版本号：{ver}")

    for req in (DOC, README, LICENSE_FILE, PACKAGE_PS1):
        if not os.path.isfile(req):
            raise SystemExit(f"!! 缺少必需文件：{req}")

    ensure_dist_package(skip_build=skip_build)

    out_dir = os.path.join(BASE, f"v{ver}")
    os.makedirs(out_dir, exist_ok=True)

    pkg_zip_name = f"{PKG_NAME}_Windows版_v{ver}.zip"
    pkg_zip = os.path.join(out_dir, pkg_zip_name)
    shutil.copy2(DIST_ZIP, pkg_zip)
    if sha256(DIST_ZIP) != sha256(pkg_zip):
        raise SystemExit(f"!! 便携包复制校验失败：{pkg_zip}")
    pkg_size = os.path.getsize(pkg_zip)
    pkg_sha = sha256(pkg_zip)
    print(f"整包  {pkg_zip_name:<30} {pkg_size / 1024:8.2f} KB  sha256 {pkg_sha[:16]}…")

    doc_dst = os.path.join(out_dir, "使用说明.txt")
    shutil.copy2(DOC, doc_dst)
    print(f"说明  {'使用说明.txt':<30} 已复制")

    sha_dst = os.path.join(out_dir, "SHA256SUMS.txt")
    shutil.copy2(DIST_SHA, sha_dst)
    print(f"校验  {'SHA256SUMS.txt':<30} 已复制")

    src_zip_name = "源码包.zip"
    src_zip = os.path.join(out_dir, src_zip_name)
    src_count = create_source_zip(src_zip)
    src_size = os.path.getsize(src_zip)
    src_sha = sha256(src_zip)
    print(f"源码  {src_zip_name:<30} {src_count} 个文件  {src_size / 1024:.2f} KB  sha256 {src_sha[:16]}…")

    note_path = os.path.join(out_dir, "发布说明.txt")
    now_str = time.strftime("%Y-%m-%d %H:%M:%S")
    lines = [
        f"TaskbarFolders（任务栏文件夹）· Windows 便携版 v{ver}",
        f"备份时间：{now_str}",
        f"GitHub 仓库：https://github.com/{REPO}",
        f"Releases 发布页：https://github.com/{REPO}/releases/tag/v{ver}",
        "",
        "目录文件清单：",
        f"  {pkg_zip_name}",
        "    内含 TaskbarFolders-Portable/（TaskbarFolders.exe + 4 个核心 DLL + Install/Uninstall + 使用说明 + README + LICENSE）",
        f"    大小：{pkg_size} 字节（{pkg_size / 1024:.2f} KB）",
        f"    SHA-256：{pkg_sha}",
        f"  {src_zip_name}",
        f"    共 {src_count} 个工程文件（已排除 .git / build / dist / bin / obj / 日志产物）",
        f"    大小：{src_size} 字节（{src_size / 1024:.2f} KB）",
        f"    SHA-256：{src_sha}",
        "  SHA256SUMS.txt",
        "    便携版所有核心组件与压缩包 SHA-256 校验值",
        "  使用说明.txt",
        "    中英文快速上手说明（与工程根目录 使用说明.txt 一致）",
        "",
        "使用与二次编译说明：",
        "  1. 解压便携版后双击 TaskbarFolders.exe 即可使用（Windows 10/11 原生 .NET Framework 4.8，零注入 explorer.exe）。",
        "  2. 支持原生任务栏固定引导（自动生成带独立 AppUserModelID 的 .lnk 快捷方式）与 Alt+Q（可自定义）鼠标旁总览弹窗。",
        "  3. 解压 源码包.zip 后运行 powershell -ExecutionPolicy Bypass -File .\\package.ps1 即可一键编译并重新打包。",
        "",
    ]
    with open(note_path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines))
    print(f"清单  {'发布说明.txt':<30} 已写入")

    if os.path.isdir(MIRROR):
        mirror_src_name = f"{PKG_NAME}_源码包_v{ver}.zip"
        print(f"\n镜像备份到 {MIRROR}：")
        for src_file, dst_name in ((pkg_zip, pkg_zip_name), (src_zip, mirror_src_name)):
            dst_file = os.path.join(MIRROR, dst_name)
            if os.path.exists(dst_file):
                print(f"  [跳过·已存在] {dst_name}")
                continue
            shutil.copy2(src_file, dst_file)
            if sha256(src_file) != sha256(dst_file):
                raise SystemExit(f"!! 镜像复制校验失败：{dst_file}")
            print(f"  {dst_name:<36} {os.path.getsize(dst_file) / 1024:7.2f} KB  哈希校验：True")
    else:
        print(f"\n（跳过镜像备份：目录不存在 {MIRROR}）")

    print(f"\n备份完成！主目录：{out_dir}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

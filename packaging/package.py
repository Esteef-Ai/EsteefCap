"""Builds the EsteefCap release zip: the portable exe + the LGPL ffmpeg + notices.

    python packaging/package.py --ffmpeg <unzipped BtbN *-win64-lgpl-shared-* folder> --source <ffmpeg source .tar.gz>

Produces release/EsteefCap-<version>-portable.zip containing:
    EsteefCap/EsteefCap.exe
    EsteefCap/ffmpeg/ffmpeg.exe + *.dll + LICENSE.txt
    EsteefCap/README.txt
    EsteefCap/THIRD-PARTY-NOTICES.txt
Attach the zip AND the ffmpeg source tarball to the GitHub release (LGPL: source next to the binaries).
"""
import argparse, glob, os, re, shutil, subprocess, sys, zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PKG = os.path.join(ROOT, "packaging")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ffmpeg", required=True, help="unzipped BtbN LGPL shared build folder (has bin/ and LICENSE.txt)")
    ap.add_argument("--source", required=True, help="the matching FFmpeg source tarball")
    ap.add_argument("--skip-build", action="store_true")
    a = ap.parse_args()

    csproj = open(os.path.join(ROOT, "src", "EsteefCap", "EsteefCap.csproj"), encoding="utf-8").read()
    version = re.search(r"<Version>([^<]+)</Version>", csproj).group(1)
    ffexe = os.path.join(a.ffmpeg, "bin", "ffmpeg.exe")
    if not os.path.exists(ffexe):
        sys.exit(f"no ffmpeg.exe in {a.ffmpeg}\\bin")
    lic = open(os.path.join(a.ffmpeg, "LICENSE.txt"), encoding="utf-8", errors="replace").read()
    if "LESSER GENERAL PUBLIC LICENSE" not in lic:
        sys.exit("that ffmpeg build is not LGPL: refuse to bundle it")
    vline = subprocess.run([ffexe, "-hide_banner", "-version"], capture_output=True, text=True).stdout.splitlines()[0]
    ffver = vline.split()[2]                                 # e.g. n9.0.2-982-g836df4e858-20261127
    commit = re.search(r"-g([0-9a-f]{7,})", ffver).group(1)
    filters = subprocess.run([ffexe, "-hide_banner", "-filters"], capture_output=True, text=True).stdout
    encoders = subprocess.run([ffexe, "-hide_banner", "-encoders"], capture_output=True, text=True).stdout
    if "gfxcapture" not in filters or "h264_nvenc" not in encoders:
        sys.exit("that ffmpeg lacks gfxcapture or NVENC")

    out = os.path.join(ROOT, "release", "portable")
    if not a.skip_build:
        if os.path.exists(os.path.join(out, "EsteefCap.exe")):
            os.remove(os.path.join(out, "EsteefCap.exe"))
        subprocess.run(["dotnet", "publish", os.path.join(ROOT, "src", "EsteefCap"), "-c", "Release", "-r", "win-x64",
                        "--self-contained", "true", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
                        "-p:EnableCompressionInSingleFile=true", "-p:DebugType=none", "-o", out, "-nologo", "-v", "q"], check=True)

    stage = os.path.join(ROOT, "release", "stage", "EsteefCap")
    shutil.rmtree(os.path.dirname(stage), ignore_errors=True)
    os.makedirs(os.path.join(stage, "ffmpeg"))
    shutil.copy2(os.path.join(out, "EsteefCap.exe"), stage)
    for f in ["ffmpeg.exe"] + [os.path.basename(p) for p in glob.glob(os.path.join(a.ffmpeg, "bin", "*.dll"))]:
        shutil.copy2(os.path.join(a.ffmpeg, "bin", f), os.path.join(stage, "ffmpeg"))
    shutil.copy2(os.path.join(a.ffmpeg, "LICENSE.txt"), os.path.join(stage, "ffmpeg"))
    fields = dict(version=version, build_name=os.path.basename(os.path.normpath(a.ffmpeg)), ffmpeg_version=ffver,
                  ffmpeg_commit=commit, source_name=os.path.basename(a.source))
    for name in ["README.txt", "THIRD-PARTY-NOTICES.txt"]:
        text = open(os.path.join(PKG, name), encoding="utf-8").read().format(**fields)
        open(os.path.join(stage, name), "w", encoding="utf-8", newline="\r\n").write(text)

    zpath = os.path.join(ROOT, "release", f"EsteefCap-{version}-portable.zip")
    if os.path.exists(zpath):
        os.remove(zpath)
    with zipfile.ZipFile(zpath, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for dirpath, _, files in os.walk(stage):
            for f in files:
                full = os.path.join(dirpath, f)
                z.write(full, os.path.relpath(full, os.path.dirname(stage)))
    print(f"{zpath}  ({os.path.getsize(zpath) / 1e6:.0f} MB)  EsteefCap {version}, ffmpeg {ffver}")


if __name__ == "__main__":
    main()

"""Recheck failed Linux panels with a Windows .NET host under Wine.

The native results stay untouched. Run only trusted packages. The Wine prefix
is disposable. The child sees the test files and writes only into its result
directory and temporary mounts.
"""
import argparse
import json
from pathlib import Path, PureWindowsPath
import shutil
import subprocess
import sys


def key(row):
    return row["File"], row["Fixture"]["Program"]


def rendered(row):
    check = row.get("Check") or {}
    return bool(not row.get("End") and check.get("Open") and check.get("Render"))


def windows_path(path):
    return str(PureWindowsPath("Z:" + path))


def resolve_input(root, name):
    if not name or Path(name).name != name or "\\" in name or ":" in name:
        raise ValueError(f"Bad input name {name!r}")
    path = (root / name).resolve(strict=True)
    if not path.is_file() or root not in path.parents:
        raise ValueError(f"Expected a file under {root}")
    return path


def run(args, missing):
    # Recreate an empty prefix on every invocation. Use the distribution's
    # fonts, which are outside Wine's Windows font folder by default.
    script = """
wineboot -i
wineserver -w
cp /usr/share/wine/fonts/*.ttf "$WINEPREFIX/drive_c/windows/Fonts/"
if [ -f "/usr/share/fonts/google-noto-vf/NotoSans[wght].ttf" ]; then
    cp "/usr/share/fonts/google-noto-vf/NotoSans[wght].ttf" "$WINEPREFIX/drive_c/windows/Fonts/NotoSans.ttf"
fi
exec wine "$@"
"""
    cmd = ["bwrap", "--unshare-all", "--die-with-parent", "--new-session",
           "--ro-bind", "/usr", "/usr", "--ro-bind", "/etc", "/etc",
           "--ro-bind", "/sys/devices/system", "/sys/devices/system",
           "--dev", "/dev", "--proc", "/proc", "--tmpfs", "/tmp",
           "--tmpfs", "/var", "--dir", "/var/tmp", "--dir", "/home/test"]
    for folder in ("bin", "sbin", "lib", "lib64"):
        cmd += ["--symlink", "usr/" + folder, "/" + folder]
    for folder, target in [(args.runtime, "/runtime"), (args.runner, "/runner")]:
        cmd += ["--ro-bind", str(folder.resolve(strict=True)), target]
    cmd += ["--bind", str(args.out.resolve()), "/results", "--chdir", "/results",
            "--clearenv"]
    for name, value in dict(HOME="/home/test", USER="test", LANG="en_US.UTF-8",
                            PATH="/usr/bin", WINEPREFIX="/home/test/wine", WINEDEBUG="-all",
                            DOTNET_ROOT=windows_path("/runtime"), DOTNET_ROOT_X64=windows_path("/runtime"),
                            DOTNET_PROCESSOR_COUNT="4", DOTNET_gcServer="0",
                            DOTNET_SYSTEM_GLOBALIZATION_USENLS="1").items():
        cmd += ["--setenv", name, value]

    files = {}
    for row in missing:
        f = Path(row["Fixture"]["File"])
        if not f.is_relative_to("/run/input") or ".." in f.parts or f.suffix.lower() != ".knxprod":
            raise ValueError("Expected a product path under /run/input")
        for path, is_product in [(f, True), (Path(row["File"]), False)]:
            if not is_product and path.suffix.lower() != ".etsapp":
                raise ValueError("Expected an ETS app")
            parent = (args.inputs / f.parent.relative_to("/run/input") if is_product
                      else args.inputs / args.apps)
            root = args.inputs.resolve(strict=True)
            parent = parent.resolve(strict=True)
            if parent != root and root not in parent.parents:
                raise ValueError(f"Outside the input directory: {parent}")
            source = resolve_input(parent, path.name)
            dest = "/input/" + path.name
            if dest in files and files[dest][0] != source:
                raise ValueError(f"Ambiguous input name {path.name}")
            files[dest] = source, is_product

    extra = []
    for dest, (source, product) in files.items():
        cmd += ["--ro-bind", str(source), dest]
        extra.append(("--products=" if product else "") + windows_path(dest))
    cmd += ["xvfb-run", "-a", "sh", "-ec", script, "wine-panels",
            windows_path("/runtime/dotnet.exe"), windows_path("/runner/TryApps.dll"),
            "--benchmark", "--cycles", "--link-groups", "--out=" + windows_path("/results"),
            "--jobs=" + str(args.jobs), "--seconds=" + str(args.seconds)] + extra
    with (args.out / "wine.log").open("w") as log:
        proc = subprocess.run(cmd, stdout=log, stderr=subprocess.STDOUT)
    # TryApps exits with 1 when any edit was not verified. Do not equate that
    # with a failure to launch the runner.
    if proc.returncode not in (0, 1) or not (args.out / "benchmark.json").exists():
        raise RuntimeError(f"See {args.out / 'wine.log'}")
    return json.loads((args.out / "benchmark.json").read_bytes())


def compare(native, fallback):
    records = {key(r): r for r in native}
    retries = {key(r): r for r in fallback}
    if len(records) != len(native) or len(retries) != len(fallback):
        raise ValueError("Duplicate app and program")
    need = {k for k, row in records.items() if not rendered(row)}
    if not need.issubset(retries):
        raise ValueError("Missing fallback results")
    results = []
    for k, original in records.items():
        other = retries.get(k) if k in need else None
        if other and (other["Fixture"]["Item"] != original["Fixture"]["Item"] or
                      PureWindowsPath(other["Fixture"]["File"]).name != Path(original["Fixture"]["File"]).name):
            raise ValueError(f"Different catalog item for {k}")
        results.append(dict(App=k[0], Program=k[1], Native=rendered(original),
                            Wine=rendered(other) if other else None))
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("native", "inputs", "runner", "runtime", "out"):
        parser.add_argument("--" + name, type=Path, required=True)
    parser.add_argument("--apps", default="bunch-of-apps")
    parser.add_argument("--jobs", type=int, default=3)
    parser.add_argument("--seconds", type=int, default=240)
    args = parser.parse_args()
    if sys.platform != "linux" or not all(shutil.which(x) for x in ("wine", "bwrap", "xvfb-run")):
        parser.error("Linux with Wine, bubblewrap and xvfb-run is required.")
    if not 0 < args.jobs <= 16 or args.seconds <= 0:
        parser.error("Use positive limits and at most 16 jobs.")
    native = json.loads(args.native.read_bytes())
    if not native or not all(r["Fixture"]["LinkGroups"] for r in native):
        parser.error("Use a native TryApps benchmark with linked group addresses.")
    args.out.mkdir(parents=True, exist_ok=False)
    missing = [r for r in native if not rendered(r)]
    comparison = compare(native, run(args, missing) if missing else [])
    (args.out / "coverage.json").write_text(json.dumps(comparison, indent=2), encoding="utf-8")
    n = sum(r["Native"] for r in comparison)
    w = sum(r["Wine"] is True for r in comparison)
    print(f"Native {n}/{len(native)}, additional Wine panels {w}, combined {n+w}/{len(native)}")
    return int(n + w != len(native))


if __name__ == "__main__":
    sys.exit(main())

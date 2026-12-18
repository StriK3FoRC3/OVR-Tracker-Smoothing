from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parent
destination = root / "OVR Tracker Smoothing-v1.1.0-win64.zip"
excluded = {"self-test-results.txt", "install-results.txt", "smoothtracking.vrmanifest", "dashboard-probe.txt",
            # Per-machine state of whoever built it: shipping these would skip the first-start driver install and leak profiles/logs.
            "settings.json", "settings.json.tmp", "driver.bin", "driver.bin.ui.tmp", "dashboard-performance.txt"}
def is_local_state(relative):
    name = relative.name
    return (relative.parts[:2] == ("app", "logs") or name.startswith("settings.json.recovery-") or name.startswith("driver.bin.")
            or name.endswith(".log") or name.endswith(".png") or name.endswith(".lock"))
if not (root / "build" / "OVR Tracker Smoothing.exe").is_file():
    raise SystemExit("build/OVR Tracker Smoothing.exe is missing. Run build.ps1 first.")
with ZipFile(destination, "w", ZIP_DEFLATED) as archive:
    for file in sorted((root / "build").rglob("*")):
        if file.is_file() and ".previous" not in file.name and file.suffix != ".pdb" and file.name not in excluded and not is_local_state(file.relative_to(root / "build")):
            archive.write(file, Path("OVR Tracker Smoothing") / file.relative_to(root / "build"))
print(destination)

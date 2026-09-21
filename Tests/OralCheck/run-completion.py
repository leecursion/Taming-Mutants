"""Run completion regression checks in an isolated Unity project.

python3 Tests/OralCheck/run-completion.py [--unity /path/to/Unity]
Requires the main project's populated Library/PackageCache.
"""
import argparse
import json
from pathlib import Path
import shutil
import subprocess

root = Path(__file__).resolve().parents[2]
version = (root / "ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split(": ")[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--unity", default=f"/Applications/Unity/Hub/Editor/{version}/Unity.app/Contents/MacOS/Unity")
args = parser.parse_args()
project = root / "Temp/CompletionChecks/Unity"
for folder in ("Assets/Editor", "Packages", "ProjectSettings"):
    (project / folder).mkdir(parents=True, exist_ok=True)
shutil.copytree(root / "Assets/Scripts", project / "Assets/Scripts", dirs_exist_ok=True,
                ignore=shutil.ignore_patterns("Editor", "*.meta"))
shutil.copytree(root / "Assets/Plugins", project / "Assets/Plugins", dirs_exist_ok=True)
shutil.copy2(Path(__file__).with_name("CompletionSmoke.cs"), project / "Assets/Editor/CompletionSmoke.cs")
shutil.copy2(root / "ProjectSettings/ProjectVersion.txt", project / "ProjectSettings/ProjectVersion.txt")
deps = json.loads((root / "Packages/manifest.json").read_text())["dependencies"]
for path in (root / "Library/PackageCache").iterdir():
    package = path / "package.json"
    if package.exists():
        deps[json.loads(package.read_text())["name"]] = "file:" + str(path)
(project / "Packages/manifest.json").write_text(json.dumps({"dependencies": deps}, indent=2))
log = project.parent / "unity.log"
print(f"Unity log: {log}", flush=True)
result = subprocess.run([args.unity, "-batchmode", "-nographics", "-projectPath", str(project),
                         "-executeMethod", "CompletionSmoke.Run", "-logFile", str(log)])
if log.exists():
    output = log.read_text(errors="replace")
    for line in output.splitlines():
        if "PASS:" in line or "COMPLETION CHECKS" in line or "error CS" in line or "Exception:" in line:
            print(line)
    if "COMPLETION CHECKS PASSED:" not in output:
        raise SystemExit(result.returncode or 1)
else:
    raise SystemExit(result.returncode or 1)
raise SystemExit(result.returncode)

"""Materialize a clean, pinned source tree; never reset an existing checkout."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
engine = root / "engine/n2system"
lock = json.loads((engine / "source-lock.json").read_text())
dest = Path(sys.argv[1]).resolve()
dest.mkdir(parents=True, exist_ok=False)

def git(*args):
    return subprocess.check_output(["git", *args], cwd=dest)

git("init", "-q")
git("config", "core.autocrlf", "false")
git("fetch", "--depth=1", lock["repository"], lock["revision"])
git("checkout", "-q", "--detach", "FETCH_HEAD")
if git("rev-parse", "HEAD").decode().strip() != lock["revision"]:
    sys.exit("Unexpected upstream HEAD")
for name, digest in lock["patches"].items():
    patch = engine / "patches" / name
    if hashlib.sha256(patch.read_bytes()).hexdigest() != digest:
        sys.exit(f"Invalid patch hash: {name}")
    git("apply", "--index", str(patch))
for src, target in [("LICENSE.TXT", "LICENSE"), ("THIRDPARTY.md", "NOTICE")]:
    if (dest / src).read_bytes() != (root / target).read_bytes():
        sys.exit(f"Refresh {target} before upgrading")

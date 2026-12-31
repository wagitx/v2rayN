#!/usr/bin/env bash
# Local patch builder (plan B): publish multi-file win-x64, diff against
# patch-baseline.json, zip only changed/new files.
# Usage: ./make-patch.sh <patch-name>   e.g. ./make-patch.sh 8.0.7-fix.3
# Output: ~/workspace/temp/v2rayn-patches/<patch-name>.zip + .txt manifest
# After the user confirms the patch works, baseline is already updated
# by this script; commit patch-baseline.json with the change.
set -euo pipefail
NAME="${1:?usage: make-patch.sh <patch-name>}"
ROOT="$(cd "$(dirname "$0")" && pwd)"
OUT="$HOME/workspace/temp/v2rayn-multifile"
PATCH_DIR="$HOME/workspace/temp/v2rayn-patches"
mkdir -p "$PATCH_DIR"
rm -rf "$OUT"; mkdir -p "$OUT"
cd "$ROOT/v2rayN"
TMPDIR="$HOME/workspace/temp/dotnet-tmp" "$HOME/workspace/tools/dotnet/dotnet" publish \
  ./v2rayN.Desktop/v2rayN.Desktop.csproj -c Release -r win-x64 \
  -p:SelfContained=true -p:PublishSingleFile=false -o "$OUT" --nologo -v q
find "$OUT" -name '*.pdb' -delete
python3 - "$ROOT" "$OUT" "$PATCH_DIR" "$NAME" <<'PYEOF'
import hashlib, json, pathlib, sys, zipfile
root, out, patch_dir, name = map(pathlib.Path, sys.argv[1:5])
baseline_file = root / 'patch-baseline.json'
old = json.loads(baseline_file.read_text()) if baseline_file.exists() else {}
new = {}
for f in sorted(out.rglob('*')):
    if f.is_file():
        new[str(f.relative_to(out))] = hashlib.sha256(f.read_bytes()).hexdigest()
changed = [k for k, v in new.items() if old.get(k) != v]
deleted = [k for k in old if k not in new]
zip_path = patch_dir / f'{name}.zip'
with zipfile.ZipFile(zip_path, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for k in changed:
        z.write(out / k, k)
manifest = patch_dir / f'{name}.txt'
lines = [f'patch {name}', f'changed/new files: {len(changed)}'] + \
        [f'  {k}' for k in changed] + \
        ([f'deleted files (remove manually): {len(deleted)}'] +
         [f'  {k}' for k in deleted] if deleted else [])
manifest.write_text('\n'.join(lines) + '\n')
baseline_file.write_text(json.dumps(new, indent=1, sort_keys=True) + '\n')
print('\n'.join(lines))
print(f'zip: {zip_path} ({zip_path.stat().st_size/1048576:.1f} MB)')
PYEOF

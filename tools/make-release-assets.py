"""Prépare les fichiers qu'une release de Terminus doit publier à côté de Terminus.exe.

Usage : python tools/make-release-assets.py <dossier contenant Terminus.exe> <version, ex. 1.7.0>

Écrit dans ce dossier :
  SHA256SUMS.txt      « <sha256>  Terminus.exe » (le programme de mise à jour vérifie le fichier avec cette somme)
  release-notes.json  {"en": "...markdown...", "fr": "..."} lu depuis release-notes/<version>/<langue>.md
"""
import hashlib
import json
import pathlib
import sys

out = pathlib.Path(sys.argv[1])
version = sys.argv[2].lstrip("v")
root = pathlib.Path(__file__).resolve().parent.parent

exe = out / "Terminus.exe"
digest = hashlib.sha256(exe.read_bytes()).hexdigest()
(out / "SHA256SUMS.txt").write_text(f"{digest}  {exe.name}\n", encoding="utf-8", newline="\n")

notes = {}
for md in sorted((root / "release-notes" / version).glob("*.md")):
    notes[md.stem] = md.read_text(encoding="utf-8").strip()
if "en" not in notes:
    sys.exit(f"release-notes/{version}/en.md est obligatoire (texte de repli et corps de la release)")
(out / "release-notes.json").write_text(json.dumps(notes, ensure_ascii=False, indent=1), encoding="utf-8", newline="\n")
print(f"{exe.name} {digest} ; notes : {', '.join(notes)}")

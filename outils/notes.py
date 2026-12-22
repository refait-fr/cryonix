"""Tire de CHANGELOG.md le titre et la description d'une version.
Usage : notes.py CHANGELOG.md 2.6.2 dossier  ->  dossier/titre.txt et dossier/description.md"""
import pathlib
import re
import sys

log, version, out = sys.argv[1:4]
text = pathlib.Path(log).read_text(encoding="utf-8")
found = re.search(r"^## %s : (.+?)\n(.*?)(?=^## |\Z)" % re.escape(version), text, re.M | re.S)
if not found or not found.group(2).strip():
    sys.exit("CHANGELOG.md ne decrit pas la version %s (ligne attendue : ## %s : titre)" % (version, version))
folder = pathlib.Path(out)
folder.mkdir(parents=True, exist_ok=True)
(folder / "titre.txt").write_text(found.group(1).strip(), encoding="utf-8", newline="\n")
body = found.group(2).strip() + "\n\nAucun fichier du jeu n'est fourni. Il faut sa propre copie du jeu.\n"
(folder / "description.md").write_text(body, encoding="utf-8", newline="\n")

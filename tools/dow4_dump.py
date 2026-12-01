"""
DoW4 data dumper
----------------
Scans the Dawn of War IV asset bundles and extracts the gameplay data objects
(units, veterancy, research, upgrades, buffs, weapons, buildings, abilities ...)
into ONE compressed file: dow4_dump.jsonl.gz

Nothing in the game folder is changed. The script only reads.

Usage (in a terminal):
    py -m pip install UnityPy
    py dow4_dump.py "C:\\Program Files (x86)\\Steam\\steamapps\\common\\<DoW4 folder>"

Options:
    --max-gb 1.5     skip bundles larger than this (default 1.5 GB; the huge ones
                     are terrain/texture packs and need a lot of RAM)
    --all            no name filter: dump every data object (much bigger file)
"""
import argparse
import gc
import gzip
import json
import os
import re
import sys
import time

try:
    import UnityPy
except ImportError:
    sys.exit("UnityPy is missing. Install it with:  py -m pip install UnityPy")

# Name prefixes of gameplay data objects we care about
PREFIXES = (
    "unit_", "vet_", "res_", "upg_", "buff_", "wpn_", "weapon_", "bdg_", "abi_",
    "con_", "md_", "skl_", "strat_", "tls_", "crsd_", "battle_slot_", "item_",
    "wargear_", "squad_", "model_", "veh_", "vehicle_", "ord_",
)
NAME_RX = re.compile(r"(cost|upgrade|research|veteran|wargear|config|balance)", re.I)


def wanted(name, dump_all):
    if not name:
        return False
    if dump_all:
        return True
    low = name.lower()
    return low.startswith(PREFIXES) or bool(NAME_RX.search(name))


def find_bundles(root):
    for dirpath, _, files in os.walk(root):
        for f in files:
            if f.endswith(".bundle"):
                p = os.path.join(dirpath, f)
                yield p, os.path.getsize(p)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("game_folder", help="Dawn of War IV install folder")
    ap.add_argument("--max-gb", type=float, default=1.5)
    ap.add_argument("--all", action="store_true")
    ap.add_argument("--out", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "dow4_dump.jsonl.gz"))
    a = ap.parse_args()

    if not os.path.isdir(a.game_folder):
        sys.exit(f"Folder not found: {a.game_folder}")

    bundles = sorted(find_bundles(a.game_folder), key=lambda x: x[1])
    if not bundles:
        sys.exit("No .bundle files found. Is this the right folder?")
    limit = a.max_gb * 1024 ** 3
    todo = [b for b in bundles if b[1] <= limit]
    skipped = [b for b in bundles if b[1] > limit]
    print(f"{len(bundles)} bundles found, {len(todo)} will be scanned, {len(skipped)} skipped (> {a.max_gb} GB)")

    n_obj = 0
    errors = []
    t0 = time.time()
    with gzip.open(a.out, "wt", encoding="utf-8") as out:
        # header line with version info
        ver = ""
        vt = os.path.join(a.game_folder, "version.txt")
        if os.path.isfile(vt):
            ver = open(vt, encoding="utf-8", errors="replace").read().strip()
        out.write(json.dumps({"_header": True, "game_version": ver,
                              "skipped": [os.path.relpath(p, a.game_folder) for p, _ in skipped]}) + "\n")

        for i, (path, size) in enumerate(todo, 1):
            rel = os.path.relpath(path, a.game_folder)
            print(f"[{i}/{len(todo)}] {rel}  ({size / 1e6:.1f} MB)", flush=True)
            try:
                env = UnityPy.load(path)
                for obj in env.objects:
                    if obj.type.name != "MonoBehaviour":
                        continue
                    try:
                        name = obj.peek_name()
                    except Exception:
                        continue
                    if not wanted(name, a.all):
                        continue
                    try:
                        data = obj.read_typetree()
                    except Exception as e:
                        errors.append(f"{rel} {name}: {e}")
                        continue
                    out.write(json.dumps({"bundle": rel, "path_id": obj.path_id,
                                          "name": name, "data": data}, default=str) + "\n")
                    n_obj += 1
            except Exception as e:
                errors.append(f"{rel}: {e}")
            finally:
                env = None
                gc.collect()

    print(f"\nDone in {time.time() - t0:.0f} s: {n_obj} objects written to\n  {a.out}")
    print(f"  file size: {os.path.getsize(a.out) / 1e6:.1f} MB")
    if errors:
        log = a.out + ".errors.txt"
        open(log, "w", encoding="utf-8").write("\n".join(errors))
        print(f"  {len(errors)} errors, see {log}")
    if skipped:
        print(f"  skipped {len(skipped)} very large bundles (use --max-gb to include them)")


if __name__ == "__main__":
    main()

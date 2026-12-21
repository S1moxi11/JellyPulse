#!/usr/bin/env python3
"""JellyPulse release helper (used by .github/workflows/build.yml, works locally too).

  python3 scripts/release.py version [--tag v1.2.3]
      Prints the 4-part version (from the tag, else from build.yaml).

  python3 scripts/release.py package --version 1.2.3.0 --publish-dir publish --out dist
      Creates dist/jellypulse_<version>.zip (JellyPulse.dll + meta.json) and prints its MD5.

  python3 scripts/release.py manifest --version 1.2.3.0 --checksum <md5> --url <zip url> [--changelog "..."]
      Adds (or replaces) the version in manifest.json, newest first.

No third-party dependency (no PyYAML needed).
"""
import argparse
import datetime as dt
import hashlib
import json
import os
import re
import sys
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def read_build_yaml():
    """Minimal reader for the flat build.yaml (scalars, folded '>' blocks, simple lists)."""
    data, key, block = {}, None, None
    with open(os.path.join(ROOT, "build.yaml"), encoding="utf-8") as fh:
        for raw in fh:
            line = raw.rstrip("\n")
            if not line.strip() or line.lstrip().startswith("#") or line.strip() == "---":
                continue
            top = re.match(r"^([A-Za-z][\w]*):\s*(.*)$", line)
            if top:
                key, value = top.group(1), top.group(2).strip()
                if value in (">", "|"):
                    block, data[key] = key, ""
                elif value == "":
                    block, data[key] = None, []
                else:
                    quoted = len(value) >= 2 and value[0] == value[-1] == '"'
                    block, data[key] = None, (value[1:-1].replace('\\"', '"') if quoted else value)
                continue
            if isinstance(data.get(key), list) and line.strip().startswith("- "):
                data[key].append(line.strip()[2:].strip('"'))
            elif block:
                data[block] = (data[block] + " " + line.strip()).strip()
    return data


def four_parts(version):
    parts = [p for p in re.split(r"[.]", version.lstrip("vV")) if p != ""]
    parts = (parts + ["0", "0", "0", "0"])[:4]
    if not all(p.isdigit() for p in parts):
        sys.exit(f"Invalid version: {version}")
    return ".".join(str(int(p)) for p in parts)


def cmd_version(args):
    tag = args.tag or ""
    print(four_parts(tag) if tag.startswith(("v", "V")) else four_parts(read_build_yaml()["version"]))


def cmd_package(args):
    meta = read_build_yaml()
    os.makedirs(args.out, exist_ok=True)
    zip_path = os.path.join(args.out, f"jellypulse_{args.version}.zip")
    plugin_meta = {
        "category": meta.get("category", "General"),
        "changelog": meta.get("changelog", ""),
        "description": meta.get("description", ""),
        "guid": meta["guid"],
        "name": meta["name"],
        "overview": meta.get("overview", ""),
        "owner": meta.get("owner", ""),
        "targetAbi": meta["targetAbi"],
        "timestamp": dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "version": args.version,
        "status": "Active",
        "autoUpdate": True,
        "assemblies": [],
    }
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as zf:
        for artifact in meta.get("artifacts", ["JellyPulse.dll"]):
            src = os.path.join(args.publish_dir, artifact)
            if not os.path.isfile(src):
                sys.exit(f"Missing artifact: {src}")
            zf.write(src, artifact)
        zf.writestr("meta.json", json.dumps(plugin_meta, indent=2))
    with open(zip_path, "rb") as fh:
        md5 = hashlib.md5(fh.read()).hexdigest()
    with open(zip_path + ".md5", "w", encoding="utf-8") as fh:
        fh.write(md5 + "\n")
    print(md5)


def cmd_manifest(args):
    meta = read_build_yaml()
    path = os.path.join(ROOT, "manifest.json")
    with open(path, encoding="utf-8") as fh:
        manifest = json.load(fh)
    plugin = next((p for p in manifest if p.get("guid") == meta["guid"]), None)
    if plugin is None:
        plugin = {"guid": meta["guid"], "versions": []}
        manifest.append(plugin)
    plugin.update({
        "name": meta["name"],
        "description": meta.get("description", ""),
        "overview": meta.get("overview", ""),
        "owner": meta.get("owner", ""),
        "category": meta.get("category", "General"),
    })
    plugin.setdefault("imageUrl", "")
    versions = [v for v in plugin.get("versions", []) if v.get("version") != args.version]
    versions.insert(0, {
        "version": args.version,
        "changelog": args.changelog or meta.get("changelog", ""),
        "targetAbi": meta["targetAbi"],
        "sourceUrl": args.url,
        "checksum": args.checksum,
        "timestamp": dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
    })
    versions.sort(key=lambda v: [int(x) for x in v["version"].split(".")], reverse=True)
    plugin["versions"] = versions
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(manifest, fh, indent=2, ensure_ascii=False)
        fh.write("\n")
    print(f"manifest.json: {meta['name']} {args.version} -> {args.url}")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="command", required=True)

    p = sub.add_parser("version")
    p.add_argument("--tag")
    p.set_defaults(func=cmd_version)

    p = sub.add_parser("package")
    p.add_argument("--version", required=True)
    p.add_argument("--publish-dir", required=True)
    p.add_argument("--out", default="dist")
    p.set_defaults(func=cmd_package)

    p = sub.add_parser("manifest")
    p.add_argument("--version", required=True)
    p.add_argument("--checksum", required=True)
    p.add_argument("--url", required=True)
    p.add_argument("--changelog")
    p.set_defaults(func=cmd_manifest)

    args = parser.parse_args()
    args.func(args)


if __name__ == "__main__":
    main()

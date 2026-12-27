#!/usr/bin/env python3
"""Adds a version to manifest.json.

Usage: update_manifest.py VERSION ZIP CHANGELOG_FILE OWNER/REPOSITORY
"""
import datetime
import hashlib
import json
import pathlib
import sys

version, archive, changelog, repository = sys.argv[1:]
path = pathlib.Path(__file__).parent.parent / "manifest.json"
manifest = json.loads(path.read_text(encoding="utf-8"))
versions = [entry for entry in manifest[0]["versions"] if entry["version"] != version]
versions.append({
    "version": version,
    "changelog": pathlib.Path(changelog).read_text(encoding="utf-8").strip(),
    "targetAbi": "12.0.0.0",
    "sourceUrl": f"https://github.com/{repository}/releases/download/v{version}/catfin_{version}.zip",
    # Jellyfin checks downloads against MD5.
    "checksum": hashlib.md5(pathlib.Path(archive).read_bytes()).hexdigest(),
    "timestamp": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
})
versions.sort(key=lambda entry: [int(part) for part in entry["version"].split(".")], reverse=True)
manifest[0]["versions"] = versions
path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

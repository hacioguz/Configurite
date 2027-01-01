#!/usr/bin/env python3
# EN: Writes a software bill of materials (CycloneDX 1.6, JSON) next to every package in a folder.
#     The list comes from packages.lock.json, the same file the packages were restored from, so it
#     holds exact versions and indirect dependencies too. Uses only the Python standard library.
# TR: Bir klasördeki her paketin yanına yazılım malzeme listesi (CycloneDX 1.6, JSON) yazar. Liste,
#     paketlerin geri yüklendiği packages.lock.json dosyasından gelir; bu yüzden kesin sürümleri ve
#     dolaylı bağımlılıkları da içerir. Yalnız Python standart kütüphanesini kullanır.
#
# Usage: scripts/make-sbom.py out

import datetime
import hashlib
import json
import re
import subprocess
import sys
import uuid
import zipfile
from pathlib import Path
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parent.parent


def purl(name, version):
    return f"pkg:nuget/{name}@{version}"


def read_package(path):
    """EN: Name, version, target framework and, for a tool, the libraries packed inside it.
    TR: Ad, sürüm, hedef framework ve bir araçsa içine paketlenmiş kütüphaneler."""
    with zipfile.ZipFile(path) as package:
        names = package.namelist()
        nuspec = ElementTree.fromstring(package.read(next(n for n in names if n.endswith(".nuspec"))))
        info = {e.tag.split("}")[-1]: e for e in nuspec.iter()}
        frameworks = {m[1] for n in names if (m := re.match(r"(?:lib|tools)/(net[\d.]+)/", n))}
        bundled = set()
        for name in names:
            if name.endswith(".deps.json"):
                for library in json.loads(package.read(name))["libraries"]:
                    bundled.add(tuple(library.split("/")))
    if len(frameworks) != 1:
        raise SystemExit(f"{path.name}: expected one target framework, found {sorted(frameworks)}")
    return info, frameworks.pop(), bundled


def commit_time():
    """EN: The commit date, so the same commit always gives the same file.
    TR: Commit tarihi; böylece aynı commit her zaman aynı dosyayı verir."""
    seconds = subprocess.run(
        ["git", "log", "-1", "--format=%ct"], cwd=ROOT, capture_output=True, text=True, check=True
    ).stdout
    return datetime.datetime.fromtimestamp(int(seconds), datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def make_sbom(path, timestamp):
    info, framework, bundled = read_package(path)
    name, version = info["id"].text, info["version"].text
    lock = json.loads((ROOT / "src" / name / "packages.lock.json").read_text())["dependencies"][framework]

    # EN: The lock file writes our own projects in lower case and without a version; they are
    #     released together, so they share this package's version.
    # TR: Kilit dosyası kendi projelerimizi küçük harfle ve sürümsüz yazar; birlikte
    #     yayınlandıkları için bu paketin sürümünü taşırlar.
    projects = {p.name.lower(): p.name for p in (ROOT / "src").iterdir()}
    resolved = {
        key.lower(): (projects[key.lower()], version) if entry["type"] == "Project" else (key, entry["resolved"])
        for key, entry in lock.items()
    }

    if bundled and bundled != {(name, version), *resolved.values()}:
        raise SystemExit(f"{path.name}: lock file and package differ: {sorted(bundled ^ {(name, version), *resolved.values()})}")

    def references(names):
        return sorted(purl(*resolved[n.lower()]) for n in names)

    components = []
    for key, entry in lock.items():
        item_name, item_version = resolved[key.lower()]
        reference = purl(item_name, item_version)
        component = {
            "type": "library",
            "bom-ref": reference,
            "name": item_name,
            "version": item_version,
            "purl": reference,
        }
        if "contentHash" in entry:
            component["properties"] = [{"name": "configurite:nuget:contentHash", "value": entry["contentHash"]}]
        components.append(component)

    own = purl(name, version)
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    repository = info["repository"]
    return {
        "$schema": "http://cyclonedx.org/schema/bom-1.6.schema.json",
        "bomFormat": "CycloneDX",
        "specVersion": "1.6",
        "serialNumber": f"urn:uuid:{uuid.uuid5(uuid.NAMESPACE_URL, own + '#' + digest)}",
        "version": 1,
        "metadata": {
            "timestamp": timestamp,
            "tools": {"components": [{"type": "application", "name": "make-sbom.py", "group": "Configurite"}]},
            "supplier": {"name": info["authors"].text},
            "component": {
                "type": "application" if bundled else "library",
                "bom-ref": own,
                "name": name,
                "version": version,
                "purl": own,
                "hashes": [{"alg": "SHA-256", "content": digest}],
                "licenses": [{"license": {"id": info["license"].text}}],
                "externalReferences": [
                    {"type": "vcs", "url": repository.get("url"), "comment": f"commit {repository.get('commit')}"}
                ],
                "properties": [{"name": "configurite:targetFramework", "value": framework}],
            },
        },
        "components": sorted(components, key=lambda c: c["bom-ref"].lower()),
        "dependencies": [
            {"ref": own, "dependsOn": references(k for k, e in lock.items() if e["type"] in ("Direct", "Project"))}
        ]
        + sorted(
            (
                {"ref": purl(*resolved[key.lower()]), "dependsOn": references(entry.get("dependencies", {}))}
                for key, entry in lock.items()
            ),
            key=lambda d: d["ref"].lower(),
        ),
    }


def main():
    if len(sys.argv) != 2:
        raise SystemExit("usage: make-sbom.py <folder with .nupkg files>")
    packages = sorted(Path(sys.argv[1]).glob("*.nupkg"))
    if not packages:
        raise SystemExit(f"no .nupkg file in {sys.argv[1]}")
    timestamp = commit_time()
    for path in packages:
        sbom = make_sbom(path, timestamp)
        target = path.with_name(path.name.removesuffix(".nupkg") + ".cdx.json")
        target.write_text(json.dumps(sbom, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        print(f"  {target.name}: {len(sbom['components'])} components")


if __name__ == "__main__":
    main()

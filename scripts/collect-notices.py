#!/usr/bin/env python3
"""Collect local dependency license texts and metadata without rebuilding native code."""

import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import xml.etree.ElementTree as ET


def copy_notices(source, destination):
    copied = []
    pattern = re.compile(r"^(licen[cs]e|copying|notice|third[-_]?party[-_]?notices|ofl|copyright)([._-]|$)", re.I)
    for directory, children, files in os.walk(source):
        children[:] = [name for name in children if name not in (".git", "target", "bin", "obj")]
        relative = Path(directory).relative_to(source)
        license_folder = any(part.lower() in ("licenses", "licences") for part in relative.parts)
        for name in files:
            if not pattern.match(name) and not license_folder:
                continue
            path = Path(directory) / name
            target = destination / relative / name
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(path, target)
            copied.append(str(target.relative_to(destination)))
    return sorted(copied)


def nuget_inventory(assets, output):
    entries = []
    for identity, library in sorted(assets["libraries"].items()):
        if library.get("type") != "package":
            continue
        package = next((Path(folder) / library["path"] for folder in assets["packageFolders"]
                        if (Path(folder) / library["path"]).is_dir()), None)
        if package is None:
            raise FileNotFoundError("Restore the NuGet package before collecting notices: " + identity)
        nuspec = next(package.glob("*.nuspec"))
        fields = {element.tag.split("}")[-1]: element.text or ""
                  for element in ET.parse(nuspec).getroot().iter()}
        folder = output / "nuget" / identity.replace("/", "-")
        notices = copy_notices(package, folder)
        folder.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(nuspec, folder / nuspec.name)
        entries.append({"package": identity, "license": fields.get("license"),
                        "licenseUrl": fields.get("licenseUrl"), "copyright": fields.get("copyright"),
                        "authors": fields.get("authors"), "notices": notices})
    return entries


def cargo_inventory(project, root_package, target, cargo, output):
    metadata = json.loads(subprocess.check_output([
        cargo, "metadata", "--manifest-path", str(project / "Cargo.toml"),
        "--locked", "--offline", "--format-version", "1", "--filter-platform", target
    ], text=True))
    packages = {package["id"]: package for package in metadata["packages"]}
    nodes = {node["id"]: node for node in metadata["resolve"]["nodes"]}
    queue = [package["id"] for package in packages.values() if package["name"] == root_package]
    if len(queue) != 1:
        raise ValueError("Expected one native library root package: " + root_package)
    visited = set()
    while queue:
        identifier = queue.pop()
        if identifier in visited:
            continue
        visited.add(identifier)
        for dependency in nodes[identifier]["deps"]:
            if any(kind["kind"] != "dev" for kind in dependency["dep_kinds"]):
                queue.append(dependency["pkg"])
    entries = []
    for identifier in sorted(visited):
        package = packages[identifier]
        name = package["name"] + "-" + package["version"]
        folder = output / "rust" / name
        notices = copy_notices(Path(package["manifest_path"]).parent, folder)
        if not notices and package["source"] is None:
            folder.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(project / "LICENSE", folder / "LICENSE")
            notices = ["LICENSE"]
        entries.append({"package": name, "license": package["license"], "authors": package["authors"], "source": package["source"],
                        "repository": package["repository"], "notices": notices})
    return entries


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--assets", type=Path, required=True)
    parser.add_argument("--sources", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--rid", choices=("osx-arm64", "osx-x64"), default="osx-arm64")
    parser.add_argument("--cargo", default="cargo")
    arguments = parser.parse_args()
    if arguments.output.exists():
        raise FileExistsError("Choose a new notices output directory.")
    arguments.output.mkdir(parents=True)
    sources = arguments.sources.resolve()
    output = arguments.output.resolve()
    notes = {"scope": "NuGet restore inventory, including build/other-platform packages; native Rust normal/build dependency closures with dev dependencies excluded.",
             "nuget": nuget_inventory(json.loads(arguments.assets.read_text()), output), "native": {}}
    target = "aarch64-apple-darwin" if arguments.rid == "osx-arm64" else "x86_64-apple-darwin"
    for repository, root_package in (("Sonatry.Core", "sonatry-core-ffi"), ("Sonatry.Data", "sonatry-data")):
        notes["native"][repository] = cargo_inventory(sources / repository, root_package, target, arguments.cargo, output)
    for repository in ("Sonatry.Core", "Sonatry.Data", "Sonatry.Net", "Sonatry.Plugins", "Sonatry.NoteTaker"):
        directory = output / "sonatry" / repository
        directory.mkdir(parents=True)
        shutil.copyfile(sources / repository / "LICENSE", directory / "LICENSE")
    directory = output / "sonatry" / "Sonatry.Capture.MacOS"
    directory.mkdir()
    shutil.copyfile(sources / "Sonatry.Core" / "LICENSE", directory / "LICENSE")
    copy_notices(sources / "Sonatry.Core" / "crates" / "sherpa-runtime" / "upstream", output / "native" / "sherpa-onnx")
    shutil.copytree(sources / "Sonatry.NoteTaker" / "packaging" / "licenses", output / "upstream")
    sherpa_runtime = next((entry["package"] for entry in notes["nuget"]
                           if entry["package"].lower().startswith("org.k2fsa.sherpa.onnx.runtime." + arguments.rid + "/")), None)
    if sherpa_runtime is None:
        raise ValueError("The restore inventory is missing the Sherpa runtime for " + arguments.rid)
    notes["remainingReleaseGaps"] = [{"component": "ONNX Runtime bundled by " + sherpa_runtime,
        "binaryVersion": "1.28.2", "license": "MIT", "upstreamNotice": "https://github.com/microsoft/onnxruntime/blob/main/ThirdPartyNotices.txt",
        "status": "The producer package contains license metadata but no complete ONNX Runtime notice. Direct upstream raw/API fetch returned404; reconcile the notice for this binary before public redistribution."}]
    notes["metadataOnlyRustNotices"] = sorted({entry["package"] for entries in notes["native"].values() for entry in entries if not entry["notices"]})
    (output / "inventory.json").write_text(json.dumps(notes, ensure_ascii=False, indent=2) + "\n")
    (output / "README.txt").write_text(
        "Sonatry includes third-party software. License texts and notices copied from local dependency sources are stored here.\n"
        "inventory.json records package-declared licenses, copyright and source information.\n"
        "Rust entries include normal/build dependency closures; NuGet entries also include build and other-platform dependencies.\n"
        "Whisper/ggml notices are included under the whisper-rs-sys tree; Sherpa's C API license is under native/.\n"
        "See remainingReleaseGaps in inventory.json: this private test bundle is not a public release.\n")
    print("Collected notices for", len(notes["nuget"]), "NuGet packages and",
          sum(len(packages) for packages in notes["native"].values()), "native Rust dependency entries.")


if __name__ == "__main__":
    main()

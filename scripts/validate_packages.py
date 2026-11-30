#!/usr/bin/env python3
"""Validates the built packages and writes SHA256SUMS next to them.

Usage: scripts/validate_packages.py <package directory> <expected commit> [version]
"""
import hashlib
import io
import pathlib
import sys
import xml.etree.ElementTree as ET
import zipfile

PREFIX = "Zolab.AspNetCore.Authentication."
REPOSITORY = "https://github.com/z0rimo/AspNetCore"
# Package -> internal dependencies. Nothing else may be depended on.
PACKAGES = {PREFIX + "OAuth": [], PREFIX + "Kakao": [PREFIX + "OAuth"], PREFIX + "Naver": [PREFIX + "OAuth"]}

errors = []


def check(condition, message):
    if not condition:
        errors.append(message)


def metadata(archive, package_id):
    root = ET.fromstring(archive.read(package_id + ".nuspec"))
    for element in root.iter():
        element.tag = element.tag.split("}")[-1]
    return root.find("metadata")


def payload(archive):
    """Entries other than the packaging bookkeeping."""
    return {n for n in archive.namelist()
            if not n.startswith(("_rels/", "package/")) and n != "[Content_Types].xml" and not n.endswith(".nuspec")}


def check_package(directory, package_id, version, commit):
    nupkg = directory / f"{package_id}.{version}.nupkg"
    snupkg = directory / f"{package_id}.{version}.snupkg"
    assembly = f"lib/net10.0/{package_id}"

    with zipfile.ZipFile(nupkg) as archive:
        meta = metadata(archive, package_id)
        text = lambda name: (meta.findtext(name) or "").strip()
        check(text("id") == package_id, f"{package_id}: id")
        check(text("version") == version, f"{package_id}: version")
        check(text("authors") == "zorimo", f"{package_id}: authors")
        check(len(text("description")) > 20, f"{package_id}: description")
        check(text("projectUrl") == REPOSITORY, f"{package_id}: projectUrl")
        check(text("readme") == "README.md", f"{package_id}: readme metadata")
        licence = meta.find("license")
        check(licence is not None and licence.get("type") == "expression" and licence.text == "MIT",
              f"{package_id}: license")
        repository = meta.find("repository")
        check(repository is not None and repository.get("type") == "git" and repository.get("url") == REPOSITORY
              and repository.get("commit") == commit, f"{package_id}: repository metadata or commit")

        groups = meta.findall("dependencies/group")
        check([g.get("targetFramework") for g in groups] == ["net10.0"], f"{package_id}: dependency groups")
        found = sorted((d.get("id"), d.get("version")) for d in meta.findall("dependencies/group/dependency"))
        expected = sorted((d, version) for d in PACKAGES[package_id])
        check(found == expected, f"{package_id}: dependencies {found}, expected {expected}")
        frameworks = [f.get("name") for f in meta.findall("frameworkReferences/group/frameworkReference")]
        check(frameworks == ["Microsoft.AspNetCore.App"], f"{package_id}: framework references {frameworks}")

        expected_files = {"README.md", assembly + ".dll", assembly + ".xml"}
        check(payload(archive) == expected_files, f"{package_id}: contents {sorted(payload(archive))}")
        if expected_files <= payload(archive):
            check(archive.read("README.md").decode("utf-8-sig").startswith("# " + package_id),
                  f"{package_id}: README heading")
            members = ET.parse(io.BytesIO(archive.read(assembly + ".xml"))).findall("members/member")
            check(len(members) > 0, f"{package_id}: XML documentation is empty")

    with zipfile.ZipFile(snupkg) as archive:
        meta = metadata(archive, package_id)
        check(meta.findtext("version") == version, f"{package_id}: symbol package version")
        check(payload(archive) == {assembly + ".pdb"}, f"{package_id}: symbol contents {sorted(payload(archive))}")
        if assembly + ".pdb" in archive.namelist():
            pdb = archive.read(assembly + ".pdb")
            check(pdb[:4] == b"BSJB", f"{package_id}: not a portable PDB")
            link = f"https://raw.githubusercontent.com/z0rimo/AspNetCore/{commit}/*".encode()
            check(link in pdb, f"{package_id}: SourceLink does not point at {commit}")


def main():
    directory, commit = pathlib.Path(sys.argv[1]), sys.argv[2]
    version = sys.argv[3] if len(sys.argv) > 3 else "0.1.0"

    expected = {f"{p}.{version}.{e}" for p in PACKAGES for e in ("nupkg", "snupkg")}
    found = {f.name for f in directory.iterdir() if f.suffix in (".nupkg", ".snupkg")}
    check(found == expected, f"package set: unexpected {sorted(found - expected)}, missing {sorted(expected - found)}")
    if found == expected:
        for package_id in PACKAGES:
            check_package(directory, package_id, version, commit)

    if errors:
        print("\n".join("FAIL " + e for e in errors))
        return 1

    sums = "".join(f"{hashlib.sha256((directory / n).read_bytes()).hexdigest()}  {n}\n" for n in sorted(expected))
    (directory / "SHA256SUMS").write_text(sums)
    print(sums + f"All checks passed for {len(expected)} packages, version {version}, commit {commit}.")
    return 0


if __name__ == "__main__":
    sys.exit(main())

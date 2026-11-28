"""Report XML documentation gaps in the selected managed package builds."""

import argparse
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from documentation_index import discover_packable_projects


ROOT = Path(__file__).resolve().parents[1]
TOOL = ROOT / "src/Tools/XmlDocCoverage/XmlDocCoverage.csproj"


def dotnet(*arguments):
    result = subprocess.run(
        ["dotnet", *arguments], cwd=ROOT, capture_output=True,
        encoding="utf-8", errors="replace",
    )
    if result.returncode:
        details = (result.stdout + result.stderr).strip()
        raise RuntimeError(details or f"dotnet exited with {result.returncode}")
    return result.stdout


def select(values, requested, label):
    selected = {value.casefold() for value in requested or values}
    unknown = selected.difference(value.casefold() for value in values)
    if unknown:
        raise ValueError(f"Unknown {label}: {', '.join(sorted(unknown))}. Available: {', '.join(sorted(values))}")
    return {value for value in values if value.casefold() in selected}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", nargs="+")
    parser.add_argument("--framework", nargs="+")
    parser.add_argument("--kind", nargs="+", default=["Type", "Method", "Property", "Event"])
    parser.add_argument("--visibility", default="Public", type=str.lower, choices=["public", "all"])
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()
    projects = discover_packable_projects(ROOT)
    # This deployment-only package has no managed reference assembly or XML contract.
    projects.pop("NekoLib.Watchdog.Host", None)
    packages = select(projects, args.package, "package")
    available_frameworks = {tfm for p in packages for tfm in projects[p].target_frameworks}
    frameworks = select(available_frameworks, args.framework, "framework")
    kinds = select({"Type", "Method", "Property", "Event", "Field", "All"}, args.kind, "kind")
    if not packages or not frameworks:
        raise ValueError("No managed package targets found.")

    dotnet("build", TOOL, "-c", "Release", "--nologo", "-v:q")
    helper = TOOL.parent / "bin/Release/net9.0/XmlDocCoverage.dll"
    report = {"checked": 0, "missingCount": 0, "targets": [], "missing": []}
    with tempfile.TemporaryDirectory() as temporary:
        manifest = Path(temporary) / "build.json"
        for package in sorted(packages):
            project = projects[package]
            targets = [tfm for tfm in project.target_frameworks if tfm in frameworks]
            if not targets:
                continue
            # Restore the whole project graph so a Windows target can reference a
            # library with a different, compatible target such as net9.0.
            dotnet("restore", project.project_path, "--verbosity", "quiet", "-p:Configuration=Release")
            for tfm in targets:
                dotnet(
                    "msbuild", project.project_path, "-nologo", "-verbosity:quiet",
                    "-target:Build", "-property:Configuration=Release",
                    f"-property:TargetFramework={tfm}", "-getItem:Compile,ReferencePath",
                    "-getProperty:TargetPath,DefineConstants,LangVersion,MSBuildProjectDirectory,"
                    "AssemblyName,IntermediateOutputPath,DocumentationFile",
                    f"-getResultOutputFile:{manifest}",
                )
                result = json.loads(dotnet(helper, ROOT, manifest, ",".join(sorted(kinds)), args.visibility))
                missing = result["missing"]
                report["checked"] += result["checked"]
                target = {"package": package, "framework": tfm}
                report["targets"].append({**target, "checked": result["checked"], "missingCount": len(missing)})
                report["missing"].extend({**target, **item} for item in missing)
    report["missingCount"] = len(report["missing"])
    if args.json:
        print(json.dumps(report, indent=2))
    else:
        for item in report["missing"]:
            print(f"{item['file']}:{item['line']}  [{item['package']} {item['framework']}]  "
                  f"{item['id']}  ({item['reason']})")
        print(f"{report['missingCount']} gaps / {report['checked']} declarations "
              f"across {len(report['targets'])} package targets.")
    return 1 if report["missingCount"] else 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, RuntimeError, ValueError) as exc:
        print(f"XML coverage failed: {exc}", file=sys.stderr)
        sys.exit(2)

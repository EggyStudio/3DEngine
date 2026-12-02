#!/usr/bin/env python3
"""Reads Metal's side of a failed compile on macOS, where MoltenVK says Metal's error code alone.

    build/metal-compile.py --results 3DEngine.Tests/TestResults --since "$(date '+%Y-%m-%d %H:%M:%S')"

Into a folder named metal under the results it writes the lines MTLCompilerService, the process
that compiles Metal's shaders, gave the unified log from the time given on, and copies each crash
report of the service and each jetsam report naming it from the diagnostic reports folders. It
then finds the first test, by the time each started, whose message says a pipeline's compile
failed, as build/test.py reads it, and runs it alone with MVK_CONFIG_SHADER_DUMP_DIR set, which
MoltenVK reads once for a process, so the dump holds that test's shaders alone. The engine's
pipeline cache is moved aside first, since MoltenVK reads the shaders it converted before from it
and dumps none of those. Each compute shader dumped whose SPIR-V is the split cascades' in the
engine's shader cache, or each one where none is, is compiled with xcrun metal, and its time, its
exit code and what the compiler said are written beside it, which a failed compile at run time
does not show. It writes summary.txt in the folder, prints it, and exits 0 whatever it found,
since it runs where the tests already failed.
"""

import argparse
import glob
import os
import shutil
import signal
import subprocess
import sys
import time
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
# The words of a test's message where a pipeline's compile failed, as build/test.py reads them.
COMPILE_FAILED = "pipeline compile failed"
SERVICE = "MTLCompilerService"
CACHE = os.path.expanduser("~/Library/Caches/3DEngine")
REPORTS = [os.path.expanduser("~/Library/Logs/DiagnosticReports"), "/Library/Logs/DiagnosticReports"]
# The split cascades' kernel as the engine's shader cache names its SPIR-V.
SPLIT = "gi_split."
RUN_MINUTES = 10
COMPILE_SECONDS = 300


def service_log(out, since):
    """The compiler service's lines in the unified log since the time given, written to a file."""
    path = os.path.join(out, "compiler-service.log")
    with open(path, "w", encoding="utf-8") as f:
        done = subprocess.run(["log", "show", "--style", "compact", "--info", "--start", since, "--predicate", f'process == "{SERVICE}"'],
                              stdout=f, stderr=subprocess.STDOUT, timeout=600)
    with open(path, encoding="utf-8", errors="replace") as f:
        lines = sum(1 for _ in f)
    return f"{lines:,} lines of {SERVICE} in the unified log since {since}, exit code {done.returncode}, in compiler-service.log"


def reports(out, since):
    """Copies the service's crash reports and the jetsam reports naming it, written since the time given."""
    after = time.mktime(time.strptime(since, "%Y-%m-%d %H:%M:%S"))
    copied = []
    for folder in REPORTS:
        for path in sorted(glob.glob(os.path.join(folder, "*"))):
            name = os.path.basename(path)
            try:
                if os.path.getmtime(path) < after:
                    continue
                if SERVICE not in name:
                    if not name.startswith("JetsamEvent"):
                        continue
                    with open(path, encoding="utf-8", errors="replace") as f:
                        if SERVICE not in f.read():
                            continue
                os.makedirs(os.path.join(out, "reports"), exist_ok=True)
                shutil.copy(path, os.path.join(out, "reports", name))
                copied.append(name)
            except OSError:
                continue
    return f"{len(copied)} report{'s' if len(copied) != 1 else ''} of {SERVICE} copied to reports" + (f", {', '.join(copied)}" if copied else "")


def first_failed_compile(results):
    """The first test, by the time each started, whose message says a pipeline's compile failed, or None."""
    failed = []
    for path in glob.glob(os.path.join(results, "results*.trx")):
        try:
            run_ = ET.parse(path).getroot()
        except (OSError, ET.ParseError):
            continue
        for result in run_.iterfind("t:Results/t:UnitTestResult", NS):
            message = result.findtext("t:Output/t:ErrorInfo/t:Message", default="", namespaces=NS)
            if result.get("outcome") == "Failed" and COMPILE_FAILED in message:
                failed.append((result.get("startTime", ""), result.get("testName", "?")))
    return min(failed)[1] if failed else None


def run_alone(test, out, project, dotnet):
    """Runs the test's method alone with MoltenVK's shaders dumped, the engine's pipeline cache moved aside."""
    pipelines = os.path.join(CACHE, "pipelines")
    if os.path.isdir(pipelines):
        aside = pipelines + "-before-the-dump"
        shutil.rmtree(aside, ignore_errors=True)
        os.replace(pipelines, aside)
    method = test.split("(")[0]
    command = [dotnet, "test", project, "--no-build", "--filter", f"FullyQualifiedName={method}",
               "--results-directory", os.path.join(out, "run"), "--logger", "trx;LogFileName=alone.trx"]
    environment = dict(os.environ, MVK_CONFIG_SHADER_DUMP_DIR=os.path.join(out, "shaders"))
    with open(os.path.join(out, "run.txt"), "w", encoding="utf-8") as f:
        process = subprocess.Popen(command, cwd=ROOT, env=environment, stdout=f, stderr=subprocess.STDOUT, start_new_session=True)
        try:
            ended = f"exit code {process.wait(timeout=RUN_MINUTES * 60)}"
        except subprocess.TimeoutExpired:
            os.killpg(process.pid, signal.SIGKILL)
            process.wait()
            ended = f"ended at its limit of {RUN_MINUTES} minutes"
    return f"`{method}` ran alone with the shaders dumped, {ended}, its output in run.txt"


def cached_names():
    """The engine's cached SPIR-V by its bytes, as the file name each is cached by."""
    names = {}
    for path in sorted(glob.glob(os.path.join(CACHE, "shaders", "**", "*.spv"), recursive=True)):
        try:
            with open(path, "rb") as f:
                names.setdefault(f.read(), os.path.basename(path))
        except OSError:
            continue
    return names


def compile_dumped(out):
    """Compiles the split's dumped compute shaders, or every one dumped where none is the split's, a line each."""
    names = cached_names()
    dumped = []
    for spv in sorted(glob.glob(os.path.join(out, "shaders", "shader-cs-*.spv"))):
        with open(spv, "rb") as f:
            dumped.append((os.path.splitext(spv)[0], names.get(f.read(), "a shader the cache does not hold")))
    split = [(stem, name) for stem, name in dumped if name.startswith(SPLIT)]
    lines = [f"{len(dumped)} compute shaders dumped, {len(split)} of them the split's"]
    version = subprocess.run(["xcrun", "-sdk", "macosx", "metal", "--version"], capture_output=True, text=True, errors="replace")
    lines.append("xcrun metal " + ((version.stdout or version.stderr).splitlines() or ["said nothing of its version"])[0])
    os.makedirs(os.path.join(out, "compiles"), exist_ok=True)
    for stem, name in split or dumped:
        base = os.path.basename(stem)
        air = os.path.join(out, "compiles", base + ".air")
        started = time.monotonic()
        try:
            done = subprocess.run(["xcrun", "-sdk", "macosx", "metal", "-c", stem + ".metal", "-o", air],
                                  capture_output=True, text=True, errors="replace", timeout=COMPILE_SECONDS)
            ended, said = f"exit code {done.returncode}", done.stdout + done.stderr
        except subprocess.TimeoutExpired:
            ended, said = f"ended at its limit of {COMPILE_SECONDS} s", ""
        with open(os.path.join(out, "compiles", base + ".txt"), "w", encoding="utf-8") as f:
            f.write(said)
        if os.path.exists(air):
            os.remove(air)
        first = said.strip().splitlines()[0] if said.strip() else "nothing said"
        lines.append(f"{base}.metal, {name}, compiled in {time.monotonic() - started:.1f} s, {ended}, {first}")
    return lines


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--results", required=True, help="the folder of the tests' results")
    parser.add_argument("--since", required=True, help="the local time to read the unified log from, as date '+%%Y-%%m-%%d %%H:%%M:%%S' writes it")
    parser.add_argument("--project", default="3DEngine.Tests")
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    out = os.path.join(os.path.abspath(args.results), "metal")
    os.makedirs(out, exist_ok=True)

    summary = []
    # Each part is said whatever the one before it met, so a log that cannot be read leaves the
    # compile still read.
    for part in (lambda: [service_log(out, args.since)], lambda: [reports(out, args.since)]):
        try:
            summary += part()
        except Exception as e:
            summary.append(f"{type(e).__name__}: {e}")
    test = first_failed_compile(args.results)
    if test is None:
        summary.append("No test's message says a pipeline's compile failed, so none runs again with the shaders dumped")
    else:
        try:
            summary.append(run_alone(test, out, args.project, args.dotnet))
            summary += compile_dumped(out)
        except Exception as e:
            summary.append(f"{type(e).__name__}: {e}")
    with open(os.path.join(out, "summary.txt"), "w", encoding="utf-8") as f:
        f.write("\n".join(summary) + "\n")
    print("\n".join(summary), flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())

#!/usr/bin/env python3
"""Runs the engine's tests and writes a page of what happened, at most 200 lines.

    build/test.py [PART ...] [--parts] [--no-build]    # the suite whole, or parts of it by name
    build/test.py --parts --split Rendering=2          # a part run in two processes by its classes
    build/test.py --parts --split Rendering=2+Glow     # and its class Glow in a process of its own
    build/test.py --parts --split Rendering=2+Glow/2   # or in two, its methods dealt between them
    build/test.py --parts --only Core --only Graphics  # of those parts, these alone, or --except them
    build/test.py --shuffle-seed N                     # and the suite once more, shuffled by a seed
    build/test.py --shuffle-seed N --shuffled-only     # the suite shuffled by a seed alone
    build/test.py --read DIR                           # the page of results already in a folder
    build/test.py --digest DIR ...                     # one page from several systems' digests

The suite runs whole, as one process, held to a time and a memory, and the line on a process names
the test it was in when it held the most. A process that ends by itself, passing or failing, is read
from its results file. One that is lost, by a crash, a hang, its time or its memory, is said first
on the page, with how far a test that prints its progress, as `[leak test] app 37 of 100`, had got,
and the minidump a test host that died left in TestResults/dumps, with the stack of the thread it
was written for where dotnet-dump, named by E3D_DOTNET_DUMP or on the path, reads it, and the times
of its slowest tests. The suite then runs again in parts, each a process of its own under the same
limits, so a part that is lost costs only its own tests, and only the parts holding a test the whole
run gave no result run again, each running those tests alone, the rest counted from what the whole
run printed, so a run lost a test short of its end goes on from where it was rather than starting
over. A part is a name after `Engine.Tests.` that holds thirty tests or more, as `Rendering`, and
everything else is one more, whose filter is the negation of the others, so no test falls between
two parts. A part named in --split runs in as many processes as it says, each test class in the one
a checksum of its name gives, so a class added or taken away moves no other, the last taking every
class the others do not name. A class named after a + runs in a process of its own, as
Rendering=2+GlobalIlluminationTests, and is dealt to none of the others, so a class that takes as
long as the rest of its part together does not hold them back past their limit. Named with a count
after a /, as GlobalIlluminationTests/2, it runs in as many processes, its methods sorted by name
and dealt to them in turn, the last taking every method the others do not name, and the page reports
them as the one class, their times added and their slowest tests taken together. --only runs the
parts of those labels alone and --except every part but those, so two jobs given the same labels,
one with each, run the whole suite between them, a part added later in the second, and --system
names the job on its page.

A test whose message says a pipeline's compile failed, as MoltenVK logs it, may leave Metal's
compiler dead for the rest of its process, so that each test after it fails to make its pipelines.
The tests that failed after it in that process then run again in a process of their own, and again
where a compile fails in that one, twice at most, their results standing in place of those they
gave before, so one failed compile costs its own test and no other. The page names the test whose
compile failed, how many ran again and how many of them passed.

The page has the run's counts, with the cases skipped where the device draws the split cascades
on its CPU, the lost processes, the failures by cause, the most frequent first,
the tests that took more than half the time a test is given before it is called hung, the slowest
first, so a test that has grown toward that bound is named before it is lost to it, and the lines
logged as warnings or errors, or with no level, that the output repeated most, left out when none
repeats. It ends the log between two marking lines, and is written to
TestResults/digest.md and digest.json. Under GitHub Actions it is also the job's summary, with a
cause an error annotation. What the processes print goes to TestResults/output*.txt, and the log has
a line for each process. It exits 0 when every test passed and no process was lost.

With --shuffle-seed, a suite that passed runs whole once more with E3D_SCHEDULE_SHUFFLE_SEED set to
the seed, which every other run has taken out of its environment, so each app shuffles its stages' systems by it as it starts, within the order a stage
holds to, and a system leaning on an order nothing asks for meets another. That run's results and
page go to TestResults/shuffled, its head naming the seed, and a failure says the command that
runs it again, since the same seed gives the same order.
"""

import argparse
import json
import os
import platform
import re
import shlex
import shutil
import signal
import subprocess
import sys
import time
import xml.etree.ElementTree as ET
import zlib
from collections import Counter
from datetime import datetime

sys.dont_write_bytecode = True
from page import ANNOTATIONS, LINE_WIDTH, PAGE_LINES, annotate, fit, summarize

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PROJECT = "3DEngine.Tests"
NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
PREFIX = "Engine.Tests."

CAUSES_SHOWN = 10
FRAMES_SHOWN = 6
DUMP_FRAMES_SHOWN = 8
DUMP_THREADS_SHOWN = 4
MESSAGE_LINES = 5
TESTS_SHOWN = 4
SLOWEST_SHOWN = 5
NEAR_BOUND_SHOWN = 10
REPEATED_SHOWN = 3
PART_SIZE = 30
SHUFFLE_SEED = "E3D_SCHEDULE_SHUFFLE_SEED"
# The words of a skip's cause where the device draws the split cascades on its CPU, which the
# suite's SplitOnTheCpu.Cause holds, so the head counts the cases a job on such a device left out.
SPLIT_ON_CPU = "draws the split cascades on its CPU"
# The words of a test's message where a pipeline's compile failed, as MoltenVK logs it and the
# suite's check of the errors a test logged carries it into the message.
COMPILE_FAILED = "pipeline compile failed"
# The times the tests that failed after a failed compile run again, each in a process of their own.
AGAIN = 2
# The system the page names, the platform's unless --system gives another.
SYSTEM = {"Darwin": "macOS"}.get(platform.system(), platform.system())
BEGIN = "=" * 30 + " the page " + "=" * 30
END = "=" * 30 + " end of the page " + "=" * 30


# -- Running

class Process:
    """One run of the tests in a process of its own, and how it ended."""

    def __init__(self, label, filter_):
        self.label, self.filter = label, filter_
        self.part = None          # the name after Engine.Tests. it runs, where it runs one
        self.classes = None       # the test classes it holds, where a split part names them
        self.methods = None       # the methods it holds, where it runs some of a class's
        self.group = None         # the class it runs some of, as the page reports it
        self.again = None         # the test whose failed compile it runs the tests after, where it does
        self.again_in = None      # the process that test ran in
        self.again_names = set()  # the tests it runs again, whose results stand for those they gave before
        self.name = "results" if label == "the suite" else "results-" + re.sub(r"\W+", "-", label).strip("-")
        self.output = self.name.replace("results", "output", 1) + ".txt"
        self.exit_code = None
        self.seconds = 0.0
        self.peak_mb = 0
        self.peak_in = None       # the test it was in when it held that, or the one it came after
        self.lost = None          # None, or "crash", "hang", "time" or "memory"
        self.running = []         # the tests it was in, where the blame collector says
        self.after = None         # the last test to end before it was lost
        self.last_lines = []
        self.progress = None      # the last line a test printed of how far it had got, as "[leak test] app 37 of 100"
        self.dumps = []           # the minidumps a lost test host left
        self.dump_lines = []      # what dotnet-dump read in the ones it left, a line each
        self.slowest = []         # its slowest tests that ended, each with its time
        self.times = {}           # each test that ended's time in seconds, where it was lost
        self.finished = {}        # what its output says of the tests that ended, where it was lost
        self.counts = Counter()

    def summary(self):
        how = LOSSES[self.lost] if self.lost else "ended"
        held = f", {self.peak_mb:,} MB at most{f' {self.peak_in}' if self.peak_in else ''}" if self.peak_mb else ""
        tests = f"{self.counts['Passed']:,} passed, {self.counts['Failed']:,} failed, {self.counts['NotExecuted']:,} skipped, "
        return f"{self.label}: {tests}{how} after {duration(self.seconds)}{held}, exit code {self.exit_code}, its output in {self.output}"


LOSSES = {"time": "ended at its time limit", "memory": "ended at its memory limit", "hang": "lost to a test that hung", "crash": "lost to a crash"}


def run(dotnet, process, args, results, seed=None):
    command = dotnet + ["test", args.project]
    if args.no_build:
        command.append("--no-build")
    if process.filter:
        command += ["--filter", process.filter]
    command += ["--results-directory", results,
                "--logger", f"trx;LogFileName={process.name}.trx",
                "--logger", "console;verbosity=normal",
                "--blame", "--blame-hang-timeout", f"{max(1, round(args.hang_minutes * 60))}s",
                "--blame-hang-dump-type", "none"]
    output_path = os.path.join(results, process.output)
    started = time.monotonic()
    with open(output_path, "w", encoding="utf-8", errors="replace") as output:
        options = {"start_new_session": True} if os.name != "nt" else {"creationflags": subprocess.CREATE_NEW_PROCESS_GROUP}
        # A test host that dies leaves a minidump of itself in the results, which the jobs upload
        # with them, so a crash in native code, a driver's, can be read where the page cannot say it.
        dumps = os.path.join(results, "dumps")
        os.makedirs(dumps, exist_ok=True)
        before = set(os.listdir(dumps))
        environment = dict(os.environ, DOTNET_DbgEnableMiniDump="1", DOTNET_DbgMiniDumpType="1",
                           DOTNET_DbgMiniDumpName=os.path.join(dumps, "%e-%p.dmp"))
        # The seed is the shuffled run's alone. A suite run under one from outside, as a test of
        # this script is inside a shuffled run of the suite, runs its other processes in the order
        # their systems were added, and the script's own tests read the plain run as plain.
        environment.pop(SHUFFLE_SEED, None)
        if seed is not None:
            environment[SHUFFLE_SEED] = str(seed)
        # An NVIDIA driver's cache of the pipelines it compiled, a folder of the suite's own and
        # larger than the driver's 128 MiB, where a desktop's cache at that size keeps no pipeline
        # new to it, so every app compiles each again and a compile can fail with VK_ERROR_UNKNOWN
        # (BUILDING.md). The folder is made here, since the driver makes none and with one it
        # cannot write in failed a compile so too. Other drivers read neither name.
        cache = environment.setdefault("__GL_SHADER_DISK_CACHE_PATH", os.path.join(ROOT, "build", "nvidia-cache"))
        os.makedirs(cache, exist_ok=True)
        environment.setdefault("__GL_SHADER_DISK_CACHE_SIZE", str(2 << 30))
        child = subprocess.Popen(command, stdout=output, stderr=subprocess.STDOUT, cwd=ROOT, env=environment, **options)
        limit_seconds = args.timeout_minutes * 60
        peak_at, peak_read = None, 0
        while child.poll() is None:
            time.sleep(0.25)
            held = largest_in_tree(child.pid)
            if held is not None and held > process.peak_mb:
                process.peak_mb, peak_at, peak_read = held, time.time(), os.path.getsize(output_path)
            if time.monotonic() - started > limit_seconds:
                process.lost = "time"
            elif held is not None and held > args.memory_mb:
                process.lost = "memory"
            if process.lost:
                kill_tree(child)
                break
        process.exit_code = child.wait()
    process.seconds = time.monotonic() - started

    text = read_text(output_path)
    if process.lost is None:
        if "inactivity time of" in text:
            process.lost = "hang"
        elif "Test Run Aborted" in text or "test run was aborted" in text or not os.path.exists(os.path.join(results, process.name + ".trx")):
            process.lost = "crash"
    process.counts = Counter(outcome for outcome, _, _ in read_results(os.path.join(results, process.name + ".trx")).values())
    # Its slowest tests from its results file, whatever its result, so a test's time on a system
    # is read from a run that passed as from one cut short, which reads them from its output.
    process.times = durations_of(os.path.join(results, process.name + ".trx"))
    process.slowest = slowest_of(process.times)
    # The test the process was in when it held the most, by the results file's times, or for a lost
    # process, which leaves none, the last test it had said ended by then.
    if peak_at is not None:
        with open(output_path, "rb") as printed:
            last = last_ended(printed.read(peak_read).decode("utf-8", errors="replace"))
        within = running_at(os.path.join(results, process.name + ".trx"), peak_at)
        process.peak_in = f"in `{within}`" if within else f"after `{last}`" if last else None
    if process.lost:
        process.finished, times = ended_in(text)
        process.counts = Counter(outcome for outcome, _, _ in process.finished.values())
        process.times = times
        process.slowest = slowest_of(times)
        process.running = tests_running(text)
        process.after = last_ended(text)
        process.last_lines = last_lines(text)
        progress = re.findall(r"^\[[a-z][^\]]*\] .+$", text, re.M)
        process.progress = progress[-1].strip()[:LINE_WIDTH] if progress else None
        process.dumps = sorted(os.listdir(dumps))
        tool = dump_tool()
        # The thread the crash came on and its signal, as createdump says them while it writes the
        # dump, where dotnet-dump marks current only the thread the dump was written from.
        crash = re.search(r"Crashing thread\s+([0-9A-Fa-f]+)\s+signal\s+(\d+)", text)
        for name in sorted(set(process.dumps) - before):
            if tool and name.endswith(".dmp"):
                process.dump_lines += read_dump(tool, os.path.join(dumps, name),
                                                (int(crash.group(1), 16), int(crash.group(2))) if crash else None)
    return process


# -- A minidump, read where it was made

def dump_tool():
    """The command that reads a minidump, E3D_DOTNET_DUMP's or dotnet-dump on the path, or None."""
    named = os.environ.get("E3D_DOTNET_DUMP")
    if named:
        return shlex.split(named, posix=os.name != "nt")
    found = shutil.which("dotnet-dump")
    return [found] if found else None


def read_dump(tool, path, crash=None):
    """
    What dotnet-dump reads in a minidump, written whole beside it as <dump>.txt, and the lines the
    page shows: the thread that crashed, its managed exception where it has one, and its frames with
    their modules, or where it runs no managed code, as a driver's thread, what each managed thread
    was in, a few frames each. The thread is the one createdump names with its signal, crash, an OS
    id and a number, where the output has it, and else the thread the dump was written for, which on
    macOS was the test host's main thread waiting on the run. A dump can only be read on the system
    that made it, which a macOS dump is not anywhere else, so the job reads its own.
    """
    commands = [("threads",), ("clrthreads",), ("pe",), ("clrstack -f",), ("clrstack -all -f",)]
    if crash:
        # The OS id given as a number, which setthread's option reads.
        commands.append((f"setthread --tid {crash[0]}", "clrstack -f"))
    accounts = {}
    for asked in commands:
        try:
            accounts[" ; ".join(asked)] = subprocess.run(
                tool + ["analyze", path] + [part for command in asked for part in ("-c", command)] + ["-c", "exit"],
                capture_output=True, text=True, errors="replace", timeout=300, cwd=ROOT).stdout
        except (OSError, subprocess.TimeoutExpired) as error:
            return [f"dotnet-dump could not read `{os.path.basename(path)}`: {error}"[:LINE_WIDTH]]
    with open(path + ".txt", "w", encoding="utf-8") as f:
        for command, text in accounts.items():
            f.write(f"> {command}\n{text}\n")
    return [line[:LINE_WIDTH] for line in faulting(os.path.basename(path), accounts, crash)]


# What a signal is on the system it came on, by its number there, where macOS and Linux differ.
SIGNALS = {
    "darwin": {4: "SIGILL, an illegal instruction", 5: "SIGTRAP, a trap", 6: "SIGABRT, an abort", 8: "SIGFPE, an arithmetic fault",
               10: "SIGBUS, a bus error, as a write to memory mapped and since unmapped", 11: "SIGSEGV, a read or write of memory not mapped"},
    "linux": {4: "SIGILL, an illegal instruction", 5: "SIGTRAP, a trap", 6: "SIGABRT, an abort", 7: "SIGBUS, a bus error, as a write to memory mapped and since unmapped",
              8: "SIGFPE, an arithmetic fault", 11: "SIGSEGV, a read or write of memory not mapped"},
}


def signal_name(number):
    return SIGNALS.get("darwin" if sys.platform == "darwin" else "linux", {}).get(number, "a signal this page does not name")


def faulting(name, accounts, crash=None):
    """The page's account of a dump from dotnet-dump's answers to the commands read_dump asks."""
    managed = {int(m, 16) for m in re.findall(r"^\s*\d+\s+\d+\s+([0-9a-fA-F]+)\s+[0-9A-Fa-f]{8,}\s", accounts["clrthreads"], re.M)}

    def kind_of(os_id):
        return "a thread the runtime runs" if os_id in managed else "a thread the runtime does not run, as a driver's or a native library's"

    if crash:
        os_id = crash[0]
        lines = [f"dotnet-dump read `{name}`, its crash on thread OS id {os_id:#x} on signal {crash[1]}, {signal_name(crash[1])}, "
                 + f"as createdump said, {kind_of(os_id)}"]
        frames = stack_frames(accounts[f"setthread --tid {os_id} ; clrstack -f"])
    else:
        current = re.search(r"^\s*\*\s*(\d+)\s+0x([0-9A-Fa-f]+)", accounts["threads"], re.M)
        if not current:
            return [f"dotnet-dump read `{name}` and named no thread it was written for"]
        os_id = int(current.group(2), 16)
        lines = [f"dotnet-dump read `{name}`, written for thread {current.group(1)}, OS id {os_id:#x}, {kind_of(os_id)}"]
        frames = stack_frames(accounts["clrstack -f"])
    kind = re.search(r"^Exception type:\s*(.+)$", accounts["pe"], re.M)
    if kind and not crash:
        message = re.search(r"^Message:\s*(.+)$", accounts["pe"], re.M)
        lines.append(kind.group(1).strip() + (f": {message.group(1).strip()}" if message else ""))
    if frames:
        lines += ["at " + frame for frame in frames[:DUMP_FRAMES_SHOWN]]
        return lines
    lines.append("It holds no managed frames, and the threads that do were in")
    shown = 0
    for thread, block in re.findall(r"^OS Thread Id:\s*(0x[0-9A-Fa-f]+)[^\n]*\n(.*?)(?=^OS Thread Id:|\Z)", accounts["clrstack -all -f"], re.M | re.S):
        top = stack_frames(block)[:3]
        if not top or shown == DUMP_THREADS_SHOWN:
            continue
        shown += 1
        lines.append(f"  {thread}: " + " < ".join(top))
    return lines


def stack_frames(text):
    """The call sites of a stack dotnet-dump printed, its explicit frames left out and a source path cut to its file."""
    frames = []
    for line in text.splitlines():
        match = re.match(r"^[0-9A-Fa-f]{16}\s+(?:[0-9A-Fa-f]{16}\s+)?(.+?)\s*$", line)
        if not match or match.group(1).startswith("["):
            continue
        site = re.sub(r"\s*\[([^\]@]+) @ (\d+)\]$", lambda m: f" in {os.path.basename(m.group(1).replace(chr(92), '/'))}:{m.group(2)}", match.group(1))
        frames.append(re.sub(r" \+ \d+(?= in |$)", "", site))
    return frames


def last_lines(text):
    """What the process printed last before dotnet test's own account of the loss, and that account's reason."""
    lines = text.splitlines()
    epilogue = ("The active test run was aborted", "Data collector 'Blame'", "Results File:", "Test Run Aborted")
    end = next((i for i, line in enumerate(lines) if line.lstrip().startswith(epilogue)), len(lines))
    # Stack frames left out, since a crash prints dozens after the words that say what it was.
    before = [line for line in lines[:end] if line.strip() and not line.strip().startswith("at ")][-8:]
    reason = [line for line in lines[end:] if "Reason:" in line][:1]
    return [line[:LINE_WIDTH] for line in before + reason]


def tests_running(text):
    """The tests the blame collector names as running when the process was lost, or else the last ones to end."""
    match = re.search(r"The tests? running when the crash occurred:\s*\n(.*?)(?:\nThis test may|\nThese tests may|\Z)", text, re.S)
    if match:
        return [line.strip() for line in match.group(1).splitlines() if line.strip()][:TESTS_SHOWN]
    return []


def last_ended(text):
    ended = re.findall(r"^\s+(?:Passed|Failed|Skipped) (\S+)", text, re.M)
    return ended[-1] if ended else None


# A test's line in dotnet test's console log, its outcome, its name and its time, as `1 m 3 s`,
# `49 s`, `12 ms` or `< 1 ms`. Read without the last, a test that ended in under a millisecond
# would have no result, and every part holding one would run again where the whole run had ended
# each of its tests.
ENDED = re.compile(r"^\s+(Passed|Failed|Skipped) (Engine\.Tests\.\S.*?) \[(?:< 1 ms|(?:(\d+) m)? ?(?:(\d+) s)? ?(?:(\d+) ms)?)\]\s*$")


def ended_in(text):
    """
    Each test a process's console log says ended, as its outcome, the first line of its message
    and its stack, as read_results gives them from a results file, which a lost process leaves
    none of, and each one's time in seconds.
    """
    finished, times = {}, {}
    lines = text.splitlines()
    for i, line in enumerate(lines):
        match = ENDED.match(line)
        if not match:
            continue
        outcome, name = match.group(1), match.group(2)
        message, stack, part = [], [], None
        if outcome == "Failed":
            for following in lines[i + 1:]:
                if ENDED.match(following) or following.startswith("["):
                    break
                stripped = following.strip()
                if stripped in ("Error Message:", "Stack Trace:"):
                    part = message if stripped == "Error Message:" else stack
                elif stripped.endswith("Messages:"):
                    part = None
                elif part is not None:
                    part.append(following.strip())
        key = name
        while key in finished:
            key = f"{name} [{len([k for k in finished if k == name or k.startswith(name + ' [')]) + 1}]"
        finished[key] = ({"Skipped": "NotExecuted"}.get(outcome, outcome), "\n".join(message), "\n".join(stack))
        times[key] = int(match.group(3) or 0) * 60 + int(match.group(4) or 0) + int(match.group(5) or 0) / 1000
    return finished, times


# The longest filter a part run again is given by its tests' names, well inside the 32,767
# characters of a command line on Windows; past it the part is given their classes.
FILTER_LENGTH = 8000


def left_filter(left, held):
    """
    A filter taking the tests of a part that a lost whole run gave no result, each class all of
    whose tests are left by its name and the others' by their methods' names, a theory's every case
    with its method, or the classes alone where that comes to more than FILTER_LENGTH characters,
    or None where they do too, when the part runs whole.
    """
    def owner(name):
        return name.split("(")[0].rsplit(".", 1)[0]
    left_by, held_by = Counter(owner(name) for name in left), Counter(owner(name) for name in held)
    whole = [f"FullyQualifiedName~{c}." for c in sorted(left_by) if left_by[c] == held_by[c]]
    methods = sorted({name.split("(")[0] for name in left if left_by[owner(name)] < held_by[owner(name)]})
    for clauses in (whole + [f"FullyQualifiedName={m}" for m in methods], [f"FullyQualifiedName~{c}." for c in sorted(left_by)]):
        if len("|".join(clauses)) <= FILTER_LENGTH:
            return "|".join(clauses)
    return None


def without_result(names, results):
    """The names a run gave no result, a theory listed by its method's name having one where any case has."""
    methods = {name.split("(")[0] for name in results}
    return [name for name in names if name not in results and name.split("(")[0] not in methods]


def after_failed_compile(path):
    """
    The first test in a results file, by the time each started, whose message says a pipeline's
    compile failed, and the tests that failed after it, or None and none where no compile failed.
    """
    try:
        run_ = ET.parse(path).getroot()
    except (OSError, ET.ParseError):
        return None, []
    tests = sorted((result.get("startTime", ""), result.get("testName", "?"), result.get("outcome", ""),
                    result.findtext("t:Output/t:ErrorInfo/t:Message", default="", namespaces=NS))
                   for result in run_.iterfind("t:Results/t:UnitTestResult", NS))
    first = next((i for i, (_, _, outcome, message) in enumerate(tests) if outcome == "Failed" and COMPILE_FAILED in message), None)
    if first is None:
        return None, []
    return tests[first][1], [name for _, name, outcome, _ in tests[first + 1:] if outcome == "Failed"]


def again_filter(names):
    """
    A filter taking the tests named by their methods' names, a theory's every case with its method,
    or None where that comes to more than FILTER_LENGTH characters.
    """
    clauses = "|".join(f"FullyQualifiedName={method}" for method in sorted({name.split("(")[0] for name in names}))
    return clauses if len(clauses) <= FILTER_LENGTH else None


def run_again(dotnet, process, args, results, done):
    """
    Runs the tests that failed after a failed compile in the process given in a process of their
    own, and those that fail after a failed compile in that one in another, AGAIN times at most, as
    Metal's compiler may die with the process whose kernel it failed, and every pipeline after it
    then fails to be made.
    """
    label = process.label
    for times in range(1, AGAIN + 1):
        first, left = after_failed_compile(os.path.join(results, process.name + ".trx"))
        if not left:
            return
        filter_ = again_filter(left)
        if filter_ is None:
            print(f"{process.label}: {len(left):,} tests failed after `{first}` failed its compile, more than a filter names, so they are not run again", flush=True)
            return
        print(f"{process.label}: {len(left):,} tests failed after `{first}` failed its compile, so they run again in a process of their own", flush=True)
        again = Process(f"{label} after a failed compile" + (f" {times}" if times > 1 else ""), filter_)
        # Named past the process it follows, so a folder read by its files' names reads it after.
        again.name = process.name + "_again"
        again.output = again.name.replace("results", "output", 1) + ".txt"
        again.again, again.again_in, again.again_names = first, process.label, set(left)
        done.append(run(dotnet, again, args, results))
        print(again.summary(), flush=True)
        process = again


def list_tests(dotnet, args):
    command = dotnet + ["test", args.project, "--list-tests"] + (["--no-build"] if args.no_build else [])
    text = subprocess.run(command, cwd=ROOT, capture_output=True, text=True, errors="replace").stdout
    names, listing = [], False
    for line in text.splitlines():
        if "The following Tests are available" in line:
            listing = True
        elif listing and line.startswith("    ") and line.strip():
            names.append(line.strip())
    return names


def slowest_of(times):
    """The SLOWEST_SHOWN tests that took longest, each with its time."""
    return [f"`{name}` {duration(seconds)}" for name, seconds in sorted(times.items(), key=lambda t: -t[1])[:SLOWEST_SHOWN]]


def parts_of(names, splits=None):
    """A process for each name after Engine.Tests. that holds PART_SIZE tests or more, as many as
    splits gives a name, as 2 or 2+SomeTests, with one more for each class named after a +, or as
    many as a class's count after a / says, as 2+SomeTests/2, and one for the rest. A class's
    process is taken from its own name, so a class added or taken away moves no other."""
    counts = Counter(segment(name) for name in names)
    large = sorted(name for name, count in counts.items() if count >= PART_SIZE and name)
    parts = []
    for name in large:
        pieces, *alone = str((splits or {}).get(name, 1)).split("+")
        pieces = int(pieces)
        classes = sorted({class_of(test) for test in names if segment(test) == name})
        counted = {c: int(n or 1) for c, _, n in (given.partition("/") for given in alone)}
        alone = [c for c in counted if c in classes]
        if pieces <= 1 and not alone:
            part = Process(name, f"FullyQualifiedName~{PREFIX}{name}.")
            part.part = name
            parts.append(part)
            continue
        for c in alone:
            if counted[c] <= 1:
                part = Process(f"{name} {c}", f"FullyQualifiedName~{PREFIX}{name}.{c}.")
                part.part, part.classes = name, {c}
                parts.append(part)
                continue
            # The class's methods dealt by name, a theory's every case with its method, the last
            # process taking the class but the methods the others name, so a method added later runs.
            methods = sorted({test.split("(")[0] for test in names if segment(test) == name and class_of(test) == c})
            dealt = [methods[k::counted[c]] for k in range(counted[c])]
            for k, held in enumerate(dealt):
                last = k == len(dealt) - 1
                taken = [m for others in dealt[:-1] for m in others]
                filter_ = ("&".join([f"FullyQualifiedName~{PREFIX}{name}.{c}."] + [f"FullyQualifiedName!={m}" for m in taken]) if last
                           else "|".join(f"FullyQualifiedName={m}" for m in held))
                part = Process(f"{name} {c} {k + 1}", filter_)
                part.part, part.classes, part.group = name, {c}, f"{name} {c}"
                part.methods = None if last else set(held)
                parts.append(part)
        rest = [c for c in classes if c not in alone]
        # A process no class falls to is left out, since a filter of no class takes every test, and
        # the last one kept takes the part but the classes the others name.
        dealt = {k: [c for c in rest if process_of(c, max(1, pieces)) == k] for k in range(1, max(1, pieces) + 1)}
        dealt = {k: held for k, held in dealt.items() if held}
        *named, last = dealt or [max(1, pieces)]
        for k in named:
            part = Process(f"{name} {k}", "|".join(f"FullyQualifiedName~{PREFIX}{name}.{c}." for c in dealt[k]))
            part.part, part.classes = name, set(dealt[k])
            parts.append(part)
        taken = alone + [c for k in named for c in dealt[k]]
        part = Process(f"{name} {last}", "&".join([f"FullyQualifiedName~{PREFIX}{name}."] + [f"FullyQualifiedName!~{PREFIX}{name}.{c}." for c in taken]))
        part.part = name
        parts.append(part)
    rest = "&".join(f"FullyQualifiedName!~{PREFIX}{name}." for name in large)
    parts.append(Process("everything else", rest or None))
    return parts


def process_of(name, pieces):
    """The process of a part's pieces that a class runs in, from 1, by the CRC-32 of its name, which
    is the same in every run, where Python's own hash of a string changes with each."""
    return zlib.crc32(name.encode()) % pieces + 1


def class_of(name):
    """A test's class by its name after its part, as Lighting.ShadowLayoutTests."""
    return name[len(PREFIX):].split("(")[0].split(".", 1)[-1].rsplit(".", 1)[0]


def label_of(name, parts):
    """The label of the part that runs a test, a split part's by the classes it names."""
    held = [p for p in parts if p.part == segment(name)]
    if not held:
        return "everything else"
    named = [p for p in held if p.classes is not None and class_of(name) in p.classes]
    # A class dealt by its methods, the process naming the test's method, or the last of them.
    named = [p for p in named if p.methods is not None and name.split("(")[0] in p.methods] or [p for p in named if p.methods is None]
    return (named or [p for p in held if p.classes is None])[0].label


def segment(name):
    return name[len(PREFIX):].split(".")[0].split("(")[0] if name.startswith(PREFIX) else ""


# -- What a process holds

def largest_in_tree(pid):
    """The resident memory of the largest process in the tree under pid, in MB, or None where it cannot be read."""
    try:
        table = process_table()
    except Exception:
        return None
    if not table:
        return None
    tree, frontier = {pid}, [pid]
    while frontier:
        parent = frontier.pop()
        for child, (ppid, _) in table.items():
            if ppid == parent and child not in tree:
                tree.add(child)
                frontier.append(child)
    sizes = [table[p][1] for p in tree if p in table]
    return max(sizes) // (1024 * 1024) if sizes else None


def process_table():
    """Each process's parent and resident bytes."""
    if sys.platform.startswith("linux"):
        table = {}
        for entry in os.listdir("/proc"):
            if not entry.isdigit():
                continue
            try:
                with open(f"/proc/{entry}/status", encoding="ascii", errors="replace") as status:
                    fields = dict(line.split(":", 1) for line in status if ":" in line)
                table[int(entry)] = (int(fields["PPid"]), int(fields.get("VmRSS", "0 kB").split()[0]) * 1024)
            except (OSError, KeyError, ValueError):
                continue
        return table
    if sys.platform == "darwin":
        out = subprocess.run(["ps", "-A", "-o", "pid=,ppid=,rss="], capture_output=True, text=True).stdout
        return {int(p): (int(pp), int(rss) * 1024) for p, pp, rss in (line.split() for line in out.splitlines() if len(line.split()) == 3)}
    if os.name == "nt":
        return windows_process_table()
    return {}


def windows_process_table():
    import ctypes
    from ctypes import wintypes

    class Entry(ctypes.Structure):
        _fields_ = [("dwSize", wintypes.DWORD), ("cntUsage", wintypes.DWORD), ("th32ProcessID", wintypes.DWORD),
                    ("th32DefaultHeapID", ctypes.c_size_t), ("th32ModuleID", wintypes.DWORD), ("cntThreads", wintypes.DWORD),
                    ("th32ParentProcessID", wintypes.DWORD), ("pcPriClassBase", ctypes.c_long), ("dwFlags", wintypes.DWORD),
                    ("szExeFile", ctypes.c_wchar * 260)]

    class Counters(ctypes.Structure):
        _fields_ = [("cb", wintypes.DWORD), ("PageFaultCount", wintypes.DWORD), ("PeakWorkingSetSize", ctypes.c_size_t),
                    ("WorkingSetSize", ctypes.c_size_t), ("QuotaPeakPagedPoolUsage", ctypes.c_size_t),
                    ("QuotaPagedPoolUsage", ctypes.c_size_t), ("QuotaPeakNonPagedPoolUsage", ctypes.c_size_t),
                    ("QuotaNonPagedPoolUsage", ctypes.c_size_t), ("PagefileUsage", ctypes.c_size_t), ("PeakPagefileUsage", ctypes.c_size_t)]

    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel32.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
    kernel32.OpenProcess.restype = wintypes.HANDLE
    snapshot = kernel32.CreateToolhelp32Snapshot(0x2, 0)
    parents = {}
    entry = Entry()
    entry.dwSize = ctypes.sizeof(Entry)
    more = kernel32.Process32FirstW(snapshot, ctypes.byref(entry))
    while more:
        parents[entry.th32ProcessID] = entry.th32ParentProcessID
        more = kernel32.Process32NextW(snapshot, ctypes.byref(entry))
    kernel32.CloseHandle(snapshot)

    table = {}
    for pid, ppid in parents.items():
        handle = kernel32.OpenProcess(0x1000 | 0x0010, False, pid)
        if not handle:
            continue
        counters = Counters()
        counters.cb = ctypes.sizeof(Counters)
        if kernel32.K32GetProcessMemoryInfo(handle, ctypes.byref(counters), counters.cb):
            table[pid] = (ppid, counters.WorkingSetSize)
        kernel32.CloseHandle(handle)
    return table


def kill_tree(child):
    if os.name == "nt":
        subprocess.run(["taskkill", "/T", "/F", "/PID", str(child.pid)], capture_output=True)
        return
    try:
        table = process_table()
    except Exception:
        table = {}
    tree, frontier = [child.pid], [child.pid]
    while frontier:
        parent = frontier.pop()
        for pid, (ppid, _) in table.items():
            if ppid == parent and pid not in tree:
                tree.append(pid)
                frontier.append(pid)
    try:
        os.killpg(child.pid, signal.SIGKILL)
    except OSError:
        pass
    for pid in tree:
        try:
            os.kill(pid, signal.SIGKILL)
        except OSError:
            pass


# -- Reading results

def read_text(path):
    try:
        with open(path, encoding="utf-8", errors="replace") as f:
            return f.read()
    except OSError:
        return ""


def read_results(path):
    """
    Each test in a results file, by name, as its outcome, the first line of its message and its
    stack. Two cases of a theory whose arguments are cut to the same name are both counted, the
    second under the name and a number, so the same cases read from a lost run and from its parts
    are still one each and a run cut short of one cannot pass for a whole one.
    """
    try:
        run_ = ET.parse(path).getroot()
    except (OSError, ET.ParseError):
        return {}
    results = {}
    for result in run_.iterfind("t:Results/t:UnitTestResult", NS):
        message = result.findtext("t:Output/t:ErrorInfo/t:Message", default="", namespaces=NS)
        stack = result.findtext("t:Output/t:ErrorInfo/t:StackTrace", default="", namespaces=NS)
        name = key = result.get("testName", "?")
        while key in results:
            key = f"{name} [{len([k for k in results if k == name or k.startswith(name + ' [')]) + 1}]"
        results[key] = (result.get("outcome", ""), message, stack)
    return results


def durations_of(path):
    """Each test in a results file that holds its time, by name, as its time in seconds."""
    try:
        run_ = ET.parse(path).getroot()
    except (OSError, ET.ParseError):
        return {}
    times = {}
    for result in run_.iterfind("t:Results/t:UnitTestResult", NS):
        match = re.fullmatch(r"(\d+):(\d+):(\d+(?:\.\d+)?)", result.get("duration", ""))
        if match:
            times[result.get("testName", "?")] = int(match.group(1)) * 3600 + int(match.group(2)) * 60 + float(match.group(3))
    return times


def running_at(path, moment):
    """The test in a results file that ran at a moment, in Unix seconds, or None where none did or the file is gone."""
    try:
        run_ = ET.parse(path).getroot()
    except (OSError, ET.ParseError):
        return None
    for result in run_.iterfind("t:Results/t:UnitTestResult", NS):
        try:
            # Python before 3.11 reads no more than six digits of a second.
            start, end = (datetime.fromisoformat(re.sub(r"(\.\d{6})\d+", r"\1", result.get(name, ""))).timestamp() for name in ("startTime", "endTime"))
        except ValueError:
            continue
        if start <= moment <= end:
            return result.get("testName", "?")
    return None


def first_line(text):
    for line in (text or "").splitlines():
        if line.strip():
            return line.strip()
    return ""


def cause_of(message, stack):
    """The exception's type, the first line of its message with numbers and paths taken out, and the engine's first frame."""
    line = first_line(message)
    match = re.match(r"^([A-Za-z_][\w.`+]*(?:Exception|Error))\s*:\s*(.*)$", line)
    kind, text = (match.group(1), match.group(2)) if match else ("assertion", line)
    plain = re.sub(r"(?:[A-Za-z]:\\|/)[^\s'\",;)]+", "<path>", text)
    plain = re.sub(r"0x[0-9A-Fa-f]+|\d+(?:\.\d+)?", "#", plain)
    frames = [frame_of(l) for l in stack.splitlines() if l.strip().startswith("at Engine.")]
    engine = next((f.split("(")[0] for f in frames if not f.startswith(PREFIX)), "")
    return kind, plain[:200], engine, line, frames[:FRAMES_SHOWN], [l.strip() for l in message.splitlines() if l.strip()]


def frame_of(line):
    text = line.strip()[3:]
    match = re.match(r"^(.*?) in (.*):line (\d+)$", text)
    return f"{match.group(1)} in {os.path.basename(match.group(2).replace(chr(92), '/'))}:{match.group(3)}" if match else text


# A line the engine logged, after the seconds it was logged at, and its level.
LOGGED = re.compile(r"^(?:\[\s*[\d.]+s\]\s*)?\[(TRACE|DEBUG|INFO|WARN|ERROR|FATAL)\s*\]")


def repeated_lines(texts):
    """
    The lines the output repeated most, as one count for lines that differ only in their numbers,
    each shown as the last of them, so a line that counts as it goes, as the leak test's app it is
    at, says how far it got, where shown as the first it said the second app 198 times.
    Only a line logged as a warning or an error counts, or one with no level, as an exception's
    message is, since a line logged below them repeats by design: each app's start logs the
    engine's banner, which filled the section with 2,190 lines of it where a system that throws in
    every frame was to be seen.
    """
    counts, last = Counter(), {}
    for text in texts:
        for line in text.splitlines():
            stripped = line.strip()
            if len(stripped) < 12 or stripped.startswith("at ") or re.match(r"^(Passed|Failed|Skipped) ", stripped) or stripped.startswith("[xUnit.net"):
                continue
            logged = LOGGED.match(stripped)
            if logged and logged.group(1) in ("TRACE", "DEBUG", "INFO"):
                continue
            key = re.sub(r"\d+", "#", re.sub(r"^\[\s*[\d.]+s\]\s*", "", stripped))
            counts[key] += 1
            last[key] = stripped
    return [(last[key], count) for key, count in counts.most_common(REPEATED_SHOWN) if count > 1]


# -- The page

def digest(results_dir, processes, listed, seconds, hang_seconds):
    """What the run comes to, as the page and its annotations read it."""
    parts_ran = any(p.label != "the suite" and p.again is None for p in processes)
    trx = [os.path.join(results_dir, p.name + ".trx") for p in processes if p.label != "the suite" or not parts_ran] if processes \
        else [os.path.join(results_dir, f) for f in sorted(os.listdir(results_dir)) if f.endswith(".trx")]
    outputs = [os.path.join(results_dir, p.output) for p in processes] if processes \
        else [os.path.join(results_dir, f) for f in sorted(os.listdir(results_dir)) if f.startswith("output") and f.endswith(".txt")]

    results = {}
    # What a whole run that was lost printed of the tests that ended, before its parts, whose
    # results stand in place of any of the same name.
    for p in processes:
        if p.label == "the suite" and p.lost:
            results.update(p.finished)
    # A process that ran the tests after a failed compile again gives the results of those alone,
    # the other cases of a theory's method it ran standing as the process before it gave them.
    again = {os.path.join(results_dir, p.name + ".trx"): p.again_names for p in processes if p.again}
    for path in trx:
        results.update((name, result) for name, result in read_results(path).items() if path not in again or name in again[path])
    outcomes = Counter(outcome for outcome, _, _ in results.values())
    split_skipped = sum(1 for outcome, message, _ in results.values() if outcome == "NotExecuted" and SPLIT_ON_CPU in message)
    causes = {}
    for name, (outcome, message, stack) in sorted(results.items()):
        if outcome != "Failed":
            continue
        kind, plain, engine, line, frames, lines = cause_of(message, stack)
        key = f"{kind}|{plain}|{engine}"
        cause = causes.setdefault(key, {"key": key, "type": kind, "message": line, "lines": lines[:MESSAGE_LINES],
                                        "more_lines": max(0, len(lines) - MESSAGE_LINES), "frame": engine, "frames": frames,
                                        "count": 0, "tests": []})
        cause["count"] += 1
        cause["tests"].append(name)
    # A theory may be listed once by its method's name and report each case by its arguments, so a
    # listed name has a result where any case of its method has one.
    no_result = len(without_result(set(listed), results))
    # Each test's time, a part's read after the whole run's where both ran it, and those past half
    # the bound a test is given before it is called hung.
    times = {}
    for p in processes:
        times.update(p.times)
    for path in trx:
        times.update(durations_of(path))
    near = sorted(((name, round(t)) for name, t in times.items() if t > hang_seconds / 2), key=lambda n: (-n[1], n[0]))

    return {
        "system": SYSTEM,
        "commit": commit(),
        "passed": outcomes["Passed"], "failed": outcomes["Failed"], "skipped": outcomes["NotExecuted"], "split_skipped": split_skipped, "no_result": no_result,
        "seconds": round(seconds), "peak_mb": max((p.peak_mb for p in processes), default=0),
        "processes": [{"label": p.label, "lost": p.lost, "seconds": round(p.seconds), "peak_mb": p.peak_mb, "exit_code": p.exit_code,
                       "running": p.running, "after": p.after, "last_lines": p.last_lines, "summary": p.summary(), "slowest": p.slowest,
                       "progress": p.progress, "dumps": p.dumps, "dump_lines": p.dump_lines} for p in as_classes(processes)],
        "causes": sorted(causes.values(), key=lambda c: (-c["count"], c["key"])),
        "repeated": repeated_lines(read_text(path) for path in outputs),
        "hang_seconds": round(hang_seconds),
        "near_bound": near,
        "again": [{"label": p.label, "in": p.again_in, "after": p.again, "count": len(p.again_names),
                   "passed": sum(1 for name in p.again_names if results.get(name, ("",))[0] == "Passed")} for p in processes if p.again],
    }


def as_classes(processes):
    """
    The processes as the page reports them, those that each ran some of a class as the one class,
    their times added, their largest memory and their counts, the first that was lost said lost with
    its tests and lines, and their slowest tests taken together, so a class's time reads as it did
    before it was dealt.
    """
    reported, merged = [], {}
    for p in processes:
        if p.group is None:
            reported.append(p)
            continue
        if p.group not in merged:
            whole = Process(p.group, None)
            whole.output = p.output
            whole.exit_code = 0
            merged[p.group] = whole
            reported.append(whole)
        whole = merged[p.group]
        whole.seconds += p.seconds
        if p.peak_mb > whole.peak_mb:
            whole.peak_mb, whole.peak_in = p.peak_mb, p.peak_in
        whole.counts += p.counts
        whole.exit_code = whole.exit_code or p.exit_code
        whole.output = whole.output if whole.output == p.output else f"{whole.output} and {p.output}"
        whole.times.update(p.times)
        whole.slowest = slowest_of(whole.times)
        if p.lost and not whole.lost:
            whole.lost, whole.running, whole.after, whole.last_lines = p.lost, p.running, p.after, p.last_lines
            whole.progress, whole.dumps, whole.dump_lines = p.progress, p.dumps, p.dump_lines
    return reported


def head(d):
    split = d.get("split_skipped", 0)
    of_split = f", {split:,} of them for the split cascades drawn on the device's CPU" if split else ""
    return (f"Tests on {d['system']} at {d['commit']}: {d['passed']:,} passed, {d['failed']:,} failed, {d['skipped']:,} skipped{of_split}, "
            f"{d['no_result']:,} without a result, in {duration(d['seconds'])}"
            + (f", {d['peak_mb']:,} MB at most" if d["peak_mb"] else ""))


def entry(cause):
    """A cause's message, its frames and its tests with a count of the rest, a line each."""
    shown = cause["tests"][:TESTS_SHOWN]
    more = len(cause["tests"]) - len(shown)
    message = cause.get("lines") or [cause["message"]]
    left = cause.get("more_lines", 0)
    return (message + ([f"({left:,} line{'s' if left != 1 else ''} more)"] if left else [])
            + [f"at {frame}" for frame in cause.get("frames", [])]
            + [", ".join(f"`{t}`" for t in shown) + (f" and {more:,} more" if more > 0 else "")])


def lost_entry(p):
    """A lost process's account, its tests and its last lines, a line each."""
    lines = [p["summary"]]
    if p["running"]:
        lines.append("In " + ", ".join(f"`{t}`" for t in p["running"]))
    elif p.get("after"):
        lines.append(f"After `{p['after']}`, the last test to end")
    if p.get("progress"):
        lines.append(f"The test had got as far as `{p['progress']}`")
    if p.get("dumps"):
        lines.append(f"It left the minidump `{'`, `'.join(p['dumps'])}` among the results, under `dumps`")
    if p.get("slowest"):
        lines += ["Its slowest tests that ended"] + p["slowest"]
    return lines + p.get("dump_lines", []) + p["last_lines"]


def page(d):
    lines = [f"## {head(d)}", ""]
    for p in d["processes"]:
        if not p["lost"]:
            continue
        held = f" holding {p['peak_mb']:,} MB" if p["peak_mb"] else ""
        lines.append(f"### Lost: {p['label']}, {LOSSES[p['lost']]}, after {duration(p['seconds'])}{held}, exit code {p['exit_code']}")
        if p["running"]:
            lines.append("In " + ", ".join(f"`{t}`" for t in p["running"]))
        elif p.get("after"):
            lines.append(f"After `{p['after']}`, the last test to end")
        if p.get("progress"):
            lines.append(f"The test had got as far as `{p['progress']}`")
        if p.get("dumps"):
            lines.append(f"It left the minidump `{'`, `'.join(p['dumps'])}` among the results, under `dumps`")
        if p.get("slowest"):
            lines.append("Its slowest tests that ended:")
            lines += ["    " + test for test in p["slowest"]]
        if p.get("dump_lines"):
            lines += ["    " + line for line in p["dump_lines"]]
        lines.append("Its last lines:")
        lines += ["    " + line for line in p["last_lines"]]
        lines.append("")
    if any(p["lost"] for p in d["processes"]):
        lines.append("The processes:")
        lines += [f"- {p['summary']}" for p in d["processes"]]
        lines.append("")
    if d.get("again"):
        lines.append("### Run again after a failed compile")
        lines += [f"- {again_line(a)}" for a in d["again"]]
        lines.append("")

    causes = d["causes"]
    if causes:
        lines.append(f"### {d['failed']:,} failed, of {len(causes)} cause{'s' if len(causes) != 1 else ''}" + (f", the first {CAUSES_SHOWN} here" if len(causes) > CAUSES_SHOWN else ""))
        for cause in causes[:CAUSES_SHOWN]:
            lines.append(f"**{cause['count']:,} × {cause['type']}**" + (f" at `{cause['frame']}`" if cause["frame"] else ""))
            lines += ["    " + line for line in entry(cause)]
            lines.append("")

    lines += near_bound(d)

    if d["repeated"]:
        lines.append("### Repeated most in the output")
        lines += [f"- {count:,} × `{line}`" for line, count in d["repeated"]]
    return fit(lines)


def again_line(a):
    """What a process that ran the tests after a failed compile again ran, and how many passed."""
    return (f"`{a['after']}` failed its compile, and the {a['count']:,} tests that failed after it in {a['in']} "
            f"ran again in a process of their own, {a['passed']:,} of them passing")


def near_bound(d):
    """The section naming the tests past half the bound a test is given before it is called hung,
    the slowest first, or nothing where none took that long."""
    near = d.get("near_bound") or []
    if not near:
        return []
    shown = near[:NEAR_BOUND_SHOWN]
    lines = [f"### {len(near):,} test{'s' if len(near) != 1 else ''} past half the bound of {duration(d['hang_seconds'])} a test is given"]
    lines += [f"- `{name}` {duration(seconds)}" for name, seconds in shown]
    if len(near) > len(shown):
        lines.append(f"({len(near) - len(shown):,} more)")
    return lines + [""]


def merged_page(digests):
    lines = ["## Tests by system", ""]
    lines += [f"- {head(d)}" for d in digests] or ["No system wrote a page, so each job ended before its tests did."]
    lines += [f"- Lost on {d['system']}: {p['summary']}" for d in digests for p in d["processes"] if p["lost"]]
    lines += [f"- Run again on {d['system']}: {again_line(a)}" for d in digests for a in d.get("again", [])]
    for d in digests:
        if near := d.get("near_bound"):
            names = ", ".join(f"`{name}` {duration(seconds)}" for name, seconds in near[:NEAR_BOUND_SHOWN])
            more = f" and {len(near) - NEAR_BOUND_SHOWN:,} more" if len(near) > NEAR_BOUND_SHOWN else ""
            lines.append(f"- Past half the bound of {duration(d['hang_seconds'])} on {d['system']}: {names}{more}")
    causes = {}
    for d in digests:
        for cause in d["causes"]:
            merged = causes.setdefault(cause["key"], dict(cause, count=0, tests=[], systems=[]))
            merged["count"] += cause["count"]
            merged["tests"] += [t for t in cause["tests"] if t not in merged["tests"]]
            merged["systems"].append(d["system"])
    ordered = sorted(causes.values(), key=lambda c: (-c["count"], c["key"]))
    if ordered:
        lines += ["", f"### Causes, the first {CAUSES_SHOWN} of {len(ordered)}" if len(ordered) > CAUSES_SHOWN else "### Causes"]
        for cause in ordered[:CAUSES_SHOWN]:
            lines.append(f"**{cause['count']:,} × {cause['type']}** on {', '.join(cause['systems'])}" + (f" at `{cause['frame']}`" if cause["frame"] else ""))
            lines += ["    " + line for line in entry(cause)]
    return fit(lines), ordered


def annotations(lost, causes, head_line, repeated, ended=False):
    """
    The annotations, which anyone can read where a run's log and summary need signing in: an error
    for each lost process and each cause, ten at most, each with its whole entry of the page, and
    a notice with the page's head and the lines the output repeated most. Where every test of its
    run has a result and none failed (ended, or the process's own for a digest's), a process lost to
    its time limit is said in a notice of its own with its whole entry, since the parts run after it
    gave its tests their results.
    """
    timed = [p for p in lost if (ended or p.get("ended")) and p["lost"] == "time"]
    said = [(f"Lost to its time, every test ended after it: {p['label']}", lost_entry(p)) for p in timed]
    errors = [(f"Lost: {p['label']}", lost_entry(p)) for p in lost if p not in timed]
    errors += [(f"{c['count']:,} × {c['type']}" + (f" on {', '.join(c['systems'])}" if c.get("systems") else "")
                + (f" at {c['frame']}" if c["frame"] else ""), entry(c)) for c in causes]
    notice = [head_line] + [f"{count:,} × {line}" for line, count in repeated]
    return errors[:ANNOTATIONS], notice, said


def publish(lines, notes, results_dir=None, d=None):
    errors, notice, said = notes
    print(BEGIN)
    print("\n".join(lines))
    print(END)
    if results_dir is not None:
        with open(os.path.join(results_dir, "digest.md"), "w", encoding="utf-8") as f:
            f.write("\n".join(lines) + "\n")
        with open(os.path.join(results_dir, "digest.json"), "w", encoding="utf-8") as f:
            json.dump(d, f, indent=1)
    for title, message in errors:
        annotate("error", title, message)
    for title, message in said:
        annotate("notice", title, message)
    annotate("notice", "The tests", notice)
    summarize(lines)


def duration(seconds):
    seconds = round(seconds)
    return f"{seconds // 60} m {seconds % 60} s" if seconds >= 60 else f"{seconds} s"


def commit():
    if os.environ.get("GITHUB_SHA"):
        return os.environ["GITHUB_SHA"][:8]
    try:
        return subprocess.run(["git", "rev-parse", "--short=8", "HEAD"], cwd=ROOT, capture_output=True, text=True).stdout.strip() or "?"
    except OSError:
        return "?"


# -- Main

def main():
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("parts", nargs="*", help="names after Engine.Tests. to run, each a process, as Rendering")
    parser.add_argument("--parts", dest="all_parts", action="store_true", help="run the suite in its parts, each a process")
    parser.add_argument("--split", action="append", default=[], metavar="PART=N[+CLASS...]",
                        help="run a part in N processes by its test classes, as Rendering=2, each class named after a + in one of its own")
    parser.add_argument("--only", action="append", default=[], metavar="LABEL",
                        help="with --parts, run the parts of these labels alone, as Core or 'Rendering GlobalIlluminationTests'")
    parser.add_argument("--except", dest="leave", action="append", default=[], metavar="LABEL",
                        help="with --parts, run every part but those of these labels")
    parser.add_argument("--system", help="the name the page gives the system, as 'Windows, first half'")
    parser.add_argument("--no-build", action="store_true", help="pass --no-build to dotnet test")
    parser.add_argument("--read", metavar="DIR", help="write the page of the results already in DIR")
    parser.add_argument("--digest", metavar="DIR", nargs="+", help="one page from the digest.json in each DIR")
    parser.add_argument("--results", default=os.path.join(ROOT, PROJECT, "TestResults"), help="where results, output and the page go")
    parser.add_argument("--project", default=PROJECT)
    parser.add_argument("--dotnet", default="dotnet", help="the command that stands for dotnet")
    parser.add_argument("--timeout-minutes", type=float, default=40)
    parser.add_argument("--hang-minutes", type=float, default=5)
    parser.add_argument("--memory-mb", type=int, default=4096)
    parser.add_argument("--shuffle-seed", type=int, metavar="N",
                        help="after a suite that passed, run it whole once more with each stage's systems shuffled by N")
    parser.add_argument("--shuffled-only", action="store_true",
                        help="with --shuffle-seed, run the shuffled suite alone, as a job of its own beside the one in order")
    args = parser.parse_args()
    # A Windows console's code page may lack what the page writes, so the log is UTF-8 everywhere.
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")

    if args.digest:
        digests = []
        for folder in args.digest:
            path = folder if folder.endswith(".json") else os.path.join(folder, "digest.json")
            try:
                with open(path, encoding="utf-8") as f:
                    digests.append(json.load(f))
            except (OSError, ValueError):
                print(f"no digest at {path}")
        lines, causes = merged_page(digests)
        lost = [dict(p, label=f"{p['label']} on {d['system']}", ended=d["failed"] == 0 and d["no_result"] == 0)
                for d in digests for p in d["processes"] if p["lost"]]
        repeated = [r for d in digests for r in d["repeated"]][:REPEATED_SHOWN]
        publish(lines, annotations(lost, causes, "; ".join(head(d) for d in digests) or lines[-1], repeated))
        return 0

    if args.read:
        d = digest(args.read, [], [], 0, args.hang_minutes * 60)
        publish(page(d), annotations([], d["causes"], head(d), d["repeated"]), args.read, d)
        return 0 if d["failed"] == 0 else 1

    results = os.path.abspath(args.results)
    os.makedirs(results, exist_ok=True)
    for name in os.listdir(results):
        if (name.startswith("results") and name.endswith(".trx")) or (name.startswith("output") and name.endswith(".txt")) or name.startswith("digest."):
            os.remove(os.path.join(results, name))
    dotnet = shlex.split(args.dotnet, posix=os.name != "nt")

    if args.system:
        global SYSTEM
        SYSTEM = args.system
    # The shuffled run alone, which Linux runs in a job beside the one in order rather than after
    # it, since the two in one job took twice a suite's time and came near the job's limit.
    if args.shuffled_only:
        if args.shuffle_seed is None:
            print("--shuffled-only runs the suite shuffled by --shuffle-seed, which it needs.", flush=True)
            return 2
        return 0 if shuffled(dotnet, args, results, args.shuffle_seed) else 1
    splits = dict(given.split("=", 1) for given in args.split)
    started = time.monotonic()
    processes, listed = [], []
    if args.parts:
        processes = [Process(name, f"FullyQualifiedName~{PREFIX}{name}.") for name in args.parts]
    elif args.all_parts:
        listed = list_tests(dotnet, args)
        processes = parts_of(listed, splits)
        if args.only or args.leave:
            # A class dealt to several processes is named by its own label, as the page names it.
            labels = {p.label for p in processes} | {p.group for p in processes if p.group}
            if unknown := [label for label in args.only + args.leave if label not in labels]:
                print(f"No part is labeled {', '.join(unknown)}. The parts are {', '.join(sorted(labels))}.", flush=True)
                return 2
            every = processes
            processes = [p for p in every if (not args.only or p.label in args.only or p.group in args.only)
                         and p.label not in args.leave and p.group not in args.leave]
            # The tests of the parts left out are no part of this run, so none counts as without a result.
            kept = {p.label for p in processes}
            listed = [name for name in listed if label_of(name, every) in kept]
    else:
        processes = [Process("the suite", None)]

    done = []
    for process in processes:
        done.append(run(dotnet, process, args, results))
        print(process.summary(), flush=True)
        run_again(dotnet, process, args, results, done)
    if not args.parts and not args.all_parts and done[0].lost:
        # Run again in parts, each a process, so a part that is lost costs only its own tests, and
        # only the parts holding a test the whole run gave no result, each with those tests alone,
        # since every part run again from the start, after a whole run that ran out its time on a
        # slow runner, could take the job past its limit with no page written.
        listed = list_tests(dotnet, args)
        parts = parts_of(listed, splits)
        for process in parts:
            held = [name for name in listed if label_of(name, parts) == process.label]
            left = without_result(held, done[0].finished)
            if not left:
                print(f"{process.label}: every test ended in the whole run, so it is not run again", flush=True)
                continue
            if len(left) < len(held) and (narrowed := left_filter(left, held)):
                process.filter = narrowed
                print(f"{process.label}: {len(left):,} of its {len(held):,} tests had no result in the whole run, so those alone run again", flush=True)
            done.append(run(dotnet, process, args, results))
            print(process.summary(), flush=True)
            run_again(dotnet, process, args, results, done)

    d = digest(results, done, listed, time.monotonic() - started, args.hang_minutes * 60)
    # A run whose every test has a result and none failed passes where a process was lost to its
    # time limit alone, the loss said in a notice, as a whole run on a slow runner runs out its time
    # before the parts give the rest of its tests their results, where failing it would end the
    # step with exit code 1 and skip the pack though every test passed. A crash, a hang or a climb
    # of memory is a fault the run met, whatever the parts gave after.
    ended = d["failed"] == 0 and d["no_result"] == 0
    publish(page(d), annotations([p for p in d["processes"] if p["lost"]], d["causes"], head(d), d["repeated"], ended), results, d)
    passed = ended and all(p.lost in (None, "time") for p in done)
    if args.shuffle_seed is not None:
        if not passed:
            print(f"The suite failed in the order its systems were added, so it is not run again shuffled by the seed {args.shuffle_seed}.", flush=True)
        elif not shuffled(dotnet, args, results, args.shuffle_seed):
            return 1
    return 0 if passed else 1


def shuffled(dotnet, args, results, seed):
    """Runs the suite whole once more with each stage's systems shuffled by the seed, into a folder of
    its own under the results, writes its page there, and says whether every test passed."""
    folder = os.path.join(results, "shuffled")
    os.makedirs(folder, exist_ok=True)
    for name in os.listdir(folder):
        if (name.startswith("results") and name.endswith(".trx")) or (name.startswith("output") and name.endswith(".txt")) or name.startswith("digest."):
            os.remove(os.path.join(folder, name))
    process = run(dotnet, Process("the suite", None), args, folder, seed)
    print(process.summary(), flush=True)

    d = digest(folder, [process], [], process.seconds, args.hang_minutes * 60)
    d["system"] += f" shuffled by the seed {seed}"
    passed = d["failed"] == 0 and d["no_result"] == 0 and process.lost in (None, "time")
    lines = page(d)
    notes = annotations([p for p in d["processes"] if p["lost"]], d["causes"], head(d), d["repeated"])
    if not passed:
        again = f"build/test.py --shuffle-seed {seed}"
        said = f"Each stage's systems were shuffled by the seed {seed}, and `{again}` runs the suite in the same order again."
        lines = fit([lines[0], "", said, ""] + lines[2:])
        notes = ([(f"Shuffled by the seed {seed}", [said])] + notes[0], notes[1], notes[2])
    publish(lines, notes, folder, d)
    return passed


if __name__ == "__main__":
    sys.exit(main())

#!/usr/bin/env python3
"""Stands for dotnet in the tests of build/test.py, so they need no dotnet and no suite.

Its tests are 40 under Rendering, 30 of the class Drawing and 5 each of Lighting and Shadows, 35
under Api and 5 of NormTests, each passing test's results giving it seven seconds for each place it
stands at in the list. Asked for them with --list-tests it lists them. Asked to run them with no
filter, as the suite whole, it does what E3D_STANDIN says: hang, grow until it is ended, or die with
exit code 134, leaving a minidump where the runtime is asked to and saying, as createdump does, the
thread it crashed on and its signal, or die-unsaid, the same without that line, or most, ending
every test of Api, each in under a millisecond, and of NormTests, one of those failing with its
message, and ten of Rendering, each longer than the one before, and then hanging. With a filter, as
a part, it passes the tests the filter takes and writes their results file, a filter of clauses
joined by | taking a test any of them takes. Told large, the suite whole holds a hundred megabytes
for two seconds while the third test of NormTests runs, as that test's result says by its times, and
passes. Told shuffle-fails, the suite whole passes, unless E3D_SCHEDULE_SHUFFLE_SEED is set, when
one test of NormTests fails, as a test leaning on the order of an app's systems does in another
order. Where E3D_STANDIN_HANG names a class, a part whose tests are all that class's ends each of
them, the later in the list the longer each took, and then hangs. Told compile, a run that holds
Drawing's fourth test fails it as a pipeline's failed compile does, and every test of Rendering
after it as a process whose compiler died fails them, and Drawing's second with a cause of its own,
and a run that does not hold the fourth passes. Where E3D_STANDIN_ADDED names a class, five tests of
it under Rendering are listed and run beside the others. Each result says when its test started, a
second after the one before it.
"""

import os
import sys
import time
from datetime import datetime, timezone

TESTS = ([f"Engine.Tests.Rendering.Drawing.Draws_{i}" for i in range(30)]
         + [f"Engine.Tests.Rendering.Lighting.Shines_{i}" for i in range(5)]
         + [f"Engine.Tests.Rendering.Shadows.Falls_{i}" for i in range(5)]
         + [f"Engine.Tests.Api.Calls.Answers_{i}" for i in range(35)]
         + [f"Engine.Tests.NormTests.N_1_{i}" for i in range(5)])
if os.environ.get("E3D_STANDIN_ADDED"):
    TESTS += [f"Engine.Tests.Rendering.{os.environ['E3D_STANDIN_ADDED']}.Holds_{i}" for i in range(5)]


def duration_of(name):
    """A test's time as a results file holds it, seven seconds for each place it stands at in the list."""
    seconds = TESTS.index(name) * 7
    return f"00:{seconds // 60:02}:{seconds % 60:02}.0000000"


# A failed compile's message as the suite's check of the errors a test logged gives it.
COMPILE = ("N 3.7: the engine logged 2 errors during this test, the first: [Vulkan.Validation] [Validation] Validation Error: "
           "VK_ERROR_INITIALIZATION_FAILED: Compute pipeline compile failed (Error code 2):\nCompilation failed.")


def failure(name, shuffled, compiled):
    """The message a test fails with, or None where it passes."""
    if shuffled and name.endswith("N_1_3"):
        return f"Expected the order to hold, but seed {shuffled} broke it."
    if compiled and name == "Engine.Tests.Rendering.Drawing.Draws_1":
        return "Expected the floor to be lit, but it was dark."
    if compiled and name == "Engine.Tests.Rendering.Drawing.Draws_3":
        return COMPILE
    if compiled and ".Rendering." in name and TESTS.index(name) > 3:
        return "[-3] ErrorInitializationFailed - Vulkan error occured"
    return None


def value(flag):
    args = sys.argv[1:]
    return args[args.index(flag) + 1] if flag in args else None


def taken(name, filter_):
    return any(all(holds(name, clause) for clause in either.split("&")) for either in filter_.split("|"))


def holds(name, clause):
    if clause.startswith("FullyQualifiedName!~"):
        return clause[len("FullyQualifiedName!~"):] not in name
    if clause.startswith("FullyQualifiedName~"):
        return clause[len("FullyQualifiedName~"):] in name
    if clause.startswith("FullyQualifiedName="):
        return clause[len("FullyQualifiedName="):] == name.split("(")[0]
    if clause.startswith("FullyQualifiedName!="):
        return clause[len("FullyQualifiedName!="):] != name.split("(")[0]
    return True


def main():
    if "--list-tests" in sys.argv:
        print("The following Tests are available:")
        for name in TESTS:
            print("    " + name)
        return 0

    filter_ = value("--filter")
    if filter_ is None:
        mode = os.environ.get("E3D_STANDIN", "pass")
        if mode == "most":
            for name in TESTS[40:]:
                if name.endswith("N_1_3"):
                    print(f"  Failed {name} [3 ms]\n  Error Message:\n   Expected the rule to hold, but it did not.\n"
                          "  Stack Trace:\n     at Engine.Tests.NormTests.N_1_3() in /src/NormTests.cs:line 30", flush=True)
                else:
                    print(f"  Passed {name} [{'< 1 ms' if '.Api.' in name else '2 ms'}]", flush=True)
            for i in range(10):
                seconds = i * 7
                print(f"  Passed {TESTS[i]} [{f'{seconds // 60} m {seconds % 60} s' if seconds >= 60 else f'{seconds} s'}]", flush=True)
            time.sleep(600)
        print("  Passed Engine.Tests.Api.Calls.Answers_0 [1 ms]", flush=True)
        if mode == "hang":
            time.sleep(600)
        elif mode == "grow":
            # 200 MB a second, up to a gigabyte, so a system where the script cannot read it
            # takes no more before the time limit ends it. Each step copies random bytes, since
            # macOS can compress a page of one byte repeated when memory is short, and a compressed
            # page is left out of the resident size the script reads.
            held = []
            block = os.urandom(10 * 1024 * 1024)
            while True:
                if len(held) < 100:
                    held.append(bytearray(block))
                time.sleep(0.05)
        elif mode in ("die", "die-unsaid"):
            # How far a test had got, and the minidump the runtime leaves where it is asked to.
            print("[leak test] app 37 of 100", flush=True)
            if mode == "die":
                print("[createdump] Gathering state for process 4242 testhost", flush=True)
                print("[createdump] Crashing thread 1a2e signal 11 (000b)", flush=True)
            dump = os.environ.get("DOTNET_DbgMiniDumpName")
            if dump:
                with open(dump.replace("%e", "testhost").replace("%p", "4242"), "wb") as f:
                    f.write(b"MDMP")
            print("the last words of a process about to die", flush=True)
            os._exit(134)

    names = [name for name in TESTS if filter_ is None or taken(name, filter_)]
    hang = os.environ.get("E3D_STANDIN_HANG")
    if hang and names and all(f".{hang}." in name for name in names):
        for name in names:
            seconds = TESTS.index(name) * 7
            print(f"  Passed {name} [{f'{seconds // 60} m {seconds % 60} s' if seconds >= 60 else f'{seconds} s'}]", flush=True)
        time.sleep(600)
    results = value("--results-directory")
    logger = next(arg for arg in sys.argv if arg.startswith("trx;LogFileName="))
    path = os.path.join(results, logger.split("=", 1)[1])
    shuffled = os.environ.get("E3D_STANDIN") == "shuffle-fails" and os.environ.get("E3D_SCHEDULE_SHUFFLE_SEED")
    compiled = os.environ.get("E3D_STANDIN") == "compile" and "Engine.Tests.Rendering.Drawing.Draws_3" in names
    large = None
    if filter_ is None and os.environ.get("E3D_STANDIN") == "large":
        begun, held = time.time(), os.urandom(100 * 1024 * 1024)
        time.sleep(2)
        large = "Engine.Tests.NormTests.N_1_2", begun, time.time()
        del held
    rows = ""
    for i, name in enumerate(names):
        started = f"2000-01-01T00:{i // 60:02}:{i % 60:02}.0000000+00:00"
        ended = started
        if large and name == large[0]:
            started, ended = (datetime.fromtimestamp(at, timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%f0+00:00") for at in large[1:])
        message = failure(name, shuffled, compiled)
        rows += (f'<UnitTestResult testName="{name}" outcome="Failed" startTime="{started}"><Output><ErrorInfo><Message>{message}'
                 f'</Message><StackTrace>   at {name}()</StackTrace></ErrorInfo></Output></UnitTestResult>' if message
                 else f'<UnitTestResult testName="{name}" outcome="Passed" startTime="{started}" endTime="{ended}" duration="{duration_of(name)}" />')
    with open(path, "w", encoding="utf-8") as f:
        f.write('<?xml version="1.0" encoding="utf-8"?><TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
                f"<Results>{rows}</Results></TestRun>")
    for name in names:
        print(f"  Passed {name} [1 ms]")
    return 0


if __name__ == "__main__":
    sys.exit(main())

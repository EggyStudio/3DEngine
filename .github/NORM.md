# Norm

The rules BevyCSharp and 3DEngine keep, each with a number, a reason and what checks it. It is the
same file in both repositories and is written by the session that writes [REVIEW.md](REVIEW.md).
[SHARED.md](SHARED.md) says what the two engines have, and this says what they keep.

## Scope

The norm covers how each engine is laid out and built: its library, generators, tests, examples,
games, documents, build scripts and workflows, and how work on them is done. What an engine does
is its own design, which the annexes point to.

## Terms

| Term | Meaning |
|---|---|
| the library | The project a game references, `BevyCSharp/` or `3DEngine/` |
| the package | The library as packed for NuGet, with its natives |
| the followed engine | The engine whose way of working a library follows, Bevy for BevyCSharp and raylib for 3DEngine |
| an example | A program in the examples project, opened by name |
| a capture | The picture the pack workflow takes of an example or a game |
| a game | A project under `games/`, built from the package; the feature test beside the games is not one, built from the package in 3DEngine and in BevyCSharp on the tree's projects unless a version is named, as the pack run and the testers' zips name one |
| the workflow | The build workflow, which GitHub runs on a push, and the pack workflow, run by hand; a rule names the one it means, and one that names neither means both |
| the pack run | A run of the pack workflow, which runs the build workflow's jobs whole, the ones a push skips among them, and packs after them |
| a batch | One finished piece of work, which is one commit |
| the working session | The session that writes an engine |
| the reviewing session | The session that reads both engines and writes REVIEW.md, SHARED.md and this file |
| the owner | The person both sessions work for |
| a rule's list | The file `build/norm/<number>.txt`, the places that do not yet keep a rule |

## How a rule is kept

A rule is one sentence in bold with its number, then why it is a rule, then what checks it. A
number is never given to another rule, and a rule withdrawn keeps its number and says so.

A check is a test in the class `NormTests` of the engine's test project, named for the rule, as
`N_3_3` is for N 3.3, with a message that begins with the rule's number. It runs with every other
test. Where a build setting or a step of the workflow is the check, the rule names that.

Code that does not keep a rule on the day the rule is written goes on the rule's list, a place a
line, with a few words of why where that helps. The test fails for a place that is not listed and
for a line whose place keeps the rule or is gone, so a list only gets shorter. A place on a list
is mended when a batch next touches it, and a mending that only moves code is a commit of its
own, apart from the batch whose work touched the file.

A rule may leave a kind of place out, and says which. Those places are on its list too, each with
its reason after a tab, and they stay there. A line with no reason is a place to mend.

One test holds this file and the tests to each other. It reads its engine's column of the table
under Conformance. A cell that begins `listed`, or begins `checked` and names `NormTests`, has its
test there, every test in `NormTests` is named for a rule that is here, and every list is the list
of a test.

A rule no machine can check says by review, and the reviewing session holds it when it reads a
commit.

## 1 Layout

**N 1.1 The library is a project an area where it is split and one project otherwise, each project
in its area's folder with its assembly and package named for the repository and the area, the flat
API's project over them the one package a game references at the one version, and its namespaces are
the ones its annex lists.** A game finds what it calls behind one `using` and one package, and a
second namespace or a second package to reference is a decision somebody made and wrote down. A test
reads the built library's public types and fails for a namespace the annex does not have.

**N 1.2 A public type that is not nested is declared in a file named for it, `Type.cs`, or
`Type.Part.cs` for a part of it.** A type is found by its name with no search, and two batches
meet in one file less often. A test reads the library's sources, with a list.

**N 1.3 A source file has at most 800 lines, generated files apart.** A file is read whole before
it is changed, by a person or by a session, and COMMITS.md has a section for the batches that
meet in a large one. A test counts the lines of the library, the tests, the examples and, in
BevyCSharp, the bridge, with a list.

**N 1.4 A test class is in the folder of the area it tests, the test project laid out as the
library is, and what the tests share is at its root.** A test is found from the code it holds, and
the code from its test. The norm's own class is at the root too. A test of what is no area of the
library, such as the documents or the package, is in a folder named for what it tests and is left
out. A test compares the two trees, with a list.

**N 1.5 Every top folder of the repository, the hidden ones apart, and every top folder of the
library is named in the table of areas in AGENTS.md, by a row of its own or by a row for a folder
within it.** A session reads that table to find where a thing belongs, and a folder it does not
name is found by search or not at all. A project is in a top folder, so the folder's row is the
project's. A test compares the table with the folders.

**N 1.6 Where the code is several projects, they lie in layers, each referencing projects of the
layers below it alone, the layers listed in the norm test.** A reference upward or across a layer is
a cycle in the making, and the compiler holds what the project files say, so the test reads the
project files' references against the list and fails one that points up or sideways. A repository of
one project keeps its areas in the same layers until its split by a test that reads from the built
library what each file names of another, each file placed in its area by a list.

## 2 The public surface

**N 2.1 A type is public only when a game reaches it, and what is public is a checked-in listing
that a tool writes from the built library.** Each public type is a promise a game may come to rely
on, and a change to the listing is read as a change to that promise. A test fails when the listing
and the library differ.

**N 2.2 Every public member is documented, and one that is not fails the build.** The
documentation is the help a game's author sees at the call, and it is carried in the package. The
build treats the compiler's warning for a missing comment, CS1591, as an error in the library.

**N 2.3 Every public call has its line in CHEATSHEET.md.** The cheatsheet is the API on one page,
and it is true only while something holds it. A test compares the names.

**N 2.4 A commit that removes or reshapes a line of the public listing says so under Replies, and
the owner sets the version before the next package.** The patch number counts commits and says
nothing of what broke. By review.

**N 2.5 The library reflects on nothing at runtime that a generator can register, and a game
published native runs in the workflow.** A game published trimmed or native keeps only what the
compiler can see is used. The pack workflow publishes a game native and plays it.

**N 2.6 A file that is missing, empty, cut short or not what its name says is answered with a
message that names it, and no exception or panic leaves the engine for it.** A game reads files
its players and its artists made. One test gives every loader each kind of bad file, as a table.

**N 2.7 An example compiles on the package alone.** A picture in the README opens an example as the
way to do a thing, so what it calls has to be what a game can call. The pack workflow builds
examples in a project of their own on the packed package.

**N 2.8 Every package the library references is in the engine's list of packages with what it is
used for, and adding one is the owner's.** A dependency is surface the engine answers for. A test
compares the project file with the list its annex names. Where the library's areas are projects
packed as one package, the project that is packed names each package from outside that an area
builds on, at the version the area names, since a package depends on what its own project names, and
a test holds the two alike.

**N 2.9 A loader keeps no file open once a load returns.** A file the engine still holds cannot
be written by the tool that made it, and on Windows cannot be removed, which ended a run of
3DEngine's when a child process had inherited the handle. One test loads through every loader and
finds its file let go, on Linux among the entries of `/proc/self/fd` and on Windows by opening it
for writing with no sharing.

**N 2.10 No exception leaves a callback that native code calls.** An exception that unwinds into
native code ends the process with no message, as a reader's exception inside Assimp ended
3DEngine's test host. Every method handed to native code catches everything and answers the
native side in its own terms, the first exception kept for whoever asked. A test finds a method
handed over that does not.

## 3 Tests

**N 3.1 A fault that is mended has a test that fails without the mend.** A fault with no test
comes back. By review, the commit's description saying what the test caught.

**N 3.2 A test that cannot run on a machine is reported as skipped, with its reason.** A test
that returns early passes, and a run's summary then counts more than ran. By review.

**N 3.3 A test of motion steps time by a set amount and counts frames.** A test that waits on the
machine's clock measures the machine, which 3DEngine's Windows run of `db942962` showed. A test
finds the clocks and the waits in the test project, with a list of those that are about something
outside the frame, each with its reason.

**N 3.4 A test keeps its files in a folder from the one helper, which removes it and says which
process holds what it cannot remove.** A delete in a `finally` puts its own failure in place of
the test's, and names nobody. A test finds temporary folders made or removed anywhere else, with a
list.

**N 3.5 A tolerance or a wait is changed only with the measurement that calls for it, in the
commit's description.** A tolerance widened to pass hides the fault the test found. By review.

**N 3.6 A number in a document names the command that measured it.** A number nobody can measure
again is not kept true. By review.

**N 3.7 A test in which the engine logs an error fails, unless the test says it expects that
error.** A system that throws is logged and the app goes on, so an error logged in every frame
of every headless test stood for thirteen hours in 3DEngine with the suite passing over it. The
test project hears the engine's log and fails the test, with a list of the tests that log an
error on the day the rule is taken.

## 4 Documents

**N 4.1 Prose follows STYLE.md, in comments, messages, documentation and Markdown.** Many sessions
write these files, and they read as one. A test counts the dashes STYLE.md forbids, which is the
part a machine can count, and the rest is by review with STYLE.md's own searches. A file that names
those dashes, or carries the followed engine's own words, is left out.

**N 4.2 A document is in the place of its reader.** The README is for somebody deciding and has at
most 320 lines of prose, the rows of its gallery of pictures not counted, since a row of pictures is
read in the time a line of prose is, `docs/` has a page an area for somebody using the engine, each
listed in the README, the cheatsheet is at the root, and `.github/` is for somebody working on the
engine. A test counts the README's lines outside its tables' rows and finds every page of `docs/`
among its links.

**N 4.3 Every link in the README, the cheatsheet and `docs/` leads somewhere, and a link in the
README or the cheatsheet is a full address.** The README is the package's page too, where a
relative link goes nowhere. A check follows each link, one into the repository against the
checkout with no request made.

**N 4.4 Code a document tells a reader to write is built by the workflow.** A tutorial stops
compiling the day the API moves unless something builds it. The pack workflow follows the README's
first program in a new project, and a page of steps is held to programs the pack workflow builds.

**N 4.5 A capture is a WebP file at the size of the followed engine's window, and a picture of an
example in the README opens that example's source.** One size down the gallery, small files, and
a picture that leads to the code that drew it. An example that asks for a window of its own, as
the followed engine's example does, and a game, whose window is its own, are left out of the size.
A test reads each capture's size and each picture's link.

**N 4.6 A rule is stated once, here, and a document that needs it cites its number.** A rule
written in two places comes to say two things. By review.

**N 4.7 A document or a comment a game's author or a contributor reads, the release notes among
them, gives a rule with its reason and names no one who decided it.** A reader of the package or of
the source has no person or session of the project to follow, and a reason stands on its own where a
name does not. Who chose what, and when, belongs to REVIEW.md's Decisions, and a commit's message,
from which release notes are made, says what changed and why without it. The sessions' own
documents, REVIEW.md, SHARED.md, NORM.md, AGENTS.md, COMMITS.md and ASKS.md, which the sessions
making games write, name them, and nothing else does; they say what was decided in plain general
words and seldom who, a role named only where a sentence must say who holds a decision, quoting no
one's own words and carrying nothing personal, since they are published with the source.
No file and no picture names the machine a session works on by its GPU's or its CPU's model, a
figure giving its device by role, as the development GPU. `NormTests`
over every Markdown file but those six, over the comments of every source, shader, script, manifest
and workflow, and the pack workflow's step that writes the release notes, for a person or a session
named as the one who chose, decided, asked, allowed, admitted, wants, sets, files or publishes, and
for `REVIEW.md` in a page a game's author reads; a word that means a thing's owner in the code, a
widget's or a handle's, is not a name.

**N 4.8 A picture a session makes while it works, a reading, a pair before and after a mend or a
capture sent for a look, is saved in the repository in the commit of the work it belongs to.** The
pictures are the devlog's substance, and one left in a session's scratch space is gone with the
session, as a day's radiance cascade captures were. Each is a WebP under `.github/assets/readings/`,
named by the date and the item, as `2026-10-24-item-51-emitters.webp`, and its caption in DEVLOG.md,
which is generated from them, is the line the folder's `captions.md` gives it, the file's name then
a bar then one sentence, which the commit that adds the picture carries, a picture with no such line
being refused at the commit's check; a picture of no item takes the day and a name. An item that
changes what is seen ends with at least one such picture, a pair before and after where it mends,
and an item built in phases one a phase, so the devlog shows the work as it goes and not at a day's
end alone; DEVLOG.md is regenerated as each item ends, and the commit after carries it as it carries
the review's files. A reading worth the devlog's reader with no picture to carry it, a table of
numbers or a few sentences, is saved beside the pictures as a Markdown file named the same way, as
`2026-10-25-item-122-resolution.md`, and DEVLOG.md carries it on its day under the pictures. By
review, the reviewer reading each commit for the pictures its report names and regenerating
DEVLOG.md as it archives an item.

**N 4.9 A picture shows what the words claim, and carries nothing for form's sake.** A plain
capture, a pair before and after or a collage of views on a white ground, as the sessions made them
before 2026-10-31, is the form by default, and the caption says which is which. Where a picture
reads something, the session adds what that reading needs and no more, as 3DEngine's canopy and
grove sheets of item 136 did. A title and a label a panel go where several panels could be confused;
a box is drawn at a place only where a number read there is given in the caption or the note, never
a box with no reading; a difference panel against a reference, or a plot, as the light hall's floor
against the turn in BevyCSharp's item 82, goes where it says more than the frames do; and every
panel keeps the same view and exposure. A pair before and after a mend carries a third panel on its
right, the after's luminance less the before's at a gain the caption names, brighter in red and
darker in blue on the panel's own black ground, so the reader sees the change the pair claims where
the eye finds none in the two frames, as none was found in the meadow's pairs on 2026-11-08, when
the difference was asked beside them; the panel is left out only where the caption says the two
frames differ to the eye. A difference panel of any kind is signed, brighter than its reference or
its before in red and darker in blue, at a gain the caption names. The ground stays white, with
labels in dark text, the difference panel's own apart. By the decision of 2026-10-31 the plain form
stays as it was, and a sheet's parts come from its reading and not from a list. By review.

**N 4.10 Every picture a session makes is kept in the repository's dump folder, apart from the
devlog's chosen few.** N 4.8 keeps the pictures chosen for the devlog; the rest, every shot,
comparison and sheet a session makes while it works, went to its scratch space and was gone with the
session. Each goes as it is made, as captured, into `.github/dump/<date>/` under the repository,
named by the time, the item and a word, as `09-41-item-83-meadow-before.png`, with a line in that
day's `captions.md`, the file's name then a bar then one sentence, written as the shot is taken. A
picture's labels, its file name and its captions line name no person and no session, as the
documents do not (N 4.7), a picture sent in is a screenshot, a reference picture the reference or
the HDRP reference, and a sheet beside it the reference sheet; the dump's names and captions of
2026-10-31 to 11-03 were reworded so by the decision of 2026-11-03. The folder is in `.gitignore`
and never committed; it is read and pruned by day, by hand. A recording's frames and any set of
pictures past a few hundred megabytes go there as well, under a folder of their own, and never into
a session's scratch space, which is RAM-backed and held 8.8 GB of one recording's frames on
2026-10-31 until the machine ran short and another session broke; a finished experiment's frames are
deleted at once. A session takes its shots there directly rather than copying them after, so nothing
is lost when a session ends or the machine restarts. Every picture a session reads or compares is
also shown in the session as it is made, with its sentence, since the work is followed by its
pictures and a capture compared behind the scenes and never shown is work that cannot be seen. By
review, the reviewer reading a day's folder against the items worked.

**N 4.11 A comment stands on the code's own terms.** It says what the code does and why in the
engine's words, and a number taken from elsewhere stands with the reason it is right here, what it
makes the frame or the program do, the source named once in the documents' references and not in the
comment. The file names of outside assets, another product's profile or process as the explanation,
"as X works it out", and the facts of the sessions' work are not written in a comment, since a
reader of the source has none of them, and a comment that leans on them says nothing to that reader.
A comment says what the code is as it stands. It does not tell what the code was before, what a mend
changed or which fault led to it, and it does not explain one thing by likening it to another, "as
the normal is", "as before", "no longer"; it gives the reason in the code's own terms, what the
value must be and what goes wrong where it is not. It names no program built on the engine, a game
or a kind of game, as its example, since the engine's source is read by those who have never seen
that program. A comment carries no reading of before and after, no cost in milliseconds or bytes and
no account of the trials that led to the code, since those are the review's records and
RENDERING.md's and go stale at the first tuning; a number stands in a comment only where the code's
choice depends on it, a size, a count or a threshold, and then with its reason. A comparison test
names the reference it compares against, since the comparison is the test. A document outside the
review's own files, a guide, RENDERING.md or a script's words, names no item, verdict or decision of
the review by number either; a reading keeps its date and its figures, a decision is told by what
was decided, and the norm's own numbers are named freely. A commit's sentence names none either, nor
an audit or which commit of several it is, since the release notes are made of the messages. By
review, and by STYLE.md's search for the products' and the sessions' words in comments, read rather
than counted.

**N 4.12 A comment line holds to 100 columns.** A comment is read in a diff and beside its code, and
one running past the width is cut there or scrolled. A summary, a parameter or a remark too long for
one line opens onto lines of its own, and a script's docstring holds to the same width. A line
holding an address or a command alone is free of it. Existing lines are rewrapped as their files are
touched. By the Tools module's sweep, which counts them.

## 5 Examples and games

**N 5.1 An example has the followed engine's name for it where that engine has one, is opened by
name, and has a capture the pack workflow takes.** The name says which of the followed engine's
examples it answers, and the capture shows it still draws. The pack workflow captures every example.

**N 5.2 Every example of the followed engine is a row of a table that a script writes from that
engine's own list.** How much of the followed engine a library carries is counted and not
guessed. The workflow runs the script and fails when what it writes differs from the table
checked in.

**N 5.3 A game is built from the packed package and played by the pack workflow.** A game built on
the project itself does not find what the package leaves out. The pack workflow packs, builds a game
on the package and plays it with no display.

## 6 Build and package

**N 6.1 A build has no warnings, and a warning fails the workflow.** A warning left standing hides
the next one. The workflow builds with warnings as errors.

**N 6.2 The tests run on every desktop system the package ships for on every push, and what draws
runs under a validation layer where the device has one.** Path separators, file locking, file events
and the names of native libraries differ between the three, a Mac's GPU draws through Metal, and a
validation layer finds what a forgiving driver lets pass. The build workflow.

**N 6.3 A package is made by a workflow run by hand, from a commit whose tests passed, numbered by
`build/version.txt` and the count of commits since it changed, and a tag of the letter v and the
version marks the commit a package was published from and the commit that raises the major or the
minor, and no other.** A working session or the reviewer raises the major or the minor in a commit
that changes `build/version.txt` alone, when a step is done and the changes behind it are
meaningful, the major at a step the size of a release, and no commit message decides a release. Tags
mark releases time apart with meaningful changes and not commits apart, and the minor and the major
are the sessions' to raise, by the decision of 2026-11-08. The reviewer sets the tag, lightweight
with no message, as it pushes the version's commit and once a pack run has published, and pushes the
tag by itself. The pack workflow and `build/version.sh`, the tags by review.

**N 6.4 A test opens the packed package and finds what it should hold, the natives for each system
among it.** A package without a native library fails on somebody else's machine. A test.

**N 6.5 The package carries the notices of everything in it that is another's.** The licenses of
what a package is built from ask that their notices go with a copy, a compiled one too.
`THIRD-PARTY-NOTICES.md` is in the package, written by a script where the dependencies are many,
and a test holds it to them.

**N 6.6 A script that more than one system runs uses only what each system's tools read.**
macOS has BSD's tools and bash 3.2, and a script written on Linux fails there on a form only
GNU's tools read, as 3DEngine's pack did on `sed -i` until `d42a5c95`. A test reads the scripts
the jobs on Windows and macOS run, and those they call, for such forms.

**N 6.7 A run that fails says what failed in a page, on each system.** A log of 60,000 lines
names nothing, an annotation saying that a process ended with code 1 names nothing, and such a
log pasted into a session on 2026-10-05 ended the session. The page is at most 200 lines. It
has the failures by cause, each with its message, its first frames and some of its tests, and
the lines the output repeated most. It ends the step's log and is the job's summary and its
annotations, and the step's log is a line for each process and the page, with what the tests
print kept in a file. One script runs the tests and writes the page, in the workflow and for a
working session, and its own tests hold the page to its limits.

**N 6.8 A test process is held to a time and a memory, and one that is lost is found by running
the suite again in parts.** A process that takes the runner's memory takes the runner, which
left three of 3DEngine's runs on Linux with no results. A test that hangs runs for the six
hours a job is given, and a crash ends every test after it. The suite runs whole, since tests
of different areas in one process find faults neither finds alone, as 3DEngine's `c06ec659`
did, and in parts, each a process of its own, only after a process is lost. The workflow's jobs
have a time limit, and the script's tests run it against a process that hangs, one that grows
and one that dies.

## 7 Working

**N 7.1 Commits are made on `main`, and the reviewing session pushes them once the previous build
run of the repository has ended.** The pushes are the reviewing session's by the decision of
2026-10-19, so a coder never pushes and no run is canceled midway by a push. By review.

**N 7.2 A commit is one finished batch, and its message has the form COMMITS.md gives.** The history
is read by its descriptions, and release notes are written from them. A test reads the messages
back, from the commit that adds the test on. A commit that changes `build/version.txt` alone is the
setting of the version, by hand or by a session, and is left out, whatever its message, and any
other commit made by hand is left out on the rule's list with that reason, as is a commit of a
working session's pushed before its fault was seen, with the fault as its reason, since a pushed
commit is not amended; the subject is pasted from COMMITS.md and not typed, which BUILDING.md says.

**N 7.3 REVIEW.md, SHARED.md and this file have one writer, the reviewing session, and the working
session writes under Replies.** Two sessions editing one file write over each other. By review.

**N 7.4 AGENTS.md changes on the owner's word, apart from a row of its table of areas that N 1.5
asks for.** Every session reads it first. By review.

**N 7.5 A branch is named for its work, never `claude/` nor a random string, and exists only while a
second session writes to the repository.** A session with `main` to itself commits on `main`. A
second writer, a cloud session among them, works on a branch such as `modeling`; the local session
cherry-picks its commits onto `main` with the repository's author and without a trailer, and the
reviewing session deletes the branch once its commits are on `main`. Decided on 2026-10-23. By
review.

**N 7.6 Every commit's author and committer are the owner's identity, on every branch.** A session
sets `user.name` and `user.email` to that identity before its first commit, a cloud session among
them, and a commit with any other identity is pushed nowhere; one that was is rewritten before it
goes anywhere, and a branch that carried one is deleted with its workflow runs. Decided on
2026-10-23, after the cloud sessions' branches named another author as their sole contributor. By
review, the reviewing session reading the author of every commit it pushes or has cherry-picked.

**N 7.7 A session spends tokens on what changes the work.** The weekly usage ran out in three days
twice, in October 2026, with four sessions working around the clock. A report to the reviewing
session is a few lines, the hash, what changed, a departure if any, the numbers that matter and the
checks, the detail in the commit's words and the devlog note; no log, table or file is pasted into a
message, a path is given. Before a batch and before a commit a session reads REVIEW.md's head, the
items it works on and the Replies, not the whole file, and reads a file's part by a search rather
than the file. A proposal is made once an item in a few lines and answered once; a reading is taken
once and recorded once. The whole suite runs once a commit on the device that traces rays, and a
software device draws only the rows the commit adds or touches, since the runners draw them all. A
new row that a software device skips is read on the first device with the rays traced and with the
rays marched, since a runner may have a device that only marches them. Filtered runs serve while
working, and a form on trial gets no test until it is taken. The reviewing session records a commit
in a few lines, the detail in the archive's item, the note and the commit, and its watch wakes once
an hour, the runs' ends reported by waits. By review, the reviewer reading each report's and each
record's length.

**N 7.8 A session runs a program offscreen or headless, and opens a window only to read what a
window alone shows.** Decided on 2026-10-30. A test, a reading, a capture and a drive run offscreen
or headless as they do; a window is opened on the development machine for the window's own
questions, the swapchain and its format, the modes and sizes, a screenshot read against an offscreen
capture, and closed when read. By review.

**N 7.9 The machine has one GPU, and a session takes its lock for what it runs there.** A program
run on the GPU is started through `flock` on `/run/user/1000/gpu.lock`, shared (`flock -s`) for a
suite, a capture, a recording or a drive and exclusive (`flock -x`) for a timing or a traced
reference, so a timing waits for the others' programs to end and none starts under it. The lock is
held until the program has ended, so a launcher that returns while its program keeps running, as
`e3d open` does, is wrapped together with the script that stops the program. A build under the lock
runs with MSBuild's node reuse off, MSBUILDDISABLENODEREUSE=1, since its nodes outlive the build by
a quarter of an hour and keep the lock's descriptor, as 14 of them held it for 14 minutes on
2026-11-10, and with the compiler's server off, -p:UseSharedCompilation=false, since Roslyn's server
outlives a build the same way and held the lock before a waiting timing on 2026-11-11. A look at
`nvidia-smi` is no turn, since another session's program can start a second after it, and three
readings were spoiled so within an hour on 2026-11-09. A program served for a reading is stopped as
soon as its pictures and numbers are taken, and the files are read with it stopped. A script stopped
under the lock ends its programs too, since a program left running keeps the lock it inherited, as a
served example held it for 70 minutes after its trial was stopped on 2026-11-10 with its own
session's suite waiting behind it; after stopping one, `lslocks` is read, and a run that has not
started within a few minutes is looked into and not waited on. The lock gives a waiting timing no
place before a suite that asks after it, so a session reads `lslocks` before it takes the shared
lock and waits where an exclusive one stands, held or waiting, and a script of several runs takes
the lock a run at a time, since a timing waited 35 minutes on 2026-11-11 while a second shared
holder joined the first. A build takes the shared lock as a suite does, though it draws nothing,
since a timing reads the frame's CPU stages too and a build running beside one doubled every stage
of a flight on 2026-11-14. A timing that waits for the exclusive lock puts a file
`/run/user/1000/gpu.waiting/<repository>-<pid>` for as long as it waits or holds and removes it at
its end, since a wait that polls holds no lock and shows in no list of holders, and a job that takes
the shared lock starts only while that folder holds no file whose process lives. A job under the
shared lock that runs longer than ten minutes is split into parts of a few minutes, each asking the
folder again before it starts, but a compile of one crate or project, which no part divides and
which asks the folder once, since a run of 35 minutes held a timing back on 2026-11-17 though it
began before the timing's wait. A series of timings takes its turns too, one session's waiting file
standing no longer than fifteen minutes in thirty while a shared job of another session waits, since
a series of two hours kept two sessions' suites from starting on 2026-11-17. A program that holds
over 1.5 GiB of the card's memory, a large scene's among them, takes the lock exclusive as well,
with no quiet wait before it and held no longer than ten minutes, since two such programs side by
side overfill the GPU's memory. A session whose wait grows long tells the reviewing session in a line, which
gives the order, an engine's illumination read first. By review.

The Tools module's `scripts/gpu.py` is the one gate for this lock, and no session writes its own or
calls `flock` itself. `gpu.py shared -- <command>` and `gpu.py exclusive -- <command>` take the
lock, write and clear the marks and keep the bounds, and `gpu.py status` lists who holds and who
waits. A build or a test that opens no graphics device takes no lock at all, and a repository none
of whose programs opens one never takes it.

**N 7.10 A session leaves the machine its memory.** The machine's memory ran out three times, the
last on 2026-11-10, when one line of Python read a session's transcript of 4 GB whole and grew to 27
GB while 18 GB of old frames stood in the RAM-backed /tmp and filled the swap, which is memory too.
A large file is searched as a stream, by grep or line by line, and never read whole, a session's
transcript above all. A program or a script that loads frames or a large file runs in a scope with a
memory bound, as the suites do. Frames, recordings and builds are written to disk, the dump or a
folder under the home's cache, and not to /tmp, and a done item's scratch is deleted when the item
closes. By review, the reviewing session reading the memory and each session's scratch at its watch.

**N 7.11 A session's programs keep their caches in a folder of the session's own.** The engine's
caches of shaders, pipelines and scene packs stand in the account's cache folder, which the
account's own programs read and write, and a session's plays on 2026-11-11 read and wrote the game's
pipelines' file there, 94 MB piled up from every package run on the account, so that a reading of a
warm cache stood on what other runs had left. A program a session starts runs with XDG_CACHE_HOME
naming a folder under the session's work folder in the home's cache; a warm cache is made there by a
first run; and a session leaves the account's own cache alone, neither reading its files into a
trial nor copying, writing or clearing them, unless the owner says so for that file. A session's
work folder under the shared work directory carries its repository's name before the item's number,
as 3dengine-i264 or voxel-i264, so two sessions on one item do not share one, and a session neither
writes into nor clears a folder it did not make. By review.

## Conformance

`checked` names what checks the rule. `listed` is checked with that many places to mend on the
rule's list, what the rule leaves out being counted apart. `to take` has no check yet, whether or
not the code keeps the rule. `by review` is held by the reviewing session.

| Rule | 3DEngine | BevyCSharp |
|---|---|---|
| N 1.1 | checked, `NormTests` | checked, `NormTests` |
| N 1.2 | checked, `NormTests` | listed 176, `NormTests` |
| N 1.3 | checked, `NormTests` | listed 4, `NormTests`, 2 of them in the bridge |
| N 1.4 | checked, `NormTests`, 14 left out | listed 73, `NormTests`, 28 left out |
| N 1.5 | checked, `NormTests` | checked, `NormTests` |
| N 1.6 | checked, `NormTests` | checked, `NormTests.N_1_6` over the built library by the areas' list, until item 119's split sets the projects |
| N 2.1 | checked, `PublicSurfaceTests` and `PublicApi.txt` | checked, `PublicSurfaceTests` and `PublicApi.txt` |
| N 2.2 | checked, CS1591 an error in `3DEngine.csproj` | checked, CS1591 and the doc faults errors in `BevyCSharp.csproj` |
| N 2.3 | checked, `CheatsheetTests` | checked, `CheatsheetTests` |
| N 2.4 | by review | by review |
| N 2.5 | checked, `build/play-native.sh` in both workflows | checked, `build/play-native.sh` in the pack workflow |
| N 2.6 | checked, `BadFileTests` | checked, `BadFileTests` |
| N 2.7 | checked, `build/examples-on-package.sh` in both workflows | checked, `build/examples-on-package.sh` in the pack workflow |
| N 2.8 | checked, `NormTests` | checked, `NormTests` |
| N 2.9 | checked, `FileHandleTests` | checked, `FileHandleTests` |
| N 2.10 | checked, `NormTests` | checked, `NormTests` |
| N 3.1 | by review | by review |
| N 3.2 | by review | by review |
| N 3.3 | checked, `NormTests`, 9 left out | checked, `NormTests`, 7 left out |
| N 3.4 | checked, `NormTests` | listed 39, `NormTests` |
| N 3.5 | by review | by review |
| N 3.6 | by review | by review |
| N 3.7 | checked, `FailOnLoggedErrors` | checked, `FailOnLoggedErrors` |
| N 4.1 | checked, `NormTests`, 2 left out | checked, `NormTests`, 4 left out |
| N 4.2 | checked, `NormTests` | checked, `NormTests` |
| N 4.3 | checked, `DocumentLinkTests` | checked, `build/check-docs.py` run by a test of the suite, outside links by hand (item 24) |
| N 4.4 | checked, `build/readme-walk.sh` in both workflows and `FirstGameTests` | checked, `build/readme-walk.sh` in the pack workflow |
| N 4.5 | checked, `NormTests`, 20 left out | checked, `NormTests` |
| N 4.6 | by review | by review |
| N 4.7 | checked, `NormTests` and `PackageContentsTests` | checked, `NormTests` |
| N 4.8 | by review | by review |
| N 4.9 | by review | by review |
| N 4.10 | by review | by review |
| N 4.11 | by review, and STYLE.md's search | by review, and STYLE.md's search |
| N 4.12 | to check, the Tools module's sweep | to check, the Tools module's sweep |
| N 5.1 | checked, the pack workflow's capture of every example | checked, the pack workflow's capture of every example |
| N 5.2 | checked, `NormTests.N_5_2` before a commit and `build/examples-table.py --check` in the workflow | checked, `build/examples-table.py --check` in the workflow |
| N 5.3 | checked, the pack workflow's games | checked, the pack workflow's Courtyard |
| N 6.1 | checked, `-warnaserror` in the workflow | checked, `-warnaserror` and `CARGO_BUILD_WARNINGS=deny` in the workflow |
| N 6.2 | checked, `build.yml` | checked, `build.yml`, the macOS job green at `156d2ce` |
| N 6.3 | checked, `pack.yml` and `build/version.sh`; the tags by review | checked, `pack.yml` and `build/version.sh`; the tags by review |
| N 6.4 | checked, `PackageContentsTests` | checked, `NormTests` on the packed package |
| N 6.5 | checked, `PackageContentsTests` | checked, `NormTests` |
| N 6.6 | checked, `ScriptTests` | checked, `ScriptTests` |
| N 6.7 | checked, `build/test.py` in the workflow and `TestScriptTests` | checked, `build/test.py` in the workflow and `TestScriptTests` |
| N 6.8 | checked, `build/test.py` in the workflow and `TestScriptTests` | checked, `build/test.py` in the workflow and `TestScriptTests` |
| N 7.1 | by review | by review |
| N 7.2 | checked, `NormTests`, 5 left out | checked, `NormTests` |
| N 7.3 | by review | by review |
| N 7.4 | by review | by review |
| N 7.5 | by review | by review |
| N 7.6 | by review | by review |
| N 7.7 | by review | by review |
| N 7.8 | by review | by review |
| N 7.9 | by review | by review |
| N 7.10 | by review | by review |
| N 7.11 | by review | by review |
| B 1 | | checked, `NativeLoader` at load |
| B 2 | | by review |
| B 3 | | checked, `NormTests`, 15 left out |
| B 4 | | by review |

## How the norm changes

Decided on 2026-10-05. The reviewing session adds a rule alone when the rule comes with its check
and no existing code breaks it. A rule that existing code breaks, or that touches what is the
owner's (dependencies, versions, AGENTS.md, what is published), waits on a decision. A rule that
existing code breaks comes with its list, and no code is rearranged to meet a rule on the day it is
written.

A working session that finds a rule wrong, or a fault of a kind no rule names, says so with a line
under Replies in REVIEW.md beginning `Rule:`.

## Annex A, 3DEngine

The followed engine is raylib, whose window is 800 by 450.

The engine's own design is [DESIGN.md](DESIGN.md), whose sections are cited as D 1 to D 11 and
are rules of this engine with their reasons there: one flat API (D 1), the frame (D 2), immediate
drawing (D 3), ImGui inside the frame (D 4), the ECS underneath (D 5), resources the program owns
(D 6), no editor (D 7), dependencies (D 8), one project (D 9), the cheatsheet (D 10) and what is
public (D 11).

Its namespaces are `Engine`, for everything a program calls, and `Engine.Files.Compiler`, which is
internal and compiles behaviors while a program runs. Its list of packages is the table in D 8.

## Annex B, BevyCSharp

The followed engine is Bevy 0.20.0, whose window is 1280 by 720.

Its namespaces are `Bevy`, for what a game calls, `Bevy.Reflected`, for the wrappers the generator
writes over Bevy's own components, `Bevy.Interop`, for the bridge's entry points and what crosses
it, and `Bevy.Physics`, for the physics, which is this library's own and not Bevy's. Its list of
packages is to be written, in BUILDING.md, with the library's packages and the bridge's crates and
what each is used for.

**B 1 The managed half and the bridge carry the same ABI number, and a bridge with another is
refused at load with a message that says so.** A structure read with the wrong layout is memory
read wrong. `NativeLoader` compares the two as the library loads.

**B 2 After a change under `native/`, all three profiles compile, headless, render and editor, and
the suite's tests of what changed run on the headless profile.** Most of the bridge is behind a
feature, and the smallest profile compiles paths the others leave out; the push's suite runs on it,
so a branch a test takes on a headless build alone is taken on the working machine before the push,
which BevyCSharp's Verdict 30 found when a component's refusal there was asserted and no longer
came. By review, the workflow testing the headless and the render profile.

**B 3 No panic crosses the C ABI.** A panic that unwinds into managed code ends the process with
no message. Every entry point runs under the guard in `interop.rs`, and a test finds an
`extern "C"` function that does not. One that only answers a constant, a flag or a count is left
out.

**B 4 An example keeps on an entity what Bevy's example keeps on an entity, in a behavior.** The
README's first program is a behavior, and a picture opens an example as the way to do a thing. A
static field is for what Bevy keeps in a resource or a `Local`. By review, EXAMPLES.md counting
the examples that do.

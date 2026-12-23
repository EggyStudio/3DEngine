# Review

Reviewed up to `c9809e72`, an idle frame allocating nothing on the managed heap once settled, pushed
at 16:04 on 2026-11-25 after the run of `3de3befe` went green at 16:04, its run green at 18:17 on
every job. The pushes before it stand in REVIEW-ARCHIVE.md under Head records.

The package stands at 6.2.60 from `baa21ff4`, one package with its templates, published at 18:58 on
2026-11-12 by the pack run 43243318284 and tagged v6.2.60, carrying 259's two commits beside what
6.2.56 of `8561816b` carried, 257, the ceiling's line, the glow lights' history at 1,440 rows and
the dither. Next by Decision 113 the three chosen on 2026-11-12, 264, the engine drawing against the
eye with a call for a moved world, 258's list its map, then 265, the lighting's kernels written once
in the RadianceCascades module, then 255's trial of the lighting kept as functions, with 255's other
step, the other first-frame pipelines made together on the workers and the trial of the lighting
kept as functions, its first mend, the probes' kernels made together, at `c1243335`. The game is on
6.2.41 of `894542da` since its `068fd5f`. After them 250's further cuts, the hits' glow at 1.41 ms
of the screen pass's 3.04 in the Ore example. All global illumination is to be fast, 4 ms as
an aim and no cap, by Decision 132; the door at 8:00 the one target by Decision 95; a fault seen in
motion is read in motion by Decision 107.

REVIEW-ARCHIVE.md beside this file holds, their numbers kept, the items done, the items closed or
parked, the verdicts settled, Decisions 1 to 93, the Replies before those here and the head records,
moved there on 2026-10-23 and again on 2026-11-09 so that this file holds the current work alone and
stays under 100 KB, read at each watch tick; a batch reads this file's head, its items and the
Replies (N 7.7), and the archive when an item, a verdict or a decision named here is wanted in full.

## Now

By the direction of 2026-10-04 the work here does not stop. A batch that ends is followed by the
next item in the order under the head with no wait for a reply, and global illumination comes before
every other engine item (Decisions 74 and 75). By the direction of 2026-11-25 the cascades' items
alone run until the cascades work. On 2026-12-22 the direction asks for global illumination that is
fast, about 4 ms a frame as an aim and no cap, and nearer the reference than now (Decision 132): the
runs that tell the module's item 74 its cause end first, then item 345 here beside the module's item
75; every other item waits.

1. **What the next page says.** Each push's run and each pack run is read by the reviewing session
    from GitHub's API, and a failure it names is a verdict here and comes first. The runs' record
    since 2026-10-04 stands in REVIEW-ARCHIVE.md under Items closed, parked or shortened, with this
    item as it stood.

Closed without a mend, recorded or parked, each in full in REVIEW-ARCHIVE.md under Items closed,
parked or shortened, and taken up again only as a new item: 142, the merge's gain past the first
bounce, closed at its two commits with the ray-query build's setting off; 212, the vestibule's door
at 8:00, its first part landed at `1c14b0bf` and its pocket mark parked; 228 and 230, the pocket
mark at 16 by 16 texels and four rays a texel, recorded with the patch kept outside the tree; 176
and 177, finer cascades inside a building and a history for the world probes, not needed as read;
143, 196, 198, 202, 216 and 231 recorded; 171 folded into 167 and 208 closed by Decision 94; 246, a
settled view's light by how the eye came to it, withdrawn as the game's script's own poses; 248, the
bounced light kept by depth texel with the probe's point moving in its tile, tried in two passes and
reverted as the screen probes' limit at shapes about a tile wide, its patches in the dump.

250. **The illumination's cost in the voxel game, read by pass, and the largest cut that holds the
    readings.** From the game's item 166 on 2026-11-10 and Decision 94, the cost recorded and cut
    after. Ore by day at High at 1280 by 720 is the scene, 8.89 ms a frame at the start. Landed.
    `cfcfda02`, a screen probe no longer marching to a faint glow light that sends it nothing, 0.31
    ms; `b7f176d9`, a ray's hit taking each face of a light past eight half diagonals as one point,
    0.11 ms; `56d77a29`, Ore's turn and walk by fixed steps; `765ca949`, the coarser cascades
    tracing half their probes a frame once the lights and the field have kept still for 16 frames,
    0.63 ms, the frame at 7.90. `afd5640f`, pushed at 13:19 on 2026-11-11, the faint lights at a hit
    taken as one point, each face's cosine from its own middle, where under a 32nd of the largest
    before them, 0.50 ms, the frame at 7.36, with gi.toggle points and a test in a hall of 49 lamps.
    What is left by the read of 2026-11-11, the rays' march and shading in the screen probes' pass
    at 1.67 ms and the marches at the hits and at the probes at about 0.8 each. The rules the item
    made. A form that holds no sum is never taken at a hit, the reference rooms the first gate, at
    Low and at High; a change of what is traced is read in process against the whole trace at the
    same frame, a light's change first; a turn or a walk played through e3d cannot judge under 2
    percent. The trials and readings as they stood on 2026-11-11 at 13:08 stand in REVIEW-ARCHIVE.md
    under Items closed, parked or shortened. Next Verdict 115, then the read of what is left before
    another cut. The screen hits' shading read by part after the cut, the pass at 3.04 ms. The hits'
    glow lights are 1.41 ms of it still and 0.97 of the finest trace's 1.31; the field's march after
    the screen's 0.59, past the reach 0.25, the screen's march itself 0.17; the probes read without
    their marches 0.04, the hidden lamps 0.04, the lamps and the sun 0.29. So what is left of weight
    is the head's own forms at the hits; no cut is picked, 254 and 255 coming first. The game's own
    reading on 6.2.60, recorded at 03:04 on 2026-11-14 from three runs at 1280 by 720 under the
    exclusive lock, a Reply in the game's REVIEW.md. Every scene is bound by the GPU. Global
    illumination takes 3.18 ms of the built room's 5.96 at Low and 6.19 of 8.76 at High, 1.82 and
    5.37 in flight; the model pass 1.90 and 1.66 in the room and 5.05 and 4.80 in flight, the
    largest stage there at Low; the field 1.2 ms in flight and nothing standing; the shadows 0.4 to
    0.6. The
    readings by pass and the cuts' Replies are in REVIEW-ARCHIVE.md under Items closed, parked or
    shortened.

264. **The engine draws against the eye, and can be told the world moved.** Decision 110 on
    2026-11-12. One render origin a frame, the window camera's eye rounded to 16 units, every place
    taken against it on the CPU in doubles; the plan and its parts, with part 8's Reply, stand in
    REVIEW-ARCHIVE.md under Items closed, parked or shortened, and the item as it stood until 00:15
    on 2026-11-14, with every read of the game's on the local packages, is in REVIEW-ARCHIVE.md
    under Items closed, parked or shortened. Its done parts, 1 to 9 with their commits, what was
    decided on the way and the game's read of part 7 stand in REVIEW-ARCHIVE.md under Items closed,
    parked or shortened, as they stood until 2026-12-10.
    To come, what a draw of the game's sections pays since the origin,
    which the game's sampled profile put under ModelRenderer.Draw as binding, 0.25 ms on its 659
    draws, the sections being mesh entities each of its own mesh with a shader that keeps positions;
    two probes of the engine's read level, so it is found on a probe built as that room is or in the
    game itself, and mended in a commit of its own. Part 7, MoveWorld, against the game's figures on
    6.2.60 recorded at 03:03 on 2026-11-14, the frame of a step of the game's origin at 228 to 250
    ms where a flight crossing none peaks near 40, every section's mesh uploaded again, the field
    holding again after 14 to 26 frames, and its contract, the call made with the step before
    anything moves, every mesh at its matrix plus the step the same still mesh, so the step's frame
    costs what any other does and the field and the light change by nothing. Part 8, the ambient
    occlusion by place, with the field's build in doubles, the splat's rows against the cascade's
    corner and the plan's snap, the grids' phase, the ball put back in the fog room, a tied cell of
    the field's color pass broken by a rule with a test that two runs read alike, and what the
    independent read names of the field, its way ahead, moving meshes' stamps and the far cascade's
    size. Part 9, the rest of that read,
    ~/.cache/claude-reviewer/audits-2026-11-13/engine-origin-gaps.md, 17 findings, four checked by
    the review, the field's way ahead taken through a world-size inverse, a frame with no window
    camera keeping the origin at the world's, the penumbra's grain hashing a world point, an
    immediate shape's corners built in world floats, with the mirrored view, the reflection probes'
    gather and the others it names; first a Reply saying of each whether it holds, each mend with a
    test that fails first, one far scene at 1,140,736 plus 0.3 with a parented pair, a mirror plane,
    a reflection probe, shadow softness, the field ahead and a moving lamp, and the standing far
    tests moved off the eighths. The game reads again after part 8, the indirect light with its
    origin off against on; on 264.6 with the camera's target on the grid it reads 0.12, 0.24, 0.35
    and 2.71 percent of pixels at High at 4,432 to 1,140,000 and 6.24 at Low at the last, one wall
    under a roof brighter with the origin off, the figure part 8 has to beat, and the game saw the
    mirror slide by 2.5 pixels and the penumbra's grain stand in stripes there, part 9's, and
    rehearsed its pin on 6.2.60-local.264.6 at 00:33 on 2026-11-14, the play, the built room at
    three qualities and two sizes, the picking and the lens passes, with the game's origin on
    nothing past the sun's shadow edges, 0.28 percent of pixels at the most, and with it off at
    1,140,000 the mottle, the streaked fog and the banded blur of 6.2.60 gone. What 264 costs a
    frame, read by the game and recorded at 01:57 on 2026-11-14, on 6.2.60-local.264.6 against
    6.2.60, three runs each under the exclusive lock. The immediate list's upload goes from 0.02 ms
    to 2.8 to 3.5 ms a frame, the game's sections reaching the engine through it, with the model
    batches +0.5 to +0.9 ms and the scene's CPU +0.3; the built room at Low gains 0.72 ms on its
    median and the flights about 8 ms on their 99th part, High in the room unchanged. Mended at
    `010671f7`, no frame reading mapped memory back, and read again by the game on
    6.2.60-local.264.8 at 06:14, the immediate upload and the model batches at 6.2.60's figures and
    the built room's median at Low 5.99 to 6.01 against 6.00 to 6.02. Read once more on
    6.2.60-local.264.9 at 11:08, the frames level with 6.2.60 or under it and the window's depth and
    the shadows within 0.02 ms; the scene's CPU stage stays +0.26 to +0.31 ms in the game where the
    engine's probe reads level, the GPU taking it up, and the game's coder sampled the process on
    both builds, all the growth in the driver's own time under the set binds and the indexed draws
    with their counts equal. The engine's coder bisected it to `80fe61d2`, part 3, the commit before
    it reading 0.43 ms and it 0.66 to 0.68. Reported at 18:39 on 2026-11-14, 264.9 with
    RenderOrigin.Override set to the world's origin stays at 0.665 and 0.637 against 0.691 and 0.639
    plain, so the cost is code part 3 added that runs whatever the origin's value; builds of
    `a0af50a3`, `80fe61d2` and `0567d8f4` with counters in the device's record wrappers read the set
    binds, the layouts, the pushes, the pipelines and the draws over 600 frames of the game, alike
    counts naming the driver's state and unlike ones the commit's calls. Read at 19:03, the counts
    are alike, part 3 making about 3 percent fewer calls of the same kinds in the same proportions,
    512.1 set binds a frame against 528.6, 1,036.2 indexed draws against 1,069.6 and 380.8 pipelines
    against 393.1, `0567d8f4` the same with its pushes at 35.9 where 380.8, so each call costs the
    driver more. Reported at 19:22, the draw list's lock is ruled out, the game's draws recorded on
    the scene pass's own thread with that thread's lock time level, 4,206 ms of 20 s on 6.2.60 and
    4,096 on 264.9, NoteEye 8.7 of it and the view memo 15, and `0567d8f4` with no eye noted reads
    0.816 and 0.740 ms against 0.669 and 0.779 as it stands and 0.503 and 0.461 on `a0af50a3`. Next
    the render thread's native stacks sampled 400 times on `a0af50a3` and on `80fe61d2`, where in
    the driver the added time falls and whether it waits there. The review's panel of six readers,
    at ~/.cache/claude-reviewer/audits-2026-11-14/driver-cost-panel.md and sent at 19:28, leaves the
    CPU's own state, `80fe61d2` itself with the override handing the driver `a0af50a3`'s calls and
    arguments but for the low bits of the pushed view; so that build read with the override, every
    timing pinned to the P-cores' threads 0 to 15 of the development CPU, both builds with
    DOTNET_EnableAVX=0 for the wide registers left dirty at the driver's entry, and the draw loop's
    compiled code compared, five runs each by turns on builds without counters. Two rounds read by
    22:24 in the game's room at Low, capped at 100 and pinned to the P-cores, cpu.hdr_scene 0.420
    and 0.458 ms on 6.2.60 and 0.761 and 0.790 on 264.9 with the wide registers, 0.444 and 0.434
    against 0.426 and 0.434 with DOTNET_EnableAVX=0, `80fe61d2` 0.715 and 0.803 with the override at
    zero. So the cost is the CPU's state around the driver's calls and no call or argument, the wide
    registers' upper halves left dirty on the render thread before the driver's SSE code with no
    vzeroupper between, by the coder's reading the 64-byte structs copied by value per instance and
    per batch since part 3. The session's five rounds, ended at 23:04, find the same dirty state
    taxing the depth and the shadows on 6.2.60 itself, every CPU pass summed 2.470 ms there and
    2.145 with the wide registers off; its mend is item 276. Each part is reported with
    RenderOriginTests on the three devices and the Windows part its tests join.

265. **The lighting's kernels written once.** Decision 112 on 2026-11-12. The radiance cascades'
    kernels, the trace, the merge, the ambient, the screen probes, their filter and the glow lights,
    go into the RadianceCascades module as Slang written once, each engine giving its bindings, its
    view's block and its field's lookups through a small interface the module names. First a read
    with the sibling's coder, as a Reply in both files, of where the two copies differ today and
    why, what is one engine's own and stays, and what the interface is. Then the move, a kernel at a
    time, each engine's tests and reference rooms holding before and after, the two engines'
    pictures of one room compared. After 264. The read takes the bridge's item 137 with it, recorded
    at 23:15 on 2026-11-12, a closed room's near wall stepped against the grids reading 0.57 to 1.02
    of its reference there by where the third cascade's probes fall behind the eye, and says whether
    a hit across a cascade's band here takes the next cascade's probes where none of them sees the
    point. The mend, the bridge's item 141, is written once in the module after the move, the room's
    test held in both engines. The two copies are read side by side in the RadianceCascades module's
    .github/KERNELS.md, pushed at 00:10 on 2026-11-14, the starting point here, read and corrected
    in this item's Reply. It shows the band's read alike in both engines, probelight's
    bouncedSeenAtBoth reading 0 past a cascade's band where none of the next cascade's probes sees
    the point, and leaves one lead open, a sky texel of four rays marked early in the trace by
    whether through carries a nothing share. The review's design read,
    ~/.cache/claude-reviewer/audits-2026-11-14/kernels-design-and-research.md, gives each of its
    twelve questions a recommendation with the code's lines, its research with sources; the read
    with the sibling's coder takes it in, saying of each part what it takes.

267. **A pixel on the picture's edge takes its normal from the neighbor inside.** From the sibling's
    `18364420` on 2026-11-12. There a neighbor clamped onto the pixel itself gave a step of nothing,
    taken as the nearer, and the surface's facing and every weight resting on it turned with a
    float's rounding along the picture's edge rows. Here depthNormal in gi_screen.slang and
    gi_screen_glow.slang takes the nearer of the texels on either side, sampled with the depth
    clamped at the edge. One read, the edge rows and columns of a view of the bounce rooms with the
    camera moved by a few float steps, and the mend where they move, the neighbor past the edge
    taken as missing, with the sibling's test. Small, with Verdict 119's mend or after it.

268. **The documents and scripts name no item, verdict or decision of the review by number.** From a
    sweep of 2026-11-13 by N 4.11 as widened that day, its list at
    ~/.cache/claude-reviewer/audits-2026-11-13/docs-item-references.md, lines 30 to 90 for this
    repository. RENDERING.md carries 33 such numbers, ten of them bare, a reading told as what an
    item left or what stood before an item; three scripts' words and one data file's comment cite a
    verdict; a line of RENDERING.md names another session's tests on the GPU and a comment of
    .gitignore says who reads and prunes the dump; a test's string holds three middle dots where its
    twin in the sibling writes escapes. Each is written to say what stands, a reading keeping its
    date and figures, a decision told by what was decided, no line but a document's or a comment's
    words changed and the test's string kept the same characters. The words "the review's records"
    for the files under .github stay. One commit, after 264's last part and before 265.

269. **The depth of field draws a small bright emitter's blur as a sparse grid of texels.** From the
    game's rehearsal on 2026-11-14, alike on 6.2.60 and on the local package of `3768c988`, so no
    part of 264. Sea lanterns out of focus under SetDepthOfField 12, 3, 0.6 show as grids of white
    texels with dark between, where a blurred light is a soft disk; the sheet is
    00-33-item-264-6-rehearsal.png in the game's dump of that day, the third column. One read, which
    of the gather's taps or its half-size image leaves the gaps, then the mend with a test of a
    small emitter out of focus reading as a filled disk. After 264 and 268.

271. **The cascades' rays traced by the device, as a backend beside the field.** Decision 115 on
    2026-11-14. What stands, at High where the device has ray queries a probe's ray can be traced
    through the meshes in place of the field behind a switch, a reflection the field misses is
    traced there, and the reference traces through the same structures. To do, after 265, in the
    shared kernels. One interface a ray is traced through, a way and a reach in and the meeting's
    distance, surface, color and emission out, with two forms, the field's march and the device's
    ray query, the cascades, the merge and the gather knowing neither. A setting chooses the form at
    every quality, the device's ability its limit, the field the form on a device that draws on its
    CPU. The field stays where the contact shadow, the light through a surface and the rough
    reflection read it, each said whether it could take the device's rays as well. First a read as a
    Reply, each form's cost by cascade on Sponza, the bounce rooms and a scene of many moving
    meshes, the structures' upkeep counted, and each against the traced reference, so the default is
    chosen on figures; the voxel game's reading of the switch as it stands today is the first of
    them. Its tests hold the two forms within a bound of each other in the rooms and run the
    device's form where the device has it, the field's on the runners. The first reading, the voxel
    game's at High on the development GPU, recorded at 13:08 on 2026-11-14, three sessions
    under the exclusive lock, the sheet 12-37-gi-field-against-device-rays.png in the game's dump.
    The switch as it stands traces every world probe's ray through the meshes after marching it
    through the field for its reach, so it reads the field against the field and the device's rays,
    not either alone, and does not reach the screen's probes. gpu.global_illumination reads 6.02 to
    6.08 ms against 6.14 to 6.19 standing in the built room, 0.12 less, and 5.69 to 5.75 against
    5.35 to 5.39 in a flight, 0.34 more; nothing else moves past the spread. The pictures part by
    0.4 to 1.6 percent of the reference's mean light between the two ways, the meshes nearer the
    reference indoors and the field nearer under leaves, the game's blocks being whole so no thin
    wall stands in a view. Each way stands far further from the traced reference than from the
    other, 1.03 of its light under a canopy, 1.29 in the built room lit by one glowstone and 2.2 in
    it unlit, so this scene's distance from the reference lies in the cascades and not in where
    their rays are traced. The read here takes a scene with thin walls and cloth, Sponza, where the
    two ways should part.

288. **The scene field and the ray scene on the processor in a frame of a streamed world.** The
    entry of 2026-11-16 in `ASKS.md` reads `cpu.scene_field` at 4 to 23 ms and
    `cpu.global_illumination` at 4 to 46 ms in the frames that bring 9 to 31 new meshes, and the
    field alone at 21 to 26 ms at the eye's step into the next section with nothing new, against a
    frame's median of 11. After item 272. Asked, a reading first on the engine's own streamed scene
    at the entry's settings, the stages inside the two marks in ms (what is rebuilt, sorted, copied
    and uploaded at a step and at a new mesh), under the exclusive lock, then the one largest part
    mended, the step's work spread over frames or kept from one step to the next, with the field's
    picture unchanged by a comparing test. A Reply with the stages before the mend. The cost read by
    the same scene before and after, the worst frame at a step and at a mesh's coming.

289. **The field's light moves with meshes the traced reference shows give nothing.** A game's
    reading in ASKS.md has two path traces of one place, one with every mesh and one with the meshes
    no ray from the eye's side reaches left out, identical at every pixel, while the cascades' frame
    changes up to 40 levels of 255 over some 1,500 pixels between the two sets, most of the left out
    meshes underground. Asked, the cause read first in a scene of the engine's own, a ground of
    blocks with and without the blocks under it, which term moves (the field's distance near a
    surface with nothing behind it, a ray passing a face a single block thick, the bounce's surface
    cache or the occlusion), then the mend so a surface lit from one side reads the same with or
    without what lies behind it, with a test comparing the two frames within a bound of pixels on
    lavapipe and the reference's error at the changed pixels before and after. A sheet with the red
    and blue difference in the readings.

290. **The water mirror's first frame.** A game's reading in ASKS.md has the frame a mirror first
draws in at 34 to 41 ms under `cpu.mirror` in five runs of five, where the same frame costs 0.4 to
16 ms with fewer meshes standing in the shadow maps and the field alone, so the first frame looks to
cost by every mesh standing, those a mirror never draws among them. Asked, the first frame read by
its parts in a scene of the engine's own with some hundreds of meshes of which a share are
shadow-only (what is made once, what is walked for each mesh, what waits on the device), then the
mend, a mirror walking only what it draws and its first frame's making spread or made ahead where it
is the making that costs, the mirror's first frame and its later frames before and after in a table,
with a test on the count of meshes a mirror's pass walks. A later reading of the same game, one
flight each way, has the first frame at 16.8 against 34.2 ms with the same 819 parts drawn and 6
shadow-only, and 842 against 854 parts standing with a mesh, so the time follows neither the meshes
drawn nor those standing, and the read by parts comes before any mend, with what was made or
compiled in the frames before the first counted among the parts. No picture asked where nothing seen
changes.

292. **The ray scene grows and compacts its corners without waiting on the queue.** A game's reading
    in ASKS.md has `cpu.global_illumination` at 32.5 to 43.1 ms in the one frame where the corner
    buffer grows from 256 to 1,024 MiB past 16,777,216 corners, 3,520 to 3,851 meshes for some 700
    placed copies, and `GpuRayScene` at the head still copies through `EndSingleTimeCommands` in
    three places, the compaction among them. Asked, the growth and the compaction made with no wait
    in the frame, the copy recorded with the frame's own commands and the old buffer let go once the
    device has passed it, or the corners kept in buffers of a fixed size added one at a time so
    nothing is copied, whichever the read of the kernels' indexing favors, said in the Reply. A test
    in a scene of the engine's own that adds meshes past a growth and reads the frame's stage beside
    its neighbors, and the light the same before and after by the tests that stand. Read together
    with item 288, whose new meshes' cost at a step is the same scene's other half, 11.4 to 17.0 ms
    for 25 to 38 meshes in the game's reading. The game's later reading names the growth whole.
    `GpuRayScene.AddCorners` grows the corner buffer fourfold, to twice the next power of two of the
    corners needed, the UVs beside it, both copies alive during the copy, 256 MiB to 1,024 MiB in the frame
    the corners pass 2 to the 24th, 43 to 57 ms with the stage at 33 to 45 ms, in 5 of 10 flights,
    the others having grown during the load. The corners of a mesh that leaves are never let go,
    16.1 million at a flight's start and 18.0 million at its end for about 3,600 meshes. Asked
    beside the above, a call by which a program reserves corners ahead, as at a world's load, the
    corners of a mesh that leaves given back for the next to take, and the growth's factor said in
    the documents with the memory it holds.

293. **The circular occluders as the window's ambient occlusion by default.** Decided on 2026-11-17,
    the circular occluders are the default and the horizon pass the one chosen by name. Asked, the
    default of `AmbientOcclusionMethod` wherever it is set turned, the documents and the feature
    list saying so, the tests and references that draw with the default drawn again and each bound
    read on the three devices, a sheet of the two ways on the Sponza by day and a room lit by glow
    blocks with the difference panel, and the frame's stage of each under the exclusive lock in a
    table. The examples and a game on the package take the default with no change of their own, said
    in the release notes. Both ways pass through the one history, 0.9 of the frame before found through the camera alone, so a thing that moves by itself leaves its occlusion behind it for some frames in either. Asked with the default, a reading of that trail, a body crossing a lit floor with the camera still and the camera turning past a still one, the frames after as a strip for each way, and the circular occluders tried with a shorter history and with none, since sixteen rays and their own filter may stand without it, the default's history set by what the strips and a still frame's grain show. It comes after items 288 and 292.

294. **A frame worked out with nothing kept from the frames before, read.** The direction given on
    2026-11-17 is that the occlusion and the global illumination should ideally work each frame out
    whole, so a change of light or geometry shows in the next frame, clear and without grain. Asked,
    a reading and no mend. First the list of everything the lit picture carries across frames, each
    with how many frames it spans and what it is for, the screen probes' kept light, the cascades'
    gather over a cycle, the field's and the ray scene's making over frames, the occlusion's
    history, the bounce taken from the frame before, and temporal antialiasing where it is on. Then
    the target scene with each of them off or made whole in the frame, one at a time and all
    together, a sheet of a still frame beside the kept one with the grain measured against a traced
    reference, a strip of the frames after a light is turned off and after a wall is taken away, and
    the frame's stages in a table, on the field and on the adapter's rays. Then what count of rays
    or probes makes the frame without history as clean as the kept one, and its cost. The bounce
    beyond the first may stay a frame behind, said apart, since it is no grain. The Reply ends in
    which parts can stand without history as they are, which at a cost, and which not on this
    device.

295. **A program's first frame with a 3D view.** The game's reading of its first shown frame gives
    the render graph 654 to 823 ms, the scene's stage at 234 to 318, the cascades' at 218 to 236,
    the window's depth at 87, the field's at 61 to 103 and the lighting's block at 24 to 28. The
    field and the probes are made with four cascades in the frames that draw no 3D view and made
    again with five in the first that does, 30 and 64 ms, though the program asked for the far
    cascade from its start, and eighteen pipelines with their pools are made in that frame from the
    driver's cache. Asked, a read of which of these the engine can make before a view is first
    drawn, the field and the probes made once at the count asked for, and a call by which a program
    has a view's pipelines and pictures made ahead while it shows a loading screen, with a test in a
    scene of the engine's own that the first frame with a view makes none of them. After items 288
    and 292, whose buffers are the same scene's.

301. **The edit mesh gives way to the Modeling module's.** Shared: Modeling's item 3 part 1
    (27e2dc9) holds the edit mesh as Modeling.EditMesh, its recipe and EditMeshBuild, reading files
    through IModelFiles; an engine can bind it, its own EditMeshData, EarClipping, FaceMerge, Csg,
    SlotLook and build giving way to the module's, with the kernel tests already moved. After item
    265.

302. **The Diagnostics module takes the console, the overlay's model, the keys and the settings.**
    Both engines carry nearly the same command registry, console host and overlay model, with keys
    that drifted apart, and neither has a registry of settings. The module `3DEngine.Diagnostics`
    holds them once. In steps, each its own commit on main with the suite whole. Step 1, the
    registry. The module comes as a submodule at `modules/Diagnostics`, embedded as the other
    modules are and never a package. The `[Command]` attribute is the module's, the generator stays
    here and emits `Registry.Process.Add` as the module's README says a generator emits, and the
    engine's own command registry, its command and parameter types go; the console host runs a line
    through the module's registry, a late answer written to the console by the host; the Modeling
    module's commands are hosted through its list of commands in place of the engine's own `model.*`
    ones. Step 2, the console, the overlay and the keys. The console's model and its ImGui drawing
    are the module's, the overlay's lines come as sections the engine fills, and the keys are the
    module's actions, F1 hide the interface, F2 screenshot, F3 overlay, F4 settings panel, F5
    console, each a setting a player rebinds, no chord of F3 with F4. Step 3, the settings. Every
    engine value a console command or an environment variable sets today is registered as a setting
    with its range, its default, whether it takes effect at the next start and the variable that
    overrides it, the panel draws them by page, and a game's settings are saved to one file in the
    player's folder through the module's file. A picture of the console and of the panel in a
    running example with each of steps 2 and 3. What the module lacks for a step goes to its session
    in five lines and is mended there, never worked round here. The lighting branch goes on beside
    this.

303. **The Sky module is named Atmosphere.** The module's repository becomes 3DEngine.Atmosphere,
    its assembly and namespace Atmosphere and its class Atmosphere becomes Air, by the module's own
    item. Once the module's commit is on GitHub the engine follows in one commit. The submodule
    moves from modules/Sky to modules/Atmosphere with the new address, the project references and
    the package's embedded assembly take the name, each `using Sky;` becomes `using Atmosphere;`,
    and the type Atmosphere becomes Air where the engine names it. The engine's own names with sky
    in them, its commands and settings pages among them, stay. The guides, the cheatsheet and the
    README's module table take the name, and `docs-on-package.py` builds the guides' blocks on a
    package of that tree before the report. No behavior changes, so no picture is asked.

310. **Rough reflections from the cascades, shown in a scene.** Reflection is the next large step
    after the branch, tried rough first and whole each frame with no history. The RadianceCascades
    module's item 10 writes the kernel that reads a reflection cone from the cascades and names the
    roughness below which it parts from a traced reference. This item waits for that Reply and takes
    its place after 307. Its first step is a Reply alone, saying what the engine draws for a glossy
    surface today (which pass, from which light, with what history) and which path takes the
    module's kernel soonest, main's own cascades or the branch's shared passes. The trial then draws
    the kernel's reflection in the feature test's materials wall and in Sponza's floor, behind a
    setting that chooses it beside what stands today, and reads it against the traced reference at
    roughness 0.2, 0.5 and 0.8 with a sheet of the three (today, the kernel, the reference,
    difference panels) and the pass's time at each quality. Sharp reflections by a traced ray lit
    from the cascades are a later item and are not begun here.

318. **The engine hands the split module its interface.** The direction of 2026-11-26 (Decision
    125), the engine's whole work. The module's rc_split.slang (its commit b3862c6 and after)
    declares what a host hands, the visible points with depth, normal and seenAt, the eye and the
    frame count, the rays' hits over a ray part and the field's march, the store's unsigned buffers
    with an atomic add and compare-exchange, and the store's light. The engine implements each over
    its own images, its ray queries and the field's march, and buffers with 32-bit atomics, behind
    the module's layout selector so the dense grid stays until the split reads nearer; the module's
    Reply under its item 18 maps each declaration onto the engine's files. First the hand compiles
    and the module's CPU ladder figures are reproduced on the device for the corridor, then the
    door's mark is read once on it. A commit a part, each with its figures; no screen layer of any
    kind in this work. Its record of the first three parts to 2026-11-26 at 15:00 stands in REVIEW-
    ARCHIVE.md under Items closed, parked or shortened; in sum, the hand compiles and reproduces the
    module's CPU corridor on the device, the split layout runs over the window behind gi.layout, the
    door misses its mark at the 3c43c5e and 0d3f67d pins, the split's rays take 54 ms of a 72 ms
    frame at 1080p for a query a part, the split store is held until the field plan is whole, and
    the sheet of the three views reads with the screen's probes off. Next the pin to bc1e297 with
    the hand's change and the reread of the door, the room and the three views. At the bc1e297 pin
    on 2026-11-26 at 15:3x the hand builds at four uints an entry, but at Low 280 of the closed
    room's 15,360 pixels gather none, the ceiling nearest the eye and the low side walls at level 2,
    their probes standing and asked, while at High none go dark; with the sight weight out none go
    dark, so the sight marches through the field at Low see none of them. Ruled the engine's march
    first, its sight marches beginning past the field's band as the rays do, the remainder to the
    module as the coarsest level's fallback with the count; the table copies' bound to 118 as
    measured. The engine's march already starts every march one field cell along, sight marches
    included; a two-cell start cleared the 280 by making the sight not look within half a metre at
    every level, and was not taken. Ruled, one cell kept, the 280 handed to the module as the
    coarsest level's fallback, the pin held until its commit. By Decision 126 a commit of its own,
    ahead of the pin, turns gi.screen and every other screen layer off by default, the GI tests, the
    reference rooms and the examples' captures following, and every reading from then on is taken
    with no screen layer. Read on the bc1e297 pin with the screen's probes off, uncommitted, split
    against the grid and the 0d3f67d pin. View 1 reads 1.065 against 1.027 and 1.091, its shade
    1.331 against 1.150 and 1.456, the far doorway 5.26 against 1.81 and 2.31; the door's left wall
    1.455 against 1.161 and 1.587, its top right 3.03 against 4.50 and 6.45 and bottom right 4.19
    against 4.91 and 11.78, settled 1.577 against 1.231 and 1.677; the gallery 1.031 and its near
    wall 1.039 against 1.655 and 1.016. The specks stay, pixels under a fifth of the grid's, 1,482
    on the door's lower wall, 5,287 on the gallery's columns and right wall and 2,188 in view 1
    along the far arcade; with the sight weight off they fall in two views and rise on the door,
    whose right parts then read 45.8 and 79.3, so the sight holds back the door's leak and the
    specks lie where a point sees no probe, the room's fault at every level and not the coarsest
    alone. Handed to the module with the counts. The pin to the module's 10c530a is committed at
    bbd0a74f on 2026-11-27 at 20:47, reply 152, held until 0ec5c7a1's run ends and the machine is
    free. The hand follows 10c530a (slots, cascades and the finest spacing pushed, the table cleared
    with the frame, 8-uint entries, repeat 512 of the coarsest spacing), the device store matching
    the CPU, copies 118 to 102. No screen layer. The door wall 1.37 of the reference (grid 1.23, the
    screen layer's 1.68), three of six parts further; view 1 1.01, its shade 1.10 and doorway 1.41
    (grid 1.81); the gallery's near wall 0.96 (grid 1.66). The specks under a fifth of the reference
    1,857, 1,595 and 4,274 against the grid's 548, 865 and 1,106, on the door's pillar and the
    gallery's column and wall, and a green ledge at the door. The floor at Low 0.9873 with its cause
    unfound. Bistro's scene pass 185 ms at 1080p with no screen layer against 31 with it, Sponza
    unchanged, the cause unchecked and read as its own step after the pin. Review, the specks and
    the green ledge are the module's, points that see no probe and a corner probe's light carried in
    from the wrong side, and go to it with the counts; the walk's figures at the engine's
    configuration are the module's 0.076, then 0.009 under its item 21. The pin moves to the
    module's 1dc336e at 959a187e on 2026-11-28, pushed at 03:2x, reply 154, its run read next tick.
    The light is two buffers, own and merged, each within lavapipe's 2^27 binding range where the
    whole 138.8 MB was not, a unit test holding the bound; splitGatherCause is pass 8 behind a
    reading flag with its command-line switch. Door wall 1.33 (grid 1.23), three of six parts
    further, bottom right 6.04 against 5.84; the views within 0.01 of the last pin; the split trace
    pass at 1080p 30.4 ms on Sponza and 41.1 on the Bistro against 46.7 and 59.7 with a query a part
    and 54.6 at the first pin. The specks by cause over three frames, none fresh and none gathering
    nothing, every probe older than 376 frames; 98, 81 and 76 percent of view 1's, the door's and
    the gallery's specks meet no cause, the share lent from behind the plane falls on 19 and 24
    percent of the door's and the gallery's against 1.6 and 1.0 of other lit pixels. Review, the
    specks are not item 23's; their pixels have old, lit probes and read dark anyway, so the next
    reading is at the pixel, the eight probes' values and weights at one speck pixel beside its lit
    neighbor, handed to the module with the counts.  The pin to the module's 4527b67 is committed at
    52aa46fb on 2026-11-28 (reply 156), the rule off by default behind gi.split_agree, the corridor
    walk under the split 1.01 at worst and 0.98 at its 99th part against the grid's 1.65 and 1.51,
    the lamp within 0.05 by frame 14 with the rule on, the views 1.03, 1.18 and 1.00 and the door
    1.23, split_trace 41.4 ms on Bistro. Its push waits for the module's run on 4527b67 to go green.
    319. **A dimming light's first bounce eases evenly over the cycle.** Found on 2026-11-26 when
    the screen layers went off (Decision 126). In the dimming room at High the view's mean steps
    within each 16-frame cycle of the world probes, the largest fall 0.61 levels against a typical
    0.097 and a rise of 0.38, 0.64 with the again pass off, where the screen's probes hid it at
    0.17; the test's bound sits 15% over the figure. The world probes' first bounce is not eased
    evenly across the cycle's frames. Read on the split layout at the pin first, since the dense
    grid's passes are not chased (Decision 10); the mend where it is the engine's, in the module
    where it is the kernels', the bound returned to the typical step.  The pin's run was red in two
    Windows halves (Verdict 144). The split is the default layout at 75847d10 on 2026-11-28
    (Decision 127, reply 157), pinned to the module's bf355c1, pushed at 18:58: the changed boxes
    given on their change frame, the sheets retaken as the split against the reference with the
    difference panels (the door wall 1.24 settled, the views 1.03, 1.18 and 1.00), 51 cases of 31
    tests held on the grid under five named causes until item 27's pin, 88 split tests skipping on a
    CPU device, the suite 2,609 green on the desk in 30 minutes. Its run was red on the CPU devices
    (Verdict 145), mended at 13df9598, green on every job on 2026-11-29. 320. **A lamp flush in a
    wall lights the ledge's front as the trace does.** Found the same way. In the east wall's lamp
    room at High the ledge's front reads 1.421 of the reference bounced once, the floor 0.944, where
    the bound was 0.95 to 1.18; the test's bound sits 15% over the figure. Read on the split layout
    at the pin first; the mend where the surplus is found, the glow light's faces or the probes'
    places by the ledge.
321. **A hidden glow block lights nothing.** Found the same way. In the glow tier at Low the floor
    reads 0.966 with the hidden block lit, against a bound of 0.02 either way, the per-pixel march
    to the glow lights summing the hidden light the screen tiles had left out; the test's bound sits
    15% over the figure. The march takes a glow light only where the point sees it, through the
    field; read on the split layout at the pin first, where the glow lights' light comes through the
    probes' hits.

326. **A frame capture tool of the engine's own, after the cascades.** Asked on 2026-11-28, written
    for later and not built until the direction says so. A command and a key capture one frame
    whole, from its first clear to its present, as a renderdoc capture would, and a frame explorer
    draws it as ImGui windows the program opens in its own frame (DESIGN.md's rule, no editor). The
    capture holds every pass of the render graph and every draw and dispatch in it in order, each
    with its pipeline and shaders, its push constants, its bound buffers and images with their size,
    format and the memory they live in, the vertex and index data of the mesh it draws with a view
    of the model, the textures it reads with a view of each, the images it writes with a view before
    and after the call, and the time the call took on the device by timestamp queries about each
    call, with the pass's and the frame's totals. The explorer walks the frame by pass and by call,
    shows a call's inputs and outputs and the state of any image at that point, lists the device's
    memory by heap with what each buffer and image takes, and saves a capture to a file the engine
    reads back later. The global illumination's passes show their probes' buffers and the split
    store's entries as what they are. Built on the Diagnostics module's panel and console where they
    fit, the device's part in the engine, the queries kept off until a capture is asked so a frame
    costs nothing otherwise. Its tests capture an example's frame offscreen and read the calls'
    count, their order and a call's data back. Sized and ordered when the cascades stand.

329. **The fog's air lit from the store's own probes.** Written on 2026-12-02 from item 327's fog
    seam, whose air away from faces scatters the sun's light alone and reads a quarter of the pin's
    in the lit room. When the module's item 39 lands, the fog asks the store for probes at its cells
    on a stride and reads them as it reads the finest ones, the stride and the rays a frame set from
    the module's sizing, read on the lit room and the open ground against the pin's probes on the
    grids and against a trace of the air, with the fog's time and the store's memory before and
    after. After item 328.

330. **The readings the split must meet before the grid's bounds are matched.** Written on
    2026-12-02 from reply 172, the sixth seam of item 327, which took the grid out and left every
    test the split reads over the grid's bound under a skip naming what lifts it. No bound is
    measured anew under the split, since a bound taken from the split's own reading would make it
    the reference of itself. Each reading is listed with the bound the grid's probes met, the
    split's reading at the pin and its reading with the seam, and its skip is lifted as it is met,
    one commit a reading with the figures in the reply. The item closes when the list is empty.

    Held over the grid's bound with the cause unread, to be read one by one against the module's
    items as they close. The rooms' view 2 at Low, Medium and High, bound 0.082, 0.082 and 0.064,
    the split 0.1286, 0.1286 and 0.1435 at the pin and 0.1867, 0.1867 and 0.2006 with the seam; view
    3 at High 0.164 against 0.2126 and 0.2004; view 4, bound 0.100, 0.101 and 0.091, against 0.1107,
    0.1108 and 0.0971 and 0.1518, 0.1518 and 0.1365; view 6, bound 0.225, 0.225 and 0.215, against
    0.2907, 0.2907 and 0.2933 and 0.3339, 0.3339 and 0.3362; view 7, bound 0.052, 0.055 and 0.051,
    against 0.1209, 0.1220 and 0.1318 and 0.2101, 0.2101 and 0.2209; view 8, bound 0.067, 0.067 and
    0.060, against 0.1258, 0.1258 and 0.1379 and 0.1946, 0.1946 and 0.2072; the grazing floor at Low
    0.13 against 0.2101 with the seam; the gloss room's rise over 300 frames 1.01 against 1.1587 and
    1.1944; the pillar's step 0.085 against 0.1089 and 0.1179; the distant light at High 0.015
    against 0.0234 and 0.0231 and at Low 0.01 against 0.0913 and 0.0823; the floor's sky fade at Low
    0.06 against 0.0910 and 0.0925, 0.1154 in a run of its own; the cascade end's fade at Low 0.06
    against 0.2072 with the seam, 0.1545 in a run of its own; the world moved by a whole step at Low
    on a device without rays, bound 1.5, passing with rays in both runs at `e716ed5`.

    Held for the module's causes. Light through, where a floor under a slab reads -0.0028 to 0.0097
    of the sky against at least 0.33 to 0.38, the canopy about -0.0017 against 0.11 to 0.28 and the
    leaves -0.0006 against 0.33; thin walls, the foot 3.7579 and 3.8209 against 1.1, the board at
    Medium 0.1061 and 0.1054 against 0.00184. Held under the store's bounce lag, the panel's two
    frames (the light never under 1 where it fell within two frames), the panel's room after it goes
    dark 148.73 and 84.60 against 1, the render texture's dark room 126.86 against 20, the lamp
    carried away at Low 2.46 against 2.32 and at High 2.62 against 2.47, the closed room at Low and
    High 0.0385 and 0.0048 against 0.002. Held under the store's pace, the far places' rows off a
    whole repeat, the room 0.3625 and 0.3592, the camera turning 1.218 to 1.364, the fog 0.3639 to
    0.4684 against 0.1, the scene against an origin at High 10 and at Low 52 and 56 against 4; the
    rows at whole repeats run and pass.

    Held under the reflection for item 310, the rooms' view 1 (0.1052, 0.1052 and 0.0980 against
    0.093, 0.093 and 0.092) and view 3 at Low and Medium (0.3028 against 0.295), the slab, Cornell,
    the foliage floor, the six mirror tests, Glossy, the polished floor and the hidden reflection,
    with the unweighted figures and the two measured alternatives in reply 172 for 310 to start
    from.

337. **The door's speck read at its pixels, from run to run.** Written on 2026-12-06 from reply 200.
    At `2028895` the door's left wall's top right third reads 1.60 of its reference in one run and
    1.17 in the next, ten of its 1,028 pixels holding a third of its light in the first and a
    twentieth in the second, the tree with twice the pools 1.76 and `e716ed5` 1.65, where the pin
    before read 1.09 and 1.12. Within a run the speck holds from frame to frame, so the picture a run
    settles on hangs on something that differs between runs at one commit. Read at the ten pixels in
    two runs at the head, each pixel's probes with their slots, cascades, ages, values and weights,
    through splitGatherCause or a reading of its own, and name what differs between the runs: the
    slot a probe is given, a ray's direction or its seed, the order of a sum, or the field. Where the
    cause is in the engine's hand, it is mended in one commit with a sheet and the two runs within
    0.05 of each other at that third; where it is the module's, the pixels and the figures go to the
    module's session. No screen layer.

338. **The door's left wall at Low lit many times its reference beside the window's recess.**
    Written on 2026-12-06 from reply 202. At Low the wall's top right third reads 25.94 to 27.05 of
    its reference and its bottom right third 43.17 to 45.87, in all four runs at `a74a59ba` and at
    `fe9b68d`, where High reads 0.79 to 0.83 at the bottom right. Of the wall's 65,897 pixels 429 to
    434 are lit past ten times the reference and past a twentieth of the view's mean, on the left
    side of the window's recess beside the lamp and along the recess's foot, and hold 0.17 of the
    wall's light; at High 2 to 18 pixels are so lit. At Low the far doorway at view 1 reads 0.65
    against High's 0.99 besides. Read at those pixels at the head first, each one's light split into
    the lamp's direct light with its shadow, the sun's, and the store's gather by cascade, at Low and
    at High, and name what Low does there that High does not: the shadow's resolution or bias, the
    field's cell size, the store's shape at Low, or the gather's sight. Where the cause is in the
    engine's hand it is mended in one commit with a sheet, the two thirds at Low within 0.3 of
    High's at the same commit; where it is the module's, the pixels and the figures go to the
    module's session. The far doorway is read in the same commit's reply. After item 337.

345. **The sweep's host side, and the readings it is held against.** Written on 2026-12-22 from
    Decision 132. First the base, at the pointer `7d58057`: the global illumination's whole time,
    the split's passes and the pixels' glow lights in `hdr_scene` together, at 800 by 450, 1920 by
    1080, 2560 by 1440 and 3840 by 2160, at view 1, the door and the gallery, the lamps off and on,
    one settled profile each with the rows' spread from one repeated view; a size the store cannot
    hold is named so. Beside it `gi.compare` against a `gi.reference` of a thousand samples at 1920
    by 1080 for the same six pictures, kept as the look's base. Both stand as one table in the
    global illumination document, one commit.

    Then the module's sweep kernel alone, handed over as a patch under its item 75, timed in a
    scratch copy over Sponza's field at 24 and 48 directions and at four cascades, each cascade's
    time apart, the barriers between slices counted. The figures go to the module and to the
    reviewing session before anything is bound. Then, once the module's ladder holds, the binding in
    a scratch copy: the surface cells' own light through the hand that lights the split's hits, the
    pixel's read in place of the split's gather, and the glow lights from the cells in place of the
    pixels' marches, read at the base's sizes and pictures with a sheet of the reference, the split
    and the sweep. The split layout stays the engine's until that sheet and table are ruled on.

    The sweep alone read 5.5 ms for the whole volume at 24 directions and 9.9 ms at 48 on
    2026-12-22, the module's item 75 holding the figures, so the binding goes on at 24. The device's
    limit on a group's shared memory goes in the start log with the base's commit, since the kernel
    takes 27,180 bytes of it and the Windows and macOS runs' limits are unread.

    The binding's table has the volume's states beside the sizes, each in ms and in cascades swept a
    frame, with its worst frame and not its mean alone: nothing changing; one lamp switched and then
    left; one lamp changing every frame; the sun through a day at the game's speed; the walk through
    the door, where the cascades move and new cells come in. The surfaces' own light has a column
    beside the sweep's.

    The surfaces' own light, read on 2026-12-22 at 1920 by 1080 over a list of the cells by a
    surface, every one in every frame with the last sweep's light reflected: 98,166, 70,183 and
    99,837 cells at view 1, the door and the gallery take 0.51, 0.36 and 0.34 ms with the lamps off
    and 0.62, 0.54 and 0.53 with them on, a glowing surface sending its glow for the sweep to carry;
    with the carried emitters in closed form instead, 0.90, 0.93 and 1.52. The walk over all
    1,048,576 cells that finds them is not in these. So the glow goes with the sweep, and the closed
    form comes back for a carried lamp only if the module's row of a small lamp's light fails
    without it.

    The binding's layout, written on 2026-12-22 in a scratch folder with nothing of it in the
    engine, ruled on: the surfaces' pass takes the module's form, a group a block that leaves one
    not due, and no list of the cells by a surface. Timed on 2026-12-23 with every block due, it
    takes 0.27 to 0.30 ms at the three views, the list 0.22 to 0.31, with the same light to the bit,
    so the list stays out for good. No lamp's direct light is in these figures, Sponza's lamps being
    glowing surfaces the field holds.

    What wakes a cascade, in place of the ring of blocks by age that stood here until 2026-12-23 and
    is in REVIEW-ARCHIVE.md under Replies archived. The surfaces' light of two cascades, every cell
    asked with the sun's shadow in it, takes 0.18 to 0.24 ms, so a cascade's surfaces are asked
    whole and no block has a mark or an age. The engine keeps for each cascade what it was last lit
    by: each lamp, the sun's direction times its strength, so the turn from sun to moon at no
    strength is no change, its color, the gain, and the light the environment map gives the six
    sides of a cell. A cascade is asked in its turn where one of these is a hundredth past what it
    was last lit by, and never compared with the frame before, since a slow day or lamp passes no
    bound in one frame. A mesh that moves, a color painted over and a cascade that moves wake the
    cascades they lie in.

    The map's light comes from the nine values `CubeFilter` writes for every map it filters, copied
    back, since working it out on the processor takes 4.3 ms for a painted map and 102 for the
    air's. A repaint counts when its values arrive, a fixed count of frames after its copy so that
    two runs draw the same, and a cascade lit in between is lit once more. A new map, a repaint and
    the air's map each take the old one's place whole in one frame. The day sky's sun in 8 bit
    levels, one often over a hundredth, is mended in a commit of its own, for the direct light. A
    moving emitter's glow stays in its stamp, since no glow light carries it any more.

    The map's reflection is weighed by the light the volume gives a face turned along the pixel's
    mirrored way over what the map gives that face, at most 1, with no share of the sky swept and no
    march. The sheet has a floor of a dark room beside a lit one under a map, next to the trace, and
    a march through the field enters only if that floor shows the sky. The fog takes a cell's six
    sums over 6 pi, the mean light about it.

    The row of a small lamp's light fails without the closed form (RadianceCascades item 75): at 24
    ways a box 1 m wide lights the floor 1.79 times too much. So a carried lamp sends nothing into
    the sweep, and its light with its shadow is worked out at the cells it reaches and kept in their
    six sums, and neither the surfaces' pass nor the pixels ask a glow light. For two cascades with
    every light moved that takes 0.25 to 0.36 ms with 8 point lamps of one march, 0.72 to 0.83 with
    64, 0.55 to 0.73 with 8 glow lights in closed form of 4 marches, and 1.17 to 1.41 with 64.

    A cascade is to move by 16 cells, so its sides lie on sides of the coarser one's blocks. Only
    the sweep needs that, so the engine's `SnapCells` in SceneFieldPlan.cs and scenefield.slang
    change with the sweep's binding, with the full suites and the three views read then, and the
    patch with its test changes is kept until that day. Read in a scratch copy on 2026-12-23 against
    8: at 1920 by 1080 0.85 percent of the pixels of view 1, 15 of the gallery and 70 of the door
    lie more than 2 levels of 255 apart, against 0.5 between two runs at 8, with no new band on the
    ground. The door's hard edge at the finest cascade's top is the split's own at either step, and
    it is not mended, since the sweep replaces that read. Seven tests fail at 16 by where their
    field then lies, and are mended in the patch with no bound changed.

    The field's own rebuilding at a move is no time of the lighting and stands in a column beside
    the table. At 16 cells a straight walk sums to 122 ms in 92 frames against 146 to 179 in 129 to
    134, a slanted one to 208 against 226 to 254, and the worst frame is 4.8 ms against 3.5 to 3.9.
    Two cascades in one frame take 3.24 at most against 3.18. Item 346 holds that worst frame.

    The field lies about the eye under the sweep. The pixel's read counts its distance from the eye
    and needs every side at least 23 cells off, and Sponza and Bistro lay the field 0.75 of its
    finest width ahead, which puts the eye outside the finest cascade. So every reading of the sweep
    runs with `SetSceneFieldAhead` at 0, the final table included, and view 1 and the door are read
    again there if the first laps ran with 0.75. At the binding the sweep lays the field about the
    eye whatever the setting says, and the setting's documentation says so.

    Sleeping by blocks lost: a moving light cost 9.9 to 12.5 ms, more than the 7.0 of every block
    worked, since blocks woke late and a wave takes as long as its longest group. Its figures are in
    the archive.

    Ruled on 2026-12-23, the module's item 75 holding the whole: a cascade is swept whole or not at
    all, and the first and the third are swept at once in the same 22 waves, the second and the
    fourth in the next frame. Timed the same night at 24 ways, a pair takes 2.55 to 2.66 ms as one
    dispatch a wave, one cascade 1.50 to 1.64 and nothing due 0.10; the module's item holds the
    rest. One cascade a frame replaced the pair, as said below.

    The aim is about 4 ms for all of the global illumination, 3840 by 2160 among the sizes, with the
    model pass's taking of the light counted in it. It is an aim and no cap, by the direction of
    2026-12-23. The pixel's read, the light of the eight cells about a point along its normal and
    along its mirrored way, is done once a depth texel into an image: it gives the same light as one
    in every pixel, to the bit in all 8,294,400, and at the largest size takes about half a
    millisecond. The model pass takes it by a search of three texels, which leaves 1,191, 1,976 and
    2,555 of the 8,294,400 pixels at view 1, the door and the gallery more than 8 levels of 255 off
    a search of eight, and 15, 41 and 59 more than 64 off. Read by eye, enlarged, where they differ
    most, the two cannot be told apart. The two forms in which a pixel reads the cells itself cost
    more and are out.

    A lamp at rest sleeps, in the simplest form, ruled on 2026-12-23 when the 4 ms became an aim. A
    cell has one store of six sums for every lamp. Each cascade keeps the list of lamps it was last
    lit by and the field's boxes rebuilt since its last turn. In its own turn it works every lamp
    again at the cells within reach of a lamp that stands in one list and not in the other, or of
    such a box, and at the cells that entered; with no difference it does nothing. Lamps are
    compared by their numbers alone. The light sent keeps its old value within `SweepBound`, so
    equality to the bit is asked of the six sums alone. The rows, each against every cell worked: a
    lamp moved, switched off, recolored, every lamp moving, a rebuilt box in reach, and an eye that
    walks past a step of the finest cascade.

    What that form replaces is in REVIEW-ARCHIVE.md under Replies archived: a ring of changed
    places, the carried lamps' sums kept apart from the resting ones', and the resting sums worked
    in quarters over a round. They saved the finest cascade's turn 0.33 ms while a lamp moves, one
    frame in four, and brought a start and a settle of their own that cost 0.7 to 1.0 ms, a delay of
    up to 8 frames, a lamp matched from frame to frame, 24 MB and a start that stayed apart in all
    of 48 frames.

    The whole on 2026-12-23 at 96 ways in four sets, the lamps on with their six sums asleep, the
    sun turning and one lamp carried, medians and the worst of 512 frames in which both controls
    kept their time: at 3840 by 2160 one cascade a frame takes 3.91, 3.34 and 3.80 ms at view 1, the
    door and the gallery and at most 4.28, 3.71 and 4.04, and two take 5.32, 4.87 and 5.24 and at
    most 5.78, 5.75 and 5.45. At 1920 by 1080 one takes 2.79, 2.59 and 2.64 and at most 3.09, 2.86
    and 2.94, and two 4.17, 4.16 and 4.07 and at most 4.64, 4.34 and 4.34.

    One cascade a frame is the count, at every size: two cost about 1.4 ms more at every view. What
    a changed lamp gives by bounces is within 0.03 by the 28th frame, by the module's item 75, and
    the direct light is exact in every frame.

    By pass at one a frame, view 1, the door and the gallery: the lamps 0.22, 0.25 and 0.20 ms and
    up to 0.48 where the carried lamp reaches into the finest cascade, the surfaces' light 0.20,
    0.24 and 0.18, the sweep 1.50 to 1.52, the sums 0.29 to 0.30, the read 0.54, 0.48 and 0.53, and
    the taking 1.13, 0.55 and 1.07 at the largest size against 0.35, 0.17 and 0.31 at 1920 by 1080.

    The taking made cheaper, closed on 2026-12-23: the gap is compared with ln 4 widths and the
    facing without its root, and the image's size leaves the frame's constants. Both make the code
    shorter, and no bit of the light or of the sky's share changes in any of the 8,294,400 pixels at
    the three views; the check found one bit turned in every 64th column. In one session it saves
    0.21, 0.11 and 0.22 ms, and compiled alone it takes 0.91, 0.37 and 0.75. One gather in place of
    the three loads saves 0.06 at view 1 alone and stays out. Blended batches take 15, 12 and 18
    percent of the taking for 22, 6 and 28 percent of its runs, so a plain load for them cannot
    close view 1 and is not built. What a run costs closes as partly found.

    The kept form's rows at one cascade a frame, one lamp carried, median and worst: 3.69 and 4.77
    ms at view 1, 3.30 and 4.02 at the door, 3.53 and 4.10 in the gallery at the largest size, 2.73
    and 3.49 at view 1 at 1920 by 1080. The worst are single jumps in the sweep or the read, whose
    work is the same in every frame, and the same frames of the session before do not have them.

    The table, once, from the binding itself: the median and the worst of one lap of 512 frames
    after a short lead-in, at 1920 by 1080 and 3840 by 2160, at the three views, the lamps off and
    on, with one lamp carried. The taking is measured in the same frame and no frame is left out.
    The first laps, with the lamps' sums in one store, read a median of 3.67 ms and a worst of 3.99
    at view 1 at the largest size, 3.16 and 3.49 at the door, and 2.66 and 3.10 at view 1 at 1920 by
    1080, where the split takes 34 to 38.

    The sleep's rows: each cause and its reversal, a lamp moved, switched, recolored, given another
    reach, every lamp at once and a box put into the field, leaves no cell off the volume worked
    whole, at 24 ways and at 96. Without the telling every cause leaves cells off, so each row can
    fail. One row at rest had one cell of light off by one once, on a form since replaced; five
    fresh starts with validation on read no cell off at 24 ways and at 96, and the row is kept.

    The move, on 2026-12-23. The volume takes the field's corner for a cascade in the turn before
    that cascade's own, and the plan holds the field's move of it back by a frame, a property of the
    plan named `Held`. In every frame of a walk with shifts each cell's stops have the corner of its
    light, a control without the holding fails, and after a held move only the cells that entered
    are built.

    A shift is named to the lamps' sums on both of its sides, one box a side, each two cells into
    the window by one constant with its reason: the field's own reading takes the next cascade
    within 1 to 1.5 cells of any side of a window, so the light about the slab that left changes
    too. The walk past a step equals the volume worked whole, to the bit, in all four cascades, at
    every step out and back. The entered slab alone leaves up to 6, 1,309 and 760 cells of the
    second, third and fourth cascade apart on the way out and none on the way back, and the slab let
    go alone the reverse. The 53 and 615 cells named here before came from a reading that gave the
    boxes in world numbers and the lamps against the frame's origin, and are withdrawn. The walk is
    equal to the bit without the two cells too, so no row shows them needed. They stay for the
    reason above, and the constant's comment gives that reason and claims no row.

    A move names 18 to 23 lamps, past the 16 places the binding keeps, so there every cell is
    worked, which is right by construction. The 16 stays unless a move's frame is the walk's worst,
    and the row keeps a count of 64, where it tests the rule. The door's row of told changes is
    never apart in 32, and its 8 controls all differ. Every cell worked twice was once seen to
    differ from itself in last places under a fixed list, the cause not found: a reading counts
    where the two are equal and is taken again where they are not.

    The fog takes the ambient lights alone in the binding's first run only. In the table and on the
    sheet it reads the light volume or keeps what it reads today, and the report says which.

    The binding's first run in the scratch copy is clean under validation, and by eye its pictures
    lie near the split's, nothing measured yet. A pale wash came from its own fade to the light
    beyond the volume, a cube about the eye, and is gone with the coarsest cascade's own box. Black
    blocks along edges wait for the module's `lightOnto`, on its main at `b6ab844`, which gives a
    share of 0 where every cell about a pixel is shut, and the taking takes a neighbor there.

    Field, stops and light lie at one corner in every frame that draws, since `lightOnto` knows the
    field's corner alone. `Held` keeps a cascade's move back until the frame of its own turn,
    however late the build ends, a whole build's last part too, and a finer cascade waits until the
    coarser one holds its new place. With that and the module's `71b769b` a row over 800 frames
    counts no cell of the window and none a pixel takes whose stops or light belong to another
    place, at budgets of 32,768, 20,000 and 2,100 triangles, and the control with free moves fails
    at all three. At 2,100 the eye comes to lie up to 29 cells off the finest cascade's middle,
    which is accepted, since that budget is not served. Where a shift's slab is not built within the
    turn's frame the cascade moves with the slab empty and its walls are made again once it is
    built. At the 32,768 served that is the usual case: 18 of 19 moves in the atrium, 17 of 20 in
    the gallery and 17 of 22 at the door over walks of 512 frames, a slab open in a third to nearly
    a half of the frames. It shows as flashes over most of the picture. Over 400 frames a view at
    1920x1080, against the same walk with each slab built in its frame, the median frame has 0.104,
    0.229 and 0.162 of the pixels off by over a tenth in the atrium, the gallery and at the door,
    and the worst 0.813, 0.942 and 0.829, where two equal walks differ in 0.005. The sky's light
    floods in through the slab, and it outlasts the slab. Item 348 mends it before the binding.

    The coarsest cascade's sides stand 23 to 41 m from the eye and not 30 m, since the eye lies up
    to 9 of its cells off the middle, and the split reached 63.5 m. The binding's own fade to the
    sky's light before that side whitens the far wall of the atrium and the end wall of the gallery,
    so it goes. A place past the window takes what `lightOnto` gives there, the light of the cell at
    the edge: a wall that looks at the eye reads the light that comes to it from the room's side,
    which the volume holds right. Only where that read gives a share of 0 and no neighbor has light
    does the sky's light stand in. The report counts the pixels past the window at each of the three
    views. A fade to the sky's light farther out comes only if a picture of open ground shows the
    edge's cells drawn out over it. A fifth cascade is not built now, and the reach is weighed with
    the sheet and the table.

    `b37879c1`, on main and green on every platform: a plan whose budget ends just as a cascade
    begins to shift does not mark the same shift again in the next update and build the whole
    cascade, with a test in the scene field's shifts. The module's own plan gets the same mend in a
    commit of its own.

    Two faults put white into the door's view. In the first the read gives a share of 0 at a texel
    and at all about it, 3,754 of 518,400 at the door, 3,122 in the gallery and 1,256 in the atrium,
    and the sky's light stood in inside the window. Such a texel looks along eight ways at 1, 2, 4,
    8 and 16 texels, 40 reads at any size of the picture, and takes the lit one whose place lies
    nearest in the world among those that face its way, else the nearest in the world of the rest.
    Where all are without light it stays dark and is counted: none at 1920x1080 in the three views,
    and 0, 7 and 179 at 3840x2160, which is accepted. The white spots of all three views were this
    fault, but for one in the atrium's alcove that takes its light from a texel of the second. In
    the second the module's read lifts a point past a thin floor and reads the light under it,
    0.0887 against 0.0019 at the door's foot. That is mended in the module (its item 75) before the
    table and the sheet.

    `A_Closed_Room_Of_Double_Sided_Sheets_Stays_Dark_Inside` reads 0.0705 of the open ground's light
    at High with the sweep on, against its bound of 0.054, the same to the last digit with the first
    mend in and at up to 12 times its frames, and 0.0602 from each point's own cascade alone. The
    room's middle is lit, 0.017, 0.036 and 0.072 of the open room's light in the three finer
    cascades, and in the row of cells on the ground every step through a sheet is open. That is the
    field's, item 347, and the room has to pass at its bound with it.

    A field of fewer than 4 cascades is swept over the cascades it has, with no least and no fall
    back to the ambient lights, and `Fog_In_A_Sealed_Room` passes with its 3. A row that reads the
    split's gather names the split as its mode.

    Next, in this order: item 347; the empty slabs, item 348; what the first frame after a switch or
    a long jump keeps of old light; the module's mend, and with it the lines of black specks on the
    gallery's right wall, where the read settles on a dark cell, read again; the table; and the
    sheet, which decides, the three views with the reference, the split and the sweep side by side
    with difference panels, and a walk read for flicker. The sheet and the table are ruled on
    together. A mend of the look that costs a few tenths of a millisecond is proposed and not held
    back for the time.

    In some stretches of frames a pass takes 1.7 to 3.5 times its rule, and a dispatch of fixed work
    beside it in the same frames, so the cause lies outside the passes. It is not looked for.

346. **The field's worst frame at a move of 16 cells.** After item 345's binding. A walk's worst
    frame, 4.8 ms, builds whole one part of 81,967 triangles, over the budget of 32,768, into a slab
    16 cells thick. Read first how many of them meet the slab, then whether a part over the budget
    is cut into ranges with boxes of their own. Beside it, an eye that moves on and back while a
    shift is under way.

348. **A shifted cascade moves with its build's last part.** Found on 2026-12-23 with the sweep, and
    in what ships today, since the split reads the same field. A shift moves its cascade with its
    first part and holds the cells it brings in empty until its last, up to 43 frames at the shipped
    budget, and item 345 has what that looks like.

    A whole build leaves the field as it was until its last part, its parts splatted into the
    working buffers and the images written by the last part's resolve. A shift does the same: every
    part is splatted for the new corner, and the last one moves the cells the cascade keeps,
    resolves the slab and moves the corner. The slab emptied at the first part, `Unbuilt` and what
    the shaders read of it go. Until then the eye lies further off the cascade's middle, some 2 m at
    a walk. Cells that stop every step until they are built are out, a dark flash in place of a
    light one. A room for the slab beside the field is taken only where the working buffers cannot
    carry it.

    The slab a shift resolves is one cell wider on the side of the cells kept. The seam and the
    pinch read the cells beside a cell, and the outermost layer before a shift was resolved with
    nothing past it, so that the foot of a sheet there would stay open after the shift. With a row,
    a foot in the window's outermost layer keeping its sheet's plane once the cascade has moved past
    it.

    A commit of its own on main before the binding. A row over a walk in which no cell of the window
    is unbuilt at 32,768 triangles, failing before. The same walk and table again, once more at
    three times the speed with the eye's greatest distance off each cascade's middle and the share
    of pixels past the finest window, and the split's walk before and after. The module's plan gets
    the same in a commit of its own.

    The mark for a further move can be left over when the eye crosses a step and comes back while
    another cascade's slab is built, and the cascade is then built whole for nothing. It costs a
    build and no wrong picture. Its mend and row come with the binding, not in this commit.

    Ruled in on 2026-12-23. The split's worst share and step after it are no worse at the three
    views, and its mean share goes from 0.2097 to 0.2129 at the door and from 0.0357 to 0.0377 at
    the gallery, less than two equal walks differ by at view 1, 0.0066. The sweep's median share off
    falls from 0.104 to 0.004, 0.229 to 0.049 and 0.162 to 0.029. The door's frames 48 to 90, where
    most of the split's pixels are off before and after, are not looked into, since the sweep's
    worst frame there is 0.129.

349. **The rows that fail with the sweep on.** Written on 2026-12-23. 12 cases fail with it, the
    same ones before and after item 347. After item 348, before the binding's table and sheet.

    The split's own rules, whose rows name the split as their mode: the field held ahead of the eye,
    each cascade about the eye or ahead of it, and the names of the split cascades' passes.

    The carried lamp's light at High, 11.5 at frame 4 against 6.5, belongs to the reading of old
    light after a switch or a long jump, a lap being 16 frames. It is read frame by frame against
    the split's.

    The wall above a threshold that reads a lamp under the floor, 9.0 against 2.4 at Medium and
    High, is a leak. It is read again with the module's mend of the pushed point, and looked into
    only if it stays.

    Taken as real until read: the room drawn into a render texture, 211 88 88 against 154 66 66, and
    the surface in the far cascade's band without a reading.

    The small excesses, the emissive bar 1.92 against 1.8 at Low and High, the panel's floor 134.2
    against 132.7 and the sunlit room's reflection 29.5 against 29.0, are each held against the
    traced reference. A bound is raised only where the reference lies nearer to the new figure, and
    the row's comment gives the reference's figure.

350. **Rooms with a traced picture of their own.** Written on 2026-12-23. The open collection
    gltf-research-scenes, release v1.4.0, holds the rooms the lighting papers use, as glTF with a
    camera and a path-traced picture each. It is a second check of the look beside Sponza's three
    views. Work on it starts after item 349, and items 347 to 349 and the binding do not wait on it.

    Four rooms, each for one thing: cornell-box for the color a wall gives its neighbors, veach-ajar
    for a room lit through a door ajar, living-room-2 for a white room lit from its windows,
    staircase for thin rails and treads. The extended form is loaded, since the core form cuts a
    light's strength to 1.

    The four are fetched one by one at the release's tag, not as the whole archive, into the tools'
    cache outside git. No file of theirs enters a repository. Each scene's license is read from its
    own folder, and a sheet of a scene under CC-BY names its author and license in the caption.

    First what the loader misses is named: the camera, the emissive strength, the glass. A gap that
    changes the light gets an item of its own. Then the split and the sweep are read against the
    engine's own traced reference at each scene's camera, 1920x1080, by the mean and by the picture.
    The collection's pictures come from other renderers in relative light, so they serve the eye and
    no figure is taken against them. The bar is item 345's: no room further from the reference than
    the split, no new leak, flicker or grain.

    The collection's landscape, 30,034 plants placed as instances, needs `EXT_mesh_gpu_instancing`,
    which the importer does not read. It waits for the vegetation work.

351. **A mesh recolored while a build in parts holds it.** Found on 2026-12-23 beside item 348, by
    reading, and in what ships today. A mesh painted another color in place, while a build in parts
    has splatted some of its cells, keeps its old color in those cells. The light it sends back
    keeps the old color with them. After the binding: a row that recolors a mesh in the middle of
    such a build and reads the cells once it ends, failing before, then the mend.

352. **The sweep's finest cascade follows the eye.** Found on 2026-12-23 with the walks of item 348.
    At the door it falls behind from frame 224 on and ends 96 of its cells off, and at three times
    the speed 148 to 160, where it stays within 13 with every slab built in its frame. The next work
    after item 348's commit and before item 349. The cause is read on the processor in the plan's
    turns, with a row that walks at three times the speed and bounds how far each cascade lies from
    the eye, failing before. A mend in what the split runs too is a commit of its own on main, one
    in the sweep's own turns comes with the binding. The rule that keeps a move back until its
    cascade's turn may give way, so long as field, stops and light lie at one corner in every drawn
    frame.

    Ruled on 2026-12-23. The base budget stays at 32,768 triangles a frame. A cascade shifts where
    its steps along the three axes together are short of its width, in place of half of it on each,
    as a commit of its own on main: with the half, whole builds of a cascade where it already lies
    take 0.32 to 0.70 of the triangles at three times the speed. The binding gets nothing beyond
    that. Lifting the budget where the eye has left the finest cascade makes field frames of 20 ms,
    and with 60 frames a second as the target no frame but 4 at the door leaves the eye outside it.

353. **The raised budget makes long frames.** Found on 2026-12-23 beside item 352, in the binding's
    copy. With 60 frames a second as the target the budget rises to between 250,000 and 345,000
    triangles, and single field frames take 10 to 22 ms where the raise means to take half the wait,
    some 5.5 ms. After item 352's commit: the same timing on main, why the budget lands so high, and
    the walk with the raise held to 4 times the base, the lift after a jump kept at 16.

354. **A mannequin made from its measures.** Noted on 2026-12-23 and parked: no one starts it until
    it is asked for. `GenMeshMannequin` beside `GenMeshSphere` generates a standing figure from
    numbers: its height, its proportions, the girth, the arms' angle and the detail, every one with
    a default. No model file is loaded or shipped. The form is the Modeling module's item 16, whose
    joints give the figure a skeleton here, so that it can be posed and animated. An example with
    sliders for the measures.

## Verdicts

Verdicts up to 162 are settled and stand in REVIEW-ARCHIVE.md under Verdicts settled.

163. **The build on `ed5c9a4e` is red on macos (1) alone, at the row of a sheet's foot.** Read at
    21:43 on 2026-12-23. The sheet at -3, which stands with its ground on the cells' faces, is met
    by nothing in the foot's cell. By reading, that cell can lack a plane only where the module's
    `seamSheet` lent none. The sheet passes there at half a cell from the middle to the bit, and the
    test `abs(offset) <= 0.5` has no margin, so a device that rounds the root or the way up by one
    step leaves the row open. A sheet on the cells' faces is a common placing, so it is a leak on
    that device and the row keeps its placing. The mend is the module's item 78. The pointer takes
    it with item 348's commit, and the row is read green on macOS there. Tally 34.

## Decisions

Decisions 1 to 126 stand in REVIEW-ARCHIVE.md under Decisions; the later ones follow.

127. **The split layout is the engine's only layout.** The direction of 2026-11-28, on seeing the
    grid's column still on the sheets, puts the whole effort on the split cascades and nothing on
    the grid's probes. gi.layout split is the default from the next commit, every reading sheet
    shows the split beside the traced reference with a red and blue difference panel and no grid
    column, the corridor test reads the split alone, and the grid's layout, its kernels, its
    settings and its tests go in the commit after, the documents with them. Item 318 carries the
    default and the sheets; the removal is its own item once the pin's run is green. ## Replies  Two
    things found before the removal. The split's hits take their bounce from the grid's world
    probes' cube faces, so the removal waits for the module's store to feed its own hits, its light
    at the hit from the cascades themselves, the module's item after the lintel's, and the default's
    reply reads the split with that bounce at zero to size it. Lavapipe before Mesa 26.3 ends the
    process in the split kernel, which the tests alone guard; the default's commit moves that guard
    into the engine, so no split stage is made on such a device and it has no probe light, no grid
    fallback kept after the removal, and the Linux job's image moves to a Mesa 26.3 lavapipe where
    one exists, its GI tests skipping until then.

128. **No file and no picture names the development machine's parts.** The direction of 2026-12-07
    widens Decision 32 to the documents under `.github` and to the sheets, as N 4.7's nothing
    personal asks of what is published with the source. A figure gives its device by role, the
    development GPU or the development CPU, and a memory size or a thread count only where the
    reading is about it; a CI runner, lavapipe, a vendor's driver and a published paper's device
    keep their names. The review's own files are swept, the commit check fails a commit that names
    a part, and item 340 carries the rest. The sheet of `62cb4aef` is remade; the older sheets keep
    the device in their footers, since remaking them means running their readings again.

129. **A case that reads what a change leaves behind reads it against a twin at the same count of
    frames.** Found on 2026-12-09 at the module's item 31. The carried lamp's case read against its
    own frame 90 and the glow case's opened line against its own frames 99 to 114, references that
    still move at a pace each rule of the module sets, so the rule that settles slower passed both
    cases where the one that settles faster failed both. Each such case runs a twin, the same scene
    with the end state from frame 0, and reads against the twin at the same frame: the lamp's left
    at a frame is its positive excess over the twin's light at that frame, and the opened line at
    frame 82 reads against the twin's line at frame 82. The bounds stay as written. Both cases are
    read so at the module's combined commit for item 31, the lamp's left at frame 90 beside them,
    and the module's review holds the figures. Read so at the module's ec9ca86 on the development
    GPU, the glow's opened line reads 0.010130 with rays and 0.006716 without, where 3e844aa read
    0.010098 and 0.006720 and 040c942 0.009997 and 0.006715: three rules of a change read the path
    without rays within 0.000005 of each other, so at frame 82 neither path holds light a rule
    leaves behind, and the path with rays reads 0.0033 to 0.0034 over it, highest under the rule
    that averages a way over the fewest frames, which is the rays' grain. The bound with rays is
    0.0105 from 2026-12-10, 0.00037 over the highest of the three and near three times their spread,
    and 0.0145 from 2026-12-23, the most of eight frames the wall was taken away in, 0.0105 having
    held in six of them at `7d58057`; 0.01 stays without. The lamp reads left[4]/left[0] 0.732 and
    its left at frame 90 5.48 of 13.62, about 4% less a frame over the first twelve frames and
    slower after, where 3e844aa read 0.797 and 7.16; the bound of 0.5 stays and the case stays red
    on the development GPU, which runs it alone, and the lamp without rays, read at the same commit,
    gives 0.720 and 4.83 of 13.30 at frame 90, 36% of its first, falling 13.30, 11.72, 10.58 and
    9.97 over the first frames and slower after. The slow tail is common to both paths, which both
    feed the split store through the march, so the light is held in the store on either path. The
    module's own lamp, handed the change, settles within a 20th by frame 14 under the restart of its
    item 31, so the lead is whether the engine hands the module the lamp's switch as a change; item
    341 reads it. At the same commit `WorldMoveTests` at High reads 1.7152 against its bound of 1.5
    on the development GPU, where `040c942` passes it; a device that draws on its processor skips
    the case, lavapipe among them. Two captures with no move between them, at the case's settle of
    68 frames, already differ by that much, and every pair reads under 1 after 300 frames more, so
    the move keeps the light and the light is still settling from the field's build. The case reads
    the move and not the settle, so in the pin it settles 300 frames longer with its bound kept,
    about 7 to 9 s more a quality on the development GPU and nothing on the Linux job; the slower
    settle goes to the module with item 341's figures.

130. **The window gather's repair stays exact, and the engine's shadows are cut next.** Decided on
    2026-12-09 at item 339. At `85b0e8c1` with the module at `040c942`, Sponza at 1080p, `hdr_scene`
    reads 2.90 to 3.28, 1.65 to 1.87 and 2.76 to 3.05 ms at view 1, the door and the gallery, and
    the repair over the eight texels around a pixel in `windowgather.slang` is about 0.6, 0.2 to
    0.35 and 0.5 ms of it, entered by 2.7, 1.3 and 3.5 percent of the pixels, along edges. No exact
    rewrite of it reads past the run-to-run spread of about 0.15 ms. Searching the two nearest
    texels alone would take about 0.5 ms off view 1 and give up the facing texel at up to 13 percent
    of the pixels that enter, so the gather's light would change along edges for under one percent
    of a frame whose split takes 78 to 84 ms. The repair stays as built. The shadows, 1.8, 1.4 and
    1.9 ms, are cut next by changes that leave the picture the same, then `window_depth`, 0.8, 0.1
    and 0.8 ms. One exact form of the repair is read after them: the pixels that enter written to a
    list and repaired by a pass of their own, 32 to a wave, with the same light. The repair entered
    at every pixel costs about 1.1 ms at view 1 and the 2.7 percent that enter cost 0.6, so the
    lanes idle beside them or their scattered loads hold most of it, and one reading tells which.
    It is kept only past the spread. Nothing goes to the module for it.

131. **The index runs go in as one change, and the fill is cut next by where it can be read.**
    Decided on 2026-12-10 at item 339. At `040c942`, Sponza at 1080p, splitting a mesh's indices
    into runs of 1024 triangles, each with its box, and drawing only the runs a pass's frustum sees
    takes cascade 0 at view 1 from 0.97M triangles to 0.43M, cascade 1 from 2.52M to 2.31M and the
    camera's depth and normals from 2.65M to 2.32M, the picture pixel-equal. `window_depth` reads
    0.72, 0.10 and 0.73 ms at view 1, the door and the gallery against 0.77 to 0.80, 0.11 and 0.80,
    and the shadows 1.87, 1.38 and 1.80 against 1.81 to 1.88, 1.41 to 1.43 and 1.86 to 1.88. The
    runs go in as one commit with the table before and after, once a second set with its base first
    and last reads no view slower in either pass. The second set read both passes faster in every
    view, the shadows by 0.8 to 4.7% and `window_depth` by 8 to 9%, while the frame read 1.4, 0.2
    and 2.0 ms slower at the atrium, the door and the gallery with the GPU's sum 0.5 ms lower, so
    the frame waits on the recording. The runs then wait for a third set with the culling and
    recording of the parts timed directly, and go in only once the frame reads no slower in any
    view. The third set, read with no other timing on the machine, read the frame 0.5 ms faster at
    the atrium and 0.7 and 0.5 ms slower at the door and the gallery, the parts' culling taking
    about 5 ms of the 9.2 ms parts draw at the atrium on a Debug build; a fourth set is read on a
    Release build where the harness builds one, with the first run after a build discarded. The
    fourth set, read so on 2026-12-10 with the block's box sorted first, a mesh placed in its own
    space only where the view's edge crosses its block and the runs tested in groups of eight, read
    the frame 89.47, 80.50 and 84.65 ms at the base against 89.36, 80.41 and 84.53 with the runs,
    the shadows 1.848, 1.426 and 1.872 against 1.831, 1.371 and 1.781 and `window_depth` 0.785,
    0.109 and 0.795 against 0.719, 0.101 and 0.731, the parts' draw at the atrium 2.4 ms with
    placing 0.14 and recording 0.75 over 3,136 run tests, and the triangles drawn in cascade 0
    falling from 972,031 to 430,889; no view reads slower, and the runs go in. Runs of 256 save 0.01
    ms more for four times the runs and are not taken. Cascade 2 and the fill each draw all of
    Sponza, and the fill turned off saves 0.42 ms in every view, so the fill is cut next. A sun's
    caster darkens only what lies behind it along the light, so a caster whose box, placed in the
    light's space, lies inside the part of cascade 2's tile that no reader takes from the fill is
    left out of the fill. That part is shrunk by every margin a reader adds: the lit-side offset,
    the one coarsest cell `groundReachedPlaced` moves a point, and the penumbra's search. It holds
    only where cascade 2's depth range covers every receiver in that part at both ends, and a caster
    inside it is then cut whatever its own depth. The test is made in the light's space and not by
    the camera's receivers, so every view that shades with the fill is covered alike. Keeping the
    maps across frames when nothing moves saves time only in still views, and the frame is read on
    the walk, so it is not taken. Cascade 2's depth reaches from 5r toward the sun to r past its
    middle, so a receiver beyond either end inside the inner part reads only the fill. The near end
    counts as much as the far one: with Softness above 0 the penumbra compares each tap with the
    receiver's plane carried out to the tap, so a caster behind a receiver's own point can still
    darken it. Where receivers lie is read once a frame from the boxes of every instance and part
    any view of the frame may draw, before a view's own cull, so the probe faces and the mirrored
    view count without being listed. The cut holds when no box inside the inner part's prism, grown
    by the cell, 1.5 cascade 2 texels and the reach a program's shader declares for reading the
    light off its surface, passes either of cascade 2's depth planes. A batch with no box, or drawn
    by a program's shader that declares no reach, draws the fill whole that frame. A draw made only
    for shadows is drawn by no view and is no receiver. The views' frusta are not used: with the
    camera's far plane at 4000 they fail whenever the sun stands behind the camera at mid height,
    and on every frame that captures a probe face.

132. **Global illumination that is fast at every size, and nearer the reference than now.** The
    direction of 2026-12-22, said again on 2026-12-23: 4 ms a frame is the aim that says how fast is
    meant, and no cap. A form is not made more complex to keep a rare frame under it, and no fault
    of the look is left in for a few tenths of a millisecond. It counts all the light that does not
    come straight from the sun or a plain lamp: the split's passes, whatever replaces them, and the
    glow lights' light at the pixels. The aim holds at each window size from 800 by 450 to 3840 by
    2160 and in Sponza at its three views, the lamps off and on, on the development machine. The
    look is judged against the traced reference: no picture further from it than the split's at
    `7d58057`, the mean over the pictures nearer, and no new leak, flicker or grain.

    The present passes cannot reach it by cuts. At 1920 by 1080 with the lamps on they take 77.2,
    67.5 and 71.5 ms at the three views, up to about 50 more in the pixels' glow lights, at the
    module's `0450bd8`; at `475ed88` the passes read 34 to 38 ms, and item 345's base at the pointer
    settles the figure; the trace follows the pixels' count, and the merge alone reads 6.4 to 7.3.
    So the light is carried through the scene field's own cells instead, swept along fixed
    directions, the module's item 75: its cost hangs on the cells and the directions, not on the
    pixels or the scene, and it draws no random rays and so has no grain. What it may lose is read
    first: light past walls thinner than a cell, streaks along the fixed directions, blur with
    distance, the seam between cascades and the light of small lamps.

    The volume sleeps where nothing changes, as a physics engine lets resting bodies sleep, and it
    sleeps by cascades: a cascade is swept whole in its turn, or not at all where neither its
    surfaces' light nor the next coarser cascade has changed since its last turn. This is no
    history: with no random rays a sleeping cascade holds what sweeping it again would give, and
    that equality is the test. So a still scene costs the pixels' read and little more, and a sun
    that moves costs the cascades swept in a frame and no more.

    One cascade is swept a frame. Until the sweep is ruled on, the split stays as it is: items 339
    and 341 leave the list, 330 and 337 wait, no further cut of the split's passes is taken, and the
    pointer moves to `58d3329`, whose light after a wall goes is no later than at `7d58057`.

    Simple code is the third bound: the method is to be easy to understand and to implement without
    losing a needed feature, the list standing in the module's item 75. The engine's side is the
    hand that lights a surface cell, the binding of four kernels and the pixel's read, with no
    second path for a device with or without ray queries. Once the sweep is ruled in,
    `gi_split.slang`, the grids' passes and their settings and commands leave in the commits after
    it.

## Replies

The replies up to 240 stand in REVIEW-ARCHIVE.md under Replies archived.

241. On item 348, a shifted cascade moves with its build's last part. The slab's parts are splatted
for the new corner into the buffers a whole build uses, the passes read the cascade where it lay
until the last part, and that part moves the cells kept, resolves the slab and moves the corner. The
cells that waited, `Unbuilt` and what the shaders read of it are gone. The slab is resolved with the
layer of kept cells beside it, and the module's pointer is at `01b5c85`, which holds its item 78.

The row over a walk in which no cascade moves before its slab is built fails on the code before and
passes. So does the row of a sheet's foot in the outermost cells, which fails with a slab without
the layer beside it. The row of a sheet's foot from item 347 has its second direction, the sheet
facing along z. On lavapipe that one fails with the module before its item 78 and passes with it,
and on the development GPU both pass with either.

Each walk is set against the same walk with every slab built in its frame, at the default budget and
1920 by 1080, before and after. The share is of the pixels off by over a tenth, and the step is the
share whose difference moved by over a tenth from one frame to the next.

| walk | mean share, before | after | worst share, before | after | worst step, before | after |
| --- | --- | --- | --- | --- | --- | --- |
| view 1 | 0.0070 | 0.0067 | 0.069 | 0.071 | 0.069 | 0.070 |
| door | 0.2097 | 0.2129 | 0.908 | 0.910 | 0.568 | 0.567 |
| gallery | 0.0357 | 0.0377 | 0.320 | 0.296 | 0.322 | 0.285 |
| view 1, three times the speed | 0.0044 | 0.0035 | 0.041 | 0.019 | 0.060 | 0.038 |
| door, three times the speed | 0.0232 | 0.0196 | 0.355 | 0.328 | 0.065 | 0.066 |
| gallery, three times the speed | 0.0097 | 0.0099 | 0.044 | 0.045 | 0.152 | 0.153 |

Two equal walks at view 1 differ by 0.0066 in the mean. Under the sweep in the scratch copy the
median share falls from 0.104 to 0.004 at view 1, from 0.162 to 0.029 at the door and from 0.229 to
0.049 at the gallery.

A mesh recolored in place while a build in parts holds it keeps its old colors in the cells already
splatted until something builds those cells again or the mesh is recolored once more, by reading
alone.

Both suites ran whole in the main tree with the module at `71b769b`, and the norms with them. On the
development GPU 2,499 pass, 2 fail and 70 are skipped. On the desk's lavapipe in the Linux job's
form 2,344 pass, 2 fail and 160 are skipped. The two are the package's on both,
`Every_Staged_File_Of_The_Shaders_Folder_Is_At_Its_Own_Path` and
`Every_Entry_Point_Of_The_Built_In_Shaders_Is_Compiled_Into_The_Cache`, which read an old package on
this machine. With the pointer moved, `SceneFieldTests`, `CascadeEdgeTests` and
`GlobalIlluminationTests` ran again in a scratch copy of the committed tree, the second direction of
the foot's row with them, under validation. On the development GPU 161 pass and 29 are skipped, on
lavapipe 89 pass and 88 are skipped, and none fails. The documents came after the suites, and the
norms and the documents' links ran once more on them.

The review's working copy is carried as it stands, with Verdict 163, the rulings on items 348 and
352, items 351 to 354, and item 347 and reply 240 in the archive.

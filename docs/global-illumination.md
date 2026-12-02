# Global illumination

Global illumination adds the light each surface reflects onto the others, tinted by its color, so a
red wall tints the floor beside it, a room the sun shines into through a window is lit away from the
patch on its floor, and a lamp carried through a cave lights it round its corners. The engine works
it out each frame by radiance cascades, with nothing baked, so every light and every mesh may move,
and an emissive surface lights its room. This page says how it works, what it costs and where it
falls short, and how a scene's light is read against a path-traced reference. The
`shaders_cornell_box` example draws the room it is built on, and `shaders_bounce_rooms` the rooms
global illumination finds hardest. `scenes_sponza` draws Intel's Sponza, fetched with `./e3d scenes
fetch intel-sponza`, from named views at an hour of the day, its lamps off until L turns them on,
their light passing the glass about each bulb. `scenes_bistro` draws the Amazon Lumberyard Bistro's
exterior, fetched with `./e3d scenes fetch bistro-exterior`, a street by day and by night, lit
after dark by its lamps, string lights and signs, each carried as a light of its own. Both open
with the camera metered as an eye adapts, and M holds it at a fixed exposure or meters it again.
Both darken their corners by the circular occluders over the cascades.

## Turning it on

`SetGlobalIllumination` takes a quality, `Low`, `Medium` or `High`, or `Off`, the default, which
draws a scene as raylib does. `shaders_cornell_box` lights a white room with a red wall and a green
one by a lamp and an emissive panel on its ceiling, whose light reaches the room only as indirect
light:

<!-- compiled with:
var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
-->
```csharp
// The scene's distance field the light is traced through, three cascades with the finest's cells
// 0.15 units wide and two built again a frame.
SetSceneField(3, 0.15f, 2);
SetGlobalIllumination(GlobalIllumination.High);
CreatePointLight(new Vector3(0, 4.2f, 0), new Color(255, 236, 210), 9, range: 12);

// An emissive panel lights the room as a lamp would.
var panel = LoadModelFromMesh(GenMeshCube(1, 1, 1));
panel.Materials[0].Emissive = new Color(255, 240, 220);
panel.Materials[0].EmissiveIntensity = 6;
// ...
DrawModelEx(slab, new Vector3(-2.65f, 2.5f, 0), Vector3.UnitY, 0, new Vector3(0.3f, 5.6f, 5.6f), new Color(200, 30, 30));
DrawModelEx(panel, new Vector3(0, 4.97f, 0), Vector3.UnitY, 0, new Vector3(1.6f, 0.06f, 1.6f), Color.White);
```

Where `SetSceneField` has not been called, global illumination turns the field on at four cascades
of its default cell, a quarter of a unit. `Config.GlobalIllumination` and `Config.SceneField` set
both for an app made from a `Config`. Nothing else changes in a program. Its lights, materials and
meshes are those it draws already, and a material's color, its texture's average and its mesh's
vertex colors are the color the light leaves a surface with. Vertex colors written in place with
`UpdateMeshBuffer`, as [Voxel-Sandbox](https://github.com/EggyStudio/Voxel-Sandbox), a voxel game
built on the engine, lights a section again by its light levels, reach global illumination in the
frame after, the field painting again the cells the mesh is nearest without building it again.

`SetBounceGain` takes the light past the first bounce times a gain, 1 by default, at which a
surface sends on its color times the light reaching it, as a path-traced reference has it. A gain
above 1 lifts the shade of the rooms the light reaches only by bouncing, the sun's first bounce off
a sunlit court left as it is, and in a closed room of light surfaces whose colors times the gain
come to 1 the light grows over the frames without end, so a gain past 1 suits darker surfaces or a
scene open to the sky.

## Radiance cascades

Each frame, probes trace rays from points around the camera and gather the light the rays meet,
which the model pass then reads at every pixel as the light arriving from all around. A probe must
see the near light finely, a lamp a block away, and the far light coarsely, a lit hillside a hundred
units off, and rays enough to see a small bright thing far away would cost more than a frame has.
Radiance cascades split the work by distance. The first cascade's probes stand close together and
trace few directions a short way; each cascade after stands its probes twice as far apart and traces
from where the one before stopped to twice as far, so the far light, which changes slowly from point
to point, is gathered by few probes, and the near light, which changes fast, by many. A cascade's
light is merged into the one before's, so a probe of the first sees the whole distance at the cost
of its own short rays.

The engine chose them because nothing has to be baked or placed by hand. The probes follow the
camera, a scene that changes is traced again in the next frame, and the cost of a frame grows with
the cascades and not with the lights or the meshes. With the probes on grids about the camera, as
`gi.layout dense` lays them, a light switched off takes its indirect light with it the frame after,
and a mesh moved casts its new shadow into the indirect light at once.

By default the probes a pixel takes the world's light from are the RadianceCascades module's split
cascades, as `gi.layout split` lays them, kept near the points the eye sees in the window's depth,
in the depth of each render texture drawn through a camera of its own and in the depth of each face
a reflection probe captures. Each point the eye sees sends a ray a frame, four while its finest
probe is under 16 frames old, and each pixel gathers the probes about its point, the probes on the
grids still lighting what those rays meet. Each way of a split probe keeps the mean of its last 256
rays. The split cascades' store holds the points within 63.5 units of the window's eye along each
axis, or of the first render texture's where the window draws no meshes through a camera, 254 of its
finest cascade's spacing, and past that box a pixel takes the light from beyond the probes alone,
which fades in across the box's outer eighth. A pixel whose gather took none, as where its texel of
the depth shows the sky past an edge, takes the light of the nearest of the eight texels around it
whose gather took any, and the light from beyond the probes where none did. The engine gives the
split cascades the boxes of the world each frame changed, the box of what came or went in each build
of the scene's distance field grown by its cell, the reach of a lamp that changed about its place
before and after, and the field's whole extent where the sun, the sky or the gain changed, a glow
light giving none, and each way whose rays may cross one lets its light go and takes the frame's
rays. What those rays meet is lit by the probes on the grids, whose bounce takes frames to settle
after a change, so a room seen open and then closed keeps 0.015 of the open floor's light 16 frames
after at `High` and 0.006 after 60, where the probes on the grids keep none. A render texture's
points ask for the store's probes and send their rays in the window's frame after the texture is
drawn, and its pixels gather the store as that frame left it over the texture's own depth, so a
scene drawn into a render texture alone is lit as the window is. A reflection probe draws each
face's depth and normals in the frame before it draws the face, so a capture takes seven frames
where it takes six under `gi.layout dense`. A mirror plane's view takes the light from beyond the
probes alone, the split's store gathering no view of its own for it, until the split cascades trace
their reflection. The fog's air takes the light from all around from the finest probes about each of
its cells, the mean of their light up and down, each probe weighed by the share its own rays let
through toward the cell, and the ambient lights' past the store's box. A coarser probe's light
starts past its interval, from past a wall near it, so the fog reads none of them, and a sealed
room's fog scatters none of the light outside it. The finest probes stand only near the points the
views see and the points their rays meet, so air away from any surface takes none of the light from
all around and scatters the sun's alone, as the air between the eye and a room it looks into from
outside, or the open sky over a plain, which the probes on the grids lit with the sky's light. Read
so, the fog takes 0.43 ms of a desktop GPU at 1920 by 1080 in a lit room, where reading the probes
on the grids it took 0.11 ms. Until the scene's distance field is whole the store waits, and every
view takes the light from beyond the probes alone, and the fog the ambient lights'. On a device
whose driver ends the process in the split's kernel, as lavapipe's before Mesa 26.3 does, the engine
makes no split stage and the probes on the grids light the window.

## The scene's distance field

The probes' rays are traced through a distance field of the scene, how far each point is from the
nearest surface of the meshes that cast shadows, which the GPU keeps from frame to frame. Global
illumination shares it with the occlusion, the sun's contact shadows and the particles that collide,
as [The scene as a distance field](materials-light-and-shadows.md#the-scene-as-a-distance-field) in
the materials guide says.

`SetSceneField(cascades, cellSize, updateBudget, triangleBudget, farCascade)` sets its shape. The
field is cascades of 64 cells a side, each twice as coarse and as wide as the one before, so four
cascades of a quarter reach 16 units across in the first and 128 in the last, and the probes stand
in the same cascades. The cell is the finest detail global illumination sees, and it sets how far an
emissive surface smaller than the probes' spacing of eight cells lights, where its light falls to a
300th of what it gives half that spacing from it, 8.7 units at a cell of an eighth and 17 at a
quarter, so a game's cell sets how far its torches light. A wall thinner than a cell is held about
its middle so it still stops light, and an emissive strip thinner than a cell lends its light to the
cells near it. A small emitter set among other meshes sends from the faces of its box that look into
the open alone, the faces the meshes around it cover read closed from the field, so a game hands a
lamp set into a wall as a whole block and it lights the room from its face that shows. The cascades
lie around the camera, so a turn builds none of them, or around the point
`SetSceneFieldCenter(point)` gives. A bounded level gives its middle once, so a cascade as wide as
the level holds all of it from every view. A point a fixed way from the camera holds what one view
looks at and leaves the view of a camera turned away to the coarse cascades, which take the sky's
light indoors, so a free camera holds the field ahead instead, as below. A game seen from above
gives its player's place each frame, as `games/Wick` does, so the finest cascades hold the rooms
about the player rather than the air under the camera. A free camera in an open world gives nothing,
and a building wider than its third cascade has its far rooms held by the fourth's coarser probes,
or `SetSceneFieldAhead(0.5f)` holds the field ahead of the camera along its view by half its finest
cascade's width, so that cascade lies before the eye rather than half of it behind, as the voxel
game's does. `scenes_sponza` and `scenes_bistro` hold it three quarters of that width ahead, so the
finer cascades hold what each view looks at as the camera turns, a turn building cascades as a walk
does. Each cascade's probes march the field from the finest cascade holding each point, so the
stretch of a coarser cascade's ray within a finer cascade's box meets what lies there at the finer
cells, and that cascade's light at a still surface steps where the finer box moves with the eye.
`gi.own_field on` marches them from the cascade they stand in outward, which holds that light, and
stays off since the coarser cells light some walls well past a path-traced reference, the wall of
Sponza's ground floor arcade by the door at three and a half times its light.
Each cascade's probes stand where the field from the cascade they stand in outward places them, so a
probe stands still when a finer cascade's box moves with the eye. A spot in a wall thinner than its
cascade's cells, which read it as open, is placed by the finest cascade holding it, so the probes of
a corridor's walls go into the corridor rather than out of it. Placed by the finest cascade holding
each spot, as `gi.own_place off` places them, a probe by a face of a finer cascade's box stands
elsewhere each time that box moves, and the light it gives steps. A probe of the first cascade deep
in a passage a unit wide reads the sunlit court through its opening at 0.62 of a path-traced
reference, as the passage's test in `GlobalIlluminationTests.Passage.cs` measures it, the probes
above it, moved out of the passage's walls into it, giving it less of the court's light than its own
rays carried on bring, a fault still open.
Each cascade holds as many probes a side as `gi.side` says from the first on, 8 for the first two
and 12 for the rest unless set, the last count given holding for the cascades past it, each even
from 8 to 24. A cascade keeps its probes eight cells apart, so 12 a side reach two probes past its
field cascade's box on each side, and the probes' images are made at the most any cascade holds, a
cascade of fewer tracing and reading the middle of that grid alone. At 8 a side a surface past the
second cascade's probes takes the coarser cascades' alone, which stand further from it, and the far
doorway's face of Sponza's first view reads 28.7 times its path-traced reference's light through the
field, 5.4 with the cascades past the second at 12. At High at 800 by 450 on an RTX 4070 the
cascades' passes take 4.76, 6.78 and 11.51 ms in Sponza at 8 a side, at the default and at 12 for
every cascade, and 5.61, 7.90 and 13.80 in the Bistro, and the probes take 29.3 MB at 8 a side and
99.0 MB at the default or at 12, as `gi.state` says. The probes of the field's last cascade past its
box stand where no field holds the scene and see none of it, so the light past the probes takes
their place from the field's side in, as at 8 a side, and more than 8 a side there adds time and no
reach. `gi.shell_parts 4` traces the probes past each
cascade's inner eight a side a quarter a frame while the cascade lies where it lay, whole on a frame
it moves, 6.11 ms in Sponza and 7.03 in the Bistro at the default, and a probe carried with its rays
moving traces every frame. A device that draws on its CPU, as lavapipe does, holds 8 a side in every
cascade unless set, since it traces the probes on its processor, where with four threads the glow
lights' tests took 13 minutes 39 seconds at the default and take 6 minutes 58 seconds at 8.
A cascade that point has gone past the grid of keeps the cells it holds, moved on the GPU, and
builds the slab of cells the move brings in alone, as a clipmap does, so a walk splats a fraction of
what building each cascade again did. One the point went half its width past or more is built again
whole, as many cascades a frame as the budget says, the finest first, and where a mesh came or went
only the cells within its band are built again, from the meshes near them, so a block broken in a
world of large section meshes costs a few frames of the budget rather than the cascades around it. A
mesh drawn in the same place for eight frames is built in from its triangles, and one that moves is
held as boxes painted its color and giving its light, so a red figure reflects red light and a
sliding block of lava lights the wall it passes as one held still does.

A frame's builds splat 32,768 triangles at most unless `triangleBudget` says otherwise, a mesh
counting its triangles by the share of its bounds within the cells built, an eighth of them at
least, the meshes within a cascade nearest the eye first, a mesh at least. A build of more goes on
over the frames after, its cascade holding what it was last built with until the build ends and the
meshes not yet built in left out meanwhile, or held as boxes where they moved before they settled,
so hundreds of sections of a world streamed in at once, on a teleport or a first load, are built
over several frames rather than stalling one. On an RTX 4070 Laptop GPU, 500 sections of 1,024
triangles arriving at once took the field 41.8 ms in one frame with no budget, and 2.5 to 6.5 ms at
most a frame over 27 frames at the default. `games/Ore` splats 18,824 triangles a build, within the
default, so its builds go as before. A scene of fewer triangles builds as many cascades a frame as
`updateBudget` says. Where the frame waits for its target frame rate, as a program at 60 frames a
second does when its work takes less, the triangle budget is raised so the builds take half the
wait, up to sixteen times the budget given, and it falls back to it where the frame waits none, so
`scenes_sponza`'s field is built again after a jump between its views in 5 to 15 frames where in 20
to 25 at the budget given. `./e3d command field.state` says the budget in force. The frame profile
names the field's cost as `scene_field`, which a game reads with `./e3d command profile` to set the
budget for its own device.

A mesh that came and has not moved, as a scene's on its first load or a world's section streamed in,
stands in for nothing until it is built, since a box much larger than what it holds fills the space
around it, as the box of a building's outer walls filled the whole of Intel's Sponza and darkened
every room for the 330 frames its 3.75 million triangles took to build at the default budget, the
atrium's sunlit floor 29, 39 and 54 of 255 where 160, 143 and 123 once built. Left out, it reads
its own from the first frames, and the sky's light reaches the floor in shade through what is not
yet built meanwhile. `scenes_sponza` keeps the default budgets, which build its triangles over
frames, where a budget of four million had each cascade a walk along its atrium carried on splat up
to 4 million triangles in one frame, 0.14 to 0.17 s of the GPU on an RTX 4070.

`farCascade` adds a far cascade past the others, which `cascades` leaves out of its count, 64 cells
a side as each is, its cells as wide as reaching that many units ahead of the camera takes. It is
held to the camera's far plane, so `float.PositiveInfinity` reaches that plane, and the world's
probes stand in it as in the others. A ray that leaves the counted cascades meets the hills and
buildings it holds before the sky, so a valley past the near field is not lit as open ground, and
the occlusion, the contact shadows and the glow lights' marches read on through it. Its cells are
coarse, so it holds land and buildings and loses what is thinner than they are, and it is built
under the budgets as the others are. Its probes trace a quarter of them a frame, so the far land's
light is up to three frames behind, and all of them on a frame it moves. The screen's probes, where
`gi.screen on` puts them in, stand in the counted cascades alone, so a surface past them takes the
far cascade's probes as every other surface does. It takes 5.5 MB of the GPU's memory beside the 27
of four cascades, and its probes 2.6 MB at High, as `field.state` and `gi.state` say.

The cascades past the first, the far cascade aside, trace half their probes a frame while they lie
where they lay the frame before, those whose places' coordinates add up to the frame's parity, each
keeping its rays' light of the frame before until its turn, and a probe whose rays move in their
cycle traces every frame. They trace whole for the 16 frames after the lights or the field change,
since a half keeping the light of before a light went out handed it back through the light past the
first bounce, so a change of light arrives as fast as traced whole and reads the same frame by
frame. The coarser cascades' light changes slowest, and each traces as many rays as the first, so in
halves they cost about half: Ore's frame at High at 1280 by 720 on an RTX 4070 went from 8.53 to
7.90 ms standing, and its cascades traced in halves in 87 of 100 samples of a walk, the rest the
frames after a section was built. `gi.spread off` traces every probe each frame, and
`gi.state` says which cascades trace in halves.

Each cascade lies mostly ahead of the eye, its middle 0.35 of its width in front, so its side behind
the eye is between 1.6 and 9.6 of its cells back. What stands behind the camera farther than that is
held by the coarser cascades alone. `./e3d command field.show 0` draws the first cascade over the
window as the field holds the scene, and `field.state` says where each cascade lies.

Past the probes' reach a surface takes a sky over a ground in place of their light, the sky's light
from above on the part of the sphere above its horizon and the ground's under it, the ground taken
as the surface's own color lit by the sky and by the sun where the shadow map lets the sun reach the
ground before it. It fades in across the last cascade's outer eighth, so a floor or a wall seen
across the field's edge changes from one pixel to the next by under 1%. Under the split cascades it
fades in across the outer eighth of the box their store holds points in instead.

## The world's probes

The world's probes stand eight cells of their cascade apart, two units at a cell of a quarter in the
first, and trace from their cascade's spacing to four times it, the first from the probe itself.
Each quality traces a number of directions a probe in each cascade, more where the far light needs
them, as the table below gives. A ray that meets a surface brings back the light that surface sends
on. That is its color times the sun's light where the field lets it through and the lamps', each
that casts shadows only where the field lets it through too, with its emission and the indirect
light that reached it the frame before, so each frame adds a bounce and a room fills with light as
it would. A
ray that meets nothing brings back the light from all around, the environment map's, the ambient
lights' or a reflection probe's, so a room is lit by the sky through its windows and dark where no
light gets in. A probe deep inside a wall, which would see the light on the wall's far side, is left
out, and the surfaces near it read the probes around it, so a sealed room stays dark beside a lit
one.

A probe that stands still reads the sun at each of its rays' hits over the patch of the face its ray
stands for, the ray's share of the probe's ways taken as a cone and the cone's width at the hit as a
disk on the face, sixteen points of the sun's shadow map spread over it. A sunlit patch narrower
than the rays' spacing on the face then lights a ray by its share where a read at the hit alone
finds the sun or none, and the probe's light holds as the shadow map's texels move with the view. In
Sponza the second cascade's probe at 7, 7, -5 brings 0.88 of a path-traced reference's light where
its rays meet a surface, where read at the hit alone it brought 0.33 and no sun, and the light of
the first cascade's at 7.5, 7.5, -5.5 moves by up to 2.2% as the view turns 3 degrees a step with
the eye held, where it moved by up to 10.9%. A probe whose rays move within their texels reads the
sun at the hit, and `gi.footprint off` reads every probe's there.

A surface reads the eight probes around it, and one it does not see, behind a wall or under the
floor, keeps a twentieth of its weight, so a surface between two meshes that sees none of them is
not left dark. A probe below every surface, most of its downward face's rays meeting nothing, as one
in the open under a floor stands, lends a surface that does not see it nothing at all, since the
light it gathers there is the open's under the floor, which that surface takes none of. In Sponza at
the default the face of the far doorway beside the floor in view 1 reads 1.81 times a path-traced
reference's light through the field with the world's cascades alone, where kept at a twentieth those
probes lit it at 5.29 times, and with 8 probes a side in every cascade 6.88 times where 28.3. With
the screen probes it reads 5.80 times where 5.90. `gi.under off` keeps them at a twentieth.

## The screen's probes

With `gi.screen on`, a debugging setting that is off unless set, at `Medium` and `High` beside the
world's probes stands a probe for every few pixels of the window,
every 12 at `Medium` and 8 at `High` up to 1080 pixels high, on the surface the window shows there. Each traces the near
light through the window's depth first, as far as the first cascade's probes stand apart, and takes
the world's probes' light past that, so the light under a table, in a corner or where a wall meets
the floor is seen at the size the window draws it and not at the probes' spacing of two units. A
probe's sixteen rays leave from other places each frame, and the probe keeps up to sixteen frames
of its light where the surface is the same one, held within the spread of this frame's light around
each point, so a bright patch narrower than a ray's share of the sky, a torch's glow on a wall or
the sun through a small window, lights a share of every probe near it rather than one probe frame
after frame, which the blend between the probes drew as a round spot. The light holds still as the
camera moves and follows a light that changed at once. A render texture that draws models through a camera of its own, as each
half of a split screen, has screen probes of its own. With the camera sliding global illumination
adds nothing that can be read to the picture's change, after a walk or a turn the light has settled
by the fifth frame, and a block's side lit only by a red wall's indirect light comes within a tenth
of its new light in the frame a lamp is brought in. Two views of `games/Sumo` at 640 by 720, each a
render texture, took 1.14 ms of the GPU between them with screen probes every 16 pixels, as
`./e3d command profile` gives `targets`, where they took 0.62 reading the world's probes alone. A reflection probe's faces take
the indirect light from the world's probes alone.

The screen's probes are off at every quality unless `gi.screen on` or the box of the screen's probes
in the global illumination window puts them in, for the window and a render texture, so what they
cost and give can be read. They read the window's depth and keep the frames before, and no such
layer lights a pixel by default, so the world's probes alone light every pixel, every surface
reading the cascades' light, smoother and coarser, with nothing of the light under a table that is
smaller than the probes' spacing. Put in, they stand at `Medium` and `High`, and `Low` leaves them
out. A surface by a wall thinner than the field's cell reads the probes it sees through the field
there, so a lamp outside a room of thin walls lights none of the floor along their foot inside. In
the Cornell box of `shaders_bounce_rooms` at 800 by 450 on an RTX 4070 Laptop GPU, the screen's
probes take 0.92 ms of the GPU at `High` where no emissive surface is carried as a light. Put in at
`Low`, the small emissive surfaces carried as lights are marched to once a tile by probes standing
for them alone, which trace nothing else and blend with what each texel held the frame before, so a
pixel reads their light at the same cost however many there are. Without them each pixel marches to
every glow light in view itself, which every quality does by default. In a voxel game's closed room
of forty glowstones at night, all in view, at 1280 by 720, the scene pass took 2.2 ms with the
screen's probes and 1.2 with those standing for the glow lights alone, where each pixel marching to
every glow light itself, as by default, took 13.3. The setting `gi.gather pixels` brings the light
by one ray from each texel of a grid of the window's pixels in place of the screen's probes, at the
size `gi.gather_size` sets, `half` unless set, each ray traced through the field as far as
`gi.gather_reach` sets, as far as the field reaches unless set, made whole each frame with no light
kept from the frame before and blended with the texels around it within the frame, and the screen's
probes stand for the glow lights alone beside it. Each ray's way is drawn by the cosine of its angle
to the surface's normal, and `gi.gather_guide cascades` draws half the texels' ways in proportion to
the light the nearest probe of the cascades holds along them times that cosine in place, each ray
weighed by the chance of its way under the two draws mixed, so the light's mean stays what it is and
more rays go where the cascades hold light. With `gi.gather_rays on`, at High on a device that
traces rays, each ray meets the window's meshes through the device's ray tracing in place of the
window's depth and the field, and the face it meets takes the sun through a ray of its own, every
face stopping it as a solid one does.

A probe's ray that meets a surface takes the light of every glow light in its reach there, about
thirty at a hit in Ore's lit caves, of which the brightest four give nine tenths. A light giving
the hit under a 32nd of the largest of the lights before it is taken as one point at its box's
middle, by the faces' own formula with one distance for every face and each face's slant toward
the hit taken from the face, and the rest by their own forms, so the many faint lights cost one
point each where their faces were up to three, and what they give is kept: in a hall lit by a grid
of glowing blocks alone the picture moved by under a third of a level on the mean at `Low` and
`High`, a level where the faint lights are left out, and Ore's frame at `High` at 1280 by 720 went
from 7.86 to 7.36 ms on an RTX 4070, the first cascade's trace from 1.59 to 1.32 ms. `gi.points
off` takes every light by its own form, and `gi.state` says which.

Past 1080 pixels high the probes stand further apart as the window is higher, every 11 pixels at
`High` at 2560 by 1440 and every 16 at 3840 by 2160, so each stands for about the same share of the
picture on any screen and their cost holds near 1080p's. In the voxel game's room of forty
glowstones, offscreen on the same GPU, global illumination and the scene pass took this with the
screen's probes put in at `High`, with `Low`'s probes for the glow lights alone put in, and with
each pixel marching to the glow lights, as every quality does by default.

| Window | `High`, global illumination | `High`, scene pass | `Low`, global illumination | `Low`, scene pass | Marching, scene pass |
|---|---|---|---|---|---|
| 1280 by 720 | 8.3 ms | 2.6 ms | 2.5 ms | 1.3 ms | 13.8 ms |
| 1920 by 1080 | 13.1 ms | 4.9 ms | 2.9 ms | 2.7 ms | 29.2 ms |
| 2560 by 1440 | 12.4 ms | 7.6 ms | 3.4 ms | 4.8 ms | 49.5 ms |
| 3840 by 2160 | 13.3 ms | 16.2 ms | 4.5 ms | 10.5 ms | 107.7 ms |

Every 8 pixels whatever the window, global illumination took 17.8 ms there at 2560 by 1440 and 35.9
at 3840 by 2160, and the Cornell box's 4.5 and 7.2 ms where 3.1 and 3.7. The nine rooms of
`shaders_bounce_rooms` read as far from their path-traced references at 3840 by 2160 as at 1920 by
1080, within 0.002 of their light.

## Emissive surfaces

A small emissive surface, one whose box is no longer than twice the spacing of the first cascade's
probes, 4 units at the field's cell of a quarter, lights what is around it as a lamp would, with no
light made for it. Its light reaches each surface from the faces of its box, and what stands between
throws a soft shadow, so an emissive block lights the floor it lies on as a path-traced reference
does, within 5% from a block out to four, at every quality. Emissive blocks that touch, as a stack
of them, are one light. A mesh of many such surfaces, as a voxel game draws its blocks of a kind in
one mesh, is cut into them, its triangles joined where they share a corner, each lighting from the
faces of its box it shows, as a block sunk in the ground shows its top alone. The 64 such lights
that send the most about the eye, each one's light over its squared distance from the eye, light so,
each as far as it lights a surface by a 300th of its own light, 21 units for a block however bright,
and one smaller than the probes' spacing as far as it lights one by a 300th of what it gives half
that spacing from it, so a lamp's small bulb lights the room around it, and a mesh of more parts
than that lights the ground around none of the rest, which `gi.state` counts. Past the four
brightest at a point, the rest are gathered by their way from it, each group shadowed as its
brightest is, so a room lit by many small lamps takes the light of every one. A larger surface, as a
panel across a ceiling, is left to the probes' rays, which meet it often enough. A frame with none
of them pays nothing for them.

## Leaves and other surfaces that let light through

The scene's distance field holds every surface solid, so the probes' rays stop at a canopy and the
floor under it takes none of the sky's light, where a canopy's leaves, a hedge or a net let some of
it through. A material's `LightThrough` sets the share of global illumination's light that passes a
unit of the surface's depth, from 0, solid, the default, to 1, which lets all of it through:

<!-- compiled with:
var leaves = LoadModelFromMesh(GenMeshCube(1, 1, 1));
-->
```csharp
leaves.Materials[0].LightThrough = 0.5f;
```

A ray that meets such a surface crosses the cells it fills and keeps that share of its light for
each unit it runs through, the rest taking the surface's color as a solid's would, the cascades'
rays and the screen's probes' alike, and the first such surface a ray crosses stands for every one
it crosses, as a canopy's leaves take much the same light, so a ray is shaded twice at most. Each
surface is crossed once, by the cascade in whose interval the ray enters it, its ray following it
past the interval's end to where it leaves it, and a screen probe's ray crosses whole what it
enters within its reach and takes the light past it from where it leaves it. A ray at a slant
crosses more of the surface, so under a slab a unit thick letting half through a unit a floor takes
about a third of the sky's light a solid slab holds back, 0.36 of it at `Low` and 0.38 at `High`
two units under it where the slab's depth along each way gives 0.36, 0.42 and 0.39 five units under
it where 0.41, and under one letting all of it through 0.99. A mesh entity's `Material` takes
`LightThrough` as well. The sun's shadow, through the shadow map, falls as before. A frame in which
no surface drawn lets light through traces the probes' rays with a build of their shader that
leaves the crossing out, so it pays nothing for it. Where leaves fill much of the view, as a canopy
thirty units across over the eye at 800 by 450, crossing them takes global illumination from 0.88
ms to 1.29 at `Low` and from 1.91 to 2.96 at `High`, and in a
voxel world's grove at 1920 by 1080, its canopies thousands of leaf blocks' faces, from 1.4 to 2.5
at `Low` and from 3.3 to 5.3 at `High`, most of it the rays' march past the leaves, which `./e3d
command gi.through off` reads by stopping the rays at them.

## The qualities and what they cost

On the development machine's laptop GPU at 800 by 450 with the frame rate unlimited, the Cornell box
of `shaders_bounce_rooms` costs this on the GPU, read on 2026-11-03, as `./e3d command profile`
names it `global_illumination`, with `./e3d command gi.state` giving the rest. They were read with
the screen's probes put in, which every quality leaves out by default, and at `Low` the probes
standing for the room's four small emitters alone are in the time.

| Quality | Probe cascades | Directions each | Screen probes put in | Memory | GPU time |
|---|---|---|---|---|---|
| `Low` | 3 | 64, 64, 64 | none, those standing for the glow lights alone | 8.28 MB, 3.65 with no glow light | 0.91 ms |
| `Medium` | 3 | 64, 64, 256 | every 12 pixels | 10.46 MB | 1.90 ms |
| `High` | 3 | 64, 64, 256 | every 8 pixels | 10.83 MB | 1.98 ms |

A cascade of 64 directions, the first two at every quality and the third at `Low`, sends
four rays along each, one from the middle of each quarter of the direction's texel, and takes their
light together, so a lamp's bright spot under a ceiling stands for a quarter of the texel it falls in
rather than the whole of it, and every probe sends 256 rays. That costs 0.10 to 0.19 ms of global
illumination at `High` and 0.03 to 0.09 ms at `Low` and `Medium` at 800 by 450 on the development
machine's GPU.

Each quality keeps to a budget on the development machine's RTX 4070, read in Sponza's atrium and
the bounce rooms with `./e3d command profile` with the screen's probes put in, without the glow
lights global illumination takes under 2 ms at `Low`, 3 at `Medium` and 4 at `High` at 1920 by 1080,
Sponza's atrium 1.56, 2.85 and 3.83, and at 3840 by 2160 at most half again as much, the atrium
1.57, 2.94 and 4.04, since the screen's probes and the glow lights' texels stand near 1080p's count
past it. The glow lights add 0.3 to 0.4 ms at any size, whatever their count, Sponza's 23 of them
0.29 to 0.42.

`Low` suits a slow GPU or a scene whose light comes from near, `Medium` most games, and `High` a
scene whose light comes from far off, a cave lit from its mouth or a valley under a sunset. A
quality traces no more cascades than the field has, and the field adds 5.5 MB a cascade. Against
path-traced references of the nine views of `shaders_bounce_rooms` each view's light differs from
its reference's by between 0.02 of it and 0.29, summed pixel by pixel, every quality alike within a
few hundredths, so the qualities differ in how far and how finely the light is seen more than in how
right it is. Each emissive surface carried as a light costs a little more. In a dark room at 1280 by
720 at `High`, one emissive block costs 0.35 ms, sixteen 1.08 and sixty-four 2.77.

At `High` the GPU's own rays trace the window's meshes from their corners, three to a triangle, held
on the GPU at 24 bytes each. The buffer holding them is made again at twice its room as often as a
mesh that comes does not fit, so it holds up to twice the corners its meshes have, and the buffer it
leaves is held beside it for the few frames that still read it, its corners copied by the frame's
own commands, so the frame does not wait for the GPU. A world whose land streams in reserves the
corners it will hold while it loads with `ReserveRayCorners`, rounded up the same way, so 20 million
reserve room for 33.5 million, 768 MiB, and no frame of its play makes the buffer again. A mesh the
rays have not met for 60 frames gives its corners back for the next that fits in them.

## Reflections and the sky

Where global illumination is on, a glossy surface, one with a roughness under 0.5, traces its
reflection too. The ray is traced through the field, and the surface it meets there reflects its
color times the light reaching it, so a mirror shows what stands behind the camera. With
`gi.screen_reflection on`, off unless set since it reads the window's depth and the frame before,
the ray is stepped through the window's depth first, and a surface it meets there reflects the light
the frame before showed on it, a ray that leaves the picture traced on through the field. At `High`,
on a GPU that traces rays itself, a reflection the field misses, past its cascades or too thin for
its cells, is traced against the meshes' own triangles, which `./e3d command gi.rays off` turns off
and `gi.rays on` back on. The traced reflection fades as a surface grows rough, from a roughness of
0.25 to 0.5, into the light the probes around the surface hold along its mirror way, which spreads
wider as the roughness grows, so stone and wood reflect the room around them, and a reflection
probe's box keeps its capture. A surface lying in a plane the program sets mirrors the scene drawn
from the camera mirrored in it instead, as [A mirror
plane](materials-light-and-shadows.md#a-mirror-plane) says. Under a roughness of 0.5 the environment
map's reflection takes what the trace and the probes leave, weighed by the share of the sky the
probes around a surface see along its mirror direction, so a glossy floor in a cave sealed from the
sky reflects none of it. In `shaders_reflections` at `Medium` the scene's pass takes 0.30 ms of the
GPU with its floor polished and 0.23 ms with it rough, as `./e3d command profile` names it
`hdr_scene`, and at `High` the GPU's rays see its 8 copies of 6 meshes in 1.23 MB, built again each
frame in some 0.02 ms.

## Where it falls short

- **Behind the eye.** A cascade's side behind the eye is a few of its cells back, so a reflection's
  hit or a probe's ray that leaves the field through that side takes the sky's light unhidden, and a
  cave reaching past it lets a little in, 1.7 levels of 255 of the engine's light in a cave of 30 by
  30 blocks under a hill at `High`.
- **A space wider than the field.** A probe's ray of the last cascade goes on until it meets a
  surface or leaves the field, and one that leaves takes the sky, so a cave lets the sky in only
  where it reaches past the field, 128 units across at the default cell, or past its side behind
  the eye (above).
- **Moving meshes.** A mesh that moves reflects and gives light as the boxes the field holds it
  as.
- **Thin things.** A closed mesh thinner than a cell is held about its middle, so a thin wall stops
  light, but a gap thinner than a cell is closed to it. A double-sided face is held by its plane in
  the cells it is nearest, so two of them two cells apart, as a field of crops, leave the gap
  between them open.
- **The screen's probes at a far doorway.** In Sponza's view 1 with the screen's probes put in, the
  face of the far doorway beside the floor reads 5.80 times its path-traced reference's light, where
  1.81 with the world's cascades alone as by default, for two causes. A screen probe's ray that
  meets a surface far off takes the normal of the field's coarse cell there, which at a corner
  points through the wall, and given the true normal at each hit the face reads 1.70 times. A pixel
  takes the light of a screen probe that stands far from it along its own plane, so the gray floor
  at the doorway's foot reads 5.03 times, where the world's cascades alone give it 1.26.

The terms of the method that stand unmended, each with its cause, the room and the figure that
show it and the forms read against it, are under Where the method stops in
[RENDERING.md](../.github/RENDERING.md).

## Reading it

`DrawBounceWindow()`, called between `BeginDrawing` and `EndDrawing` as any ImGui window is, shows
what global illumination holds while a scene's light is worked on, as `shaders_bounce_rooms` does
on Tab:

<!-- compiled with:
var showBounce = true;
-->
```csharp
BeginDrawing();
// ...
if (showBounce) DrawBounceWindow();
EndDrawing();
```

It gives what `gi.state` gives and draws the view chosen from its list over the window, and its
boxes leave parts of global illumination out. The same is in a running program through `./e3d`, as
[The command line](command-line.md) says, and in the settings panel's `gi` page.

| Command or setting | What it does |
|---|---|
| `gi.state` | The quality, the cascades of probes and their rays, the screen's probes, the reflections and the GPU memory each takes, how many small emitters are carried as lights, and at `High` where the device traces rays how many probes of each cascade carry their rays past their interval with the rays moving |
| `gi.show <view>`, `gi.show_cascade <cascade>` | Settings that draw over the window the screen's probes as tiles, their light, filtered or the share of it the frames before gave, or the cascade's rays' light, its merge or its probes as cubes |
| `gi.difference <png>` | Draws the frame over the window against a reference |
| `gi.passes <on\|off>` | The setting that times global illumination's passes apart in the profile, the ray scene, each cascade's trace, the merges, the gather, the screen's probes, their filter and the glow lights, as `gpu.gi_` lines, the rest staying `gpu.global_illumination` |
| `gi.history`, `gi.filter`, `gi.merge`, `gi.again`, `gi.follow`, `gi.glow`, `gi.through`, `gi.albedo`, `gi.specular`, `gi.normals`, `gi.spread`, `gi.points`, `gi.footprint`, `gi.under`, `gi.own_place` `<on\|off>` | Settings that leave out the screen's probes' light of the frame before, their filter, the merge, the light past the first bounce, the indirect light following a light out, the emissive surfaces carried as lights, the crossing of what lets light through, the surfaces' colors, their reflection of the indirect light, their normal maps, the coarser cascades' trace in halves, the faint glow lights taken as one point, the sun at a still probe's hit read over the patch of the face its ray stands for, the probes below every surface left out where a surface does not see them or each cascade's probes placed by the field from the cascade they stand in outward |
| `gi.gather <probes\|pixels>`, `gi.gather_size <full\|half\|quarter\|eighth>`, `gi.gather_reach <units>`, `gi.gather_guide <off\|cascades>`, `gi.gather_rays <on\|off>` | Settings that bring the cascades' light to the picture by the screen's probes or by one ray from each texel of a grid of the window's pixels at the size set, traced through the field as far as the reach set, `0` for as far as the field reaches, its ways drawn by the cosine or half of them toward the light the cascades hold, its rays meeting the meshes through the device's ray tracing where set, made whole each frame and blended within it, the screen's probes then standing for the glow lights alone |
| `gi.cascade <cascade>`, `gi.meshes <on\|off>`, `gi.own_field <on\|off>`, `gi.toward <on\|off>`, `gi.surface <on\|off>`, `gi.layout <dense\|split>`, `gi.split_agree <on\|off>`, `gi.screen <on\|off>`, `gi.screen_cascades <on\|off>`, `gi.screen_reflection <on\|off>` | Settings, off unless set but for the cascade and the layout, that keep one cascade's light alone, `-1` for all, trace the probes' rays through the GPU's own rays at `High` and march each cascade's probes' rays through the field from the cascade they stand in outward, have a pixel read its probes' faces moved toward the surfaces their rays met, have it take the probes' light at its point as the RadianceCascades module gathers a surface point, lay those probes out on grids about the eye rather than as the module's split cascades kept near the points the eye sees, have each of their ways start again from the frame once its frames disagree with its light, put the screen's probes in, have them stand in cascades of their own traced by the GPU's own rays to the scene's end, or step a glossy surface's reflection through the window's depth before the field |
| `gi.side <counts>`, `gi.shell_parts <turns>` | Settings that set how many probes a side each cascade holds from the first on, as `8,8,12`, the last count holding for the cascades past it, and the turns the probes past each cascade's inner eight a side trace in, `0` for every frame |
| `gi.probe <x> <y> <z> [samples] [bounces] [cascade]` | The light arriving at the probe nearest a point against a path-traced reference of it, each face by where its ways were met, and the ways that carry most of the face furthest from it, each with how far its rays went against what and how far the reference's path through the texel's middle first met, and whether the probe was carried past its interval with its rays moving |
| `field.march <x> <y> <z> [dx] [dy] [dz] [sun]` | Marches the scene's distance field from a point along a way, or toward the sun, as the passes march it, and says where it met a surface, in which cascade and cell, and each step, with `sun` marching on from that surface toward the sun as a probe's hit does |
| `gi.screenprobe <x> <y> [samples] [bounces]` | Each of the sixteen rays of the screen's probe under a pixel, where it was met and its light, against a path-traced reference along the same way |
| `gi.rays <on\|off>` | The setting of whether `High` traces what the field misses through the GPU's own rays |
| `gi.reference <png> <samples> [bounces] [specular\|gloss]` | Path traces the window's picture through the GPU's rays, as the reference global illumination is measured by, `-1` bounces for as many as a path takes, `specular` for the first face's reflection of the indirect light and `gloss` for every face's |
| `gi.compare <png>` | The window's light against that reference, region by region, with a picture of the difference |
| `gi.split_cause <path>` | Under `gi.layout split`, what each pixel's gather is read by, into two PFMs beside the path, its probes' weights by the share they let through toward its point and by their trilinear weights alone with the share of the first lent from behind its plane, and the frames since its youngest probe was taken, with how many of the pixels seen gather nothing, take the trilinear weights alone, hold a probe younger than 16 frames or are lent half or more from behind their plane |

A scene is read against its reference by drawing it, tracing `gi.reference` once with a thousand
samples a pixel, and reading `gi.compare` for how far each region's light lies from it, or
`gi.difference` for where, red where the frame is brighter and blue where it is darker. The
reference needs a GPU that traces rays.

## See also

- Examples: [`shaders_cornell_box`](../3DEngine.Examples/Shaders/ShadersCornellBox.cs),
  [`shaders_bounce_rooms`](../3DEngine.Examples/Shaders/ShadersBounceRooms.cs),
  [`shaders_reflections`](../3DEngine.Examples/Shaders/ShadersReflections.cs),
  [`shaders_scene_field`](../3DEngine.Examples/Shaders/ShadersSceneField.cs)
- [`games/Wick`](../games/Wick/Program.cs), a game lit by a lamp the player carries through dark
  rooms, its light reaching round corners and through doorways only as indirect light
- [`games/Ore`](../games/Ore/Program.cs), a voxel landscape whose mesh's vertex colors global
  illumination reads, walked in the first person, its emissive ore the only light at night
- The cheatsheet's [Global illumination](../CHEATSHEET.md#global-illumination)
- Previous: [Materials, light and shadows](materials-light-and-shadows.md)
- Next: [Shaders and compute](shaders-and-compute.md)
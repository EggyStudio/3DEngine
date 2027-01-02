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

Each frame, probes near the surfaces the eye sees trace rays and gather the light the rays meet,
which the model pass then reads at every pixel as the light arriving from all around. A probe must
see the near light finely, a lamp a block away, and the far light coarsely, a lit hillside a hundred
units off, and rays enough to see a small bright thing far away would cost more than a frame has.
Radiance cascades split the work by distance. The first cascade's probes stand close together and
trace a short way, and each cascade after stands its probes twice as far apart and traces on from
where the one before stopped, so the far light, which changes slowly from point to point, is
gathered by few probes, and the near light, which changes fast, by many. A cascade's light is merged
into the one before's, so a probe of the first sees the whole distance at the cost of its own short
rays.

The engine chose them because nothing has to be baked or placed by hand. The probes follow what the
eye sees, a scene that changes is traced again in the frames after, and the cost of a frame grows
with the cascades and not with the lights or the meshes.

The probes are the RadianceCascades module's split cascades, kept near the points the eye sees in
the window's depth, in the depth of each render texture drawn through a camera of its own and in the
depth of each face a reflection probe captures. Each point the eye sees sends a ray a frame, four
while its finest probe is under 16 frames old, until the points of a probe have sent it 32 in the
frame, 128 while it is that young and 256 along ways whose light a change let go, so the rays follow
the probes in view and not the window's size, and each pixel gathers the probes about its point. A
view smaller than 1280 by 720 has few points for each probe, so each of its points sends more, up to
four times as many at 640 by 360 and under, held to the same bounds.
Each way of a probe keeps the mean of its last 256 rays. Past a cut to another view the light comes
up a few percent dark and fills in over about a second. The cascades' store holds the points within
63.5 units of the window's eye along each axis, or of the first render texture's where the window
draws no meshes through a camera, 254 of its finest cascade's spacing, and past that box a pixel
takes the light from beyond the probes alone, which fades in across the box's outer eighth. A pixel
whose gather took none, as where its texel of the depth shows the sky past an edge, takes the light
of the nearest of the eight texels around it whose gather took any, and the light from beyond the
probes where none did. The engine gives the split cascades the boxes of the world each frame
changed, a box for each mesh that came or went in a build of the scene's distance field, grown by
the field's cell, those that overlap as one and the nearest joined past 16,
the reach of a lamp or a glow light that changed about its place before and after, and the field's
whole extent where the sun, the sky, the gain or a setting that a hit reads did. A light is held
against what it was when last told and told again once it lies a hundredth of itself from it, so a
slow change is told as a quick one is. A lamp or a glow light is held against the range its light
has had of late, so one that flickers is told by its first swings and again as it stands, the probes
taking its mean in between, and one that comes on, goes out or moves is told at once. The field does
not follow how bright a glow light is. It holds an emissive surface too large to be one at the
middle of the range its light has had of late, told as a lamp's is, so a flicker builds the cells
about it at its first swings and again as it stands, and one that comes on or goes out builds them
at once. Each way whose rays may cross a box lets its light go and takes the
frame's rays. What those rays meet takes its bounce from the store's own probes, each way the mean
of its last rays, which takes frames to follow a change, so a room seen open and then closed keeps
0.096 of its open light in the frame it closes at `High` and under 0.0001 of it 16 frames after. A
render texture's points ask for the store's probes and send their rays in the window's frame after
the texture is drawn, and its pixels gather the store as that frame left it over the texture's own
depth, so a scene drawn into a render texture alone is lit as the window is. A reflection probe
draws each face's depth and normals in the frame before it draws the face, so a capture takes seven
frames. A mirror plane's view takes the light from beyond the probes alone, the store gathering no
view of its own for it.

The fog's air takes the light from all around from the finest probes about each of its cells, the
mean of their light up and down, each probe weighed by the share its own rays let through toward the
cell, and the ambient lights' past the store's box. A coarser probe's light starts past its
interval, from past a wall near it, so the fog reads none of them, and a sealed room's fog scatters
none of the light outside it. The finest probes stand only near the points the views see and the
points their rays meet, so air away from any surface takes none of the light from all around and
scatters the sun's alone, as the air between the eye and a room it looks into from outside, or the
open sky over a plain. Read so, the fog takes 0.43 ms of a desktop GPU at 1920 by 1080 in a lit
room. Until the scene's distance field is whole the store waits, and every view takes the light from
beyond the probes alone, and the fog the ambient lights'. On a device whose driver ends the process
in the split's kernels, as lavapipe's before Mesa 26.3 does, the engine makes no split stage, and
its frames take the light from all around alone, as `gi.state` says.

## The scene's distance field

The split's rays are traced through a distance field of the scene, how far each point is from the
nearest surface of the meshes that cast shadows, which the GPU keeps from frame to frame. Global
illumination shares it with the occlusion, the sun's contact shadows and the particles that collide,
as [The scene as a distance field](materials-light-and-shadows.md#the-scene-as-a-distance-field) in
the materials guide says.

`SetSceneField(cascades, cellSize, updateBudget, triangleBudget, farCascade)` sets its shape. The
field is cascades of 64 cells a side, each twice as coarse and as wide as the one before, so four
cascades of a quarter reach 16 units across in the first and 128 in the last. The cell is the finest
detail global illumination sees, and it sets how far a small emissive surface lights, to where its
light falls to a 300th of what it gives four cells from it, 8.7 units at a cell of an eighth and 17
at a quarter, so a game's cell sets how far its torches light. A wall thinner than a cell is held
about its middle so it still stops light, but for a little of a small lamp's where it stands turned
from the grid, as [Where it falls short](#where-it-falls-short) says, and an emissive strip thinner
than a cell lends its light to the cells near it. A small emitter set among other meshes sends from
the faces of its box that
look into the open alone, the faces the meshes around it cover read closed from the field, so a game
hands a lamp set into a wall as a whole block and it lights the room from its face that shows. The
cascades lie around the camera, so a turn builds none of them, or around the point
`SetSceneFieldCenter(point)` gives. A bounded level gives its middle once, so a cascade as wide as
the level holds all of it from every view. A point a fixed way from the camera holds what one view
looks at and leaves the view of a camera turned away to the coarse cascades, which take the sky's
light indoors, so a free camera holds the field ahead instead, as below. A game seen from above
gives its player's place each frame, as `games/Wick` does, so the finest cascades hold the rooms
about the player rather than the air under the camera. A free camera in an open world gives nothing,
and a building wider than its third cascade has its far rooms held by the fourth's coarser cells, or
`SetSceneFieldAhead(0.5f)` holds the field ahead of the camera along its view by half its finest
cascade's width, so that cascade lies before the eye rather than half of it behind, as the voxel
game's does. `scenes_sponza` and `scenes_bistro` hold it three quarters of that width ahead, so the
finer cascades hold what each view looks at as the camera turns, a turn building cascades as a walk
does. A cascade that point has gone past the grid of keeps the cells it holds, moved on the GPU, and
builds the slab of cells the move brings in alone, as a clipmap does, so a walk splats a fraction of
what building each cascade again did. One the point went its whole width past or more is built again
whole, as many cascades a frame as the budget says, the finest first, and where a mesh came or went
only the cells within its band are built again, from the meshes near them, so a block broken in a
world of large section meshes costs a few frames of the budget rather than the cascades around it. A
mesh drawn in the same place for eight frames is built in from its triangles, and one that moves is
held as boxes painted its color and giving its light, so a red figure reflects red light and a
sliding block of lava lights the wall it passes as one held still does.

A pixel takes a lamp less far where the picture cannot show it, to where the lamp's light on a white
surface, times the exposure, falls to a 1,024th of white, and takes none of one whose light falls
under that within its own box. So lamps that burn by day cost little, and each comes back as the sun
goes down or the exposure rises in a dark room. An exposure that follows the scene is read a few
frames late, and twice as much is allowed for. The light that bounces takes every lamp at its whole
reach.

A frame's builds splat 32,768 triangles at most unless `triangleBudget` says otherwise, a mesh
counting its triangles by the share of its bounds within the cells built, an eighth of them at
least, the meshes within a cascade nearest the eye first, a mesh at least. A build of more goes on
over the frames after, its cascade holding what it was last built with until the build ends and the
meshes not yet built in left out meanwhile, or held as boxes where they moved before they settled,
so hundreds of sections of a world streamed in at once, on a teleport or a first load, are built
over several frames rather than stalling one. On the development GPU, 500 sections of 1,024
triangles arriving at once took the field 41.8 ms in one frame with no budget, and 2.5 to 6.5 ms at
most a frame over 27 frames at the default. `games/Ore` splats 18,824 triangles a build, within the
default, so its builds go as before. A scene of fewer triangles builds as many cascades a frame as
`updateBudget` says. Where the frame waits for its target frame rate, as a program at 60 frames a
second does when its work takes less, the triangle budget is raised so the builds take half the
wait, up to four times the budget given, and it falls back to it where the frame waits none. `./e3d
command field.state` says the budget in force. The frame profile names the field's cost as
`scene_field`, which a game reads with `./e3d command profile` to set the budget for its own device.

A mesh that came and has not moved, as a scene's on its first load or a world's section streamed in,
stands in for nothing until it is built, since a box much larger than what it holds fills the space
around it, as the box of a building's outer walls filled the whole of Intel's Sponza and darkened
every room for the 330 frames its 3.75 million triangles took to build at the default budget, the
atrium's sunlit floor 29, 39 and 54 of 255 where 160, 143 and 123 once built. Left out, it reads
its own from the first frames, and the sky's light reaches the floor in shade through what is not
yet built meanwhile. `scenes_sponza` keeps the default budgets, which build its triangles over
frames, where a budget of four million had each cascade a walk along its atrium carried on splat up
to 4 million triangles in one frame, 0.14 to 0.17 s of the development GPU.

`farCascade` adds a far cascade past the others, which `cascades` leaves out of its count, 64 cells
a side as each is, its cells as wide as reaching that many units ahead of the camera takes. It is
held to the camera's far plane, so `float.PositiveInfinity` reaches that plane. A ray that leaves
the counted cascades meets the hills and buildings it holds before the sky, so a valley past the
near field is not lit as open ground, and the occlusion, the contact shadows and the glow lights'
marches read on through it. Its cells are coarse, so it holds land and buildings and loses what is
thinner than they are, and it is built under the budgets as the others are. It takes 5.5 MB of the
GPU's memory beside the 27 of four cascades, as `field.state` says.

The eye stands 28 to 36 cells from each side of a cascade that lies around it, and what stands
farther off is held by the coarser cascades alone. Where a program holds the field ahead of the
camera, the sides behind the eye lie nearer by as much. `./e3d command field.show 0` draws the first
cascade over the
window as the field holds the scene, and `field.state` says where each cascade lies.

Past the probes' reach a surface takes a sky over a ground in place of their light, the sky's light
from above on the part of the sphere above its horizon and the ground's under it, the ground taken
as the surface's own color lit by the sky and by the sun where the shadow map lets the sun reach the
ground before it. It fades in across the outer eighth of the box the split cascades' store holds
points in.

## The split cascades' probes

The split cascades' probes stand where the points the eye sees ask for them, the finest a quarter of
a unit apart whatever the field's cell, each of the six cascades twice the spacing of the one
before, in a store of 16,384 slots that holds 1,079 MB of the GPU's memory at every quality and
window size, as `gi.state` says. A ray that meets a surface brings back the light that surface sends
on. That is the sun's light where the field lets it through, or at `High` where the meshes' own
triangles do, and the lamps', each that casts shadows only where the field lets it through too, with
the glow lights' where the field or at `High` the meshes let them through, its emission and the
light the store's probes give it, times its color, so each frame adds a bounce and a room fills with
light as it would. A ray that meets nothing brings back the window's sky, the environment map's
light or the ambient light's color, so a room is lit by the sky through its windows and dark where
no light gets in. The point at each texel of the view's depth, two pixels wide, gathers the probes
about it by the normal the model pass shades it with, each weighed by the share its own rays let
through toward the point, as `gi.split_cause` reads it. Where the store has no slot left for the
finest probes a point asks for, those nearest the eye are served first, and a point left without one
takes the light of the wider cascades' probes it sees. A pixel takes the light of the point nearest
it that lies on its own surface.

A render texture that draws models through a camera of its own, as each half of a split screen, has
its pixels gathered over its own depth, as a reflection probe's faces have.

The glow lights light each pixel straight, the four brightest in its reach, each by its own form at
the pixel weighed by how much of it the points of the depth about the pixel see. At `High` on a GPU
that traces rays a point finds that by rays to places on the faces the light shows it, four to a
light seen small and eight to one within eight of its half diagonals, which turn over each two by
two points, so the four points a pixel reads hold four times as many. Elsewhere it marches the field
to the halves of each of the box's faces. The mean of the points a pixel reads softens a shadow's
edge by up to two pixels. A pixel with none of those points on its own surface, as at an edge or on
a thin rod, marches the field once to each light it keeps, and so does every pixel of a surface the
depth does not hold whole, one that casts no shadow or is seen through.

With `gi.march off`, where the split's rays meet the window's meshes, at `High` on a GPU that traces
rays, a ray that meets an emitter carried as a glow light takes that emitter's own light, as it
takes any surface's, and the probes carry it to the surfaces about it, so the glow lights light no
pixel straight and a hit takes none of them by their faces. In Bistro at 1920 by 1080 on the
development GPU that takes global illumination's passes from 362 ms to 228. A probe meets an emitter
no wider than twice the finest probes' spacing along few of its rays, so the surfaces about such an
emitter read apart from their reference and flicker as the rays move frame to frame, and `gi.march`
stays on until the module samples so small an emitter by more rays at a hit. Where the rays march
the field they meet a small emitter through cells that hold its faces and its glow more coarsely
than its meshes, and take less of its light than the glow lights give, so there the glow lights
light each pixel straight either way.

Where a hit takes the glow lights by their faces, a split ray that meets a surface takes the light
of every glow light in its reach there, about thirty at a hit in Ore's lit caves, of which the
brightest four give nine tenths. A light giving the hit under a 32nd of the largest of the lights
before it is taken as one point at its box's middle, by the faces' own formula with one distance for
every face and each face's slant toward the hit taken from the face, and the rest by their own
forms, so the many faint lights cost one point each where their faces were up to three.
`gi.points off` takes every light by its own form, and `gi.state` says which.

At `High` on a GPU that traces rays, a hit sees each glow light by one ray toward the middle of the
light's box, or of the face of it the hit faces most squarely, whole where the ray meets none of the
window's meshes and not at all where it meets one. The ray ends a cell short of the box, where the
field's march ends, since the light's own faces lie on the box and the fixture that holds a light,
as a lamp's holder and cap about its bulb, stands within the last cell before it, where a ray toward
the light's middle meets it from much of the room. Elsewhere the hit marches the field toward the
light and weighs it by how much of a cone as wide as the light passes, so a light half hidden past
an edge gives the hit part of its light there, where the ray gives it all or none.

Where no glow light lights a pixel, in a frame that has none or with `gi.march off`, the split's
two traces are the kernels built without the glow lights' form, whose code gives a hit none of their
light there. At Sponza, which has none, at 1920 by 1080 at `High`, that takes 10.9 to 11.8 ms off
the trace, read back to back with the kernels built with it.

## Emissive surfaces

A small emissive surface, one whose box is no longer than 16 cells of the field's first cascade, 4
units at a cell of a quarter, lights what is around it as a lamp would, with no light made for it.
Its light reaches each surface from the faces of its box, and what stands between throws a soft
shadow, so an emissive block lights the floor it lies on as a path-traced reference does, within 5%
from a block out to four, at every quality. Emissive blocks that touch, as a stack of them, are one
light. A mesh of many such surfaces, as a voxel game draws its blocks of a kind in one mesh, is cut
into them, its triangles joined where they share a corner, each lighting from the faces of its box
it shows, as a block sunk in the ground shows its top alone. The 64 such lights that send the most
about the eye, each one's light over its squared distance from the eye, light so, each as far as it
lights a surface by a 300th of its own light, 21 units for a block however bright, and a small one
as far as it lights one by a 300th of what it gives four cells from it, so a lamp's small bulb
lights the room around it, and a mesh of more parts than that lights the ground around none of the
rest, which `gi.state` counts. Past the four brightest at a point, the rest are gathered by their
way from it, each group shadowed as its brightest is, so a room lit by many small lamps takes the
light of every one. A larger surface, as a panel across a ceiling, is left to the split's rays,
which meet it often enough. A frame with none of them pays nothing for them.

## Leaves and other surfaces that let light through

The scene's distance field holds every surface solid, so the split's rays stop at a canopy and the
floor under it takes none of the sky's light, where a canopy's leaves, a hedge or a net let some of
it through. A material's `LightThrough` sets the share of light that passes a unit of the surface's
depth, from 0, solid, the default, to 1, which lets all of it through:

<!-- compiled with:
var leaves = LoadModelFromMesh(GenMeshCube(1, 1, 1));
-->
```csharp
leaves.Materials[0].LightThrough = 0.5f;
```

The path-traced reference `gi.reference` traces crosses such a surface, keeping that share of a
path's light for each unit it runs through, and a mesh entity's `Material` takes `LightThrough` as
well. The split's rays end at such a surface as at a solid one and carry none of the light past it,
so a floor under leaves letting half their light through takes what it takes under solid ones. The
sun's shadow, through the shadow map, falls as before.

## The qualities and what they cost

The qualities differ in what the split's rays are traced through. `Low` and `Medium` march them
through the scene's distance field, and `High`, on a GPU that traces rays itself, traces them
against the meshes' own triangles and marches none through the field, which
`./e3d command gi.rays off` turns off and `gi.rays on` back on.

### Intel's Sponza at 1920 by 1080 at `High` with `gi.rays on`

On the development GPU, with the module at `52db539`, no validation layer, `gi.passes on` and the
lamps lit by `./e3d command sponza.lamps on`, each pass takes the GPU time below in milliseconds at
Sponza's first view, the door's and the gallery's, the mean of two runs with the GPU held by no
other job, each run the median of 120 frames, and after it half the two runs' difference where that
is 0.05 ms or more. The lamps are lit before the scene's first frame is read, and the eye comes to
the door and to the gallery from the first view, 300 frames before the reading. The split's passes,
`gi_split_glow` among them, take 16.8 to 23.6 ms of a frame of 21.4 to 35.7 ms, their trace 1.7 to
4.0 ms of that, and the engine's own passes 4.7 to 12.8 ms, most of them the model pass, the GPU's
passes summing to the frame within 0.2 ms at each view. With `gi.split_rest on` and the eye still
the frame takes 30.1, 17.4 and 29.5 ms 300 frames after the view was set.

A cut of the eye leaves probes behind in the store, which are merged for as long as they hold light.
At the door 12,000 of the 15,360 finest probes are left from the first view, and they take about 5
ms of the frame, all of it in the merge and the facings.

The last column sets the rows beside the six stages of Table 2 of "Split Radiance Cascades:
Real-Time Global Illumination via Sparse Radiance Probes" (arXiv 2607.20384v2), a single frame of
its split cascades in its Sponza on an RTX 3080 Laptop GPU, 8.6 ms in all. Its figures leave out the
G-buffer and the shadow rays, cast every frame's full rays and hold the light in 32-bit floats, and
the table gives no resolution. Its table's frames light one bounce, so the seeds stand beside none
of its stages.

| Pass | What it runs | First view | Door | Gallery | Table 2's stage, ms |
|---|---|---|---|---|---|
| `gi_split_trace` | The rays from the seen points to the finest probes in view, shared out by probe, traced against the meshes' triangles by the GPU, or marched through the field without its rays, each hit lit by the sun, the lamps, the glow lights and the probes about it | 3.96 | 1.74 | 2.75 | Generate rays 0.4, Trace rays 1.3 |
| `gi_split_gather` | Each seen point's light gathered from the finest probes' tables of 130 normals, with the sky's share along its mirror way | 1.04 | 0.80 | 0.88 | Shade pixels 2.5 |
| `gi_split_glow` | The share of its four brightest glow lights' light that reaches each seen point, read by the GPU's rays, or by marching the field without them | 3.64 | 1.40 | 2.73 |  |
| `gi_split_merge` | Each cascade's light merged into the one below, the coarsest first | 6.62 | 6.15 | 8.30 | Merge 1.0 |
| `gi_split_facings` | Each finest probe's light facing 72 normals for the hits and 130 for the gather, kept from its merged light | 3.10 | 3.12 | 3.08 |  |
| `gi_split_seeds` | The rays of the finest probes the hits seeded, their hits lit as the pixels' are | 1.45 | 0.86 | 2.84 |  |
| `gi_split_light` | Each way's light kept from the sums the trace adds its rays' light to | 2.05 | 1.99 | 2.41 | Deposit 2.2, its adds made in the trace |
| `gi_split_clear`, `gi_split_keep`, `gi_split_ask`, `gi_split_ask_cascades` | The store's probes moved where its origin steps, its table emptied, its probes kept, each seen point's ask for its finest probe, and each cascade's probes asked for from the one below | 0.62 | 0.70 | 0.55 | Initialize probes 1.2 |
| `gi_split_seed_asks` | The seeds the hits asked for, counted and taken | 0.22 | 0.05 | 0.07 |  |
| `hdr_scene` | The window's meshes drawn into the HDR target, each pixel lit with the light of the point nearest it on its own surface and with its four brightest glow lights by the share the points about it take, marching once to each where none of them lies on its surface | 9.93 ± 0.09 | 2.64 | 9.09 ± 0.07 |  |
| `shadows` | The lights' shadow maps | 1.55 | 1.31 | 1.59 |  |
| `window_depth` | The window's own depth, for its ambient occlusion and the sun's contact shadows | 0.69 | 0.10 | 0.71 |  |
| `ambient_occlusion` | The window's ambient occlusion | 0.36 | 0.35 | 0.38 |  |
| `bloom`, `main_pass` | The bloom's spread and the window's pass that tonemaps the HDR target | 0.26 | 0.26 | 0.26 |  |
| `scene_field`, `gi_glow_faces` | The field's builds and the glow lights' faces | 0.01 | 0.01 | 0.01 |  |
| The split's passes |  | 22.7 | 16.8 | 23.6 | 8.6 in all |
| The engine's own passes |  | 12.8 ± 0.1 | 4.7 | 12.0 |  |
| The frame |  | 35.5 ± 0.1 | 21.4 | 35.7 |  |

Each emissive surface carried as a light costs a little more, its light taken at each split ray's
hit in its reach and at each pixel's.

At `High` the GPU's own rays trace the window's meshes from their corners, three to a triangle, held
on the GPU at 24 bytes each. The buffer holding them is made again at twice its room as often as a
mesh that comes does not fit, so it holds up to twice the corners its meshes have, and the buffer it
leaves is held beside it for the few frames that still read it, its corners copied by the frame's
own commands, so the frame does not wait for the GPU. A world whose land streams in reserves the
corners it will hold while it loads with `ReserveRayCorners`, rounded up the same way, so 20 million
reserve room for 33.5 million, 768 MiB, and no frame of its play makes the buffer again. A mesh the
rays have not met for 60 frames gives its corners back for the next that fits in them.

### Intel's Sponza at four window sizes

All the global illumination of a frame is the split's passes and, where the lamps are lit, the glow
lights, whose shares `gi_split_glow` finds and whose light `hdr_scene` gives each pixel. The table
gives both in milliseconds of the development GPU's time, with the module at `e9d2b40`, at `High`
with `gi.rays on`, no validation layer and `gi.passes on`, the GPU held by no other job. With the
lamps lit by `./e3d command sponza.lamps on` a cell reads the split's passes but `gi_split_glow`,
the glow lights and the two together, the glow lights taken as `gi_split_glow` and `hdr_scene` less
what `hdr_scene` takes after `gi.glow off`. With them off no glow light lights a pixel, and the cell
reads the split's passes alone.

Every cell is the median of 120 frames, read 300 frames after the eye came to the view, to the door
and the gallery from the first view, with the lamps lit or off since the scene started, and the part
without the glow lights 60 frames after they went off. `hdr_scene` with the glow lights off then
lies within 0.4 ms of what it takes with the lamps off, at each size and view. Each cell is the mean
of two runs within 0.3 ms of it, but for the gallery with the lamps lit at 2560 by 1440 and at 3840
by 2160, the mean of four within 0.6 and 1.9 ms.

The last two columns set the pictures at 1920 by 1080 beside `gi.reference` traced with a thousand
samples a pixel, first with each face reflecting the indirect light by its diffuse share alone, and
then with `gloss`, where every face a path meets reflects it by its gloss too. The rays from the eye
meet every see-through surface the frame shows, the lamps' panes among them, whose `BouncesLight` is
off. Each gives the picture's light over the reference's, and in brackets the sum of the pixels'
differences over the reference's light. Each cell is the mean of three starts, which lie within
0.002 of it.

| View | Lamps | 800 by 450 | 1920 by 1080 | 2560 by 1440 | 3840 by 2160 | Against the reference | Against it with `gloss` |
|---|---|---|---|---|---|---|---|
| First view | Off | 15.2 | 16.7 | 18.2 | 22.5 | 1.045 (0.111) | 0.963 (0.126) |
| Door | Off | 13.9 | 14.0 | 14.8 | 17.9 | 0.872 (0.282) | 0.653 (0.379) |
| Gallery | Off | 15.0 | 18.1 | 19.3 | 22.6 | 0.998 (0.165) | 0.864 (0.218) |
| First view | On | 17.9 + 3.7 = 21.7 | 20.5 + 11.0 = 31.4 | 23.2 + 16.3 = 39.4 | 29.2 + 30.7 = 60.0 | 1.027 (0.370) | 0.933 (0.365) |
| Door | On | 15.4 + 0.8 = 16.1 | 15.3 + 2.8 = 18.1 | 16.4 + 4.6 = 21.0 | 20.0 + 9.7 = 29.7 | 0.947 (0.366) | 0.899 (0.389) |
| Gallery | On | 16.6 + 3.1 = 19.7 | 21.2 + 9.3 = 30.5 | 22.8 + 15.3 = 38.1 | 27.3 + 29.8 = 57.1 | 0.989 (0.438) | 0.883 (0.463) |

The split's passes but `gi_split_glow` take 1.3 to 1.6 times as long at the largest size as at the
smallest, of 23 times the pixels, and the glow lights 8.2 to 12.9 times.

### The trace's hits' light in Sponza

The trace's hits' light is read apart by leaving one part of a hit's light out at a time, each row
the trace less the trace without that part, read with the module at `45d4b38` in four runs taken in
turn with runs as built, each run the mean of three readings of `./e3d command profile`. The parts
overlap, so they sum to more than the hits' light, and the ask for the next frame's probes reads
more than its own cost, since fewer probes stand without it. The rows with the lamps off were read
before a hit saw the glow lights by the device's rays, which leaves the trace with the lamps off
within 0.06 ms of what it was at each view. The rows with the lamps on read the scene after `./e3d
command sponza.lamps on`, which lights the galleries' and the vestibule's lamps, 23 emitters carried
as glow lights.

| Part of a hit's light | Lamps | First view | Door | Gallery |
|---|---|---|---|---|
| All of it, the trace past its rays | Off | 15.73 | 13.18 | 14.39 |
| The light of the store's probes about the hit, and its ask for them | Off | 13.62 | 12.13 | 13.19 |
| Each probe's share toward the hit | Off | 6.61 | 5.69 | 6.02 |
| Each probe's light facing the hit, four loads from its facing block | Off | 5.60 | 4.87 | 4.91 |
| The ask for the next frame's probes | Off | 4.44 | 3.00 | 3.94 |
| The hit's own light, the sun's, the lamps' and its glow | Off | 5.14 | 4.15 | 4.51 |
| The sun's and the lamps' light | Off | 4.14 | 3.79 | 4.32 |
| The sun's device ray | Off | 0.97 | 0.36 | 0.73 |
| The glow lights' light, each seen by marching the field | On | 83.34 | 58.98 | 68.69 |
| Their marches through the field, each light taken unhidden in their place | On | 50.42 | 37.03 | 42.24 |
| The glow lights' light, each seen by one device ray | On | 43.40 | 29.33 | 34.73 |

A hit whose sun and lamps give their diffuse light alone, with no GGX reflection, takes the trace
2.10, 2.46 and 1.88 ms longer at the three views, a cost of the kernel's shape. With the lamps on,
the device's rays toward the glow lights take the trace from 105.29, 78.59 and 87.83 ms to 65.70,
49.11 and 54.04, and the frame from 243.9, 136.0 and 231.6 ms to 219.1, 104.9 and 199.5, of which
`hdr_scene`, where each pixel then marched to the four brightest glow lights in its reach, takes
121.2, 20.6 and 103.3.

A hit reads the sun before the loop over the lamps, with a march of the field and a reflection of
its own. Read as the loop's first turn, with its device ray inside the loop, the sun held the trace
longer by about what its ray costs, as the table below gives. A hit the sun does not reach reads
none of its reflection, which the loop's turn added at nothing, so a hit's light is the same sum in
the same order. The field's frames read alike to the byte, and the views move no more than a second
run moves them. Each row is the mean of its runs, each run three readings of the profile, with half
the runs' spread after it where that is 0.05 ms or more, three runs with the lamps off and two with
them on, the sun read either way in turn.

| Sponza, ms | Lamps | First view | Door | Gallery |
|---|---|---|---|---|
| `gi_split_trace`, the sun the loop's first turn | Off | 21.62 | 19.30 ± 0.17 | 19.11 |
| `gi_split_trace`, the sun before the loop | Off | 20.82 | 18.18 | 18.18 |
| The GPU's passes, the sun the loop's first turn | Off | 62.6 | 54.7 | 60.4 |
| The GPU's passes, the sun before the loop | Off | 61.8 | 53.7 | 59.5 |
| The frame, the sun the loop's first turn | Off | 64.9 ± 2.1 | 55.1 ± 0.5 | 65.8 ± 2.3 |
| The frame, the sun before the loop | Off | 64.5 ± 2.1 | 54.3 ± 1.1 | 66.9 ± 0.4 |
| `gi_split_trace`, the sun the loop's first turn | On | 65.06 ± 0.08 | 48.60 ± 0.12 | 53.94 ± 0.08 |
| `gi_split_trace`, the sun before the loop | On | 64.36 ± 0.30 | 48.33 ± 0.28 | 53.31 ± 0.21 |
| The frame, the sun the loop's first turn | On | 231.1 ± 0.1 | 108.5 ± 0.1 | 206.7 ± 2.8 |
| The frame, the sun before the loop | On | 229.3 ± 0.4 | 106.1 ± 1.7 | 201.1 ± 0.7 |

The model pass compiles to the same shaders either way, so the frames with the lamps on fall past
the trace by the spread of `hdr_scene`'s runs. The gallery's frame with the lamps off waits on the
processor, its nine profiles 60.5 to 67.8 ms with the sun in the loop and 66.1 to 68.2 with it
before.

## Reflections and the sky

A surface reflects the environment map's light as far as the sky lies open along its mirror way, or
a reflection probe's capture inside its box. For the part of the way that meets the scene no ray is
traced. The light gathered at the pixel stands in for what lies there, the lamps' light with it. A
rough surface takes up to half of it and a metal takes all of it, so iron bars and lamp housings are
lit by what lights the wall behind them. A smooth pane that is no metal takes little, and `gi.state`
says what a glossy surface reflects. A surface lying in a plane the program sets mirrors the scene
drawn from the camera mirrored in it instead, as [A mirror
plane](materials-light-and-shadows.md#a-mirror-plane) says.

## Where it falls short

- **A space wider than the field.** A split ray of the last cascade goes on until it meets a surface
  or leaves the field, and one that leaves takes the sky unhidden, so a cave lets the sky in where
  it reaches past the field, 128 units across at the default cell. Where the field is held ahead of
  the camera its side behind the eye lies nearer by as much.
- **Moving meshes.** A mesh that moves reflects and gives light as the boxes the field holds it
  as.
- **Mirrors.** A glossy surface shows no picture of the room it stands in. A smooth metal gives the
  mean light at its place in one even color, and a smooth pane stays darker than the room.
- **Light through.** The split's rays end at leaves, a hedge or a net as at a solid surface, so the
  ground under them takes none of the light they let through.
- **Leaves painted on cards.** The split's rays and the distance field take the whole of a surface
  drawn with `MaterialAlphaMode.Mask` as solid, the part its alpha cuts away too, so leaves painted
  on cards keep more light from each other than they do in the reference, and a tree of them in the
  shade is drawn too dark. The light of small emissive surfaces passes such a card by the part of it
  cut away at `High` on a GPU that traces rays itself, and meets the whole of it elsewhere.
- **Thin things.** A closed mesh thinner than a cell is held about its middle, so a thin wall stops
  light, but for a little of a small lamp's where the wall stands turned from the grid. In cells of
  a quarter, behind walls of 0.4, 0.8 and 1.2 cells turned by 9 and 17 degrees, a face ten units
  from the lamp took at most 0.0125 of light where 0.024 to 0.026 arrives with no wall, and behind a
  wall of 1.6 cells at most 0.0001. More comes through where the way to a lamp crosses such a wall
  at a slant. Behind one about 0.2 of a unit thick, in cells of a quarter, a spot took 0.229 of the
  lamp's light where it should take none. A gap thinner than a cell is closed to light.
  A double-sided face is held by its plane in
  the cells it is nearest, so two of them two cells apart, as a field of crops, leave the gap
  between them open.
- **A lamp in a wide closed fitting.** The indirect light of a lamp that casts shadows looks past
  what stands within a quarter of a unit of the lamp, or half a cell where that is more, so a small
  fitting drawn as a model does not hide it. In a closed fitting 0.6 of a unit wide the room keeps
  a quarter of the lamp's indirect light in cells of a half and none in cells of a quarter, and in
  one 0.8 wide none in either. A lamp that casts no shadows keeps it all.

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
| `gi.state` | The quality, the split cascades and the GPU memory their store takes, what a glossy surface reflects, the device's rays at `High`, and how many small emitters are carried as lights |
| `gi.show <view>` | The setting that draws over the window the frame against the reference `gi.difference` read, or nothing |
| `gi.difference <png>` | Draws the frame over the window against a reference |
| `gi.passes <on\|off>` | The setting that times global illumination's passes apart in the profile, the split cascades' from `gi_split_clear` to `gi_split_glow` and the glow lights' faces, as `gpu.gi_` lines, the rest staying `gpu.global_illumination` |
| `gi.again`, `gi.glow`, `gi.albedo`, `gi.specular`, `gi.normals`, `gi.points` `<on\|off>` | Settings that leave out the light past the first bounce, the emissive surfaces carried as lights, the surfaces' colors, their reflection of the indirect light, their normal maps or the faint glow lights taken as one point |
| `gi.march <on\|off>` | The setting, on unless set off, that has the glow lights light each pixel straight and a split ray's hit take them by their faces, where off has the split's rays take the carried emitters' own light where they meet the window's meshes |
| `gi.split_rest <on\|off>` | The setting, off unless set, that has the split cascades' probes rest once their light has settled, sending no rays until the scene or its light changes where their rays may pass or a point comes into view, a room lit through a narrow gap reading darker at rest, one of the research scenes at 0.94 of its light |
| `field.march <x> <y> <z> [dx] [dy] [dz] [sun]` | Marches the scene's distance field from a point along a way, or toward the sun, as the passes march it, and says where it met a surface, in which cascade and cell, and each step, with `sun` marching on from that surface toward the sun as a split ray's hit does |
| `gi.rays <on\|off>` | The setting of whether `High` traces the split's rays through the GPU's own, against the meshes' triangles in place of the field |
| `gi.voxels [on\|off]` | Takes the bounced light of the window, the render textures, the reflection probes and the view mirrored in a plane from the world kept as voxels in place of the split cascades, or gives it back to them. The method is still being built, no spot light bounces in it, the fog takes none of its light, and squares of the picture can flash while a mesh moves among many lamps |
| `gi.forms <list> <frames> <folder>` | Reads forms of the light one after another into one table, a line of the list a form, each with its passes' times, its difference from the folder's `reference.png` and a picture ([Trying forms of the light](editing-while-running.md#trying-forms-of-the-light)) |
| `gi.split_empty [on\|off]` | Empties the split cascades' store, so the light fills anew from the next frame, or turns whether each save of a kernel does so too |
| `gi.reference <png> <samples> [bounces] [specular\|gloss]` | Path traces the window's picture through the GPU's rays, as the reference global illumination is measured by, `-1` bounces for as many as a path takes, `specular` for the first face's reflection of the indirect light and `gloss` for every face's |
| `gi.compare <png>` | The window's light against that reference, region by region, with a picture of the difference |
| `gi.split_cause <path>` | What the gather of each point of the view's depth, two pixels apart, is read by, into two PFMs beside the path, its probes' weights by the share they let through toward its point and by their trilinear weights alone with the share of the first lent from behind its plane, and the frames since its youngest probe was taken, with how many of the points seen gather nothing, take the trilinear weights alone, hold a probe younger than 16 frames or are lent half or more from behind their plane |

A scene is read against its reference by drawing it, tracing `gi.reference` once with a thousand
samples a pixel, and reading `gi.compare` for how far each region's light lies from it, or
`gi.difference` for where, red where the frame is brighter and blue where it is darker. The
reference passes a surface drawn with `MaterialAlphaMode.Mask` where its alpha is cut away, and it
needs a GPU that traces rays.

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
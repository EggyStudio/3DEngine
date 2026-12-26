# Rendering

What the renderer draws, how a frame moves through it, and the order it grows in. The target is a
forward renderer small enough for one reader to read whole, with enough of a frame graph
underneath that shadows, post processing and render targets are added as nodes, and nothing that
needs an offline toolchain beyond `slangc`.

## What exists

- **A Vulkan device** (`GraphicsDevice`, over Vortice.Vulkan) targeting Vulkan 1.4 with
  `VK_KHR_swapchain`, three frames in flight, mailbox presentation where the surface offers it, a
  depth image of its own, and optional validation layers. Buffers and textures are carved out of
  blocks (`GraphicsDevice.Memory`), a block mapped for good once a buffer the CPU writes is carved
  from it, since where the device's own memory and the memory the CPU sees are one type, as on
  lavapipe, a block made for the device's own buffers holds either kind, and one the CPU writes
  carved there unmapped took a null pointer, which ended a voxel game's play (`DeviceMemoryTests`).
  `IGraphicsDevice` is the interface the rest of the engine draws through, and `NullGraphicsDevice`
  stands in for it in tests. An area's work on the device, its compute stages and the passes that
  record them, is a part the device keeps (`GraphicsDevice.Part`), a class in the area's own
  project, as `FogStages`, `CubeFilter`, `SceneFieldStages`, `GlobalIlluminationStages` and
  `ParticleStages` are in the renderer's, over the internal surface `DeviceSurface.txt` beside the
  device lists, and the ray scene's work is extension members of the device (`GpuRayScenes`).
- **Dynamic rendering and synchronization2.** A pass is begun on the images it draws into
  (`GraphicsDevice.Rendering`), with no render pass object or framebuffer made ahead, and moves
  them into their attachment layouts and out to the layout they are read in by barriers of its
  own. A pass (`IRenderPass`) is only the formats and samples it draws at, compared by value, which
  is all a pipeline is made for, so the caches of pipelines key on it. Every barrier is
  synchronization2's (`GraphicsDevice.Barriers`).
- **A frame in three steps**, each a list of systems in `Renderer`:
  1. **Extract** copies what the frame needs out of the game's `World` into a separate `RenderWorld`
     (`CameraExtract`, `LightExtract`, the draw lists), so the game can change its world while
     the frame is drawn.
  2. **Prepare** uploads what changed (`GpuMeshesPrepare`, `GpuTexturesPrepare`,
     `LightingUboPrepare`) and fills per-frame buffers through `DynamicBufferAllocator`.
  3. **Graph** runs the render graph's nodes in topological order. `MainPassNode` begins and
     clears the swapchain pass at the picture's size, and the model and immediate nodes draw the
     scene into it. Where the picture's size is other than the window's, by `render.scale`,
     `render.aspect` or `SetPicture`, the frames are drawn into images of the device's own, and
     `PresentNode` ends that pass, begins the window's pass on the window's own image at its size,
     cleared black, and draws the picture onto it where the window places it (`scaled.slang`, a
     blend of four loads, the nearest pixel or sharp blocks, by `render.filter`). The interface
     node and ImGui draw into that pass at the window's size, and where the two sizes are the same
     `PresentNode` does nothing and they draw on in the one pass. Once the
     pass has ended, a node drawing into windows of its own does so in `AfterWindowPass`, as ImGui's
     does for its viewports, each window's swapchain image acquired as it is drawn, waited on and
     signaled by the frame's one submit and presented by its one present beside the main window's
     (`GraphicsDevice.Windows`). The ImGui node draws each command with the texture it names, a
     program's through the set the immediate pass draws it by (`GpuTextures.SetFor`), by the id
     `GetImGuiTextureId` gives (`ImGuiTextures`), and the font atlas where it names none.
- **The immediate pass** (§2) draws the shapes and textures the flat API records.
- **The model pass** (§3) draws the meshes `DrawModel` records and every mesh entity, which
  `MeshEntityDraws` records through each camera entity, lit by the light entities or, with
  none, drawn unlit as raylib draws them (§4).
- **Shaders** are Slang, compiled to SPIR-V by `slangc` and cached (§1).
- **A distance field of the scene** around the window's eye, in cascades built on the GPU from the
  meshes that cast shadows, which ambient occlusion, the sun's contact shadows and particles read
  (§4), and **global illumination** traced through it as Radiance Cascades each frame (§4).
- **A frame profile** of the schedule's stages, the renderer's steps and each pass on the CPU and
  the GPU, with two stress examples that find how much a frame holds (§6).

## 1. Slang through slangc

Every shader is a `.slang` file holding all of its entry points, and `SlangLoader` turns it into a
`ShaderProgram` with the SPIR-V of each stage. A function marked `[shader("vertex")]` or
`[shader("fragment")]` is an entry point, and its SPIR-V names it `main`. `SlangCompiler` runs
`slangc` per stage with `-target spirv -matrix-layout-column-major`, which gives `mul(matrix,
vector)` the meaning `matrix * vector` has in GLSL over the same bytes, so the engine uploads
`System.Numerics` matrices unchanged.

Each result is cached in `shaders` under the engine's version in the user's cache folder
(`UserCache`), read first from `source/.slang-cache` beside the running program, keyed by a hash of
the source, the entry point, the arguments, and every file it imports or includes, looked for beside
the file that names it and then in the import directory as slangc looks, followed through their
imports, with paths written with forward slashes. A machine
without `slangc` reads the cache, an entry whose sources have changed is never used, and a shader
added beside the others leaves their entries valid. `e3d shaders <folder> <cache>` fills a cache
ahead of time, which is how `build/pack.sh` ships the built-in shaders compiled.

The driver's compiled pipelines are kept in `pipelines` under the engine's version in the user's
cache folder, a file named for the program (`GraphicsDevice.PipelineCache.cs`), read when the device
is made where its header names the GPU and the driver's cache, with one in `source/.slang-cache`
beside the program merged into it, and written back when the device is let go where it changed,
through a file of its own moved over the old one. With the driver's own cache empty, the voxel
game's first turn to its water, the first frame with a reflection plane, took 26.5 to 30.2 s of the
wall clock compiling the mirrored pass's pipelines, and 0.98 s where the file held them.

**A program's start after its folder is deleted, read on 2026-11-01.** Sponza's example built into
an empty folder took 51 s to answer, its renderer's start spending 44.9 s on 68 stages slangc
compiled one after another and its first frame 25.1 s on the driver making 25 pipelines, the start
saying each in its log. With the compiled shaders and pipelines in the user's cache folder, built
again into an empty folder it answers after 7.0 s, its renderer starting in 0.35 s and its first
frame taking 1.8 s, 0.3 of them the pipelines. The voxel game, its program's folder holding neither,
answered after 54 s with an empty cache and waited 45 s more on 24 pipelines at its twentieth frame,
and answers after 2.3 s with them cached, those pipelines made in 0.5 s, the driver's own cache
empty in both, since `XDG_CACHE_HOME` moved it with them. Compiled ahead before the renderer loads
them, as many slangc processes at once as the machine has cores (`SlangLoader.CompileAhead`), every
built-in shader's plain build and the builds the renderer loads, 74 stages on 32 threads, the
renderer starts with no cache in 7.1 s in Sponza and 7.4 s in the game, 6.5 and 6.8 s of them the
compiles, which took 101 and 134 s of slangc in all, and they answer after 14.8 and 16.9 s.

**A program short of the GPU's memory, read on 2026-11-01.** Beside another program holding 3.5 of
the GPU's 8 GB, `scenes_sponza` stopped with `ErrorOutOfDeviceMemory` making its field's pool, 384
MB for twice its build's 3.75 million triangles. The device reads what is free where the driver says
(`VK_EXT_memory_budget`, `FreeDeviceMemory`), an allocation it has no memory for says how much was
asked and how much was free (`DeviceMemoryException`), and the large ones that can do with less or
without take less or go without, each said in the log. The field's pool takes half of what is free
at most and is halved until it fits, down to the frame's meshes, the field and global illumination
left off where even those do not fit, and the GPU's own rays at `High` are left off where their
structures do not fit. Beside a program holding 3.7 GB the driver's budget said 1,389 MB was free
where the pool could not take 96 MB, and Sponza draws with its rays off and a pool of 48 MB where it
stopped.

`slangc` is a tool rather than a library. `build/fetch-slang.sh` downloads a pinned release into
`build/tools/slang`, and the compiler is looked for in `ENGINE_SLANGC`, then on the `PATH`, then
there. Linking Slang into the engine would add a native library of tens of megabytes to every
game for the sake of compiling while it runs, and running `slangc` as a process does the same with
nothing shipped.

Slang is chosen over GLSL because one language covers vertex, fragment and compute with modules,
generics and interfaces, and because the same source can later target Metal or Direct3D without a
second set of files.

`slangc -reflection-json` is read for the uniforms a shader declares at the top level, for every
descriptor in every set, each with its set, binding and kind (a uniform buffer, a combined image
sampler, a sampled image and the sampler declared apart from it, a storage buffer or image), and
for each input of a vertex stage by its semantic, all cached beside the SPIR-V. Descriptor set
layouts are made from it (`ShaderProgram.LayoutOf`), the model pass's material and lights sets
from `model.slang`, the bloom, composite and FXAA passes' from their shaders, and a program's own
shader's set 0 joined with what its pass binds (`ShaderProgram.Merge`), so a binding added to a
shader reaches its pipeline with no layout written for it. The vertex formats are the engine's,
each attribute written once beside its pass with the semantic it is read by
(`VertexStream`), and a vertex stage of a program's own is fed each at the location Slang gave its
semantic, so it may declare its inputs in any order. A stage whose inputs carry no semantic, or a
cached one from before they were kept, is fed at the engine's own locations.

Compute shaders are compiled from a function marked `[shader("compute")]`, and their storage
buffers found in the reflection as structured buffers, apart from textures. A dispatch
(`GraphicsDevice.Dispatch`) is submitted at once to the queue the frames use, in a command buffer
of its own with a barrier before it against every earlier write and one after it for every later
read and the CPU's, and a fence the next dispatch or a wait frees its objects by. It runs after
the frames already submitted and before the one being recorded, which is submitted at
`Stage.Last`. Storage buffers are host-visible, so `ReadShaderBuffer` and `UpdateShaderBuffer`
wait for the dispatches in flight and copy through the mapping. `UpdateShaderBuffer` does not wait
for the frames in flight, so one still drawing from a buffer may see the write.

A compute shader writes a texture it declares as `RWTexture2D`, which the reflection tells from a
sampled one by its access, and samples a `Sampler2D`, both set with `SetShaderValueTexture`.
Textures are made with storage usage, and their sRGB views for sampling only, since an sRGB format
cannot be storage. The image a dispatch writes is moved to the general layout in its command buffer
and back to the one textures are sampled in after it, and the shader's image carries no format,
which the device's `shaderStorageImageWriteWithoutFormat` feature, enabled where it is supported,
allows. A render target's colors are made with storage usage where the device stores their
formats, asked once a format (`StoresTargets`), and as a transfer's destination. Where it does not,
as some devices do not store the window's eight-bit BGRA, the shader writes a stand-in of eight
bits a channel in RGBA order or of the target's floats, which every device stores
(`GraphicsDevice.CreateStandIn`), kept with the target's texture. The dispatch blits the target into
it before the shader and blits it back after, a blit taking each channel into its own where a copy
would move the bytes as they lie, and a test writes one target both ways on a device that stores
it and compares the pictures. A texture reaches the GPU in the frame after it is loaded, so a
dispatch before then is skipped with the reason in the log.

A shader that draws reads storage buffers too, declared as `StructuredBuffer`, at the bindings
Slang gives them in its first set. The buffers set on it travel with each draw after the
textures in the draw's snapshot of its own textures, and the immediate and model passes bind them
in the set a shader with resources of its own has, from `ShaderBufferStore`, which the render
world is handed. A buffer a draw was not given is bound to 16 zero bytes. The dispatch's barrier
after it makes what it wrote visible to the frame drawn after it, so a simulation stepped on the
GPU is drawn with no copy through the CPU, as `shaders_compute_life` draws its grid.

## 2. The immediate pass

`Draw` calls from the flat API (see [DESIGN.md](DESIGN.md)) record into the `DrawList` resource, a
growing array of 24-byte vertices (position, texture coordinate and color) and a growing array of
32-bit indices into it, split into batches. A quad, which every sprite, glyph and rectangle is, is
four vertices and six indices. A batch is a run of consecutive shapes with the same topology (lines
or triangles), transform, depth mode, texture, blend mode and scissor, so a scene of shapes drawn
through one camera is two batches. Untextured shapes sample a white pixel, so one shader draws both.
`ImmediateNode` runs after `main_pass` and draws the batches up to the one after the last drawn with
depth or through a 3D camera, the scene's, into the picture, and `InterfaceNode` the rest, the
interface's, after `present` at the window's size and before ImGui. The vertices and indices are
written into the dynamic buffer arena in one copy each, and each batch is one indexed draw with
`immediate.slang`, the batch's transform a push constant. The list is cleared in `First`.

A batch also carries a shader id and four `float4` values. Inside `BeginShaderMode`, the batch draws
with the stages of a program the flat API compiled (`ShaderStore`), whose fragment stage, and
vertex stage when it has one, replace the engine's. Every immediate shader imports
`shaders/engine.slang`, which declares the vertex output, the texture binding and the 128-byte push
block (the transform, then the four values), so a program's shader matches the pipeline without
declaring any of it. Uniforms a shader declares at the top level, which Slang puts in a uniform
buffer at binding 0, travel with the batch as the bytes they held when it was recorded, and the
batch binds a set of its own with them beside its texture, from a ring kept per frame in flight.
Textures a shader declares beyond the module's, found by name in Slang's reflection, take the
bindings Slang gave them, binding 0 among them for a shader with no uniforms, so such a shader
has a descriptor layout of its own built from them, and the batch's set holds the textures
`SetShaderValueTexture` set, as they were when it was recorded. A model shader's are the same,
beside the material's maps. A `SamplerCube` is marked in the reflection, and the shader cache
keeps the mark, so it is bound the cube view of a texture `LoadTextureCubemap` made, eight bits a
channel in six layers, or a black cube where none is set, and a 2D slot handed a cube binds the
white texture, since neither view can stand for the other.
An unloaded shader's stages and pipelines are destroyed after the frames in flight that might use
them.

This is raylib's rlgl layer in Vulkan terms. It keeps shapes, grids, gizmos and debug lines out of
the ECS and out of the mesh path. A batch carries the faces it culls, the back ones of a shape
drawn inside `BeginMode3D` and none of a 2D one until rlgl's culling is switched, so a 2D shape's
triangles may wind either way, and its pipelines blend by alpha unless a batch was recorded
inside `BeginBlendMode`, which makes a pipeline for each of raylib's modes the batch asks for. Alpha
is laid over by alpha in every mode, so a render target keeps the coverage of what was drawn into
it. A batch recorded inside `BeginScissorMode` carries its rectangle, clipped to the target, and
the pass sets the scissor to it and back to the whole target after its last batch. A texel with no
coverage is discarded, so a sprite's empty corners write no depth.

A line drawn at one sample a pixel takes the pixels OpenGL's would, by the diamond rule of the
line rasterization extension's Bresenham mode, where the device has it, so a grid lands where
raylib's does. With several samples a line stays the driver's, whose samples smooth it. OpenGL
counts rows up the screen and Vulkan down, so the two break a tie between rows the other way round,
a line on the boundary between two rows drawn on the lower in raylib and a pixel whose middle is on
a shape's lower edge filled there. The pass moves every untextured batch a 256th of a pixel down
the screen after its transform, which breaks each tie as raylib's does. A textured batch is left
where it is, since a texture filtered between its texels would take a trace of the next row.

Textures loaded through the flat API go into `TextureStore`, and `GpuTexturesPrepare` uploads them
before the graph runs, keeps one image, view, sampler and descriptor set per texture for every pass
that samples them, and destroys an unloaded or replaced texture's objects four frames later, once
no frame in flight can read them. A texture's filter and wrap are its sampler's, so changing either
replaces the sampler and set and keeps the image. The device makes one sampler for each distinct
set of settings, which every sampler asking for the same shares and the last let go destroys, since
a device allows only so many at once (96 under MoltenVK on a Mac, where a scene of many textures
passed it at one a texture), and it logs an error where a new set of settings would pass its limit.

## 3. Meshes and materials

Every mesh draws through one pass, `ModelNode`, before the immediate shapes, the flat API's
models and the ECS's mesh entities alike. A mesh is uploaded once into vertex and index buffers in
the device's own memory, copied from staging buffers in the uploads' batch (32-byte vertices of
position, normal and texture coordinate, 32-bit indices) through `MeshStore` and
`GpuMeshesPrepare`, while vertices replaced each frame go through a ring of buffers the CPU writes,
and `DrawModel` records a mesh, a world transform, the camera and a material
each frame. Draws of the model pass's own shader that share a mesh and its five maps are one
instanced draw, in the order each such batch first appears. Each draw is an instance of 96 bytes
in a second vertex buffer stepped per instance (`ModelRenderer.Instance`, `ModelInstance` in the
shader), holding the world matrix as three rows of a 3x4 (the rotation for normals and the
translation less the frame's origin, `RenderOrigin`) and the material's factors. The camera's
view-projection, taking a place against that origin to clip space, and the origin are a push
constant for the batch (`modelPush`), as a light's are in the shadow pass, so draws recorded
through two cameras are batched apart. A mesh's colors and second texture coordinates are vertex
buffers at bindings 2 and 3 where it has them, and its stream of the program's own (`MeshStream`)
one at binding 5, past the subsurface pass's binding 4, read as `CUSTOM0` by a vertex stage of the
program's own alone, which a mesh without it feeds from sixteen bytes of zeros at a stride of 0 in a
format of the input's class; a write of the stream in place goes into the next of a ring of buffers,
as replaced vertices do. A mesh uploaded from its positions alone gives twelve bytes a vertex at
binding 0, its normal and texture coordinate read as zeros at binding 6 at a stride of 0, and every
pipeline that binds a mesh's vertex, the model pass's own and a shader's of the program's own, the
solid and masked shadow pipelines and the velocity pass's, has a form for it, picked by the mesh as
it draws; the pass that scatters light under a surface leaves such a mesh out. The CPU keeps its
positions with zero normals, which the field, the glow lights, picking and bodies read as any
mesh's, and its colors alone, so a write of them uploads nothing, and a relight that writes its
stream and then its colors, as the voxel game relights a section, stays the stream's write in place,
where it took the mesh's positions, indices and stream up again whole. A ring of buffers written in
place is given back for one buffer in the device's own memory once four frames pass with no write.
Under a stone roof of 129 by 129 blocks at 12 columns, which relights the layer of sections under
it, 116 and 156 meshes held rings two frames after, 14.7 and 20.4 MB of buffers the CPU writes,
every one given back once the land settled, and the roof's frame spent 54.1 and 54.9 ms in the
meshes' prepare where 57.0 and 57.4 uploading them whole (`./e3d command memory.buffers`,
`./e3d command profile.slowest`). `model.slang` shades by the frame's lights, or when the
world has none and no environment draws the color unlit, texture times color with the material's
emissive light, as raylib's default shader draws a model.
`model.slang` is built on the `modelpass` module, which a model shader of the program's own imports
too. A draw with one is drawn by a pipeline made from it, and its uniforms, copied when the draw
was recorded, reach it in a uniform buffer at binding 0 of the first descriptor set, where Slang
puts uniforms declared at the top level, beside the texture at binding 1.

A mesh entity is a `Mesh` and a `Material`. The mesh is positions three per triangle, or vertices
and the indices of their triangles, with optional normals and texture coordinates, or a mesh the
program uploaded with streams of its own. `MeshEntityDraws` uploads the arrays once, keyed by the
positions array, frees them the first frame no entity holds them, drawn or not, and copies the
material's base color, normal and metallic-roughness texture assets into `TextureStore`. A triangle
without normals is lit by its face's normal, and an indexed vertex by the mean of the faces it is a
corner of. A material that names a program's shader is drawn as `DrawMesh` draws with one, a draw of
its own, the shader's values copied once a frame for every entity drawn with it. The draws of one
look, the shader, the values and the shader's own textures it was given and the five maps, take one
descriptor set a frame for every pass, where each took one made and written whole in each pass that
drew it, which took the four passes' recording of the voxel game's sections at its open view from
4.6 to 5.3 ms of the main thread to 2.7 to 2.8 at 12 columns and from 7.6 to 8.2 to 3.8 to 4.2 at
16. An entity whose `Visible` is false is drawn nowhere, and one whose `ShadowOnly` is true is drawn
into the shadow maps alone and held in the scene's field as any other, since a surface blocks light
whether it is drawn or not. A thousand meshes of their own, a box each in a grid of 32 by 32 under a
shadowed sun, drawn through `DrawMesh` each frame cost 0.21 to 0.25 ms of the program's calls and
0.53 to 0.61 ms of `model_batches`, and as entities standing still 0.15 to 0.19 ms of
`MeshEntityDraws` and 0.35 to 0.47 ms of `model_batches`, through the engine's shader and through
`toon.slang` alike, frames of 3.1 to 4.1 ms either way.

**The order of the opaque draws, read on 2026-10-25.** The voxel game's sections drawn through
`DrawMesh` took twice the GPU's scene pass the same sections took as entities, 19.8 to 21.2 ms
against 9.8 to 10.3 in its cherry grove at 1920 by 1080 at High on 5.2.313, with the same draws,
triangles, pipelines, culling, depth state and coverage of the depth pass. The cause is the draws'
order. Each section's solid faces, its faces cut out and its lava came by turns, each a batch alone
through the terrain shader's solid pipeline, which keeps the GPU's early depth test, or its cut-out
one, so the pass bound a pipeline 315 times a frame, where the entities, gathered by their look and
drawn after the game's plants, bound one 7 times. On a scratch copy of the game with the engine at
`23b4793b` the scene pass read 13.1 to 14.1 ms for the sections through `DrawMesh` and 9.3 to 10.8
as entities; the `DrawMesh` sections' batches bound by their pipeline read 9.2 to 10.6, nearest
first within each pipeline 8.4 to 9.0, and nearest first alone 11.8 to 13.0. The model pass draws a
view's opaque batches by the pipeline each draws with, in the order each pipeline first comes and
nearest first within it, each run between two batches that write no depth apart, so a sky drawn
first with depth writes off keeps its place (`ModelRenderer.Order.cs`). With it the sections
through `DrawMesh` read 8.9 to 12.9 ms where 14.4 to 21.2, and as entities 12.4 to 14.6 where 10.5
to 15.0, another program holding part of the GPU through both, the frames within the spread two
runs of one build show, an RMSE of 0.0011 to 0.0057. The thousand meshes above, in Release, take
0.03 to 0.15 ms more of the scene pass's recording where all are of one pipeline, 1.44 to 1.58 ms
where 1.07 to 1.46, and through `toon.slang`, solid and cut out by turns, 2.45 to 2.60 where 3.19
to 3.30, the frame 6.96 to 7.26 ms where 7.56 to 7.99, through `DrawMesh` and as entities alike.
`./e3d command models.draws` says how many pipelines the views' passes bound.

A draw's maps are in its set, the first. Its base color texture, normal map, metallic-roughness
map, emissive map and occlusion map are at bindings 1 to 5. Its factors are in its instance, its
color and emission linear, decoded on the CPU, then its metallic, roughness, normal and occlusion
strengths, and the vertex stage hands them to the fragment stage unblended across the triangle.
The instances are written into a ring kept mapped, with a region per frame slot, the shadow pass's
and each target's one after another, and a ring outgrown is replaced by one twice the size. The
model pass's own draws share one set per combination of maps, so draws differing only in their
factors share a set and a draw call. A set no frame in flight binds is freed. A draw with a shader
of its own is a batch of one, with a set of its own holding its uniforms.

A material is double-sided unless it says otherwise, as a glTF file can, whose draws are batched
apart and drawn by a pipeline that culls back faces. The back of a double-sided face is lit by its
normal turned toward the viewer, as glTF has it. A format that does not say, as OBJ, is
double-sided.

A material's alpha mode says what its alpha means, as glTF's does. Opaque ignores it. Mask cuts
the surface out where the color times the texture is below the cutoff and leaves the rest solid,
in the opaque batches. Blend, the default for a material the program makes, lets what is behind
show through. The mode reaches the fragment stage in the instance's emission `w` (below zero for
opaque, the cutoff for mask, zero for blend), read by `alphaTested`. A tint with alpha on a model
whose file says opaque blends it, as raylib's tint fades a model.

An opaque material's batches are kept apart from the others, and their pipelines set the fragment
stage's specialization constant 0, `solidMaterial`, which folds `alphaTested`'s discard away. A
stage that can discard lets a device turn its early depth test off, as lavapipe and the tiling
GPUs do, so a fragment behind a wall would be lit before the test threw it away. The development GPU
tests depth early under a discard and defers only the write, so the fold saves
nothing there. In the voxel game's closed room on a flat world, the land outside behind the walls
cost the model pass 0.34 to 0.42 ms at eight columns against two before and after, with the glow
lights' march per fragment on or off. That cost is the vertex and raster work of 289 columns of
sections against 25, all inside the frustum, which a depth pass ahead of the model pass would add
to rather than remove. Culling the sections the eye cannot see removes it, the game's own flood
fill through its sections' open faces first.

The pipeline blends by alpha and writes depth, so a draw that lets what is behind it show must
come after that. A draw is translucent when it blends and its color has alpha below 255 or its
base color texture has a pixel neither clear nor solid (`TextureStore.IsTranslucent`, found when
the pixels are uploaded). It stays out of the opaque batches and is drawn after all of them, in
the order the program recorded it, batched only with the draws beside it that share its mesh and
set. `MeshEntityDraws` records its translucent entities after the opaque ones, from the farthest
from the camera to the nearest.
A normal map's tangent frame is worked out per pixel from the derivatives of the position and the
texture coordinates (Christian Schüler's cotangent frame), so a mesh needs no tangents, and up in
the map is toward the top of the image, as glTF has it.

What follows is where meshes go from there.

A mesh carries position, normal, tangent, two texture coordinates and a color, interleaved, with
indices of two bytes on the GPU where it has 65,536 vertices or fewer, four past that, the CPU
keeping four-byte ones for picking, bodies and the scene's field. The voxel game's sections at 12
columns took 8.23 MB of indices where 16.47 and the frame's mesh uploads 0.028 to 0.035 ms while it
streamed where 0.026 to 0.032 (`./e3d command memory.buffers`, `./e3d command profile`). A mesh
uploaded from its positions alone whose every position is a whole multiple of one power of two
within 32,767 of it, as the sections' sixteenths of a block are, gives the GPU three 16-bit integers
of that power a vertex where three floats, R16G16B16_SSCALED on the development GPU, or four where a
device reads no three as a vertex's. The power is folded into the three columns of each instance's
matrix that turn a position, and into those of the frame before that the motion pass reads, so the
vertex stage works out the floats it did, bit for bit, and no shader changes. The sections at 12
columns took 40.0 MB of vertices where 55.0 and the frame's mesh uploads 0.065 to 0.081 ms while
they streamed where 0.043 to 0.044, for the passes that find the grid and pack it, and the pictures
at the spawn and in the village differed from the floats' as two runs of the floats differ from each
other (`./e3d command memory.buffers`, `./e3d command profile`, `./e3d shot`). Models come
from Assimp, which supplies the mesh data, the material factors and the texture paths in one pass,
and textures are decoded by StbImageSharp with mipmaps generated on the GPU. A KTX2 file of BC1, BC5
or BC7 blocks goes to the GPU as it is, every level the file holds copied in by the CPU or from one
staging buffer, the image made in the plain format so a view of the sRGB one reads a color decoded.
A BC5 normal map holds x and y alone and samples its blue as 0, which no map of three channels has,
so the model pass works its z out from x and y there, where read as it was the normal pointed into
the surface and Sponza's sunlit floor read 15 of 255 where 153. The texture store's average color
and its translucency come from a level of it the GPU unpacks into four bytes a pixel by a blit and
reads back the frame it is uploaded in, the first level for BC7, whose alpha may be anywhere
between, and one of 64 texels a side for BC1, whose alpha is clear or solid, and BC5, which has
none. The buffer it is read through is in memory the CPU caches, as every buffer the CPU only reads
is where the device has such memory, since reading the write combined memory a device offers first
took 34 ms for 4 MB on the development GPU, and Sponza's 72 textures upload in about 70 ms where the
first level of each read that way took 2.4 s.

Where the device has Vulkan 1.4's host image copy, which 1.4 leaves optional, a texture the CPU
writes is copied into its image by the CPU, with no staging buffer and, for a KTX2 file's levels, no
command. The choice is made when the device is made, for each format whose image the device samples
as fast with the usage the copy takes (`VkHostImageCopyDevicePerformanceQuery`), and the device's
line names the formats. A texture of four bytes a pixel has its first level copied so and its
smaller levels blitted on the GPU after it, and a rectangle written into one the frames may be
sampling goes through the queue as before. Sponza's 72 textures were ready on the development GPU in
39 to 71 ms where through staging buffers 88 to 154, and on lavapipe in 43 to 44 where 86 to 87, the
staging buffers' 128 MB of host-visible blocks at most, 64 MB of them kept after, taken by none, and
on lavapipe, whose device memory is the CPU's, the texels went into the image's own memory with no
second copy. The atrium at 1920 by 1080 at High draws its scene pass in 15.78 ms where 16.03 to
16.09 before (a scratch test over the textures' files, `./e3d command profile`, `HostCopyTests`).
MoltenVK 1.4.2 offers the copy, its layouts and fast access on the macOS runner's paravirtual
device, and then crashes in `vkBindImageMemory` at the first image made for it, so under MoltenVK
textures go through the staging buffer as before and the device's line says why (Verdict 100).

The material holds glTF's metallic-roughness model, which Assimp maps every format it reads
onto, and all of it is drawn. Emission is added after the lights, so it shows with none.
Occlusion darkens the light from all around (ambient lights), and leaves a lamp's light to the
shadow map. A program that needs something else writes a Slang shader that imports `modelpass`.

A skinned mesh is posed on the GPU. When a model is loaded, each skin hands the mesh store its
four joints and weights a vertex (`MeshStore.SetSkin`), and `GpuMeshes` makes a `GpuSkin` for it,
which holds the vertices at rest, the joints and the weights in storage buffers, a vertex buffer the
posed vertices are written into, which the model pass draws, and a ring of buffers for the joints'
matrices, one more than there are frames a buffer is read in. A pose hands over only the
matrices (`MeshStore.PoseSkin`), and `SkinningNode`, the first node of the graph, records for
each mesh posed that frame a dispatch of `skin.slang` into the frame's command buffer, with a
barrier before it that waits for earlier frames to finish reading the vertex buffer and one after
it that makes the posed vertices visible to the shadow and model passes. A matrix is four rows,
applied as System.Numerics applies a matrix to a row vector, so the CPU's layout is read as it is.
With no renderer the CPU poses the vertices itself, as it did before, and they are the mesh's own.

Morph targets ride the same dispatch. A mesh's targets, read from glTF through Assimp as how far
each moves each vertex, are a sixth storage buffer of the skin, two float4 a vertex (position and
normal) target after target, and each frame's weights follow the joints' matrices in the ring's
buffer, with a push constant of the joint and target counts. `skin.slang` moves a vertex toward its
targets before the joints move it. A mesh with targets and no skeleton is given a skin of one joint
that never moves, so it takes the same path. A clip's weight channels are sampled with its bones
(`ModelAnimation.KeyframeMorphWeights`), and `SetModelMorphWeight` poses the model again as its bones
were last posed. A clip played on part of the skeleton (`UpdateModelAnimationLayer`) takes each
bone's pose relative to its parent from the second clip from a bone down, and composes it onto
where the first clip puts that bone's parent.

Particles take the skins' path too. `ParticleExtract` copies each `ParticleEmitter`, placed by its
entity's world matrix, with the window's camera (`MeshEntityDraws.WindowCamera`) and the frame's
seconds, held to a tenth of a second. `ParticleRenderer` keeps a storage buffer for each emitter, a
header of eight float4 values and then two a particle (position and age, velocity and life), and the
`particles` node, after `skinning`, records a dispatch of `particle_step.slang` for each, a thread a
particle, with everything the step and the draw need in its 128 bytes of push constants. The frame's
births are its share of the rate, the fraction owed carried to the next frame, and its burst, in a
run of slots after the last frame's, so the oldest are replaced, each started within the emitter's
radius with its velocity turned within the cone and its speed and life varied by a hash of its slot
and a seed of the frame and the emitter. Only the slots that may hold a live particle are stepped,
sorted and drawn, counted back from the newest, which the CPU bounds by the runs of births of the
frames before and the longest life a particle of each can draw, so a dispatch of those slots, a
thread's slot that many back from the newest, meets every particle alive, and an emitter whose
particles have all died records nothing. The step writes the newest slot into the header's fourth
value, which the draw counts an instance back from where no sorted key names its particle. Twenty
empty emitters of the voxel game's sizes, lit and laid over by alpha, read 0.19 ms of
`cpu.particles` and 0.26 of `gpu.particles` taking every slot, and 0.027 and 0.000 taking those
alone, against 0.008 and 0.000 with no emitter. The first thread writes the colors, sizes and brightness
into the header, which the draw reads, so nothing of an emitter is written from the CPU while a
frame in flight reads it. The header's next three values are the rows of the matrix the draw places
a particle by, written into the command buffer before the dispatch, the identity for particles in
the world and the entity's world matrix for those an emitter keeps in its space (`Local`), which
start about its middle there, turn with it and meet nothing. A program's `Points` are a buffer of
their own, made again when the points change and stepped by no dispatch, its whole header written
each frame the same way, and an emitter laid over by alpha sorts each buffer from the eye in the
space its particles are kept in. A particle alive falls by gravity and slows by the emitter's drag,
as an exponential of the step, whose bits ride in the push block's last word. Where an emitter
collides, the node first draws the window's meshes that cast shadows into a depth at half the
window's size, with `DrawDepth`, as ambient occlusion draws its own, and binds it with the view it
was drawn through as the step's second set, one written each frame in flight, and the white texture
with collision off in frames none collides. The step finds a particle's pixel in that depth, the
surface there in the world through the inverse view-projection, and its normal from the texels
beside it, turned toward the camera, and a particle that crossed that surface's plane from the
camera's side in the step bounces off it, keeping the share of its speed into it that rides with the
collision's two bits in the capacity word's spare high bits, or ends there. A particle already
behind a surface, as one passing behind a post, crosses nothing. On `shaders_particles` the depth
costs the graph about 0.03 ms of CPU and the GPU about 0.01 ms. The draw (`particles.slang`) imports
the model pass, binds its material set with the emitter's texture as the base color, white without
one, and the window's lights set as sets 0 and 1 and the particles as set 2, and draws six vertices
an instance, a square facing the camera's eye that `eyeInWorld` finds from the view-projection, or
the way the header's eighth value gives, the emitter's normal or the particle's velocity turned as
the particle is placed, its normal turned toward the eye so it is lit from either side, over
the window's scene decoded to linear light (§5) or after a target's meshes into the target, depth
tested and not written, added or laid over by alpha. The square is a round dot, or the texture
tinted where the emitter has one, whole or the frame of a sheet the share of the life gone picks,
mixed with the next frame by how far the life is through its own where the emitter blends them, the
branch on the emitter's setting so both samples are taken where every pixel takes them. The look's
last value packs whether it is lit and textured, the sheet's columns and rows and whether they blend
into an integer a float holds exactly, since the push block has no room left. A lit particle goes
through `lit` as a rough surface facing the camera and an unlit one through `toDisplay`, so both
follow the view's output flag, and the window's particles undo the window's encoding, since they are
drawn over its decoded light, so an additive cloud adds up in linear light as emitted light does.
Emitters laid over by alpha are drawn after the additive ones, from the farthest from the camera's
eye to the nearest by where each emitter is. Within an emitter laid over by alpha,
`particle_sort.slang` sorts after the step, in the emitter's buffer after its particles, a key a
particle of its negative squared distance from the window's eye, a large one for the dead and
infinity for the padding to a power of two, by Batcher's bitonic sort. Blocks of 512 keys are sorted
in a workgroup's shared memory in one dispatch, and an emitter of more takes a dispatch for each
step across blocks and one for the steps within them after it, so 400 particles cost 0.02 ms of the
GPU where a dispatch a step took 0.47. A render target drawn through a camera of its own sorts them
again from its eye before its pass, and the window again from its own before its scene's particles
are drawn where a target sorted after it (`ParticleRenderer.SortFor`), each emitter keeping the eye
its buffer was last sorted from. An emitter of 300 in `games/Sumo`'s two views added 0.025 to 0.03
ms of the GPU to `targets`, as `./e3d command profile` gives it, 0.38 against 0.35. The step clears
and the sort sets a flag in the header, by which the draw reads each instance's particle through the
sorted keys. `TargetsNode` draws them into each render target after its meshes, with its own lights,
since the step runs before the targets, through the camera of the target's first `BeginMode3D`,
which `Mode3DCamera.Targets` keeps, or the one its meshes were drawn through for a camera entity's
texture. A target drawn only in 2D has no camera for them. A reflection probe's capture draws them
into each face after its meshes, through the face from the probe's middle, lit by the capture's
lights, so a fire in a room shows in its metal.

## 4. Lights and shadows

Every place the frame hands the GPU is taken against one render origin a frame (`RenderOrigin`),
worked in doubles on the CPU, among them the instances' translations, the lights', the reflection
probes' and the glow lights' places, the field's corners and eye, the screen probes' eye, the ray
scene's copies and the fog's eye and height. A matrix from a place to clip space is handed as the
origin's translation times the world's, and one back from clip space as the world's times the
translation back, so the shaders work on places, the world's points less the origin, and find a
world point where they need one as the origin plus the place, as the penumbra's grain and a
program's `world` do. The renderer stands the origin at the window camera's eye rounded to a whole
count of 16 units along each axis (`RenderOrigin.Near`), so a place near the eye is small and a
whole place far out stays whole against it, and the ray scene's top level, built again as the
origin moves, is built as the eye crosses a step. Each camera's eye is noted with its
view-projection where `BeginMode3D` or a camera entity makes it (`ModelDrawList.NoteEye`), with the
view-projection made with the eye at nothing, and a view is pushed as that times the way from the
origin to the eye, worked in doubles (`RenderOrigin.Seen`), since a view-projection made in floats
far out carries the rounding of its translation, which no origin taken after takes back. The
culling's boxes and planes, the immediate pass's 3D shapes of the engine's own shader, the moving
entities' velocity and the particles' placing rows are taken against the origin the same way. A
test sets another origin (`RenderOrigin.Override`) to read a scene alike against both, and reads a
room at 4,096, 71,680 and 1,140,736 units out as the room at the world's origin. A program's
shader keeps the world numbers it had but for the instance's rows, whose translation is a place, the
precision coming of it, and which a shader reading it as a world point adds `modelPush.origin` to.
`ModelVertexOutput.world` is a property, the place plus the origin, which set moves the place, so `lit` and `litLight` light the point a program's shader moved
it to; the lighting's functions a shader calls with a point, as `lightReaching`, take a world point
and take the origin off first (`placeOf`), and the engine's own lighting calls the ones ending in
`Placed`, which take places. The push is read by both stages, since `world` adds `modelPush.origin`.

A pass that reads its frame before keeps that frame's camera as the frame noted it, its eye and its
view-projection made with the eye at nothing. The antialiasing's, the occlusion's and the motion
blur's ways from this frame's clip space to the frame before's are the inverse of this camera made
with its eye at nothing, times the way from this eye to the other worked in doubles, times the
other camera made so (`RenderOrigin.Reprojection`), which holds no float of the world's size and
reads the same against any origin. The antialiasing lets a pixel's history go where the depths the
frame before saw around it stand nearer than the pixel's own, a comparison the sky's depth makes
within the reprojection's rounding, so the same product taken against the origin lost the wall's
top edge against the sky as the origin stepped, 50 levels apart where the origin was held. The
screen probes' frame before and the reflections' history view are read against this frame's origin
from their eyes (`WindowView.UnjitteredAgainst`, `RenderOrigin.Seen`). The screen probes' way from
clip space back to a point's way from the eye is the inverse of the camera made with the eye at
nothing, and the occlusion's scale of a unit against the picture's height and its history's depth
along the view are read off the inverse of its view against the origin. A test turns the camera
across a room at High under temporal antialiasing and motion blur, with the occlusion and a glossy
floor reflecting the frame before, and reads the last frame after the blur as the same frames at
the world's origin, alike at every pixel at 4,096, 71,680 and 1,140,736 units, where histories
reprojected through views in world numbers read 71, 133 and 70 levels apart at the most.

The passes that read a pixel's distance from the eye from the depth, the fog and its decode, the
scattering's blur and the depth of field, take the depth's points back through the camera against
the frame's origin from its eye (`WindowView.InverseAgainst`, `WindowView.UnjitteredInverseAgainst`)
and the eye's place against it, so a distance holds no float of the world's size; through the
camera in world numbers a point far out comes back rounded to the float's step at the eye. A test
stands the camera in fog that thins upward, through the depth of field's blur, by a ball whose
light scatters under its surface, and reads the frame the lens passes leave far out as the same
frames at the world's origin, alike at every pixel at 4,096, 71,680 and 1,140,736 units, where the
camera in world numbers reads 0.78, 17 and 40 levels apart at the most. The particles meet the
depth through the camera in world numbers, as they are kept in world numbers.

The field's build hands the splat each mesh's rows with their translation taken against the
cascade's corner in doubles, and the corner as nothing (`SceneFieldRenderer.Instances`), so a mesh
far out and turned is put in the cells as at the origin. A moving mesh's stamp keeps its world
matrix and inverts it taken against the frame's origin (`SceneFieldRenderer.StampRows`). The
cascades lying ahead of the eye take their way from the view made with the eye at nothing, added to
the eye once (`SceneFieldRenderer.AheadOf`), and the far cascade's cell follows the far distance
the camera gives where its projection is made, carried with its eye (`ViewEye.Far`), since a far
plane read back from a float projection holds only within a hundredth at any distance. A test draws
a room with a turned block into a render texture at Low and reads it far out as at the origin,
where placed in world floats it read 4 levels apart at 686 texels at 1,140,736.

A view drawn for the frame is noted by its eye wherever the renderer makes one. The mirrored view of
a program's plane is the window's eye mirrored in the plane, worked in doubles, with the window's
turn mirrored in the plane through the world's origin and its near plane laid against the mirrored
eye (`MirrorPlane.Mirrored`), and each face of a reflection probe's capture is the probe's middle
with the face's turn, which the filter's gather reads a way through alone. With no window camera
the origin stands at the first render target's eye. The soft shadow's grain turns its taps by a
point's cell of a 256th of a unit counted from the origin plus the origin's cells, both whole and
mixed as integers (`grain.slang`), so one world point turns alike against any origin, and global
illumination tells a light's place apart within a hundredth of a unit, where its other values are
told within a hundredth of themselves. A test reads a room with a mirror's plane, a reflection
probe, a softened sun and a parented block far out as at the world's origin, but at the sun's
shadow edges, and another a room drawn into a render texture alone.

Every place the frame writes into memory the GPU reads is taken against the origin as it is first
written there, and that memory is never read back, since mapped memory a driver may write in order
reads back slowly. The immediate pass records each run of shapes against an anchor, the eye of the
3D camera it is drawn through rounded as the frame's origin is (`DrawList.SetAnchor`), while the
transform is that camera's, so its vertices are copied as they are and each run is drawn through its
camera against its own anchor from the eye. A shape is built about its middle taken against the
anchor in doubles with its offsets along the model transform's axes (`DrawList.At`, `DrawList.Way`),
so a box, a sphere or a billboard far out keeps its size, and a point a program gives is taken
against the anchor as it is recorded. The model pass writes each instance against the origin as it
goes into the ring, a group's copies and a packed mesh's scale with it, and works each view's push
once a frame; the moving instances' velocity is written so too. A pass pushes each view it draws
through once, since every pipeline of the model passes takes the push in one range, which stays set
across the pipelines bound after it, and a batch drawn through the view of the batch before finds
it by comparing the matrices (`ViewMemo`), so a frame of many batches of a program's shader, solid
and cut out by turns, pushes and finds its views as often as one of few (`ModelOrderTests`). The
maps the uploads write through,
`IGraphicsDevice.Map` and `DynamicBufferAllocator.Map`, hand out a `WriteOnlySpan`, which can be
set, sliced, cast, written a value into, copied into, cleared and filled and has no member that
reads, so a read of mapped memory does not compile, and the buffers whose GPU results are read, a
compute buffer's, the probes' filter's, the field's and global illumination's readbacks and the
reference tracer's, have a map of their own that reads (`IGraphicsDevice.Read`). A test reads the
type's members and finds none that hands the memory back (`WriteOnlySpanTests`).

The views the flat API draws through note the camera's eye with them, each eye of a stereo frame
with its offset taken with the camera's turn, a projection set through rlgl inside the camera's 3D
and the modeling window's outlines, whose shapes are recorded against the eye with the mesh's place
a move of their own, so they keep their millimeter off the face (`NotedEyeTests`, the outline test
of `ModelingWindowTests`). Two cameras whose view-projections are one matrix keep neither eye. The
shadowed lights are ranked through each view's camera against the origin with their places against
it (`LightingUboPrepare.PlacedViews`), the bounce view's probes are drawn through the window's camera
from its eye, and the window's camera is the same camera as the frame before's only with the same
eye where no eye was noted. `GetRayCollisionMesh` and the pointer's picking take the ray into a
mesh's own space, the sphere round a mesh too, and the glow lights' boxes are gathered against the
origin, each light known from frame to frame by its middle in world numbers (`GlowLights.Light.Key`)
and placed from its middle as gathered. Shapes drawn inside `BeginShaderMode` in 3D keep world
numbers, since a program's immediate shader is handed its `POSITION` in them.

A program that moves its world back near the origin by a whole step says so with `MoveWorld`
(`WorldMove`, handed to the render world as `WorldMoved` for the frame drawn next), and what the
engine keeps by place moves with it. The field's plan knows every mesh by its matrix moved, its
cascades' corners and boxes moved and their cells kept where the step is a whole count of a
cascade's cell (`SceneFieldPlan.Move`). Global illumination moves its probes' corners, the box of
what changed, the lights' places the frame before and the glow lights' keys
(`GlobalIlluminationRenderer.Move`), and the passes read the cameras their histories were made
through moved (`WindowView.Moved`), the temporal resolve's, the motion blur's, the occlusion's, the
screen probes' and the reflections'. The reflection probes' places and captures move, the particles
alive in the world's space move by the step shader's move (bit 31 of its counts), the mesh
entities' places the frame before move, and the shadows' texels' lattice lies in the numbers of the
world before every step (`RenderOrigin.Less`). The physics moves every body and static with its pose
before the step, and the audio every spatial voice. The soft shadow's grain repeats every 256 units,
so a step of a multiple of 256 leaves it as it was. `WorldMoveTests` moves a thousand blocks,
sixty-four mesh entities, a lamp, a reflection probe and a burst of particles by 4,096 at Low and
High, the field's still meshes kept and none built again, and the frame after reads as the frame
before.

`LightExtract` copies every `Light` entity into the render world, and `LightingUboPrepare` packs up
to 16 into one uniform buffer per frame, which `ModelRenderer` binds as a second descriptor set from
a ring of one per frame in flight. The set's images, seventeen of them, are bound apart from two
samplers they share, one blending and one reading the nearest texel, since Metal allows a stage
sixteen samplers and a combined image sampler counts as one, so the model pass's fragment stage
reads seven with the material's five maps and a program's shader has nine left. The device reads its
limits of samplers and images a stage when it starts and refuses a pipeline past them with a
sentence of the counts (`GraphicsDevice.Limits`), where the driver would draw nothing, and a test
holds every built-in shader to sixteen. A `Light` is a kind (directional, point, spot or ambient), a
color, an intensity, a range and a spot's inner and outer angles, and each is one 64-byte entry.
`lights.slang`, which `modelpass.slang` imports beside the set it reads (`lightset.slang`), adds
each light by Lambert's cosine, a directional light by its direction, an ambient light everywhere
alike, and a point or spot by the square of the distance, brought smoothly to nothing at its range
and cut by a spot's cone. The light that arrives is reflected by the material's metallic-roughness
model. Each light but an ambient one reflects by GGX's distribution, Smith's height-correlated
shadowing and Schlick's Fresnel, toward a camera the shader finds from the transform alone, since
the push constants have no room for its position, and scatters diffusely what Fresnel leaves, none
of it off a metal. An ambient light scatters its diffuse share and reflects the share the split
sum's table gives (below) with no environment to reflect. A light's color times its intensity is
the light a white diffuse surface facing it returns, so the diffuse term is the albedo itself and
the specular term is multiplied by pi to match. Fresnel's base, one less the dot of the view and the
half vector, is held to 0 to 1, since with a point light at the camera's own point, as a game's held
light is, the half vector is the view's and their dot rounds a hair over 1, and lavapipe takes a
power as exp2 of a logarithm, so the fifth power of a base a hair under 0 was no number and a room
lit so read 12,617 of 57,600 pixels black in specks where the development GPU read none
(`PointLightAtEyeTests`).

The pass lights in linear space. Frames and render targets stay UNORM and hold sRGB-encoded bytes,
so the immediate pass, text and every 2D color stay byte for byte as raylib draws them. A texture
image can also be viewed as sRGB, and the model pass samples a base color through that view, so
the sampler decodes it before filtering. A draw's color bytes are decoded in the shader, and normal
and metallic-roughness maps are read as linear, as glTF has them. A light's color and intensity
are linear. The pass encodes what it returns, and `toDisplay` does the same for a model shader of
the program's own that works out a color itself.

The sum goes through a tonemap that leaves the brightest channel alone up to 0.9, bends it smoothly
toward 1 past that, and scales the other two channels with it. A sum past one keeps its hue where a
clamp per channel turns it white, and a color below the bend is unchanged. A world with no light
entities and no environment draws its models unlit, so a color near white keeps its shade as
raylib's does. Where the curve runs depends on the view, which a flag in its lighting buffer,
`output`, tells `toDisplay` and `unlit`. The window's view, `output.y`, writes its light into the
HDR frame sRGB-encoded with no curve, carried on past 1 (`linearToSrgbPastWhite`), and the curve
runs once over the frame in the composite (§5), after the frame's blending, from the module
`color.slang` both import. A render target's view, neither flag, has eight bits to hold its light,
so its curve and encoding run at the end of the model pass. A reflection probe's faces, `output.x`,
keep their light linear.

An `EnvironmentMap`, a world resource set by `SetEnvironmentMap` from an equirectangular image,
lights a frame from all around. A Radiance `.hdr` file is read as linear floats, so a sun keeps its
brightness past white, and an eight-bit image is decoded from sRGB through a table of half floats,
an image wider than 4096 halved until it fits, which is all the CPU does. The `environment` node,
ahead of every pass, uploads the image of a map it has not seen with its mips and filters it on the
GPU (`GraphicsDevice.RecordEnvironmentFilter`) with the stages a reflection probe's capture goes
through, below. `env_gather.slang` resamples the image into a source cube twice the target's width,
each texel averaging four samples read from the image's mip whose rows are as far apart as the
samples, and into the sky cube. The image's own mips would weigh a row by its length, which near a
pole holds one direction many times over, where a cube's texels differ in solid angle by a factor
of about five at most, so the source's mips weigh each direction by what it covers and a light at
the zenith is spread as one on the horizon is. The target is a half-float cube with faces 64 texels
wide, mip 0 for a mirror and each mip after for a roughness of `mip / (mips - 1)`, by GGX
importance sampling with the eye along the normal (Karis's split sum), each sample reading the
source at the level its solid angle covers. The model pass looks the mirror direction up at the mip
for the surface's roughness, weighted by the split sum's table, and lights the diffuse share by the
image's irradiance, both darkened by occlusion. The irradiance is the source projected onto the nine
spherical harmonics of bands 0 to 2, each band scaled by its share of a cosine lobe (Ramamoorthi and
Hanrahan), so a surface takes the light of the whole half of the sky it faces. The cube is set 1's
binding 2, a black cube when there is none, the irradiance a storage buffer at binding 14, zeros
when there is none, and the lighting buffer carries the map's intensity and its last mip. With a map
set models are lit by it, whether or not there are light entities.

The filter writes a second cube for the sky, at a quarter of the image's width a face up to 512
texels, resampled with no prefiltering, at set 1's binding 3. `DrawSkybox` records a model draw
of a cube around the camera with `sky.slang`, which looks the sky cube up along the way from the
eye through each pixel and sets its depth a millionth inside the far plane, so whatever else the frame
draws is in front. The draw goes through `toDisplay` and the curve like a reflection does, and is
left out of the shadow map (`ModelDraw.CastsShadow`).

A day sky given air (`SkyDay.Atmosphere`) has no image on the CPU. Its map
(`EnvironmentMap.FromAir`) names the Atmosphere module's air, the way toward the sun and the sun's
light outside the air times the camera's pre-exposure, and the filter draws its image on the GPU
ahead of the gather (`GraphicsDevice.RecordAirSky`), its mips blitted after. The Atmosphere module
makes the air's tables once for each air on the CPU (`SkyLight.Tables`), each lane of three of its
wavelength bands its transmittance by height and zenith in 256 by 32 cells, its light scattered more
than once by height and the sun's zenith in 128 by 32 as logarithms, and its row of the sky's light
on a level ground, which the filter puts in one buffer (`AirTables`), and each texel of the image of
1,024 by 512 is the module's march of 48 steps along its way from the ground as its README gives it
(`atmosphere.slang`), the sun's light scattered toward the eye once by the molecules' and Cornette
and Shanks's phase functions and more than once from the second table, and the ground's where the
way meets it, lit by the sun through the air and by the sky, each lane's light turned into linear
sRGB by its own matrix. So the sky cube's texels read within 0.17% of the module's luminance along
their ways and the irradiance within 0.15% of the module's sky projected onto the nine harmonics
(`AirSkyTests`), the same nine putting a level floor 1.9 to 6.0% over the module's own integral of
the sky, since they take in a little of the ground below the horizon. The drawn sky, the light from
all around and the sky the field's rays meet are that one image, and the sun's disc is added by
`sky.slang` alone, at the disc's luminance through the air, its light at the ground over the
module's disc of 0.533 degrees (`Sun.DiscLuminance`), fading as its middle crosses the horizon by
the share of the disc above it (`Sun.DiscShare`), so the light from all around holds no sun the
directional light also gives.

At night the same draw adds the moon, the stars and the Milky Way by their luminance from the Sky
module (`DaySky.Night`). The moon stands on the sun's path behind the sun by the clock's elongation
(`SkyClock.MoonPhase`), at the equator as the day sky's sun is, its disc the module's 0.518 degrees
across, its sunlit part at `Moon.LitLuminance` for its phase angle through the air along its way and
its dark part at the earthshine, the terminator found on the sphere the pixel sees. Once the sun is
12 degrees down the light is the moon's, `Moon.At` through the path the sun's light takes
(`DaySky.AirLightAt`), and the sky's image adds the module's night luminance under it, 2.26e-4
candelas a square meter in the module's color of the night sky (`AirSky.Night`). The Bright Star
Catalogue's 9,096 stars go to the GPU once as a storage buffer sorted into a cube of 32 cells a side
(`DaySky.StarGrid`), and `sky.slang` sums each star of the pixel's cell and the eight about it on
the same face as a Gaussian 0.8 of the pixel's angle across holding its illuminance, the band's
profile under them (`Night.GalaxyLuminance`), both dimmed by the air's optical depth at the zenith
over the sine of the height, held at twenty times it. A star within a pixel of a face's edge loses
the part of its spread across it. The pixel's angle is the longer of its two steps and a star's
angle from the pixel's way the chord between them, where the length of `fwidth` had made the pixel
1.4 to 1.9 times its angle and `acos` of the ways' dot had given the angle in steps of 3.5e-4
radians, a third of a pixel 4 degrees across. Sirius lands on a frame 4 degrees high with 0.9991 of
the illuminance its magnitude gives through the air and 0.1683 of it in each of the four pixels
about its corner, a Gaussian of 0.8 of a pixel giving 0.168, and the moon's middle within 5% of its
luminance with its disc its half degree across (`DaySkyNightTests`). The sky's draw carried no
storage buffer at first, so the model pass bound its stand-in of 16 bytes in the stars' place, and
with no robust access the cells' ends read past it ran loops long enough to lose the device on the
development GPU and drew no star on lavapipe, which reads zero there. Each read is still held within
the stars, as a guard.

scenes_sponza's metered night reads black but for the moon. On the 26th day at 2:00 the moon stands
79 degrees up, its phase angle 21 degrees, and its light is 0.167 lux as the module gives it
(`DaySky.AirLightAt`), but the meter takes each texel's luminance as at least 1/4096 of the frame's
light so black does not pull its mean to minus infinity (`exposure.slang`), 7.5 candelas a square
meter at the example's EV 14.64, and exposes any night as one that bright, a floor returning 0.4 of
the moon's light at 1/350 of it and the moonless sky's 2.26e-4 candelas a square meter at 1/33,000.
The frames lifted 8 stops show the stars and the moonlit floor.

A `ReflectionProbe` entity, which `CreateReflectionProbe` makes, is a box whose surfaces reflect
what is around its middle rather than the environment map. `ProbeNode`, after the window's shadow
and before its passes, captures the first probe out of date, one face a frame. The window's batches,
or the first render target's when the window draws no meshes, are drawn through six views of a right
angle from the probe's middle into half-float render targets of 64 texels (`ModelRenderer.Draw` with
a view-projection pushed in place of each batch's), lit by the window's lighting buffer with its
output flag set, so the light stays linear and as bright as it was drawn, cleared to the window's
clear color in linear light. The frame that draws the sixth face filters them on the GPU after it
(`GraphicsDevice.RecordProbeFilter`), so a capture costs that frame's work and nothing is read back.
`probe_gather.slang` fills a cube of faces 64 texels wide, each texel reading the face that looks
most nearly along it through that face's own view-projection, and `probe_mips.slang` makes its mips,
each texel the average of four. `probe_prefilter.slang` writes the probe's cube of faces 32 texels
wide (`FilteredCube`), mip 0 for a mirror read from the gathered cube's level of the same width, and
each mip after by GGX over 64 samples, each read from the gathered level its solid angle covers, as
the environment map is filtered. `probe_irradiance.slang` projects the gathered cube's level 16
texels wide onto the nine harmonics in one group of 64 threads, into a storage buffer of the probe's
own. A source cube of each width is made once and shared by every filter. A probe is captured twice,
the second time with the first bound, so the metal in its room reflects the room in the capture
rather than the sky. A probe whose map is of an earlier placement or of lights since changed gives a
capture no light, its intensity 0 in the capture's lighting buffer, so its first pass sees only the
lights and its second bounces that. `ReflectionProbes.Sync` keeps the lights that reached each box
when it was last asked for, and asks again when one is added or removed, grows or dims by a quarter,
turns color, or moves a quarter of a unit or turns past eleven degrees, so a lamp switched off is
seen and a flickering one is not. A probe whose `Refresh` is above 0 is captured again that many
seconds after each capture, one pass with the last bound, while what it is wanted as stays, so it
stays ready, and a capture a placement or a light needs goes before a refresh, the refresh of the
probe captured longest ago first. Four probes with a capture, those whose boxes come nearest the
camera, are bound at set 1's bindings 5 to 8 and their irradiance buffers at 10 to 13, and the
lighting buffer carries each one's middle, intensity, half size and last mip after the
environment's. A surface in a box takes its reflection and diffuse light from the smallest box
holding it, the reflection looked up where the reflected ray leaves the box (box projection), and a
surface in none keeps the environment map.

A `ReflectionPlane`, a world resource `SetReflectionPlane` sets, is a plane whose glossy surfaces
mirror the scene as the camera mirrored in it sees it. `MirrorNode`, after the probes and before the
window's scene, draws the window's batches again through the window's view-projection mirrored in
the plane and turned upside down, which keeps each face's order of corners, with its depth row
replaced by the plane scaled to put the frustum's far corner at depth 1 (Lengyel's oblique near
plane), so what lies under the plane is clipped rather than mirrored up through it, and a batch
wholly under it is culled by that near plane before it is drawn (`ModelRenderer.Draw` with `depth`).
They are lit as a probe's faces are (`ModelRenderer.ProbeCaptureLights`), by the window's lights and
shadow maps with no screen's probes, ambient occlusion or traced reflection, into a half-float
target at half the window's size with a depth of its own, cleared to the window's clear color in
linear light, the particles drawn over them, and the picture is copied into an image with its mips
(`GraphicsDevice.RecordPlanarReflection`) at set 1's binding 38, white where no plane is drawn. The
lighting buffer carries the plane, the image's last mip, how far off the plane a surface still takes
it, and one over the window's size. `mirrored` in `lights.slang` reads it at the pixel's place
turned upside down, at the mip `min(lastMip, 6)` times twice the roughness, all of it on the plane
and none a tenth of a unit off it or with the normal more than 26 degrees from the plane's, and the
model pass lays it over the traced or the probe's reflection by that share, faded out from a
roughness of 0.25 to 0.5 as the trace is. Nothing is drawn while the eye stands under the plane, nor
for a render target or a probe's faces. Its pipelines are made on worker threads the first time it
asks for them (`PipelineCache.GetOrBegin`, `ModelRenderer.Draw` with `waitless`), the batches still
waiting for theirs left out and the window reading none of the view until a frame draws it whole
(`MirrorRenderer.Whole`), so the frame a plane is first set in waits for no compile. With the
driver's cache and the program's own both empty, the voxel game's first turn to its water took 4.6 s
of the wall clock where 26.8 to 30.2, 3.6 s of it the window's own pass compiling the water's
pipelines. In `shaders_reflections` the `mirror` node takes 0.046 ms of the GPU at 800 by 450 with
global illumination off and 0.27 ms at 1920 by 1080 at `High`, and 0.11 to 0.16 ms of the CPU.
Summit has no water, and with a sea of roughness 0.05 added at a height of -0.5 for the reading it
takes 0.10 ms of the GPU at 960 by 540 and 0.16 ms at 1920 by 1080 and 0.15 to 0.17 ms of the CPU,
the frame 1.23 to 1.25 ms without the plane and 1.35 to 1.38 ms with it. In the voxel game's cherry
grove at seed 1, 2,241 draws, it takes 1.3 to 1.7 ms of the GPU at 800 by 450 and 1.5 to 2.1 ms at
1920 by 1080 over the grove, 2.2 to 2.8 ms looking along its river from four blocks over the water,
and 3.7 to 4.1 ms of the CPU, which the window's depth pass takes for the same draws (4.1 ms), so
the frame, bound by the CPU, takes 3 to 5 ms longer. Before the batches under the plane were culled
the CPU took 4.5 ms, the sections under the river being few beside the land over it.

The first directional light with `CastsShadows` set casts the frame's one shadow, in three cascades.
`ShadowFit` cuts each view's camera out to 150 units into slices ending at 12, 45 and 150 units, or
out to the distance `SetShadowDistance` puts in `ShadowSettings` in the same proportions, and fits a
tile of a depth map two tiles on a side, 2048 texels a tile unless `SetShadowMapSize` puts another
size in `ShadowSettings`, to the sphere around each, so the near slice spends its texels on a few
units and the far one on many. Each is moved in whole texels so the edges of shadows hold still as
the camera moves, and reaches four radii further toward the light for casters above the view. The
cascades are fitted in places, to each camera's view as it is pushed from its eye against the
frame's origin, and the texels they are moved in lie in world numbers, the origin's place within a
texel in the light's view added before the snap and taken after (`RenderOrigin.Phase`), so a
cascade far out has the texel it has at the world's origin and holds still as the origin steps; the
spot and point lights are fitted from their places, and every shadow's view and projection takes a
place against the origin as fitted (`FrameShadow.Origin`), pushed and read as it is. Ten
spot lights with `CastsShadows` set draw into the fourth tile, ranked by what they matter to every
camera the frame draws meshes through, the window's and each render target's. Those whose reach
(their range around them, or the shadow distance for one with none) a camera's frustum holds come
first, then those whose light reaching an eye is greatest, their brightness over one plus the square
of how far their reach is from it, times the share of that camera's picture their reach covers, its
box put through the camera and held within the picture, the whole of it where the box reaches round
past the eye (`LightingUboPrepare.Rank` and `Share`), the most of any camera, then those whose reach
comes nearest one. So a lamp lighting a wall across the view keeps its shadows over a brighter one
lighting a corner of it, at no cost that can be read, `prepare.LightingUboPrepare` in `./e3d command
profile` taking 0.010 ms in Wick's first doorway and 0.017 to 0.020 ms in Manor's hall with the
share and without. The tile is the whole of it for one, a quarter each for up to four, and past four
a quarter each for the first two and a sixteenth each for the rest, in its lower half
(`ShadowFit.SpotTileArea`), each through a perspective projection from the light as wide as its
outer cone and as deep as its range, or the shadow distance for a light with none. A shadowed spot
light carries its slot, counted from one, in its cone's third component, as a point light does, and
its projection and texel width ride in the lighting buffer. `ShadowNode` clears the map once and
draws the window's meshes into each tile in use, before the window's passes, with `shadow.slang`'s
vertex stage and no fragment stage, through a depth-only pass (`GraphicsDevice.CreateShadowMap`). A
render target that draws meshes has cascades fitted to its own camera and a lighting buffer of its
own (`TargetShadows`), and `TargetsNode` draws the map for it before its pass, so a split screen
drawn into two textures shadows each view. Views whose cameras are near enough share one set of
cascades fitted to all of their cameras (`ShadowFit.FitCascades` over several), each joining the
first group whose first cascade fitted to all of it is no more than a quarter wider in its texels
than any member's own (`LightingUboPrepare.SharedTexelGrowth`), so a view reads its shadows from the
shared map as from its own, and a group drawn one after another draws the map once, by its first
view with that view's meshes (`ModelRenderer.ShadowMapsDrawn` counts the draws). With no sun every
view's map is the same and all share it. Sumo's two views, facing each other across the ring, share
theirs, and its render textures take 0.35 to 0.37 ms of the GPU in `targets` where they took 0.45,
and a view of that layout differs from itself drawn alone at 77 of 28,800 pixels, along its shadows'
edges (`SharedShadowTests` holds two near views and two far apart to their own). The window's map is
drawn after every target, where it shares none with the last of them, and the point lights' faces,
the same from every camera, once a frame. Each view draws its own batches and instances, which its
model pass draws after it, reading each instance's world matrix, color and cutoff, and each tile and
face pushes its light's view-projection, so the frame's instances are written once for both passes.
A batch is gathered by the kind of shadow its draws cast as well, none, solid or masked, and a
masked one is drawn with `shadow.slang`'s fragment stage and its maps, which cuts it out below its
cutoff as the model pass does, so its shadow has its holes. A blended draw that is clear anywhere is
drawn the masked way too, its fragment stage keeping a texel where its alpha passes a threshold that
interleaved gradient noise spreads over the texels, so the sixteen samples the model pass weighs
give a shadow as dark as the surface is opaque. The map is bound at binding 1 of the lights' set, beside
the cascades' matrices and texel widths in the lighting buffer, and the white texture takes its
place in a frame with no shadow. The shader takes the nearest cascade whose tile holds the point, a
little inside its edge, moves the point off its surface by a texel and a half of that cascade along
its normal turned to the sun's side (`litSide` in `lights.slang`), and weighs the sixteen
comparisons of the four by four texels around it bilinearly by where the point lies among them,
three texels' worth, so the comparison ramps across each texel. A two-sided face lit from its back, as a plant's thin wall is, has its normal facing away
from the light, and moved along it as given the point went behind the face as the light sees it, so
the face shadowed itself in speckles and stripes. In a field of wheat's walls a block tall under the
voxel game's sun at ten in the morning, 56 degrees up, the walls' light spread 0.149 of its mean
within each wall against 0.053 in a path-traced reference, read as each wall's standard deviation
over its mean at High at 800 by 450 and weighted by its pixels, and turned to the light's side
0.054; a step toward the light for a face the sun grazes, tried beside it, changed nothing more. A
test's wall lit from its back reads 0.4403 as its twin lit from its front does, where it read
0.1909, spread 0.298 of its mean. The voxel game's plants, whose shader reads the shadow through the
same lookup, are the first to gain. A spot or point light's lookup turns the normal to its lamp's
side the same way. Across the outer fifth of a tile the next cascade is read as well and blended in,
so the shadow's softness changes over a band where one cascade gives way to the next, and past the
last cascade's band the shadow fades out rather than ending at a line. A spot light's texels widen
with distance from it, so its offset grows with that distance. A model shader with a vertex stage of
its own casts the shadow of its mesh as it was before that stage moved it.

**The comparisons weighed bilinearly, read on 2026-11-02.** Compared at the nine nearest texels the
shadow stood still across each texel and stepped at its side. On a face the sun grazes, as the
arches of Sponza's atrium at noon, whose light runs nearly along the face, a texel spans some seven
pixels, and the edge stood in stairs that changed their pattern in flight as the face passed from
one cascade to the next. Weighed bilinearly at sixteen, the stairs ramp, and a wall's shadow on a
floor under texels of some eight pixels, a map of 256 texels a tile, steps by 8 levels between
neighboring pixels at most where it stepped by 72, of a drop of 146 across the edge
(ShadowEdgeTests, `.github/assets/readings/2026-11-02-item-188-shadow.webp`).

**A wall the sun grazes against the reference's direct light, read on 2026-11-08.** A white wall at
a roughness of 1, the sun 45, 70 and 80 degrees from its normal and the eye 5, 15 and 40 units off,
in the first and second cascades, is read against a path-traced reference of the sun's direct light
alone (bounces 0). From 5 units its lit part reads within 0.4% of the reference at each angle. With
the sun's shadows and without them its lit part reads alike to 0.13% at 45 degrees from 5 units and
to 0.04% at every other angle and distance, so the map does not shadow the face it grazes, and an
overhang along the wall's top holds the band it shades at 0.008 to 0.016 of the lit wall's light
from 5 units where the reference holds none. From 15 and 40 units the wall reads 21% to 2.3 times
over the reference with the sun's shadows and without them alike, the light past the probes' reach
that a wall takes from a ground of its own color (`distantSun`), 0.308 at 80 degrees from 40 units,
which a wall standing over no ground lacks. In Sponza at 8:00, the sun some 30 degrees from the
faces facing +x and 87 degrees from those facing +z, a texel of the map spread some nineteen times
its width along the second, with the sky's light, the lamps and global illumination off, the insides
of the sunlit patches read 0.880 to 1.012 of the sun's direct light on the faces facing +x and 0.554
to 1.357 on those facing +z. Without contact shadows they read alike, and without the map, its reach
a unit and no fill, the first read 0.1 to 1.3% higher and the second 0.8 to 5.3%, so the map holds
back up to a twentieth of a grazed face's sunlit light. The rest of each face's difference stands
without the map, in the shading, where the frame bends the normal by the stone's normal maps and the
reference takes the face's own, not read apart here. The offset of a texel and a half along the lit
side's normal and the depth bias of 0.0005 of the depth range stand (`gi.reference`, `gi.compare`).

**Sponza's grazed faces without their normal maps, read on 2026-11-08.** `gi.normals off`
lights every face by its own normal and leaves the materials' normal maps out, with global
illumination on or off (the fourth bit of the lighting buffer's `screen.w`). In Sponza at 8:00,
against the sun's direct light as above, the insides of the sunlit patches on the faces the sun
grazes, facing +z, read 0.914 to 1.086 where with their maps 1.064 to 1.357, the balcony's block 76
1.086 where 1.357 and block 34 0.994 where 1.198, and the balcony's view 0.993 where 1.161, so their
excess is their normal maps' bumps catching a sun 87 degrees from the face, which the reference,
taking each face's own normal, has none of. The faces toward the sun, facing +x, read 0.889 to 1.121
where 0.880 to 1.116, the most lit three 0.906, 0.889 and 0.897, so their shortfall is not the
maps'. A copy in the reference takes its material's color times its texture's average over the whole
image, where the frame takes each pixel's, which a face showing a darker part of its texture than
the whole reads as a shortfall, not read apart here (`gi.compare`).

**Sponza's faces against a reference that reads the textures, read on 2026-11-08.** With the
reference taking each copy's texture and normal map at each point it meets, read against the sun's
direct light as above in the insides of the sunlit patches the reference without textures marks, the
faces toward the sun read 0.903 to 1.068 of it where they read 0.880 to 1.116 against the copies'
average colors, the atrium's block 82 0.946 where 0.891. The faces the sun grazes read 0.978 in the
arcades and 1.013 in the lookup where 1.064 and 1.087, and without the frame's normal maps 0.840 and
0.862 of the reference that has them, so the reference's maps give those faces the light the frame's
give them. The balcony's three faces along the view's top edge read 1.383, 0.740 and 0.749, their
insides a few hundred pixels, at 1920 by 1080 no nearer, where the frame's sunlit patch and the
reference's part on faces 87 degrees from the sun, recorded and not read apart. Over the stone the
frame and the reference part pixel by pixel in a speckle, the frame's textures filtered to its
pixels where the reference reads them whole, which evens out over a face (`gi.compare`).

Past the last cascade a fill cascade reaches on to the camera's far plane (`ShadowFit.TryFitFill`),
which `SetShadowFill` turns off and the cascades' count leaves out. It is fitted as the others are,
to the sphere around the views' slice from the shadow distance to their far planes, and is fitted
none where every far plane comes first or a projection has none. Since the map's four tiles are
taken, it is drawn into a depth image of its own of one tile, after the map and with its pipelines,
and bound at binding 37 of the lights' set, the white texture in its place where a view has no
fill. The lighting buffer carries its matrix and its texel's width in the slot after the counted
cascades', a width of 0 saying there is none, and `lightReaching` reads it as the cascade after the
last, which gives way to it across its outer fifth as to the next of its own. Through `Camera3D`'s
45 degrees at 16 by 9, its far plane of 4,000 units and the shadow distance of 150, its texels are
3.8 units wide where the last cascade's are 0.11, and its depth bias, the same 0.0005 of the depth
range as each cascade's and so about three of its texels, is 11.7 units, so a caster lower than
that leaves no shadow in it and the fill shadows the land with its hills and buildings. The
share of the point the map holds that the contact shadows past the map's reach are taken by counts
the cascades alone, falling to 0 across the last one's edge whether the fill reads on past it or
not, so those contact shadows go on over the fill's coarse texels. A test holds a square's shadow
on a wall at twice the shadow distance with the fill and none without it.

The fill leaves out the casters no reader takes it from (`ModelRenderer.FillCut.cs`). A point reads
the fill only where the last counted cascade does not hold it alone, past the square of 0.796 of its
tile's half width or before or beyond its depth range, and each read moves the point a texel and a
half of the map it reads off its surface. A reader past the square, moved for the fill, lies no
further inside it than the difference of the two moves, and its taps reach two of the fill's texels
further, or 25 under a sun with a width, so the square shrunk by both and by a sixteenth of each
texel, for the rounding of the GPU's sums, holds no point the fill is read for. Where every surface
any view of the frame may draw lies wholly past the whole square or within the cascade's depth
range, the fill's pass tests each caster's box against the shrunk square's four planes as against
its frustum's planes, and leaves out each instance, and each part of a mesh drawn in parts, that
lies inside them. The whole square is held and not the shrunk one, since a surface between the two
may read the fill with taps that reach into the cut. The surfaces are the boxes of every instance
and part of the window's batches and each render target's, gathered once a frame before any view's
cull, so the probes' faces and a mirrored view count without being listed, each grown by the field's
widest cell, which `groundReachedPlaced` moves a point by, a texel and a half of the cascade and the
reach a program's shader said with `SetShaderLightReach`, and a box that fails is tested again in
its groups and runs. A batch with no box, one drawn by a program's shader that said no reach, and a
lit particle draw the fill whole that frame, and a draw made for the shadows alone and the engine's
sky, whose shader reads none of the light, are no surfaces. Through `Camera3D`'s far plane of 4,000
units and the shadow distance of 150, the cut square reaches about 76 units either side of the last
cascade's middle, and under a sun with a width the fill's margin of about 101 units is wider than
the square, so the fill is drawn whole there at those settings. At Sponza's view 1, door and gallery
at 1080p on the development GPU, the cut leaves out 49%, 2% and 31% of the fill's 3,746,852
triangles, and the fill takes 0.21, 0.41 and 0.33 ms where it took 0.40, 0.41 and 0.44 ms, the
door's square the smallest since its fill's texels are the widest. Five tests hold the frame pixel
for pixel with the fill cut and drawn whole, a pole in the middle of the last cascade, the same
under the engine's sky, a box past its far plane, a mesh drawn with a program's shader before and
after it says a reach, and a steep face before the near plane under a sun with a width.

**The sun's width, read on 2026-10-26.** `SetShadowSoftness` gives the sun a width across in
degrees, carried in the lighting buffer as twice the tangent of half of it, the edge's spread per
unit of a caster's height over a point, after the environment's light. Where it is set, each cascade
is read as percentage-closer soft shadows read a map (`penumbra.slang`). Sixteen depths on a
golden-angle disc search for what lies in front of the point over the width a caster at the
cascade's near plane would spread the sun to, held to 24 texels either side; where they find none
the point is lit, where all sixteen find one it lies in the shadow's core, and between, sixteen
bilinear comparisons are taken over the width the found casters' mean depth spreads the sun to, a
texel at least, the disc turned by a hash of the point. Each tap is compared with the surface's own
depth there, its slope across the map solved from its normal and the cascade's rows and held to that
of a surface 80 degrees from the sun, so a wide edge on a slope does not shadow the slope, and the
taps stay a texel and a half inside the tile. A pole 5 units tall under a sun 45 degrees up has its
edge between a quarter and three quarters of the light 0.04 units across at its foot and at its tip
with no width, and 0.08 and 0.24 at 3 degrees (`ShadowSoftnessTests`); read over twice the sun's
spread, as first written, the foot's was 0.14. With no width the cascades are read as before and the
bounce rooms and the voxel game's grove draw as they did. At the sun's 0.53 degrees the bounce
rooms' scene pass took 0.04 to 0.06 ms more at 800 by 450 and 0.25 to 0.41 at 1920 by 1080, and the
grove at 1920 by 1080 takes 7.4 to 7.9 ms at Low where 6.5 to 6.7 and 8.0 to 8.4 at High where 7.3,
the same at 3 degrees, most of it the search at every point the sun reaches; the way out in the
shadow's core took 0.2 to 0.3 ms off it.

What looks like faces fighting in a sunlit scene of the voxel game is the sun's map read where it
is coarse or where a face shadows itself, and global illumination has no part in it. In a flat
world at ten in the morning at 1280 by 720 at `High`, a field of wheat, whose thin walls are
two-sided and masked, carries speckled stripes of dark and light that move as the eye turns, the
walls shadowing themselves, and a pond beside it takes the wheat's shadow in square steps, the grid
of eight texels a block the game chooses for its shadows. Both stand as they were with global
illumination off and go with the sun's shadows off, and no face of the game's blocks, its water or
its leaves fights another. The pattern the screen's probes leave on the grazing floor of
`shaders_bounce_rooms`, rows of scallops at their tiles, reads under a level of sRGB light, seen
only with its contrast stretched.

Twelve point lights with `CastsShadows` set, chosen and ranked the same way, shadow everything
around them, each in six faces, a little wider than a right angle so the nine comparisons near a
face's edge stay on it. The first four have faces of a quarter of a tile, 512 texels by default, a
layer each, and the other eight half that, four faces to a layer after theirs
(`ShadowFit.PointFaceArea`), 36 layers in all, with each comparison kept inside its own square. The
faces are layers of a second depth image, each layer cleared once and drawn with the faces it holds, with the
shadow pipelines and sampled as an array at the lights' set's binding 4, and their views and
projections ride in the lighting buffer after the lights, in the order +X, -X, +Y, -Y, +Z, -Z. A
shadowed point light carries its slot, counted from one, in its cone's third component, and the
shader picks the face by the axis the point lies furthest along, which is the face whose view
holds it, so no cube map's conventions have to agree with the matrices. The image is moved to the
layout it is sampled in when it is made, so its layers can be bound before any is drawn, and until
a point light casts a shadow a stand-in of two texels is bound in its place.

### The scene's distance field

`SetSceneField` builds a signed distance field of the meshes drawn into the window that cast
shadows, in cascades of 64 cells a side around the window's eye, each twice as coarse and as wide
as the one before, for the passes that need to know what the window's depth does not hold
(`SceneFieldRenderer`, `GraphicsDevice.SceneField`). The cascades lie one after another along z in
one 3D image of half floats, which every pass binds once with a uniform buffer saying where each
lies (`scenefield.slang`). A cell holds its distance to the nearest surface in world units, below
zero behind a face of a mesh that is not double-sided, exact within four cells and held at four
beyond, so a trace through it steps at least that far through open space.

A far cascade past the counted ones, which `SetSceneField`'s `farCascade` asks for and its count
leaves out, lies last in the image, 64 cells a side as each is. Its cells are as wide as reaching
that distance ahead of the eye from its lead takes, held to the window's camera's far plane, at
least twice the last counted cascade's and rounded up to a sixteenth of that, so a far plane read
from the camera's matrix gives the same cells each frame (`SceneFieldPlan.FarCellFor`). The uniform
buffer's counts give its place in their fourth component, and nine cascades fit. It is planned,
built and stamped as the others are, under the cascades' and the triangles' budgets, the finest
first. Global illumination gives it a cascade of probes after those the quality traces, as many
directions as the cascade before it, standing in it where each other stands in the field's cascade
of its number (`cascadeAt` in `scenefield.slang`, `SceneFieldPlan.CascadeOfProbes`), so at `Low` with
four counted cascades its probes follow the second's. The far cascade is read only by a ray that
leaves the counted cascades. The cascade before its probes traces as the last does, on to the far
cascade's diagonal, its rays meeting the far cascade's cells only once they have left the counted
ones and bringing the sky where they meet nothing, and the merge takes nothing above it. The far
probes give their light to the pixels past the counted cascades alone, the last counted cascade
fading into them no more across its band (`fadesOn` in `cascades.slang`). The far cascade holds a
wall thinner than a cell as thin as the last counted cascade holds one,
where half its own cell, 37 blocks at the voxel game's far plane, held the flat world's ground of
four blocks as a slab rising past the eye. Merged from the far probes, which stood in that slab, the
cascade before them took their light over its own sky and their share of the sky in place of its
own, and the voxel game's play check's glass frame read 168, 157, 106 with the far cascade at the
far plane where 185, 167, 126 without it, its red wall 139 where 154, in sRGB levels at an exposure
of 1; with both mended they read the same either way. The bounce rooms' grazing floor at `Low` with
a far cascade read 0.108 of its light from its reference, 0.069 since, and their other views alike
within 0.007. Seed 1's deep cave reads the same with the far cascade and without it, its tops 90
blocks ahead 9, 13, 18 at High, which is the game's fog alone, 0, 0, 0 with the fog off, since no
cascade's light reaches them. At seed 1's cherry grove at 1920 by 1080 the far cascade costs the
scene pass 0.2 to 0.3 ms and global illumination 0.25 ms, 8.0 to 8.3 against 7.8 to 8.0 and 2.6
against 2.4, as it did before the mend. A probe
of the first cascade facing a black wall 40 units off, past two counted cascades of 0.15, read 1.14
of a sky of pi where it read 3.14 without the far cascade (`GlobalIlluminationTests`). On lavapipe,
by `./e3d command profile`, the Cornell box's field at its three cascades and a far one to the far
plane took 27.0 MB in place of 21.5 and its probes 8.68 in place of 6.04, global illumination 263 to
282 ms in place of 222 to 231 for a third more rays, and a frame building two cascades 17.4 ms in
place of 17.1. Ore's at its four cascades of half a block and a far one to 384, cells of 8, took
32.5 MB in place of 27.0 and its probes 11.32 in place of 8.68, global illumination 509 to 532 ms in
place of 445 to 460 for a quarter more rays, and the field's builds 61 ms a frame in place of 66, the
same within the noise.

The far cascade's probes trace a quarter of them a frame, two of their eight layers along z in turn,
each part's rays' light kept until its turn comes again and the merge and the gather taking them
whole each frame, and all of them on a frame the far cascade moved, whose probes' light of the
frames before lay elsewhere (`FarParts` in `GraphicsDevice.GlobalIllumination.cs`). Read by a GPU
mark after each dispatch in a scratch build, the voxel game's far cascade cost the frame at 1920 by
1080 2.1 ms at seed 1's cherry grove at Low and at High, and 1.0 and 2.1 ms in its deep cave. Its
probes' rays took 0.55 to 0.75 ms of it and their gather 0.11 to 0.15, the cascade before them
carrying its rays on to the far edge 0.14 to 0.38, the screen's probes' trace 1.0 in the cave at
High and 0.09 at the grove, and the scene pass's judgment of thin walls in the far cascade's cells
0.45 to 0.74 in the grove. A quarter a frame, global illumination takes 0.4 to 0.47 ms less there,
3.96 ms against 4.43 at the grove at Low and 7.44 to 7.51 against 7.85 to 7.89 at High, and the
cave's picture with the far cascade on reads a mean of 0.0010 and 0.0001 of 255 at Low and High as
before, where 2.18 and 0.42 without it (`./e3d command profile` over 300 frames on the idle
development GPU on the power-saving profile, `GlobalIlluminationTests`).

The screen's probes stand in the counted cascades alone, the light beyond a ray that ends past them
still read from the far cascade's probes, and a surface past the counted cascades takes the far
cascade's world probes in the model pass as every surface does at Low, the screen's probes' hold
fading across the last counted cascade's band (`screenHold` in `lights.slang`). A pixel in the far
cascade is not judged by a wall thinner than a cell (`byThinWall`), its cells as wide as its reach
makes them and wider than every wall of a world of blocks, where the judgment read the field about
eight times a far pixel and marched to the probes at most of them. At the cherry grove the frame
takes 15.94 to 16.23 ms at Low where 16.72 to 16.94, and 19.24 at High where 20.06 to 20.10, the
scene pass 10.65 to 10.80 ms where 11.23 to 11.39 and 10.39 to 10.45 where 10.95 to 10.98, and its
far trees' shade changes a little, 0.6% of its pixels at High apart by more than 8 levels. In the
deep cave at High the frame takes 0.2 ms less, its far walls lying inside the counted cascades, and
the far cascade still costs the screen's probes there 1.1 ms, a ray whose world probes beyond its
reach hold no light marching on through the field, as the cave's dark sends every ray. With that
march left out the trace takes 1.28 to 1.31 ms where 2.42 to 2.46, and 1.27 to 1.31 without the far
cascade. `scenes_sponza`'s eight views at 8:00 and noon read within 0.007 of before against
references traced after item 190 gave the floor its color, the door's shade at 8:00 1.762 where
1.765, each the mean of three runs that spread by 0.014 (`./e3d command profile` over 300 frames, a
GPU mark after each dispatch, `gi.compare`, `GlobalIlluminationTests`).

A screen probe's ray past its reach marches on through the field only where no world probe around
its end holds light, and where they hold light and it is dark it takes their dark. A probe that sees
none of the probes above it carries its own rays on to the field's edge, so the probes around a
ray's end hold light wherever any stand, and the march stays for a closed corridor whose second
cascade's probes all stand outside it, as those of `CascadeEdgeTests`' corridor did before item 137
placed them inside, its far end reading 0.062 of the open one's light at High under its bar of 0.12
as before. In the deep cave at High global illumination takes 4.50 to 4.66 ms where 5.61 to 5.76,
and the frame 9.48 to 9.80 where 10.59 to 10.72, its far walls as dark, and `scenes_sponza`'s eight
views at 8:00 and noon move 0.009 at most against those references, the door's shade at 8:00 1.759
where 1.762, within the runs' spread of 0.018 (`./e3d command profile` over 300 frames,
`gi.compare`, `CascadeEdgeTests`).

A cascade's corner lies on a grid of eight of its cells, so it moves only when the eye has gone that
far, and where it moves by fewer cells than it is wide, those along the three axes taken together,
it shifts, the cells it keeps moved on the GPU and the slab it brings in built alone
(`SceneFieldPlan.Shifts.cs`), and farther it is built again, as many a frame as the budget allows,
the finest first (`SceneFieldPlan`). A shift moves its
cascade with its build's last part, the slab splatted for the new corner until then into the
buffers a build works in, so the passes read the cascade where it was, and whole, until every cell
of the slab is built. Where the eye comes back before a cascade's build began, the cascade lies
where it should and nothing is built (`SceneFieldPlan`). The slab is built with the layer of kept
cells beside it, which lay outermost
with no cell past it, where a sheet's plane is found from the cells beside one. Where a still mesh
came into it or left, the cells within the band of the box around what came or went are built again
alone, from the still meshes within the band of those cells and of a cell around them, which a
cell's distance is read beside, and the rest of the cascade stays as it was
(`SceneFieldPlan.Regions.cs`). Until then a cascade keeps the place and the meshes it was built
with, which the uniform buffer says, so a pass never reads one cascade at another's place. A mesh is
still when it has been drawn the same, mesh, vertices, matrix and sides, for eight frames running. A
frame that draws the meshes the frame before did, in the same order, is read by place, each mesh
compared with the one at its place, where working each frame out whole hashed every mesh's instance
several times. In a Release build of the voxel game at eight columns, 1,836 meshes, the plan took 92
µs a frame in place of 1,600 and the field's node 0.39 ms of the CPU in place of 1.8 to 2.0, by
`./e3d command profile`. A still mesh replaced in place, by a mesh of other vertices drawn through
the same matrix where it was, as a game's section meshed again when a block is placed, stays in the
field as it was until its replacement is still, and the replacement is not stamped meanwhile, so one
build takes the one out and puts the other in, nor after it settles while a cascade around it the
budget leaves for a later frame holds the one it replaced. Stamped there as its boxes, a section of
the voxel game's ground filled the air above it in the two cascades a budget of two left, and a
closed stone room lit by one glowstone went dark for the frame eight after a block of its floor
broke and came back the next, 89 and 87% of the pixels changing by more than 8 levels in the two
frames, where only the frame of the break changes, 9% of them (`SceneFieldTests`, `voxel.flicker`).
A mesh that moves keeps its vertices and is stamped as before, and one kept for a replacement that
never settles leaves after sixteen frames. Three walls around a lamp that lights them by indirect
light alone, replaced with a block beside the lamp, read 116 on the wall before and 69 six frames
after, the walls gone from the field at once and their replacement standing in as a few boxes. Kept,
the wall held 114 to 116 until the replacement settled (`GlobalIlluminationTests`). Its triangles go
into one buffer in its mesh's own space the first time a build needs them, so a build hands the GPU
each instance's matrix and where its mesh's triangles start. The buffer is made to hold every
triangle of the build in progress, which goes on over frames under the triangles' budget, and each
mesh's open edges are found once and kept. Made for one frame's part of the build, the next part's
meshes overflowed it, and the voxel game's eye stepped a section east and back twenty times at 12
columns made it 427 times with every mesh's open edges found again, 9.5 ms of the CPU a frame. A
build clears a uint a cell to the band, then a workgroup a triangle puts the triangle in the world
and takes, for each cell within the band of its bounds, the distance to it in 1024ths of a cell
above a bit set where a double-sided triangle's nearest point to the cell lies on its rim, a bit set
where the triangle is double-sided, a bit set where the cell is in front of the face, which for a
double-sided one is the side of its plane the cell lies on, the way the face looks in eight bits,
and seven bits of the mesh's own last, from its matrix's turn and scale, its color and its
triangles (`SceneFieldRenderer.Tie`), keeping the least by an atomic minimum (`field_splat.slang`).
Of two triangles as near, as a crate on the ground, the one the cell lies behind wins, the cell
being inside some mesh, and of two meshes' faces alike in all but the mesh, as two boxes' sides in
one plane, the mesh's bits say which paints the cell, where the thread that wrote last did, which a
CPU device orders otherwise from run to run; a test draws such faces twice and reads the two runs
alike at every pixel, where Mesa 26.2.4 read 1,841 and 10,900 pixels apart in two runs of three
without the bits. The bits leave the translation out, so a mesh moved with the world keeps them and
a repaint after the move matches the words its build kept. A cell
is behind a face only within 60 degrees of straight back from it, so where an edge or a corner is
nearest, as above a pillar's rim, a face the way runs along does not put the cell inside. A cell
whose nearest point is on an edge no other triangle shares by the places of its ends
(`SceneFieldRenderer.OpenEdges`, the corner's w in the pooled triangles) is in front, so a ground
plane puts no wedge below its rim inside. A triangle of next to no area beside its longest side is
passed over, since its face turns whichever way rounding took it. `GenMeshSphere`'s last row meets
its pole at corners the rounding of sin(pi) leaves apart, and taken as faces they turned 97 to 143
of the 1662 cells within half a unit of a sphere inside, beyond the pole, where none is now
(`SceneFieldTests`). The face a cell lies straight behind, its nearest point inside the face and not
on an edge, is kept apart as well, in a uint a cell. Taken within 25 degrees of straight back, a
wall thinner than a cell standing on a floor had its bottom face, buried against the floor's top and
22 degrees off straight back from the cells along its foot, kept as the face behind them, which held
none of them, and a lamp outside a closed room of walls 0.3 thick in cells of 0.5 lit the floor
along a wall's foot inside 48% past the room's own dim lamp, where 1% now
(`GlobalIlluminationTests`). Sponza's views at 12:00 moved by 0.004 at most in the share of their
light off their references, read pixel by pixel, but the door's, which went from 0.569 to 0.529 as
its light rose from 0.640 to 0.700 of its reference's, and the gallery's, from 0.485 to 0.465, the
lion's light 0.979 where 1.003, and the bounce rooms moved by 0.004 at most, the field's build as
long (`./e3d command gi.compare`'s PFMs, `./e3d command profile`). A second pass turns the uints
into distances in both the image the meshes alone make and the one the passes read
(`field_resolve.slang`). A double-sided mesh has no inside,
and a sheet of one between two rows of cells leaves half a cell in each, which a trace steps over.
The field keeps the plane of the double-sided face a cell's nearest point lies inside of, within a
cell of its middle, in the image's other three channels, its way times two cells more than its
offset from the middle. Its way is the face's own in 32 bits, 16 along each side of the octahedron
the sphere is folded onto, which the painting pass keeps for the cell beside its code, the least
where two triangles of one sheet give the cell one code, in four bytes a cell while the field builds
(`sheetWays`, `sheetOf`), since the code's own eight bits, read at their square's middle, lean a
plane, and two cells beside each other along one sheet would hold planes standing apart where they
meet.
The probes' rays read their distance from that plane, less a quarter of a
cell, where nearer than the cells' blend (`fieldDistanceSheetIn`), so they meet a sheet from either
side wherever it lies, as the walls and floors of Manor's rooms, imported from OBJ files, need, and
two sheets two cells apart leave the space between them open, as the voxel game's crops stand. The
normal the probes are moved off a surface by and their hits are shaded with is the plane's way
toward the side a point lies on there, its own way on the plane, since the distance's gradient
cancels across a sheet (`fieldNormalSheet`). A cell a second double-sided face of another way passes
within three quarters of a cell of, as where two walls cross on a cell's side, keeps its plane too,
in an image the probes' rays read beside the field (`SheetVolume`), at no cost the voxel game's
grove reads. A cell a solid face lies as near as a sheet does, or nearer, keeps the solid's face and
no plane of its own, as the ground keeps the row of cells along the foot of a sheet that stands on
it, where light would cross the sheet from one cell's middle to the next. Such a cell takes the
plane a cell beside it keeps, where that plane passes within half a cell of its middle, as the
RadianceCascades module asks of a field's build (`seamSheet`). The light inside a closed room of
sheets on a solid ground reads 0.003 of the open ground's at `High` and 0.004 at `Low`, where it
reads 0.041 without that plane (`SceneFieldTests`), and the field's build in `shaders_scene_field`
takes 2.2 to 2.7 ms a frame with the plane and without (`field.rebuild 6000`).
Every other reader holds a sheet below zero within half a cell either side as before,
by how much of the cells around keep a plane (`fieldDistanceIn`), since the plane read in each of
the model pass's marches cost its scene pass 1.3 ms more in the voxel game's cherry grove at `High`
at 1920 by 1080 with no sheet near. A closed wall thinner than a cell may have no cell's middle
inside it either, and a cell in front of one face and less than a cell before another straight
behind it that looks the other way takes the middle of the two, less half a cell, so the wall is
held a cell thick. A wall turned from the grid still lets a little of a glow light through. Where it
stands midway between two rows of cells the field reads about 0 inside it and never below, which the
glow light's march takes for an edge grazed, and the way out along a point's normal leads through
the wall where the point faces it. In cells of 0.25 at `High`, behind walls of 0.1 to 0.4 halfway to
a lamp ten units off, turned by 9, 17 and 45 degrees, a face reads over 0.0004 at 51 of 108 places.
The most is 0.0125 behind walls of 0.1 and 0.2, 0.008 behind 0.3 and 0.0001 behind 0.4, where 0.024
to 0.026 arrives with no wall and a path-traced reference reads none behind one. Where the way to
the lamp crosses a wall 0.216 thick at a slant, the march lets 0.229 of the lamp by, since the step
across the way toward the nearest face leaves the wall mostly through its thickness, 0.185 long. The
way out read along the wall alone stops it and takes the scene's pass up to 3.8 ms longer, so the
march keeps the shorter step. A level slab of 0.1
to 0.8 over a floor lets none through. The faces of a box's edge, which meet square, are not taken
for a wall. It took a
cascade's build in `shaders_scene_field` from 0.44 ms to 0.46 on the GPU (`field.rebuild 4000`,
Release). A cell outside every surface whose neighbors along two axes lie inside one, while the cell
across the diagonal from it lies outside and no nearer a surface, is held inside at its distance
(`pinched` in the module's `rc_field_code.slang`). The cells about an edge two blocks meet along
make that pattern. Between the four cells about such an
edge the distance never fell below zero, so in the voxel game's room of stone whose wall steps a
block over halfway, its halves meeting along one edge, a march from the floor east of the wall saw
half of a glowstone west of it through the edge, and the floor about the edge's foot read 21 sRGB
levels at 1280 by 720 at `High` with the screen's probes left out and 20 with them, where a
path-traced reference reads none and the edge closed by a block 2 and 0; held inside, it reads 2 and
0 (`GlobalIlluminationTests`). A room's corner makes the pattern too, and there the room's own cell
stays open. The Cornell box, whose walls are single faces 2 units wide, reads 0.747 of a path
trace's light by the split at `High` in cells of 0.25 and lies 0.210 of it away over blocks of 8 by
8 pixels, and with the room's cell held it reads 0.651 and 0.309. No view of the bounce rooms moves
from its reference by 0.001 at 800
by 450 or at 160 by 90, and a cascade's build in `shaders_scene_field` takes 0.578 ms where 0.557 on
the development machine's GPU (`field.rebuild 4000`). A second dispatch of the splat paints each
cell the color and the emission of the triangle whose word it kept, the material's color times its
texture's average in linear light (`TextureStore.AverageColor`), times its vertices' colors where
its mesh has them, each corner's sRGB bytes pooled in the bits of its place's fourth word and
blended at the cell's nearest point as the model pass blends them across the face, into an image of
each beside the distances, for global illumination, so a mesh of many colors, as a voxel game's
section, reflects each of them; a mesh still settling is stamped in its color times its vertices'
mean. Built every frame in the voxel game at eight columns, the field's node took 0.46 to 0.48 ms of
the GPU where it took 0.41 to 0.45 (`field.rebuild 4000`, Release). An emitter thinner than a cell,
as a strip on a wall, may be no cell's nearest surface, so where an instance's thinnest extent is
under a cell a third dispatch lends the cells within a cell of its triangles its light and the area
of its faces near each, those a closed mesh turns toward the cell, within a square a cell wide about
the cell's middle laid on the face, seen along each axis, and the resolve gives a cell the larger of
its nearest surface's light and the lent light times the share of a cell's face those faces cover
along the axis they cover most of, a whole face at most. The lend's buffer, six words a cell, 6 MB,
is made the first time a build has such an emitter. A mesh that moved more recently, a skinned one,
and a still one that moved before it settled whose cascades are not yet built again, but for one
that replaced a mesh in place, are stamped each frame as boxes, the nearest the eye first to 256
boxes, into the bricks of four cells they come within the band of, each cell the least of the still
image's distance and those of the boxes that come within its brick, which the plan lists brick by
brick (`field_stamp.slang`), and the bricks stamped the frame before are stamped again so a box that
left one is gone. A mesh that came and has not moved, as a scene's on a first load or a world's
section streamed in, is not stamped until it is built (`_movedIn` in `SceneFieldPlan`), since its
box stands in for it badly where it is larger than what it holds, as while Intel's Sponza built over
330 frames the box of its outer walls filled the building and the atrium's sunlit floor read 29, 39
and 54 of 255 where 160, 143 and 123 once built, and left out it reads its own from the first
frames. A mesh drawn through the matrix of one that left, as a mesh uploaded again each frame is,
counts as moved. A cell is painted the color of the nearer of the still meshes and the boxes, a box
its mesh's color as the splat reckons it, from a copy of the still meshes' colors the resolve writes
beside the image the passes read, so a cell a box painted takes the still color again once the box
has left, and its emission, from a copy of the still meshes' emission beside it, 2 MB a cascade,
none where a glow light carries it. A skinned mesh is a box for each joint around the vertices at
rest it holds most, posed by the joint's latest matrix, and one that does not bend a box for each of
up to eight parts its triangles are cut into where each cut takes a third of the volume away
(`SceneFieldRenderer.Cut`), or the box around all of it, the triangles sorted along each axis by
keys made of their middles' bits, where LINQ's sort took 1.3 ms to cut a section of the voxel game.
A mesh past what the room left for a box each of the meshes beyond it is the box around all of it,
so a crowd past 256 boxes is figures near the eye and boxes beyond. Three dancing robots in
`shaders_cornell_box` are 147 boxes in 540 bricks, stamped and painted in 0.06 ms of the development
GPU (0.05 unpainted) and placed in 0.45 ms of the CPU in the Release build, as their meshes' 57
boxes were. A still mesh whose vertices' colors are written in place (`UpdateMeshBuffer` at 3,
`MeshStore.TakeRecolored`) is pooled again with them, and in each built cascade not built again that
frame the paint pass runs over its triangles alone against the words the cascade's last build kept,
a megabyte a cascade, writing the colors the passes read directly, so a relit section's indirect
light takes its new colors in the frame after without its distances found again; the ray scene
writes the colors into the mesh's corners, which its structure does not read. Where the field kept
the colors of a mesh's last upload, a lamp placed in the voxel game's dark room lit it indirectly
from walls as dark as they had been. A mesh whose material's `BouncesLight` is false is left out of
the field as one that casts no shadow is, and so out of the glow lights and the ray scene the global
illumination reference traces, while it casts its shadows, since the voxel game's walking animals,
four to six pieces each, cost the field 16 to 28 microseconds of the CPU and 13 to 15 of the GPU a
piece a frame, 17 of them taking the CPU's share from 0.8 ms to 2.9 and the GPU's from nothing to
1.0. Most of that GPU time was cascades built again, since a piece that stood for eight frames
between walks settled into the field and left it when it walked on, each time marking the cascades
around it. A mesh that moved within the last 1,024 frames, as a place in the order drawn or as one
gone whose vertices a mesh new in the frame has, settles only after standing that long, a still copy
of the same mesh after eight, and the game's animals stand one to eight seconds, up to 960 frames at
120 a second, and 76 figures of five pieces walking among a land of 400 meshes and standing 45
frames in every 135 had a cascade built again every frame, 6.2 ms of the GPU's, and have none, 0.16
to 0.19 ms, and standing 240 to 960 frames they had one every fourth frame with 480 frames as the
count and one in fifty with 1,024, those of the figures that stood from the first frame and settled
before they walked. A frame in which a mesh drawn in the same place in the order moved is read by
place, as one in which nothing moved, where it was read whole with every mesh in a dictionary, and
the plan's work for those figures, 2.7 ms of the CPU's in a build that is not optimized, is 1.2 ms,
4.1 microseconds a box, and 0.68 ms in the Release build, 2.4 a box, the stamp on the GPU 0.6 a box.

**A world's change built cell by cell, read on 2026-11-01.** Read with the cascades ahead of the
eye, before they lay around it. In the voxel game at seed 1 at 12 columns at `High`, 1280 by 720,
breaking a block five under the eye, the field took 60 frames from the section meshed again being
drawn to holding it whole and splatted 1.65 million triangles, the cascades around the section built
again whole, with the cells around it built alone 29 frames and 654,000 triangles, and with a mesh
counting its triangles by the share of its bounds within the cells built 16, eight of them the
section settling (`field.state`). A block broken every ten frames for 300 frames took the field
0.910 ms of the GPU a frame on average and it never held the change, and with the cells built alone
0.132 ms, each break held within 16 frames. The cells built again where a mesh was replaced in place
hold the distances, colors and emission a whole build of the scene gives them, to the last bit
(`SceneFieldTests`). In Sponza, whose walls cross every cascade, a move past the first cascade's
grid took 21 frames and 772,000 triangles and took 11, and one past the third's 302 frames and 9.9
million triangles and took 288, its coarser cascades holding most of the building's triangles, which
a cascade shifted as a clipmap takes in its slab alone (below). An emissive bar of lava five units
long sliding before a gray wall, past the four a glow light may be at cells of a quarter, lit the
wall 100% under a path-traced reference at `High`, its box stamped in its color alone, and 34% under
with its emission stamped, where held still until it settles it reads 37% under. `Low` reads that
wall 96 and 97% under with the bar moving or settled alike, as before.

Three passes read it. `ao.slang` adds, where light does not bounce, an occlusion read along the
normal and four ways leaning from it at four distances out to the radius, and traces the sun's light
toward the sun from a cell and a half out, darkened by how near a surface the ray passes as a share
of how far along it is, its share in the occlusion image's green channel, which the model pass
multiplies the shadowed directional light by, so the pass runs for the contact shadows alone where
the occlusion is off. `SetContactShadows` leaves the trace out (`ContactShadows.Off`), or has the
model pass take the contact shadow as little as the shadow map holds the point
(`ContactShadows.PastShadowMap`, the default, the lighting buffer's `ambientOcclusion.y` 2), the
map's share from `lightReaching`, 1 within its counted cascades and falling to 0 across the last
one's edge, so a shadow the map draws keeps its hard edge, and the fill past them holds none.
`particle_step.slang`
steps a colliding particle's move through the field where the field holds the place it moves to, and
meets the window's depth elsewhere. `field_view.slang` draws one cascade over the window as the
field holds the scene, where `field.show` asks. A render texture drawn through a camera of its own
reads the field as the window does, for its occlusion, the sun's contact shadows and global
illumination, and a probe's faces read only the indirect light through it.

### Global illumination

`SetGlobalIllumination` traces the indirect light between surfaces through the field each frame
as Radiance Cascades (`GlobalIlluminationRenderer`, `GraphicsDevice.GlobalIllumination`), in the
`global_illumination` node after the occlusion and before the probes. Nothing is baked.

A cascade of world probes lies every eight cells of the field's cascade of the same number, eight a
side, so each cascade's probes are twice as far apart as the one before's. Each probe traces an
octahedron of directions, a texel each, across an interval. The first cascade's runs from the probe
to four times the spacing and each after's from its spacing to four times that, so a cascade's
interval begins half way along the one below's (`gi_trace.slang`). `Low` traces 8 by 8 directions in
each of three cascades, `Medium` 16 by 16 in its third, and `High` traces 8 by 8 then 16 by 16 in
four, no more cascades than the field has. A ray that meets a surface brings back its painted color
times the sun's light where the window's shadow map lets it through, as the frame before's shadow
pass drew it, where one of its counted cascades holds the hit, and elsewhere where a trace toward
the sun through the field gets through, and the point and spot lights', each that casts shadows only
where a trace toward it gets through too (`hiddenLampLight`), given as the model pass has a light,
what a white surface facing it returns, and its color over pi times the indirect light that reached
it the frame before, which the probes hold as the light reaching a face, blended from the probes
around it that it sees, a trace through the field to each in front of it (`bouncedSeenAt`), with its
emission (`shadeProbeHit` in `probelight.slang`). The map is drawn from the meshes themselves, where
the field holds them at its cells. Through the field alone the hits of the probes in the vestibule
of Sponza's main door saw none of the sun a path-traced reference sees there, a probe of the first
cascade reading 77% under the reference's sun alone at its rays' hits, and `scenes_sponza`'s door
view at 15:00 at `High` read its ten largest surfaces at 0.32 to 0.73 of the reference, where with
the map they read 0.94 to 1.58 (`gi.probe`, `gi.compare` and `build/region-pattern.py`). The
balcony's, the atrium's and the nave's views gain 1 to 12%, their surfaces over the reference
further over. In the door's and the nave's views at 1920 by 1080 at `High` global illumination takes
0.02 to 0.14 ms less of 3.0 to 3.2, a read of the map in place of a march toward the sun at the hits
it holds (`./e3d command profile`), and the bounce rooms' thin room and window's room read nearer
their references at `High`, 0.086 and 0.232 of their light apart where 0.092 and 0.248, the corridor
0.257 where 0.253 (`BounceRoomsTests`). The screen's probes' hits take the sun through the field
still, since a render target draws its own shadow into the same map before its screen's probes
trace.

The march toward a lamp from a hit (`hiddenLampLight`) starts a cell and a half off the surface and
looks from its first step, stopping half a cell or 0.25 of a unit short of the lamp, whichever is
more, so its own fitting does not hide it. Stopped two cells short, it passed over a floor the lamp
hangs close under, and of 16 closed rooms in cells of 0.5 with a lamp 0.7 under the floor the worst
read 2.365 of its light without the lamp at `High`, where it reads 0.999. In cells of 0.25 a lamp in
the middle of a closed cube keeps 0.989 of its indirect light where the cube is 0.3 wide, 0.949
where it is 0.4 and none where it is 0.6, and in cells of 0.5 it keeps 0.948, 0.877 and 0.225
(`GlobalIlluminationTests.LampEnds.cs`).
Kept two cells clear at its start as well, as `seesThrough` keeps both its ends, it began a unit
past its point in cells of half a unit and passed over a wall that near, so with a lamp outside a
closed room of walls 0.3 thick, 0.7 from the wall's middle, the hits of a probe inside brought 0.110
of the lamp's light a channel where a path-traced reference brings none, and they bring 0.042 now,
those so near the wall that the clearance at the lamp takes the wall in too still lit, Sponza's
views and the bounce rooms within 0.002 of before (`GlobalIlluminationTests`, `gi.compare`'s
frames).
The faces are read where each cascade lay the frame before, its corner then carried in
the lights' buffer, since they were gathered there (`gatheredAt` in `gi_trace.slang`). That indirect
light is taken at a share each probe keeps, its whole but the frame after the probe's own light,
what its rays brought straight from the sun, the lights and emissive surfaces, fell by a fifth
or rose by a quarter, when it is the share its own light kept, channel by channel, at most four
times; the trace sums each workgroup of a probe's rays' own light and all they brought back, and
the gather adds the sums up and sets the share (`gi_ambient.slang`). A probe whose own light is
under a quarter of all its rays bring, lit by indirect light around a corner, is judged by
the own light of the 27 probes of its cascade within one of it summed instead, which 27 of its
workgroup's rays read before the rest trace, and a cascade that moved since the frame before keeps
the whole. So the indirect light from a light that went out goes with it the frame after,
where it lingered over the frames each bounce takes (`gi.follow off`). A ray is traced
from its probe, so a probe a little above a floor does not bring back the light under it for the
cascade below to take, and one that meets a surface before its interval begins brings back that
surface's light for its own probe's faces, marked so the merge of the cascade below reads it as
dark, as that surface lies nearer the probe than the ray below reaches. A ray of the last cascade
that meets nothing brings back the environment map, or the ambient lights' color, and one of any
other cascade lets the light from beyond through. The three closed a room to a lamp over its roof
or under its floor, which lit it before nearly as brightly as the lamp unshadowed, at a cost within
the noise of 0.03 ms in `shaders_cornell_box`.

The cascades are merged from the last down (`gi_merge.slang`). A texel whose ray met nothing adds
the cascade above's texels inside its own, blended between the eight probes of the cascade above
around it by how near each is, a probe inside a mesh passed over, and a probe the field hides from
this one passed over too. The first eight threads of each probe trace those eight lines through the
field into shared memory before the probe's texels read them, so a probe under a ceiling takes
nothing from one above it, which sees the sky. Each probe of every cascade then sums its merged
light into six faces of a cube, irradiance from each axis's two ways (`gi_ambient.slang`), which a
ray's hit reads the frame after for the indirect light that reaches it, and the model pass reads
where no screen probe holds a pixel. A hit reads each face moved toward its light at the surface the
face is read for, gathered beside it (Each hit's probes read at its surface, below). Between the
eight probes around a point, a probe is weighed by how near it is and, as DDGI weighs them, how
squarely it stands in front of the surface, and one
behind the surface's plane next to nothing, how near taken from a point half the probes' spacing off
the surface along its normal (`Lean` in `gi.slang`), so a wall lying in a plane of probes takes the
light of the row in front of it as well as theirs. A probe nearer a surface than a tenth of its
spacing, or inside a mesh, is moved along the field's normal to stand that far off it, half its
spacing at most, as DDGI moves its probes (`placed` in `scenefield.slang`), so probes in a wall's
or a ceiling's plane stand in the room before it; the trace moves each probe before its rays leave,
the merge reads where it moved them, and the gather writes each probe's move into its faces' alpha,
two more than its move along each face's axis in its spacing and 0 for a probe that holds nothing,
which every pass that reads the faces takes its place from. The field holds a solid as the faces
around it, so its cells deeper inside than the faces' band read as the open, and a probe standing
there traces through the rock to the backs of the faces around it. In the voxel game the last
cascade's probes deep in a mountain held the sky they found past the field's side and the grass they
met from below. A ray that stops half a cell or more behind a face came on it from behind, having
stepped from such a cell straight into the cells behind it, and the trace marks its distance below
zero; a probe whose rays met more faces from behind than from in front, or more than a quarter of
them from behind, the share DDGI takes, is passed over as one inside a mesh from the next frame, its
rays traced all the same so it is found again, as DDGI finds its probes inside geometry by the share
of rays that met back faces. The rooms read their references as before to the fourth place, and
global illumination costs 0.02 ms more in `shaders_bounce_rooms`, 1.47 where 1.45. The voxel game
leaves a section's faces against a lamp block out of its mesh and draws the lamp apart as a cube, so
the field reads the stone beside the lamp as the open in front of the lamp's faces, its cells as far
outside as they lie inside, up to 0.64, and a probe whose spot was the corner of a wall, a floor and
a lamp against them was moved 0.30 into the stone, its rays meeting 21 faces from behind of 64 and
42 in front. At night it held the lamp's light 340 to 2450% over the reference across its faces, and
the grass outside the wall took it, 5.8 times the reference's light on the grass by the wall's foot
with the screen's probes off, red over green 1.21 where 0.36, and with them on red over green 0.71
at the wall's foot where 0.57. Walled in by the quarter, it holds nothing, and the grass reads 1.42
times the reference as the grass beside it does, 1.38, red over green 0.37, and 0.56 at the wall's
foot. Of the four cascades' probes the quarter walls in three the majority did not, this one and two
inside the ground under the grass, 19 of 64 from behind and 20 in front, and none in
`shaders_bounce_rooms`, whose views read as before to the last place at 160 by 90
(`GlobalIlluminationTests`).
A ray of the last cascade that meets nothing brings the sky's light marked a
quarter in its alpha, which the merge reads as it reads a ray that met a surface, and each merged
texel carries the share of it that reached the sky in an image of its own, 1 for a ray of the last
cascade that met nothing and the cascade above's blended where a ray met nothing, which the gather
weighs as it weighs the light into a sixth image of faces, each face's share of the sky. The model
pass weighs the environment map's reflection by it where global illumination is on, read along the
mirror direction from the eight probes around the surface as the light is (`skyAt` in `probelight.slang`),
since the occlusion alone weighed it before and nothing said the sky was not there. A box sealed on
every side under a blue sky read 37.5 in blue on its rough inside walls and 0.13 after, an open
floor 62.7 and 61.8 (`GlobalIlluminationTests`). It took the voxel game's scene pass at eight
columns from 1.55 to 1.65 ms of the GPU and its global illumination from 1.26 to 1.32 in a Release
build, and the Cornell box's from 0.69 to 0.70 ms at `High` with 0.84 MB more, by
`./e3d command profile` and `gi.state`.

Where `gi.screen on` puts them in, off unless set (below), the first interval is traced again on the
screen (`gi_screen.slang`). A probe stands on the surface at the middle of each tile of 16, 12 or 8
pixels by the quality, read from the half-size depth the occlusion pass draws, which it draws for
the probes alone where the occlusion and contact shadows are off. It sends 16 rays over the
hemisphere around the surface's normal, one through each texel of the hemisphere's square of four by
four, each tile's from one of sixteen places in its texels, every four tiles by four holding each
place once (below), twice as far as the world's probes are apart where a ray ends in the finest
cascade and as far as they are apart past it, stepped through the depth while on the screen and
through the field from where they leave it.
Reaching as far as the probes are apart, a wall two units before a pillar beside a lamp took the
light past that from the probes standing at the pillar's dark face, and its indirect light read 0.68
of a path-traced reference's where 1.05 without the pillar, and reaching twice as far 0.79 and 1.01,
a gap of 22 points where 37; the 27 cases of `shaders_bounce_rooms` sum 3.778 where 4.006, the
corridor 3 to 9% under where 17%, the strip's room at 800 by 450 4% over where 10%, and the carried
lamp's room 3 points further under, 6% at 800 by 450, the world's own rays there meeting the red
wall its lamp lights 8 to 16% under the reference too. Reaching twice as far everywhere, a closed
room near the field's side behind the eye took 0.0037 of the sky's light where 0.0007, which the
coarser cascades and the probes beside that side let in, and 0.0015 bounded so; and a ray that went
behind the depth and then off the picture was handed to the field where it went off, past the wall
it had gone behind, which lit a closed room with the lamp outside it 92 levels where 8 at most, so
such a ray is handed to the field from the last point it stood in front of the depth (`traceScreen`
in `gi.slang`). A surface the march meets is taken only where its face, as the depth around the hit
gives it, turns toward the ray, and a face met from behind is passed as the depth is. Taken as met,
a ray of a probe on the carried lamp's room's far wall past the green wall's end, the lamp carried
beyond the wall and the wall moved, met the face the eye sees, lit, where the face toward the probe
is dark, 1375% over the reference along it (`gi.screenprobe`), and its green lay over the far wall
and the floor past the wall's edge, green over red 0.97 and 1.44 there where the reference reads
0.74 and 0.99. Passed, the field reads the ray 57% under, and green over red reads 0.83 and 1.08.
The rooms' views at 800 by 450 move by 0.0015 of their light at most, none further by more than
0.0001, and that room so lit by 0.0002 further, its floor past the edge 14% under where 1%, the
green having covered the shortfall of the light its probes read beyond their rays' reach. At 160 by
90 the grazing floor's view at `High` widens by 0.003, the probes on its ceiling having met their
own ceiling at no distance, lit, 55 to 460% over the reference along those rays, which covered their
sixteen fixed ways' reading under the light over their hemisphere, 6 and 7% under where 9 and 22%
over; the corridor's at `Low` by 0.006, its floor's tiles 85% under where 47%, as `High` reads them,
87%; and the Cornell box's at `Low` by 0.0006, spread over the box, no tile moving by more than
0.0001 of its light. The reflections in shaders_reflections read as before at `High` and `Low`,
their floor and balls within 1%. It costs the illumination pass 0.01 to 0.03 ms in the carried
lamp's room and 0.03 at `Low` to 0.09 at `High` in shaders_reflections, and the reflections 0.01
(`./e3d command profile`, the frames unlimited).
The pass costs 0.05 to 0.07 ms more in the rooms' views at `High`, 0.06 to 0.14 in
the corridor's and 0.08 to 0.15 in the voxel game's room of glowstone, the least of eight readings
each beside another program's use of the GPU. Three and four times as far read the wall past the
pillar up to 1.75 of the reference, and a weight in the probes' blend for how much of the surface's
half of the sphere each shares, by its reach, moved the wall 0.01 to 0.04. A ray that meets nothing
in its reach takes the world's first cascade, or past it the second, blended between the eight
probes around the surface that a trace from a cell in front of it reaches, each probe's light along
the ray blended between the four texels of its octahedron around the ray's way, across the square's
edges as the octahedron folds (`folded` in `gi_screen.slang`). A probe's rays leave from one of
sixteen places in their texels, every four tiles by four holding each place once and every probe
moving on to the next place each frame, and the first of two passes (`gi_screen_filter.slang`)
keeps each probe's light over up to sixteen frames where its surface was, this frame's rays one
frame more in the mean, so a probe that keeps them has sent every ray of a texel's sixteen. The
second blends each probe's kept light with the 5 by 5 around it on a surface alike in normal, each
point read from the depth and weighed by how near it lies to the plane of the probe's surface. The
probe's point is read from the depth, found in the frame before through that frame's camera, which
the view carries, and the four probes then around it blended where each stood on a like surface,
their kept light and how many frames it holds, kept in two images the frame's kept light and
surfaces are copied into after the filter. Each of the four is weighed by where it
stands, the middle of the half-sized depth's texel under its tile's middle, a pixel past that
middle; weighed by the tiles' middles, a still view's blend took a pixel's share of the probes to
its right and below every frame, a sixteenth of a tile at `Low` and an eighth at `High`, which held
the thin room and the Cornell box 0.2 to 0.5 points of their light nearer their path-traced
references and the window's room and the carried lamp 0.3 to 0.6 further (`BounceRoomsTests`). The
filter's weights spread wider took the thin room further from its reference still, and narrower
nearer, so the drift had brought it there rather than the filter's width. A probe whose surface the
frame before did not show, at the edge of the picture or behind what moved, takes this frame's light
alone. The kept light is held first within twice the spread of this frame's light among the like
probes around, each channel's standard deviation by the filter's own weights, so where a light
changed the history is pulled to it, and where it holds still the history lies inside and
keeps its calm. A block's side lit only by a wall's indirect light comes within a tenth of its new
light in the frame a lamp is brought in, where it took seven frames without the hold. With the
camera sliding a hundredth of a unit a frame through a Cornell box, global illumination adds −0.03
levels a frame to the picture's change and 0.03 without the history, at `Low` on the development
GPU, where the slide alone changes 0.48, and on lavapipe −0.03 and 0.02 (`GlobalIlluminationTests`),
the hold costing nothing that can be read in Wick's first doorway. From the count of frames kept on
2026-10-30 (`2ad96a80`) until 2026-11-03, `gi.history off` left that count unset, so the
probes took whatever the GPU held there and a room's screen probes gave 0.150 where 0.187 with the
frames kept, and Sponza's lookup at 8:00 read 27% darker than the mean of its own frames. The
readings with the history left out in this file were taken before then and hold, and the one item
142 took on 2026-11-03 read the fault. The model pass blends the four probes around a pixel the
same way, falls back to the world's probes where none is like it, those it sees
through the field (`bouncedSeen`, as the thin room's corner reads them), and puts the result in
place of the diffuse light from all around, the environment map's, the ambient lights' and the
reflection probes', which reaches a surface only through the rays that meet nothing.

Where `gi.gather pixels` is set, the screen's probes stand for the glow lights alone and the light
comes by one ray from each texel of a grid of the window's pixels, at full, half, quarter or eighth
size (`gi.gather_size`, half unless set), traced as a probe's ray is through the depth and then
through the field past the probes' reach to the gather's own (`gi.gather_reach`, as far as the field
reaches unless set), a hit lit as a probe's ray's hit is, its light past the first bounce from the
cascades at the hit, and a ray that meets nothing taking the cascades' light along it where it
leaves the coarsest cascade. Ended at the probes' reach, a ray reads the cascades' light along its
way there, which lends the light their probes see of a sunlit floor to ways that go on to meet a
dark wall, and the wall across the room from the floor at Sponza's door took light the triangles'
reference does not give it. The ray's way is drawn by its cosine to the normal (`cosineWay` in
`gi_ways.slang`), each four by four texels holding the sixteen strata of the hemisphere's square
once as a probe's sixteen rays do, at a place in its stratum the same from frame to frame, so a
still view holds still with nothing kept from the frame before. The order a block's texels take the
strata in and each texel's place are drawn from the block's and the texel's own bits (`scattered`),
since blocks that took the strata alike, each at a place from interleaved gradient noise, which
runs along diagonals, would send the rays that meet a small sunlit patch from texels in lines, and
a still view would draw those lines across the whole picture. With `gi.gather_guide cascades`
every other texel draws its way from a table of eight by eight cells of the hemisphere's square in
place, each cell weighed by the brightness of the light the nearest probe of the finest cascade
holds along its middle's way times that way's cosine and the share of the hemisphere it spans
(`guideWeight`), and each ray, drawn either way, is weighed by its cosine over the chance of its way
under the two draws mixed half and half (`guidedWay`), so the texels' mean stays the irradiance.
The eight texels of a four by four block that draw alike take eight strata of the whole square once
(`guidePoint`), since the sixteen strata split by the checkerboard leave each draw two rows of them,
the cosine's draw then turning to one side alone. With `gi.gather_rays on` the screen pass's
build with `RAY_QUERY` runs the gather in place of the plain one, its ray meeting the window's
meshes (`meshHit` in `meshrays.slang`) from its start to its reach and the face it meets lit by
its own normal, color and gloss (`shadeProbeHitAt`) with the sun reaching it through a ray of its
own (`MeshSun`), the ray scene bound at 18 to 20 as for the probes' trace and the screen pass's
bindings there moved past it. The texels are blended with the five
by five around them within the frame by the filter's second pass with no cycle standing in, and the
model pass reads them as it reads the probes, the grid's texel in place of the tile. At full size a
pixel reads its own texel alone, and at the smaller sizes a pixel whose four texels stand on a
surface like its own for under a quarter of their weight reads the nearest texel that does, the one
under it first and then the eight around it (`screenNearest`), the world's probes coming in only
where none does. A pixel at a wall's edge whose own texel shows the surface beyond, as where the
pixel's samples cover the wall but its middle does not, so reads the wall's texel beside it.

A glossy surface traces its reflection in the model pass (`tracedReflection` in `lights.slang`),
where it has its own normal, its normal map's included, and its roughness, so only a fragment under
a roughness of 0.5 traces and a scene of rough surfaces pays nothing. Where
`gi.screen_reflection on` puts it in, off unless set (below), the mirror ray is stepped through the
window's half-size depth of this frame, 12, 16 or 24 steps by the quality, spaced more finely near
the surface, and the step it meets a surface in is halved five times (`traceScreen` in `gi.slang`,
which the screen probes trace through too). The surface it meets is looked up in the frame before's
picture through the camera of the frame before, its level of blur by the roughness, and blended
toward the field's shading of the same point at the picture's edge, and where the frame before's
depth there held a point away from the hit, something in front of the surface then, the field's
shading is taken in its place. A ray that leaves the picture or meets nothing on it is traced on
through the field, and the surface it meets there is shaded as a probe's ray shades one. Where it
meets nothing, the probe's or the environment's reflection stands, as it does for a surface as it
grows rough, the traced reflection fading from a roughness of 0.25 to 0.5, and the ambient lights'
specular fades with it. Where the window's march is put in, the window's scene decoded to linear
light (§5) is copied after the model pass at half size into an image with its mips, and the window's
half-size depth beside it (`GraphicsDevice.RecordKeepFrame`), which the next frame's reflections
read, and without it no frame is kept.

A rough surface reflects the light the world's probes hold along its mirror way (`probesReflected`
in `lights.slang`, `reflectedAt` in `roughreflect.slang`), which takes the place of the environment's and the
ambient lights' reflection from a roughness of 0.25 to 0.5 as the trace fades, so stone and wood
reflect the room around them, where they reflected the sky the probes around them saw along the
mirror way, and a glossier surface keeps the environment's reflection and the sky's detail in it.
The gather writes each probe's light about eight by eight directions of its octahedron (`ways` in
`gi_ambient.slang`), every merged direction weighed by its share of the sphere and its cosine to the
direction to the power of 8, the lobe a surface of roughness 0.5 reflects over, one in each two by
two of a cascade's sixteen by sixteen. Each probe's block has a texel's border, each texel the one
across the octahedron's edge from it, as DDGI borders its probes (8 bytes a texel, 1.6 MB at High's
four cascades of 512 probes). The pixel weighs the eight probes of the finest cascade around it as
the light from all around weighs them, how much of each it sees read filtered between the four
directions of the probe's reach about the way to it (`probeSeesBlended`), and reads each probe's
light along the mirror way in one filtered read within its block, mixed toward the light reaching a
surface facing the mirror way, its three faces, as the roughness goes from 0.5 to 1. In the Cornell
box, the blocks clamped at their edges where they had no border left a seam on the walls at the
eye's height, where the mirror way crosses level in the octahedron's folded half, the directions'
plain means left the octahedron's facets in the walls' reflection, and the reach read at its nearest
direction left shards along them. The finest cascade is read alone, as the sky's share is, since
faded across its outer band the reads doubled there took the scene pass in Sponza's nave at 1920 by
1080 1.5 to 2.0 ms more, and a surface the probes hold whole makes no gather for the sky's share. In
a closed box of emissive metal walls of roughness 0.6, whose probes hold the box's light along every
way, 2.004, a wall seen square on read 1.675 where its emission and the probes' light times its
specular share gave 1.676, and none of it reflected before (`RoughReflectionTests`). The specular
share was then Karis's fit for mobile, which lies under GGX's albedo at middle roughness and over it
at the roughest, so the reference with the first face's specular share traced reads that wall at
1.832, and the box's walls at 1.907 at a roughness of 0.5 and 1.354 at 1 where the frame read 1.724
and 1.444. Against that reference, with the fit, `shaders_cornell_box` at `High` reads its red and
green walls 3% over and 1% under where 28% and 22% under, its ceiling 6% under where 12%, and its
floor 2% over where 6% under, the walls paler as the reference's are with the ceiling's light on
them. `shaders_reflections`' floor of roughness 0.58 reads 1% over where 14% under, and at 0.88 3%
under where 7% under, the pillars' colors in it, and `scenes_sponza` at 15:00 reads its floor 8%
under in the atrium's view where 12%, and 20% under in the nave's where 36% (`gi.compare`). The
rooms of `shaders_bounce_rooms` against references traced the same way read nearer in the Cornell
box, the corridor, the strip's, the grazing floor's, the carried lamp's and the emissive blocks',
the grazing floor's from 0.093 to 0.116 of its light to 0.041 to 0.047, and further in the thin
room's and the window's, the thin room's from 0.044 to 0.058 to 0.090 to 0.107, every surface of it
8 to 10% over alike, the gain past the first bounce its probes hold, which its rough surfaces'
reflection of no indirect light hid (`BounceRoomsTests`). In Sponza's nave at 1920 by 1080 at
`High`, four runs alternating with the engine before it on the idle development GPU with the
powersave profile, the scene pass took 0.46 to 0.72 ms more of 11.7 to 11.9, and global illumination
0.06 to 0.13 more of 3.0, the gather's lobe, where with another program holding a third of the GPU
they read 0.28 to 0.97 and 0.36 to 0.44 more (`./e3d command profile`).

The share of the light from all around that a surface reflects by its specular lobe, by which the
probes' light along the mirror way, the environment, the probes' share of the sky and an ambient
light are each reflected, is read from a table of 32 by 32 texels the renderer makes once when it
first draws (`SpecularShares`), set 1's binding 40, 8 KB of half floats. Each texel integrates GGX's
lobe at its cosine to the eye and its roughness by 1,024 half ways drawn by its distribution, each
weighed by Smith's height-correlated shadowing as the direct light has it, the scale on F0 and the
bias apart (Karis's split sum). It replaced Karis's fit for mobile, which gave a metal of F0 0.502
seen square on 0.336 of the light around it at a roughness of 0.6 where the lobe gives 0.414, and
0.225 at 1 where 0.154. In the box of emissive metal, a wall seen square on reads 1.918, 1.827 and
1.327 at a roughness of 0.5, 0.6 and 1, where the reference traced for that view reads 1.925, 1.832
and 1.313 and the fit read 1.675 at 0.6 (`RoughReflectionTests`). `shaders_reflections`' floor reads
0% from its reference at a roughness of 0.58 where 1% over with the fit, and 2% over at 0.88 where
3% under, and `scenes_sponza`'s floor 7% under in the atrium's view where 8%, and 17% under in the
nave's where 20%. `shaders_cornell_box`'s walls, which reflect as a white of F0 0.04 where the fit
and the lobe differ little, read within a point of the fit, the green wall 2% under where 1%
(`gi.compare`), and the rooms of `shaders_bounce_rooms` within 0.004 of their light of what they
read with the fit (`BounceRoomsTests`). In the same runs the table took the scene pass between 0.11
ms less and 0.28 more than the probes' reflection with the fit, within the runs' spread, and global
illumination the same (`./e3d command profile`).

A pass in screen space in front of the probes for rough surfaces, marching the depth along the
mirror way and reading the frame's light where it meets it, was tried and is not kept, both forms
read against the references with the fit. With a cone the roughness's alpha times the distance
across, `shaders_reflections`' floor of roughness 0.58 read 6% over its reference where the probes
alone read 1% over, each pixel 0.010 of its light from the reference's in the mean where 0.005, the
balls and the pillars in it nearly as a mirror shows them. With a cone 2.6 times as wide and its
share faded out as the roughness goes from 0.5 to 0.75 and over the last quarter of its reach, it
read that floor 1% under, each pixel as near the reference's as with the probes alone, the Cornell
box's red wall 1% under where 3% over, its green wall 3% under where 1% under and its floor 1% under
where 2% over, and Sponza's floor as before, and it left a step across the floor where the screen's
hits end, since the probes and the reference blend the back wall with the sky over the lobe where
one ray's cone blurs only what the screen shows about its hit (`gi.compare`). The glossy trace
stands in front of the probes to a roughness of 0.5, and a rough pass in screen space done well is
several rays a pixel kept across frames and denoised.

Where the device traces rays (`VK_KHR_ray_query` with its acceleration structures, turned on at
start where the driver has them, `GraphicsDevice.CanQueryRays`), the split cascades' kernels are
built a second time with `RAY_QUERY` defined (`SlangLoader`'s variants, which `e3d shaders` compiles
into a program's cache too), and their set holds the window's meshes as the GPU's rays see them
(`meshrays.slang`). Each mesh the field gathered, the skinned left out, gets a bottom-level
structure from its triangles the first frame it is drawn, its corners kept in one buffer, and at
`High` the top-level structure of every copy is built again on a frame a copy moved, came or went,
each copy's color and emission written each frame into one of a ring of buffers a frame in flight. A
build waits on every fragment and compute pass before it, so keeping the structure while nothing
moved took 0.13 to 0.17 ms a frame off global illumination in Sponza at `High` (`./e3d command
gi.passes on`, then `profile`). The split's rays are traced there and march none of the field
(`meshHit`). The triangle a ray meets, its face from the corners turned toward the ray, is lit by
the sun and the glow lights where a ray toward each meets no mesh before it (`MeshShadows`), by the
lamps, those that cast shadows hidden where the field stands between (`directReflected` in
`gi.slang`), and by the store's own probes about it (`litBy` in `gi_split.slang`). `directReflected`
reads the sun before its loop over the lamps, the shape lavapipe draws, where the loop ahead of the
sun's branch is not (`build/mesa/uniform-loop-compute`). A device that draws on its CPU leaves ray
queries off, since lavapipe crashes in a fragment shader after a ray query
(`build/mesa/ray-query-fragment`). `gi.rays` turns the path off and on in a running program.

Global illumination is measured against a reference the engine traces itself through the same
structures (`BounceReference`, `gi_reference.slang`), each copy's surface record holding its
material's roughness, metallic and share of light through for it. A hit takes its mesh's vertices'
colors as well, blended as the model pass blends them, carried in the w of each corner the
structures' build leaves unread, so a mesh of many colors, as a voxel game's section of white
concrete, is traced as drawn, where traced in its copy's color alone the game's rooms read a third
brighter in the reference than in the frame. A copy with a color texture takes its color before the
texture times the texture's at the hit's texture coordinates, which the structures' corners keep in
a buffer beside them, and a copy with a normal map has its face bent by the map in the hit
triangle's tangent frame as the model pass bends it, x along rising u and y along falling v. The
copies' textures are bound to the reference as an array of 256 at most, indexed by a slot that
differs from one ray to the next, Vulkan 1.2's shaderSampledImageArrayNonUniformIndexing, which the
device asks for where the driver has it, the white texture in every slot past them, and a copy whose
texture finds no slot keeps its color, its texture's average over the whole image
(`BounceReferenceTests`). `gi.reference <png> <samples>` traces that many paths a pixel from the
window's view, a few a submission, each waited for. It lights the first face as the model pass
lights one, specular and the share its face reflects included, and every face after as global
illumination lights one, with the sun and the lamps that cast shadows reaching a face where a ray
toward them gets through, the emission at every face, the way on drawn by the cosine, Russian
roulette from the third bounce, and the environment map or the ambient lights where a path meets
nothing. `gi.reference <png> <samples> -1 specular` traces the first face's specular share too, a
way drawn about its mirror way by GGX's distribution of the normals the eye sees (Heitz, 2018)
against its diffuse way by their shares by Karis's fit, so the reference reflects the indirect light
the model pass reflects from the probes and the environment, where it reflected none of it, and a
closed box of emissive metal reads 1.815 with it where 1.00 without (`RoughReflectionTests`).
`gi.reference <png> <samples> -1 gloss` traces every face a path meets so, a camera's and a probe's,
lit by the lights' specular past its metal and going on by the same draw, as the bridge's reference
traces every face, so the gloss of what a path meets carries light between bounces, each face after
the first sending on its diffuse share of what its gloss leaves, as the probes' hits do, so it sends
on no more than reaches a face, where its first face keeps the model pass's whole diffuse share
beside its gloss. A white metal wall four units high under the sun at 45 degrees mirrors it back
onto the floor by its foot, which reads 1.906 times the floor away from it with every face's gloss
and 1.204 with the first face's alone, and a metal plane and a gray one at a grazing view read the
sky's light times their Fresnel either way, the plane being the first face (`BounceReferenceTests`).
Against every face's gloss, before the probes' rays carried it and before its later faces conserved,
the bounce rooms at High at 800 by 450 read their light past the direct 11 to 35% under, the Cornell
box 12% with its walls 9 to 15% under and the green wall 13%, the corridor 35% with its walls 28 to
29% and its floor and ceiling 51 to 52% under, the strip's room 32%, where against the first face's
they read 5% under to 4% over and the strip's room and the emissive blocks 17 and 16% under. With
its later faces conserving, the reference with every face's gloss holds 3 to 23% more light past the
direct than the first face's, the most in the corridor (`gi.reference` with 512 paths,
`gi.compare`'s frames). A path after the camera's first ray crosses a copy that lets light through
by its share to the power of its depth along the ray, from the face it enters by to the nearest face
the copy turns out along the ray, `cross(b - a, c - a)` as the field takes it, or to another copy's
face nearer, a sheet with no face to leave by having none, while the camera sees the copy and it
shadows the sun and the lamps as the model pass and the shadow maps hold it. A scene with no such
copy is traced as before. It writes a PNG of the light, the light itself as a PFM, what each pixel's
first ray met, the copy and the axis its face turns toward, and the names of those regions, a flat
slab's top a floor and its underside a ceiling, a standing slab a wall by its color and the way it
faces, and the rest blocks by their order. `gi.compare <png>` reads the window's decoded light back
and gives each region's mean light in each channel against the reference's, the difference and its
share of the reference, and writes a picture of the difference, red where the frame is brighter and
blue where it is darker. `BounceReferenceTests` holds the reference to a closed box whose walls are
all equally emissive, which it shows as their emission over one less the walls' color, 2.01 within
2%, and to a lone slab under a lamp, which the frame and the reference read alike to a hundredth of
a percent, and to a floor under a black slab a unit thick letting half through, which takes 0.3358
of the open floor's light where the slab's depth along each way gives 0.3360. The Cornell box at 800
by 450 takes 1.0 s on the development GPU for 1,024 paths a pixel. `shaders_bounce_rooms` holds the
cases global illumination finds hardest, a room each forty units apart with a camera fixed on it.
They are the Cornell box, a room of walls thinner than the field's cell with a lamp outside it, a
corridor lit from its open end, the sun through a window, white blocks beside red walls one, three
and six units off, a small bright strip in a dark room, a floor seen at a grazing angle, and a room
whose lamp a key carries and whose wall another moves. `build/bounce-rooms.sh` captures each view,
traces its reference at `High` and compares each quality's frame with it.

**The probes' rays lighting what they meet by its gloss, read on 2026-11-08.** The field keeps each
face's roughness and metallic share beside its way in the faces images, four bytes a cell where one,
the way in bits 0 to 7, the roughness in 8 to 15 and the metallic share in 16 to 23 in 255ths, and
bit 24 where a surface's gloss painted the cell, a shape stamped over the field taking a material's
default of a roughness of a half and no metal (`glossBits` and `faceGloss` in `scenefield.slang`).
The splat paints it with the cell's color from the instance's records, which carry the roughness and
metallic the ray scene's surfaces hold, and the field takes 60 bytes a cell of its cascades and 28
of one where 54 and 24, 8.5 MB more at five cascades of 64 cells a side. A probe's ray lights what
it meets by its gloss's share at the ray's angle of the light from all around, by Karis's fit of the
split sum, and its color past its metal of what the gloss leaves, as though the face reflected that
light evenly (`reflectedShare` in `probelight.slang`), at the field's hits, the device's rays' and
the screen's, as the bridge's probes light theirs. The two shares sum to one at most, since the
light past the first bounce comes back to the probes each frame. With the whole diffuse share beside
the gloss's, a smooth face seen at a grazing way, whose gloss the fit puts near one, sent on nearly
twice what reached it, and Sponza's door view at 8:00 read 27 times its reference's light, its
door's fittings and its lantern white, and a closed room of walls of a white of 250, nearly smooth,
under a lamp read 13,247 and then 20,935 300 frames on, where it holds 11.80
(`GlobalIlluminationTests`). Against every face's gloss the bounce rooms read their light past the
direct at High within 4% in the closed rooms, the Cornell box 0.982, the thin room 1.034, the
window's 1.030, the grazing floor 1.029 and the carried lamp's 0.964, and the corridor 0.823, the
strip's room 0.824 and the emissive blocks 0.859. Sponza's views read against every face's gloss at
High, light and pixels' difference over the reference's light, the door 0.550 (0.804) at 8:00 and
0.966 (0.382) at noon where 0.585 (0.858) and 0.758 (0.450), and the lion 0.982 (0.349) and 1.018
(0.260) where 0.931 (0.355) and 0.852 (0.283), every view's pixels nearer and the door at 8:00
holding the vestibule's pockets' lack. Global illumination at 1920 by 1080 at High takes 4.52 to
4.56 ms in the atrium at noon, 3.84 to 3.89 at the door at 8:00 where 3.86 to 3.91, and the Cornell
box, the corridor, the strip's room and the grazing floor within the base's spread (`./e3d command
gi.passes on`, then `profile`, quiet, powersave-bazzite). The even share leaves a metal's reflection
of a light, thrown along its mirror way, spread over every way, so a probe a unit from a sunlit
metal wall reads its face toward the wall 0.854 and 0.815 of a reference with every face's gloss at
a roughness of 0.6 and 0.3, where a dielectric's reads 1.104 and 1.142, and a closed box of emissive
metal's probes hold 10.5% under it (`GlobalIlluminationTests`, `RoughReflectionTests`). The tests
read against every face's gloss, the bounce rooms' references traced again and their bounds 15% over
their readings. Lit instead by each light's GGX toward the ray and the probes' faces about the ray's
mirror way for the gloss's share, the lobe widened by the half-angle of a texel where the ray stands
at its texel's middle, 0.0657 of alpha squared at 8 by 8 and 0.0158 at 16 by 16, the metals read
1.087 and 1.116 beside the dielectrics' 1.110 and 1.112 against the reference before its later faces
conserved, at 0.29 ms more in the atrium, and gated by the hit's gloss, the even share where the
gloss's is under a twentieth of the diffuse share's, at 0.47 ms more, both shadings kept in the
shaders, so it waited under the frame's budget until the record after this one.

**Each light's reflection at a probe's hit, landed on 2026-11-08.** With no budget (Decision 94),
the form read above lands. A probe's ray lights what it meets by each light's diffuse share past its
Fresnel and its GGX reflection toward the ray, the sun and the lamps as the reference's faces light
them, the lobe widened by the texel's half-angle where the ray stands at its texel's middle
(`texelWidening` in `gi.slang`). It lights it by the indirect light's diffuse share past what the
gloss takes of the probes' faces about the normal and by the gloss's share of a lobe of the same
faces about the ray's mirror way, read in the gather's one loop (`glossyHit` in `probelight.slang`),
the two summing to one at most as the rule kept above holds them, at the field's hits, the device's
rays' and the screen's, whose moving rays take no widening. The sun and the lamps are read in one
loop with one march of the field and one reflection (`directReflected` in `gi.slang`), the sun
marched where its shadow does not hold the hit and each lamp casting shadows marched to it, so a
lamp the field hides lights none of the hit. The glow lights go by the even shares. The probe a unit
from a sunlit wall reads its face toward the wall 1.112 and 1.110 of the reference for dielectrics
of a roughness of 0.3 and 1 and 1.087 and 1.116 for metals of 0.6 and 0.3, where the even shares
read 1.104, 1.142, 0.854 and 0.815, the closed room of smooth white walls 11.66 and steady where
11.81, and the closed box of emissive metal 1.513 of its reference's 1.689 as before, its light
alike along every way. Past the direct light the bounce rooms read, the reading before in brackets,
the Cornell box 0.970 (0.982), the thin room 1.021 (1.033), the corridor 0.922 (0.891), the window's
room 1.029 (1.030), the red walls 1.590 (1.587), the strip's room 0.822 (0.824), the grazing floor
1.028 (1.027), the carried lamp 0.966 (0.964) and the emissive blocks 0.856 (0.859), each room
within its bound. Sponza's views against every face's gloss read the door 0.548 (0.824) at 8:00 and
0.904 (0.388) at noon where 0.548 (0.830) and 0.979 (0.386), and the lion 1.003 (0.348) and 0.984
(0.257) where 0.985 (0.350) and 1.019 (0.260). With the lights at the hits by the even shares and
the mirror's lobe kept, the door at noon reads 0.979, and with the indirect light by the even shares
and the lights by GGX 0.904, so the lights' reflection carries the door's fall. The reference lights
its faces by the same reflection of each light, and at noon a vestibule probe of the first cascade
reads its own rays' hits 42% under the reference where 36%, and one of the second 32% where 20%, so
the even shares lit a rough stone hit's sun over what the reference gives it, covering part of the
hits' shortfall in the light past the first bounce, which now shows, and the figure is recorded.
Global illumination at High at 1920 by 1080 takes 4.86 to 4.93 ms in the atrium at noon where 4.74
to 4.78, 4.02 to 4.10 at the door at 8:00 where 4.01 to 4.03, 3.05 to 3.06 in the Cornell box where
2.88 to 2.90 and 3.32 to 3.33 in the strip's room where 3.06 to 3.31, in quiet readings alternated
between the two. The test of the red wall's screen hits beside the Cornell box's white wall reads
them with the rooms' walls at a roughness of 1, whose lobe stands the same whatever the normal,
since by the corner the hits take the normal the window's depth gives across it and at a roughness
of a half the lamp's reflection read past a wall facing +x left their green at 0.036 to 0.048 of the
color, where at 1 they hold 0.011 to 0.012, the wall's own 0.013. The sixteen places a moving ray
takes stand in one table in `gi.slang` for the trace and the screen's probes
(`GlobalIlluminationTests`, `RoughReflectionTests`, `BounceRoomsTests`, `gi.compare`, `gi.probe`,
`./e3d command profile`).

**The pocket mark and the carried-only march against every face's gloss, read on 2026-11-08.** After
the lights' reflection at the hits, against references traced with every face's gloss, light and
pixels' difference over the reference's light, the door view at 8:00 reads 0.548 (0.824), with the
pocket mark 1.153 (0.676) and with the carried-only march beside it 1.397 (0.938), at noon 0.904
(0.388), 1.013 (0.348) and 1.066 (0.422), and the lion view at 8:00 1.003 (0.348), 1.171 (0.403) and
1.132 (0.423), at noon 0.984 (0.257), 0.993 (0.259) and 1.036 (0.261). With a probe pocketed only
where seven eighths of its texels meet a face within their interval, the door reads as with three
quarters and the lion 1.279 (0.438) and 1.022 (0.263). So neither brings the door at 8:00 into its
band of 0.9 to 1.1, the lion at 8:00 leaving it with either, and both stay parked by the stop rule,
the door's remainder at 8:00 0.548 of its light, the vestibule's pockets' lack, and the mark's
door at 8:00 the nearest to its reference yet read (`gi.compare`).

**Sponza's lamps through their glass, read on 2026-11-08.** The pack keeps each lamp's glass, its
one gray material with no texture and no light of its own, as four solid panes about the bulb open
at the top and the bottom, inside a cage of metal bars, and the field, the shadow maps and the ray
scene held the panes so, so a lamp's light left through the openings alone and lit a spot on the
floor under it, as on the vestibule's floor by the wooden door at 2:00, a path-traced reference
holding the same spot and the frame within 1 to 13% of it by surface. `scenes_sponza` keeps the
glass out of the shadow maps and of global illumination (`BouncesLight`), so the light of every path
a lamp's light takes, the field's, the glow lights', the shadow maps' and the reference's, passes
it, and draws it mostly clear, and the spot goes, the floor lit about the lamp. Against the
reference with the glass passing light, the floor by the lamp reads 12 to 24% under it and the walls
and blocks by it 21 to 56%, alike with the glow lights left out of global illumination, with the
light past the first bounce left out and with the glow lights' march stopped three cells short of
the bulb, so the shortfall lies in none of those and is recorded. The lamps are off when the example
starts and L or `sponza.lamps` turns them on, the 23 bulbs nearest the eye carried as glow lights
when on and none when off, and at 2:00 with the lamps off the vestibule's floor under its lamp reads
0 in every channel, metered, and with them on 9, which `build/drive-sponza.sh` holds (`gi.compare`,
`gi.state`, `frame.read`).

**The probes' texels at 16 by 16 in High's near cascades, read on 2026-11-08.** High lays a probe's
light in octahedrons of 8 by 8 texels in its first two cascades, four rays a texel, and of 16 by 16
in its third. Read with 16 by 16 in all three and one ray a texel, so the rays a frame stay 393,216,
the world probes take 25.72 MB where 11.35, and global illumination at 1920 by 1080 takes 4.54 to
4.62 ms in the atrium at noon where 4.37 to 4.45 and 3.81 to 3.90 at the door at 8:00 where 3.61,
the merge 0.10 to 0.12 ms of the difference, under powersave-bazzite. The lobe's widening at a hit
follows the size (`texelWidening`). Against references traced with every face's gloss and the lamps
off, as the example starts, light and pixels' difference over the reference's light, the door view
reads 0.372 (0.826) at 8:00 and 0.897 (0.382) at noon where 0.355 (0.853) and 0.888 (0.385), and the
lion view 1.021 (0.318) and 0.985 (0.256) where 0.994 (0.344) and 0.985 (0.257). The second
cascade's probe at 18,2,-2 reads its face toward the court 2.23 times the reference where 1.29, a
texel a quarter the size taking the cascade above's sunlit way whole, while its own rays meet a
surface within a tenth of the reference's distance along 231 of its 243 ways where 43 of 61. Past
the direct light the bounce rooms read, the 8 by 8 reading in brackets, the Cornell box 0.949
(0.970), the thin room 1.021 (1.021), the corridor 0.781 (0.936), the window's room 1.031 (1.029),
the red walls 1.291 (1.590), the strip's room 0.796 (0.822), the grazing floor 1.013 (1.028), the
carried lamp 0.945 (0.966) and the emissive blocks 0.852 (0.856), each within its bound. The
corridor's walls read, in bands of 40 to 70 pixels across the view from its brightest columns, 0.86,
0.84, 0.54, 0.69, 0.79, 0.82, 0.87 and 0.92 of the reference where 0.96, 0.90, 0.72, 0.92, 1.22,
1.17, 1.15 and 1.14, so the far walls' excess goes and the whole corridor reads under. The specular
of the vestibule's walls at 8:00, read against references traced with the lamps on before their
glass let light through, so that the two sizes' ratio alone is read, falls to 0.46 of the 8 by 8
reading on the gray block's side facing -x, 0.88 on its side facing -z and 0.70 on the red block's.
So 16 by 16 alone takes the door at 8:00 0.017 nearer and the corridor further from its reference,
and is not landed, the door's remainder at that size 0.628 of its light, the vestibule's pockets'
lack of the court's sunlit light.

With the pocket mark at 16 by 16 the door view reads 1.071 (0.603) at 8:00 and 1.013 (0.328) at noon
and the lion view 1.113 (0.367) and 0.999 (0.253), where the mark at 8 by 8 reads 1.194 (0.671),
1.015 (0.348), 1.166 (0.395) and 0.992 (0.259), the door at 8:00 within its band of 0.9 to 1.1 and
nearest its reference's pixels of any reading, the lion at 8:00 past it by 0.013. The corridor reads
0.860 past the direct, its bands 0.87, 0.86, 0.68, 0.83, 0.91, 0.93, 0.97 and 1.00, where the mark
at 8 by 8 takes it to 1.383, its bands 1.02 to 1.70. Four rooms then read past their bounds at High,
the thin room 0.044 of its light off its reference against 0.03, the strip's room 0.314 against
0.31, the grazing floor 0.067 against 0.06 and the carried lamp 0.105 against 0.10, and the pocket
probe's test reads its light as NaN, where 16 by 16 alone holds all 42 of the rooms' tests. Global
illumination with the mark takes 4.67 to 4.70 ms in the atrium and 3.89 to 3.92 at the door. The
carried-only march beside the mark at 16 by 16 reads the door 1.446 (0.907) and 1.120 (0.399) and
the lion 1.131 (0.405) and 1.009 (0.251), past the mark alone (`gi.compare`, `gi.probe`, `gi.state`,
`BounceRoomsTests`, `./e3d command gi.passes on`, then `profile`).

**The pocket mark at 16 by 16 and four rays a texel, read on 2026-11-08.** With High's first two
cascades at 16 by 16 texels, one ray a texel, and a probe of the cascades above whose texels meet a
face within their interval for seven eighths of them or more, and not every one, marked as standing
in a pocket and passed over by the probes below, which carry their own rays on past their interval,
Sponza's door view reads 1.050 (0.596) at 8:00 and 1.013 (0.328) at noon and the lion view 1.044
(0.320) and 0.985 (0.246) against references traced with every face's gloss and the lamps off, the
door at 8:00 inside its band of 0.9 to 1.1 with the lion. The bounce rooms hold their bounds but the
grazing floor, 0.063 of its light off its reference against 0.06, 0.059 without the mark. Marked at
three quarters the lion at 8:00 reads 1.112, at fifteen sixteenths the door 1.174, and in the third
cascade and above alone the door 1.156, and with a probe whose every texel meets a face marked as
well, as one in a closed room, the thin room, the strip's room, the grazing floor and the carried
lamp read 0.044, 0.314, 0.067 and 0.105, past their bounds. The same form at 8 by 8 reads the door
1.168 and the lion 1.268. The 16 by 16 texels alone take the floor under a canopy of leaf blocks to
0.134 and 0.155 of the sky's light the canopy holds back, two and a half and five and a half units
under it, where a path-traced reference takes 0.17 and 0.21 and 8 by 8 reads 0.156 and 0.248, and a
probe facing a sunlit metal wall to 1.27 and 1.20 of the reference at a roughness of 0.3 and 0.6
where 1.116 and 1.087, each past its bound. Four rays a texel in the first two cascades, 1,024 a
probe, read the canopy's floor 0.167 five and a half units under, the metal walls 1.21 and 1.16, and
with the mark the door 1.105 and the lion 1.108 at 8:00 and 1.026 and 0.999 at noon, the rooms
within their bounds, and Sponza's world probes take 40.70 MB where 26.33 and global illumination at
1920 by 1080 6.94 to 6.98 ms in the atrium at noon where 4.34 to 4.72 and 5.91 to 5.98 at the door
at 8:00 where 3.56 to 3.69, under powersave-bazzite. Neither form is landed, and the door's
remainder at 8:00 stands at 8 by 8, 0.645 of its light (`gi.compare`, `gi.state`,
`BounceRoomsTests`, `GlobalIlluminationTests`, `./e3d command gi.passes on`, then `profile`).

What the light holds is drawn to be looked at (`BounceViewRenderer`), as `gi.show` and
`DrawBounceWindow` choose it. `gi_view.slang` draws over the window after its shapes and before
ImGui, in the `bounce_view` node after `scene_field_view`. It draws the screen's probes as tiles
over the picture, their light as their rays brought it, filtered, or the share the frame before's
gave, which the filter writes into the blended light's alpha as one more than it; a cascade's rays
or merge, read through a sampled image in the general layout their compute work leaves them in
(`GraphicsDevice.BindProbeVolume`), the recording then adding a barrier from those writes to the
fragment stage and one from that stage to the next frame's rays; and the decoded frame against a
reference uploaded as half floats. `gi_probes.slang` draws a cascade's probes as cubes, an instance
a probe, in the HDR scene's pass after its meshes, so the scene hides them as it hides a mesh.
Through the immediate pass they would be a batch with depth after the program's own, which would
move the line between the scene and the interface drawn over it. The `gi.` settings leave out the frame
before's light or the neighbors' in the screen's filter (flags in `ScreenView.grid.w`), the screen's
probes (the lighting buffer's `Screen.y`), the merge, the surfaces' colors, every surface drawn
white so the frame shows the light alone (`Screen.w`), or every cascade but one, the cascades above
it giving nothing and those below passing its light on where their rays meet nothing (the push of
`gi_merge.slang`). `BounceViewTests` draws each view at `Low` and leaves each part out.

**Global illumination, measured before its fixes.** Each room of `shaders_bounce_rooms` at 800 by
450 on the development GPU, as `build/bounce-rooms.sh <folder> 1024 "Low Medium High" "1 2 all"`
measures it, each quality's frame over every region against a reference of every bounce, and High's
against references of one bounce and of two (`gi.reference <png> <samples> <bounces>`).

| Room | `Low` | `Medium` | `High` | `High` against one bounce | against two |
|---|---|---|---|---|---|
| The Cornell box | −30% | −30% | −33% | −17% | −27% |
| Thin walls, a lamp outside | −54% | −54% | −58% | −15% | −35% |
| A corridor lit from its end | −22% | −21% | −21% | −3% | −8% |
| The sun through a window | −75% | −75% | −73% | −50% | −63% |
| Red walls beside white blocks, outdoors | −1% | −1% | −1% | −1% | −1% |
| A small bright strip | −87% | −87% | −87% | −67% | −77% |
| A floor at a grazing angle | −67% | −67% | −66% | −27% | −45% |
| A lamp carried, a wall moved | −60% | −60% | −60% | −31% | −45% |

The quality moves the error by a few points, and the error grows with the share of the light past
the first bounce, so rays are not what is short. `gi.probe <x> <y> <z> <samples> <bounces>` places
the loss. It reads the probe of the first cascade nearest a point, its own rays' light, its light
merged with the cascades above and its six faces, and traces the light arriving at its middle from
each of its directions as a reference. A probe in each room's middle at High, with the frame's light
given one bounce (`gi.again off`) against its hits lit directly (`gi.probe x y z 256 0`),
and with every bounce against every bounce, as the hit shading is and with the lamps' and the sun's
light at a hit times pi.

| Room | Its rays' hits, once | times pi | Merged, every bounce | times pi |
|---|---|---|---|---|
| The Cornell box | −49% | −2% | −60% | −21% |
| Thin walls, a lamp outside | −48% | +62% | −76% | −26% |
| A corridor lit from its end | no light within reach | | −100% | −100% |
| The sun through a window | no light within reach | | −90% | −70% |
| Red walls beside white blocks | −67% | +5% | −74% | −19% |
| A small bright strip | no light within reach | | −100% | −100% |
| A floor at a grazing angle | −72% | −11% | −81% | −40% |
| A lamp carried, a wall moved | −75% | −22% | −88% | −61% |

So the loss lay in the trace first. `shadeHit` and `shadeProbeHit` in `probelight.slang` lit a hit
as `color / Pi * arrived`, where `directReflected` gives the lamps' and the sun's light as the model
pass has a light, the light a white surface facing it returns, so a lit surface sent on a pi-th of
its light and only the indirect light reaching it, which the probes hold as irradiance, was right
over pi. The reflections' hits through the GPU's rays in `lights.slang` lit the same way. With the
lamps' light times pi the probes' hits come within 2 to 22% of the reference, the thin room's apart,
where they were 48 to 75% under, and each room's frame at High against every bounce gains from 4 to
31 points, to −22% in the Cornell box, −27% with thin walls, −17% in the corridor, −57% through the
window, −57% at the grazing floor and −51% with the lamp carried, the strip and the outdoor blocks
unchanged. The merge and the gather lose little beside it. Each face the model pass reads equals the
one gathered from the merge to the third digit, and the merge trails the rays' own hits by 1 to 7
points. The gather took each texel of a probe's octahedron as an equal share of the sphere, which
read a uniform sky's ±z faces at 0.82 of its light at 4 texels a side, `Low`'s and `Medium`'s first
cascade, and 0.93 at 8, and its ±x and ±y faces at 1.04 and 0.98. What remains after pi is the light
past the first bounce, read at a hit from the frame before's probes. In the Cornell box, with pi,
the probe's merged light is 0.973 with one bounce against the reference's 1.010, and 1.111 with
every bounce against 1.431, so it holds a third of the 0.421 past the first bounce. The thin room's
walls, under the field's cell, let the outside lamp's light through, which pi makes 62% too much at
the probe and 82% at `Low`'s frame against one bounce. The corridor's and the window's probes hold
almost nothing of the sunlit floor's light, a limit of their own to be read, and the strip, 0.06
thick under cells of 0.15, is in no cascade of the field, so its room stays 87% under whatever the
trace does.

The four artifacts the Cornell box shows, each picture the frame at High above the reference with
every bounce, both linear light drawn through the same curve, measured from the frame's light that
`gi.compare` writes beside its difference (`-frame.pfm`):

- **Bands across the floor.** Each row of the floor left of the tall block lies −12.6% to +15.5%
  about a smooth fit at High, where the reference's rows lie within ±2.3% and `Low`'s and
  `Medium`'s within ±4.7%. The screen's probes draw them. With them off the rows lie within ±6.5%,
  with their filter off within ±34% and with their history off within ±28%. The filter weighs a
  neighbor by how near its distance from the eye is, within 2%, and on a floor seen at a slant the
  probes in rows 8 pixels apart lie farther apart than that, so it blends nothing along the slope
  and each row keeps its own noise.
  ![The Cornell box's floor, the frame at High above the reference](assets/bounce/cornell-floor-bands.webp)
- **The floor at the red wall's foot.** The floor beside the wall reads 0.94 of the floor 40 pixels
  on in the frame at High and 0.89 in the reference, so the corner darkens by 6% where it should by
  11%, and it lacks the red the reference spreads onto it.
  ![The floor at the red wall's foot](assets/bounce/cornell-red-wall-foot.webp)
- **The halo under the emissive panel.** In linear light the ceiling falls away from the panel
  faster in the frame than in the reference, to 0.28 of its light at 60 pixels from the middle
  where the reference keeps 0.33, and to 0.15 at 120 against 0.21. The halo reads broad because the
  rest of the ceiling is 31% short of its light.
  ![The ceiling around the emissive panel](assets/bounce/cornell-ceiling.webp)
- **The small block's side facing the green wall.** It is 82% under the reference at High, 76% at
  `Low`, with its green at 0.041 against 0.242, yet its green over its red is 2.6 where the
  reference's is 3.2, so the tint is there and the light a fifth of it, the trace's loss above.
  ![The small block's side facing the green wall](assets/bounce/cornell-small-block.webp)

A fifth shows at the grazing floor's ceiling, a step where the screen's probes end, at the edge of
the field's first cascade, past which the model pass reads the world's probes, which `gi.screen
off` takes away with the probes (above, the frame; below, the frame with them off).
![The grazing room's ceiling with and without the screen's probes](assets/bounce/grazing-screen-step.webp)

On the Cornell box's view global illumination costs 0.36 ms of the GPU at `Low`, 0.44 at `Medium`
and 0.53 at `High`, as `./e3d command profile` names it `global_illumination`, with the frame rate
unlimited (`./e3d eval "SetTargetFPS(0)"`). The fixes are taken in the order of the gain measured,
the lamps' light at a hit times pi, here and in the reflections, with the thin room's leak it
raises, then the light past the first bounce, the screen's filter along a slanted surface, the
gather's shares of the sphere, the step where the screen's probes end, and the sun's light into the
corridor and the window's room.

**The fixes, each measured.** The first takes the lamps' and the sun's light at a hit times pi
beside the indirect light, in `shadeHit`, `shadeProbeHit` and the reflections' hits, so a lit
surface sends on the whole of its light. Every room's frame over every region against every bounce,
by `build/bounce-rooms.sh`, each cell the error before the fix → after it, as in the tables after.

| Room | `Low` | `Medium` | `High` | `High` against one bounce |
|---|---|---|---|---|
| The Cornell box | −30% → −16% | −30% → −15% | −33% → −22% | −17% → −4% |
| Thin walls, a lamp outside | −54% → −12% | −54% → −13% | −58% → −27% | −15% → +51% |
| A corridor lit from its end | −22% → −18% | −21% → −17% | −21% → −17% | −3% → +3% |
| The sun through a window | −75% → −64% | −75% → −64% | −73% → −57% | −50% → −23% |
| Red walls beside white blocks | −1% | −1% | −1% | −1% |
| A small bright strip | −87% | −87% | −87% | −67% |
| A floor at a grazing angle | −67% → −62% | −67% → −61% | −66% → −57% | −27% → −9% |
| A lamp carried, a wall moved | −60% → −52% | −60% → −52% | −60% → −51% | −31% → −15% |

Global illumination costs what it did, 0.36, 0.44 and 0.53 ms by quality on the Cornell box's view.
The thin room's frame passing the one-bounce reference by 51% is its walls' leak, now a share of the
whole light, and a closed room with a lamp under its floor holds 14.6 levels where it held under 8,
both the probes' visibility's to mend.

The second weighs each direction a probe gathers by its texel's share of the sphere, one over the
cube of its octahedron point's distance from the middle, beside its cosine, with the weights scaled
to sum to pi (`octahedronShare` in `gi.slang`, `gi_ambient.slang`), and the screen's probes' rays
the same over their hemisphere, where an equal share read a uniform sky at 1.04 of its light. Every
face of a probe under a uniform sky reads pi to 2% at `Low` and `High` (`GlobalIlluminationTests`).
Before and after, over every region against every bounce and, in the last column, `Low` against one
bounce.

| Room | `Low` | `Medium` | `High` | `Low` against one bounce |
|---|---|---|---|---|
| The Cornell box | −16% → −21% | −15% → −20% | −22% | +4% → −2% |
| Thin walls, a lamp outside | −12% → −8% | −13% → −9% | −27% → −23% | +82% → +89% |
| A corridor lit from its end | −18% → −15% | −17% → −15% | −17% → −15% | +1% → +4% |
| The sun through a window | −64% → −63% | −64% → −62% | −57% → −56% | −35% → −33% |
| A floor at a grazing angle | −62% | −61% | −57% | −18% → −19% |
| A lamp carried, a wall moved | −52% → −50% | −52% → −50% | −51% → −49% | −18% → −14% |

The Cornell box against one bounce comes within 3% at every quality, −2, −1 and −3%, where the
faces along x and y read 4% over and hid part of what the light past the first bounce lacks, which
shows as 5 points more under every bounce at `Low` and `Medium`. The outdoor blocks and the strip
are unchanged, the closed room with a lamp under its floor holds 17.3 levels where it held 14.6, and
global illumination costs what it did, 0.36, 0.44 and 0.53 ms.

The third finds the light past the first bounce short in a cascade's own faces. A ray of a cascade
past the first that met a surface before its interval began was blocked dark, so those cascades'
faces lacked every surface nearer their probes than the interval's start. With one bounce, a
probe of the second cascade in the Cornell box read 63% under a reference of the light arriving
at it (`gi.probe 0 2.5 0 512 0 1`). Most of that box lies past the first cascade's reach from the
view's camera, so its surfaces, and the hits that read them for the indirect light reaching a
surface, took those faces. Such a ray now brings back the surface's light for its own probe's faces,
alpha a half, and the probe reads 5% under. The merge into the cascade below still reads it as dark,
since the surface lies nearer that probe than the ray below reaches. Taken as light, it read the
ceiling beside the lamp for one two units off, up to 26 times too bright along those ways, and
blocked dark in the merge the first cascade stays where it was, 2% under with one bounce. Before and
after, over every region against every bounce.

| Room | `Low` | `Medium` | `High` | `High` against one bounce |
|---|---|---|---|---|
| The Cornell box | −21% → +2% | −20% → +2% | −22% → −10% | −3% → +11% |
| A corridor lit from its end | −15% → −9% | −15% → −9% | −15% → −8% | +5% → +13% |
| A floor at a grazing angle | −62% → −53% | −61% → −50% | −57% → −46% | −8% → +15% |

The thin room, the window's room, the carried lamp, the outdoor blocks and the strip read within a
point of what they did, and the probe in the Cornell box's middle reads 15% under with every bounce
where it read 20%. Shading those rays costs 0.006 to 0.008 ms, for 0.36, 0.45 and 0.54 ms by
quality. The Cornell box's reference frame is drawn again, its back wall and blocks brighter.

The fourth weighs the screen's probes by the plane of the surface rather than by their distance
from the eye. The filter reads each neighbor's point from the depth under its tile's middle and
weighs it by how far that point lies from the plane of the probe's surface, and the model pass
carries the pixel's own plane to each of the four probes' tile middles by how its point moves from
pixel to pixel (`ddx` and `ddy` of its position) and weighs each by how near its distance from the
eye is to that plane's there. Weighed by distance alone, rows of probes 8 pixels apart on a floor
seen at a slant lay further apart than the 2% allowed, so the filter blended no row with the next,
and beside an emissive wall at the floor's far end the model pass found no probe near enough, took
the world's probes, and the wall's light ended in a line, falling by half within four rows where it
falls by 18% at most (`GlobalIlluminationTests`). The rows of the Cornell box's floor lie this far
about a smooth fit.

| Quality | Before | After | The reference |
|---|---|---|---|
| `Low` | −4.1% to +4.8% | −1.1% to +2.3% | ±2.3% |
| `Medium` | −3.0% to +4.3% | −1.3% to +1.6% | ±2.3% |
| `High` | −12.9% to +15.3% | −4.0% to +5.9% | ±2.3% |

What is left at `High` is the world's probes, whose blend between probes 1.2 units apart shows on
the floor by itself at ±8% with the screen's probes off, the history changing it little, −3.3% to
+5.2% with it off. The
error over every region moves a point at most in any room, and the cost is within the noise,
global illumination 0.37, 0.45 and 0.54 ms by quality and the scene's pass 0.16 ms.

The fifth takes on the leaks. Each probe keeps how far its rays went along sixteen by sixteen before
a surface stopped them, the trace writing each ray's distance and the gather laying them out as the
probes' reach, and `bouncedAt` weighs a probe by whether a surface, taken three tenths of the
probes' spacing off along its normal, lies within that reach, its weight falling to a twentieth over
an eighth of the spacing past it, a cell of the probes' cascade (`probeSees` in `gi.slang`), as DDGI
weighs its probes by the distances they traced. Cut to nothing over a quarter of the spacing, the
weight left a pixel with one or two of its probes seen to their light alone, which drew a notch
beside the Cornell box's tall block and a smear by its green wall. A closed room with a lamp under
its floor took 15.3 levels of the lamp's light, lent by the probes beneath the floor to the walls by
it through the light past the first bounce, which `gi.again off` took to nothing. It takes
1.6, and its test's bound is 8 again, the lamp over its roof giving 6.1. The thin room's leak was
the field's. Its walls, 0.1 thick in cells of 0.15, lay between two cells' middles, each 0.025
outside the wall, so a march toward the lamp outside stepped over them and the lamp lit the floor
inside, which the room's probe read on its face toward the floor at 255% over a reference of hits
lit directly. The field holds a wall thinner than a cell, where it held one thinner than half a
cell, as a sheet half a cell thick about its middle, and that probe's hits read 6% over where they
read 63%. Before and after, over every region against every bounce. Kept at eight by eight, a
direction of the cascades of sixteen a side took the mean of the four rays in it, some 25 degrees
across, and the far end of the closed corridor of `CascadeEdgeTests`, in the fourth cascade with
probes sixteen units apart, took the sky-lit outside from probes whose rays passing beside the
corridor and meeting its walls were blended so, 0.499 of the light of the same end open where 0.183
kept at sixteen, each ray its own direction. The window's room of `shaders_bounce_rooms` reads 0.247
of its light from its reference at `High` where 0.232, brighter on each surface than a reference it
reads over, and every other room within 0.001 (`BounceRoomsTests`). The reach takes 1.05 MB at
`High` where 0.26, and global illumination in Sponza's door and nave views at 1920 by 1080 as long
as before within the runs' spread (`./e3d command profile`).

| Room | `Low` | `Medium` | `High` | `High` against one bounce |
|---|---|---|---|---|
| The Cornell box | +1% → +7% | +2% → +8% | −10% → −6% | +11% → +17% |
| Thin walls, a lamp outside | −8% → −32% | −9% → −32% | −23% → −43% | +58% → +18% |
| A corridor lit from its end | −11% → −19% | −10% → −18% | −9% → −16% | +12% → +3% |

The thin room reads under every bounce as the other rooms do, its leak having covered the
shortfall, and the Cornell box passing its reference by 7 and 8% at `Low` and `Medium` and the
corridor falling 8 points are the light the probes weighed out had lent them; the window's room,
the grazing floor, the carried lamp, the outdoor blocks and the strip move a point at most. The
Cornell box's small block reads its side facing the green wall 26% under at `Low` and 44% at `High`,
where it read 76 and 82% under before the first fix. The floor at the red wall's foot still darkens
by 3 to 6% where the reference darkens by 11%. The merge's bilinear fix, which the corner was to
have, is not tried. It needs each parent's light from its interval's start kept apart from the early
hit the third fix keeps for the parent's faces, and a march from this probe's interval end to each
of eight parents' interval starts for every direction of every merge. The reach costs some 0.05 ms
at each quality, global illumination 0.42, 0.51 and 0.59 ms, the scene's pass 0.012 ms more at
0.173, and 0.75 MB at `High`, where the world's probes take 5.32 MB.

The sixth was to read the sun's visibility at a hit from the shadow cascades rather than trace it
through the field's cells, for the sunlit floors the window's and the corridor's rooms hold little
of. Measured first, the hits were right, and the probes beside the window room's patch of sun read
their rays' light 0% and 20% from a reference of hits lit directly. The loss was the merge's. The
probe in the room's middle read its face toward the floor 78% short with one bounce, the patch lying
past its rays' reach, and every probe of the cascade above that could see it met the floor before
its own interval began, which the merge reads as dark (the third fix). Each cascade's rays reach
four times its probes' spacing, where they reached twice, as far again as the next cascade's
interval begins, so a surface its probes meet early this probe's ray meets itself; the middle probe
reads 15% short where it read 50%. Over every region against every bounce.

| Room | `Low` | `Medium` | `High` | `High` against one bounce |
|---|---|---|---|---|
| The Cornell box | +7% → +17% | +8% → +17% | −6% → +5% | +17% → +30% |
| Thin walls, a lamp outside | −32% → −10% | −32% → −9% | −43% → −14% | +18% → +76% |
| A corridor lit from its end | −19% → −18% | −18% → −17% | −16% → −16% | +3% → +4% |
| The sun through a window | −62% → −50% | −62% → −50% | −56% → −50% | −20% → −10% |
| A floor at a grazing angle | −53% → −35% | −50% → −33% | −45% → −27% | +17% → +56% |
| A lamp carried, a wall moved | −49% → −27% | −49% → −27% | −48% → −32% | −10% → +18% |

The rooms' errors summed fall from 310 points to 245 at `Low` and from 302 to 232 at `High`. The
Cornell box passes its reference by 17% at `Low` and `Medium`, where the probe in its middle, read
at `High`, holds within 5% of hits lit directly, so the coarser qualities' overshoot is left to be
read with their tiers. A room's light fades over more frames once what lights it goes out, an
emissive panel's 22.5 levels left 18 frames on and none 48 on (`GlobalIlluminationTests`). The
closed room with a lamp under its floor holds 1.6 levels as it did, and the sun's visibility from
the shadow cascades is not tried, the hits reading the sun right. The longer rays cost 0.003 ms at
`Low`, 0.05 at `Medium` and 0.07 at `High`, global illumination 0.42, 0.55 and 0.66 ms. The Cornell
box's, Wick's and Manor's library's reference frames are drawn again.

The seventh was for the halo under the Cornell box's panel, its ceiling 31% short away from the
panel in B. The fixes before it took it away, and the ceiling reads 8% over at `Low` and 3% at
`High`, falling from the panel to 0.36 of the middle's light 60 pixels off at `High` where the
reference keeps 0.33. Of the two things the seventh was to measure, the first interval's length is
the sixth fix's, and `High` traces 64 directions in its first cascade already. `Low` and `Medium`
traced 16, and their Cornell box passed its reference by 17%, since a ray of 16 over the bright
patch beside the lamp stood for a sixteenth of the sphere. They trace 64 in their first cascade, as
`High` does. Over every region against every bounce, `Low` and `Medium`.

| Room | `Low` | `Medium` |
|---|---|---|
| The Cornell box | +17% → +6% | +17% → +8% |
| Thin walls, a lamp outside | −10% → −15% | −9% → −14% |
| A corridor lit from its end | −18% → −18% | −17% → −17% |
| The sun through a window | −50% → −53% | −50% → −53% |
| A floor at a grazing angle | −35% → −35% | −33% → −34% |
| A lamp carried, a wall moved | −27% → −32% | −27% → −32% |

The rooms that fall a few points were read brighter by the same coarse rays, a lit patch standing for
a sixteenth of the sphere, and the summed error holds, 245 → 247 at `Low`. Global illumination costs
0.003 ms more at `Low` and 0.007 at `Medium`, 0.42 and 0.56 ms. As `GlobalIlluminationTests` reads
the look on the development GPU at `Low`, with the camera sliding global illumination adds 0.95
levels a frame to the picture's change, where it added 1.23 after the sixth, and 3.48 without the
history, and an emissive panel's room
falls from 211 levels to 24.3 18 frames after the panel goes dark, 5.3 at 24 and 0.9 at 30.

The eighth takes away the step where the screen's probes ended, at the edge of the field's first
cascade, past which a surface took the world's probes alone and a slanted ceiling drew the edge in
stairs. A screen probe past the first cascade takes the light from beyond its rays from the second
cascade's merge, so the screen's probes reach as far as the second cascade does, a probe of the
second whose ray met a surface early lending that surface's light here, as the way along it from
that probe. On a floor fifty units long seen from one end at `Low`, 161 of the 182 probes on it hold
light where 106 did, the rest past both cascades (`GlobalIlluminationTests`). On the grazing room's
ceiling at `High` the largest jumps from one row of pixels to the next, the thousandth part of them
that jump most, fall from 93.8% of the light to 41.8%. The error over every region moves little, in
these rooms and by a point at most in the others.

| Room | `Low` | `Medium` | `High` |
|---|---|---|---|
| The Cornell box | +6% → +6% | +8% → +5% | +5% → +6% |
| A corridor lit from its end | −18% → −21% | −17% → −21% | −16% → −21% |
| A floor at a grazing angle | −35% → −37% | −34% → −36% | −27% → −28% |

The probes past the first cascade trace their rays where they held nothing, which costs 0.028 ms at
`Low`, 0.013 at `Medium` and 0.017 at `High`, global illumination 0.45, 0.57 and 0.66 ms. In the
look, global illumination adds 1.00 levels a frame to the sliding picture's change where it added
0.95, and 3.68 without the history, and the panel's room fades as it did, to 24.3
levels 18 frames on and 0.9 at 30.

Each cascade's light fades into the next across its outer band, eight of its cells, a probes'
spacing (`CascadeBand`), the screen's probes' into the world's across the last cascade's, and the
last cascade's into the light from beyond the probes, a sky over a ground (below), which takes the
place of global illumination past it (`bouncedHold`); a surface's depth in
a cascade is that of its point leaned off it as the probes are read for it, so a floor on a
cascade's lower side, its probes half a spacing over it, lies half a spacing inside. The passes that
read the field to its edge, the occlusion from it, the sun's contact shadows and the glow lights'
marches, fade across the outer band of the field's coarsest built cascade the same way
(`fieldHold`). Every band is read from the coarsest cascade built, and on a side the eye stands near
it ends six cells short of the eye or is none, the field's info carrying the eye (`bandHold`). A
cascade lies 0.35 of its width ahead of the eye, so the eye stands 1.6 to 9.6 cells from its side
behind it, and across that side the last cascade's band gave a closed room's walls the sky's light
whole wherever it reached them, by the heading as the cascades turned with the eye, 0.11 to 0.14 of
the open floor's light at six headings of twelve, where with the band kept clear of the eye they
read under 0.0004 at every one; read from the last cascade while it was not built, a closed room's
floor under an ambient light took 9.4 times the light it settles at in the frames before. The last
cascade's hold is read at the surface itself where that holds more than its leaned point, since a
surface facing the eye leans four cells toward the side behind it, which may stand 1.6 cells behind
the eye, and a pillar's face a block before the eye leaned past that side, held nothing and took the
sky's light whole, in the voxel game's cave at three headings of a turn and in `CascadeEdgeTests`
0.157 of the open floor's light where 0.0006. A reflection's hit lies where the eye does not look,
so a glossy floor can mirror a wall past the last cascade's side behind the eye, which takes the
sky's light unhidden. A probe's ray that leaves the field through that side takes the sky as well,
so a cave reaching past it lets a little in. One of 30 by 30 blocks under a hill reads 1.7 levels of
255 at `High` with the game's own shading off and 0.01 with the sky left out of the probes' rays;
and at `Low`, whose last cascade's rays reached 16 units, a cave wider than that took the sky past
them at every heading, that one 27 levels, until the last cascade's rays went on to the field's edge
(the grazing floor's room, below). Read from one cascade alone, the light stepped at each one's end,
on a canyon's floor under a sky with no sun, seen from twenty units up and twelve degrees down as
the voxel game's hills were, from one row of pixels to the next by 14% at the screen's probes' end
at `High`, 10% at the third cascade's and 15% at the last's, by 18% twice at `Medium` and by 25% at
`Low`, whose screen probes end with its last cascade, and on the game's hills at sunset from 0.6 to
1.0 of the sky's light where the last ended; faded, the canyon's floor changes from row to row by
3.7%, 3.8% and 1.9% at most at 320 by 180 (`CascadeEdgeTests`) and by 2.9%, 3.0% and 1.0% at 640 by
360.

The light from beyond the probes is a sky over a ground, the distant ambient (`distantAround` in
`lights.slang`), faded in across the last cascade's band, an eighth of its width. The sky's light
from above, the environment's irradiance straight up or the ambient lights' light, lights the share
of the sphere above a surface's horizon, (1 + n.y) / 2 of it, and below the horizon the ground sends
back its color times the sky's light on it and each directional light's on a floor
(`distantSun`), the ground's color taken as the surface's own. The shadowed light's share is read
through the shadow map where the ground the face looks at lies, the point moved along its normal by
a cell of the field's coarsest built cascade and read as a floor (`groundReached`), since at the
point itself a face turned from the sun lies behind its own mesh as the sun sees it and would take
none of the sunlit ground before it. So a wall with the sun behind it takes the ground lit where its
own shadow ends short of that point and shadowed where it reaches past, as a hill's shaded side in
its own long shadow at a low sun does, at nine more taps of the map for the pixels past the probes
that face some ground. A floor takes the sky's light from above alone, which the environment's
irradiance along its normal gives it too, and a wall half the sky and the ground's light, where the
irradiance along its normal gave it the map's light below its horizon whole and the ambient lights
all of theirs. Along a wall facing
the sun beside a floor under a sky, seen across the field's edge at 320 by 180, the largest change
from one pixel to the next fell from 2.32% to 0.88% at `High`, where the last cascade ends, and the
wall past the field read 2.8% darker than inside it where 6.3%; the floor's 0.27% is the same
(`CascadeEdgeTests`). With global illumination off a surface takes the environment's irradiance
along its normal and the ambient lights' light whole.
In `games/Ore` seen from its highest column, its field set to two cascades of a quarter block so
the field's edge lies on its land sixteen blocks out, the grass tops and the far hills past the edge
take the sky over a ground where they took the environment's light whole, up to 59 sRGB levels
apart. At Ore's own four cascades of half a block the field reaches past its 48 columns, and no
pixel changes by more than 9 levels.
![Ore past its field's edge, without the distant ambient and with it](assets/cascades/ore-field-edge.webp)

The ninth gives the field the light of an emitter thinner than a cell. A strip 0.06 thick on a wall,
under cells of 0.15, painted no cell its own, the wall nearer every cell's middle, so its light was
nowhere in the field and added nothing to global illumination. A probe beside it read none of the
4.1 its face toward the strip should have. Each emissive instance carries its thinnest extent, its
mesh's bounds along its own axes scaled into the world, and where that is under a cell a third
splat lends the cells within half a cell of its triangles its light times its thickness over the
cell, the share of a cell's face it covers, the most any of its triangles gives, in a buffer of
256ths a channel (`field_splat.slang`). The resolve gives a cell the larger of that and its nearest
surface's light, so an emissive panel under a ceiling, which paints its own cells, is not counted
twice. That share gave a strip its 0.4 and an emissive sheet as thin a seventh of its light where
its face covers a cell's face whole, and half a cell left out the cells inside a wall a sheet lies
flat on, exactly half a cell behind it, which the field blends with those in front where it is read
at the sheet, so a sheet 0.02 thick on a wall emitted 1.27 of its 2 at its face. The share is read
from the area of the emitter's faces near each cell, those a closed mesh turns toward the cell,
within a square a cell wide about the cell's middle laid on each face, seen along each axis and
taken along the axis they cover most of, a whole face at most, and lent to the cells within a cell,
so the sheet emits its 2 and the strip keeps its 0.4 (`SceneFieldTests`), where summed over
the axes a strip's front and top faces would lend a cell beside it twice what it shows from either. The probe beside the strip reads 12% under a reference of hits lit directly, the one in the
room's middle 78%, the band the strip's light lies in seen there across some seven degrees, and the
strip's room reads 45, 44 and 41% under every bounce by quality, where it read 87%. A closed room lit
by such a strip alone reads 131 levels on its floor where it read none (`GlobalIlluminationTests`).
The Cornell box's panel, 0.06 thick too, lends its edge's cells its light, the box 1 to 2 points
brighter, +7, +6 and +8%, and every other room moves a point at most. The splat runs in a loop of
its own, after a branch every thread takes alike, where in the loop of the distances and the paint
it cost a cascade's build 0.027 ms with no emitter at all; a build with no such emitter clears and
reads none of the buffer, and a cascade's build in `shaders_scene_field` takes 0.459 ms where it
took 0.455 (`field.rebuild 4000`). Read from the faces' area, the lend costs the two builds a frame
of `shaders_bounce_rooms` 0.350 ms where its first share cost 0.343 (`field.rebuild 4000`, twice
each). A panel 0.06 thick under a ceiling, as the Cornell box's, emits its whole 2 at its face where
it emitted 1.8, and the ceiling a tenth past its edge emits a fifth of it where it emitted none,
from the cells whose squares take in part of its face, so the Cornell box reads +9, +7 and +10% by
quality where it read +7, +6 and +8%, and the strip's room −46, −44 and −42%, the rest as they were
(the references `build/bounce-rooms.sh` made, compared with `gi.compare`). Global illumination costs
0.44, 0.57 and 0.66 ms. The look is read from here over five slides of the camera, along x either
way, up, ahead and askew, and global illumination adds 0.87 levels a frame to the picture's change,
0.51 to 1.28 by slide, where it adds 3.10 without the history, 1.39 to 3.92, and the panel's room
fades as it did.

The tenth holds the fade. Each frame a probe's rays take the indirect light reaching what they meet
from the probes of the frame before, so once a light goes out its indirect light goes on, less
each frame by what the walls send on. An emissive panel's room in a render texture fell under a
level of light 30 frames after the panel went dark at `Low` and 28 at `High`, and a lamp carried
across a room split by a wall left light behind it for 14 and 13 frames, a quarter of a level a
channel over where the picture settles. A probe now sums its own light, what its rays bring
straight from the sun, the lights and emissive surfaces, with all they bring, a workgroup of 64
rays at a time in the trace, added up in the gather, and where its own light fell by a fifth or
more against the frame before's, the next frame's rays take the indirect light at the share its
own light kept, channel by channel. A probe whose own light is under a quarter of all its rays
bring is judged by every probe's own light summed instead, since its own light is too little of
its light to say what went out. The two do different work. Judged by its own light alone, the
light the lamp leaves behind goes in 8 and 7 frames, and the panel's room in 29 and 26, since most
of the room's probes are lit more by the panel's indirect light than by the panel, under the
quarter; judged by the sum alone, the room goes in 2 frames at both qualities and the lamp's trail
stays at 14 and 13, since a lamp carried keeps the sum. Together the room goes under a level 2
frames after the panel and the lamp's trail in 8 and 7 (`GlobalIlluminationTests`, the room read
each frame and the lamp's picture against where it settles 90 frames on), and a corridor around a
corner from a lit room, whose probes see none of its lamp, falls to nothing within a frame of the
lamp going out, where taken whole it kept 156 of its 241 levels 24 frames on. A share for a fall
alone made the light the lamp has not yet brought to its new side worse, 10.3 levels short the
frame after where 8.4 were taken whole, the indirect light left on the old side gone before the new
side's came, and a light that flickers would have its indirect light cut at each fall and kept at
each rise, so a rise by a quarter or more is taken at its share as well, four times the indirect
light at most, and the
light not yet come is 8.1 levels short the frame after and goes in 12 and 11 frames where it went
in 15 and 13. Where nothing changes the shares are whole and every room reads as it did, the hold on
or off (`gi.follow off`); the sums of a cascade that moved since the frame before are not
set against each other, and the five slides' crawl holds to the hundredth, 0.86 levels a frame
(0.51 to 1.28) against 3.10 unheld (1.39 to 3.91), which `GlobalIlluminationTests` now reads
over the five. Blocks circling a lit room with the camera still change the picture 1.08 levels a
frame at `Low` with the hold and 1.06 without, and 0.97 at `High` either way, so the field's stamps
of moving meshes do not set it off. Global illumination costs 0.444, 0.585 and 0.676 ms where it
cost 0.438, 0.576 and 0.661, timed one after the other on the Cornell view of
`shaders_bounce_rooms`; summed by one thread a probe in the gather, the 256 rays of the finer
cascades cost `High` 0.022 ms.

The eleventh reads the three rooms still far under after the tenth, which look too dim from afar,
at their probes, with `gi.probe` at `High` against references of no bounce, one bounce and
every bounce, and finds two causes, the first in most of the rooms. The reference counts the
bounces after the first
surface a path meets, so a probe's rays with `gi.again off` are set against its reference
of no bounce. In the window's room a probe a unit past the sunlit patch read the light straight
from the sun 70% short, and the room's ceiling and side walls read 0.003 of the reference's 0.086
and 0.07, 91 to 97% short at one bounce already. The room is six units across and three high, a
whole number of the first cascade's spacing of 1.2, so its walls and ceiling lie in planes of its
probes, which stand inside them and hold nothing, and a surface weighed its probes at its own
point, the trilinear weight all on those in its plane and none on the row in front. Weighed from a
point half the spacing off the surface along its normal, the row in front takes the weight that
the probes inside the wall drop. Each room's error over every region against its reference with
every bounce (`build/bounce-rooms.sh`'s references, `gi.compare`), by quality.

| Room | `Low` | `Medium` | `High` |
|---|---|---|---|
| Cornell box | +9% → +10% | +7% → +8% | +10% → +11% |
| Thin walls | −15% → +6% | −14% → +6% | −14% → +6% |
| Corridor | −21% → −21% | −21% → −21% | −21% → −21% |
| Window | −53% → +8% | −53% → +10% | −50% → +17% |
| Red walls | −1% → −1% | −1% → −1% | −1% → −1% |
| Strip | −46% → −15% | −44% → −24% | −42% → −15% |
| Grazing floor | −37% → −8% | −36% → −5% | −28% → +13% |
| Carried lamp | −32% → −5% | −32% → −4% | −32% → −4% |

The errors summed fall from 214 points to 74 at `Low` and from 198 to 88 at `High`. A lean of 0.3
of the spacing reads within two points of it in every room, and 0.75 brings the Cornell box to +6
and +8% and takes the thin room to +12% and the grazing floor at `High` to +17%, 76 and 99 summed,
so it is half. A closed room whose ceiling and walls lie in planes of probes, lit by an emissive
panel on its floor, reads 191 levels on its ceiling at `Low` and 195 at `High` where it read 9.8
and 13.3 (`GlobalIlluminationTests`). The window room's middle probe brings 22% over the
reference where it brought 46% under, its light straight from the sun still 20% short and the
light past the first bounce over, as the Cornell box reads over too, and its walls and ceiling
read 32 to 48% over at `High` where they read 91 to 97% under. A surface in a plane of probes now
marches to the row in front, where it marched to none, so global illumination costs 0.473, 0.621
and 0.720 ms where it cost 0.446, 0.588 and 0.678, timed one after the other twice. More light
passes the first bounce, and it takes longer to settle. Taken whole, the panel's room falls under a
level 45 frames after the panel where it fell in 30, and with the hold in 2 still; the lamp carried
across the split room leaves 3.2 levels behind it where it left 8.5, the room settling brighter, of
which the hold keeps 0.17 at `Low` and 0.22 at `High` 4 frames on where taken whole it keeps nine
tenths, the last of it under a quarter of a level by frames 10 and 9 where taken whole by 18 and 16;
and the light the lamp has not yet brought to its new side goes in 18 frames where it went in 12.
The carried lamp's test reads the share left 4 frames on, since its last part, which lavapipe takes
to frames 11 and 12, lies near a quarter of a level. The corridor, two units
wide, keeps its −21%. Its walls read 0.000 of the reference's 0.004 and every probe of its first
cascade brings nothing, its rays meeting only walls no light reaches straight, since the second
cascade's probes, 2.4 apart, stand at its walls' planes a unit and a fifth either side of its
middle, inside the walls, so no probe carries the sunlit end's light along it into the first
cascade's reach. That is the method's limit. A corridor narrower than the second cascade's spacing
holds none of its probes where their rows fall in its walls, and moving such a probe into the
open, as DDGI does, takes it to the nearer free side, here outside the corridor, 0.1 past the
walls' outer faces against 0.2 to their inner.

The lean, read after it was committed, also takes the five slides' crawl from 0.86 levels a frame
to 0.36 (0.26 to 0.47), and unheld from 3.10 to 1.63 (1.40 to 1.80), as `GlobalIlluminationTests`
reads them.

The tenth's probes judged by every probe's own light summed tied each passage lit by indirect light
alone to every lamp in the level. In a corridor around a corner from its lit room, with a second
room apart whose lamp holds some half of every probe's own light, that lamp going out dimmed the
corridor by 3.3 and 3.7% 3 frames on at the two qualities, and a lamp that flickered there would
flicker it. Such a probe is judged by the own light of the 27 probes of its cascade within one of
it summed, this frame's against the frame before's, and the corridor keeps its light to the tenth
of a level (`GlobalIlluminationTests`). The panel's room still goes under a level 2 frames after
the panel, and a corridor around a corner of walls of 0.72 falls to nothing within a frame of its
own room's lamp going out where taken whole it fades in 22 frames. The rise counts for these
probes too. The light not yet come to the carried lamp's new side goes in 11 and 10 frames where
it went in 18, 1.9 and 1.1 levels short 6 frames on where 5.2 and 4.6, and the light left
on the old side lingers, 0.47 levels at `High` 12 frames on where 0.12, as the probes near the new
place take their indirect light raised by what their own light rose, the new light's first bounce in
it; judged by falls alone they read as the level's sum read them, 18 and 17 frames for the light not
yet come. Global illumination costs 0.468, 0.621 and 0.722 ms against 0.474, 0.621 and 0.719, within
the noise. The slower fade taken whole was read for the loop's gain before it was judged a fault. In
a closed box whose walls are all of one color, lit by an emissive panel, the hold off, the first
cascade's probes' light falls each frame after the panel goes dark by 0.515 at walls of 0.503 once
the field settles, the white panel some 4% of the surface at 1, and by 0.26 to 0.27 at walls of
0.25, so the light past the first bounce keeps its walls' share and no more. The rooms the tests and
`shaders_bounce_rooms` light are white, the tests' of 1, whose light a closed room never loses, so
they fade over more frames now that the lean lets their walls take part.

The probes of a wall's or a ceiling's plane, which the lean passes over since they stand inside it,
are moved into the room. A room's signed error over every region lets one region's excess hide
another's shortfall, as the strip's room's ceiling read 39% over while its back wall read 56% and
its floor 35% under, so each room is read here by the mean of each pixel's difference from the
reference as well, as a share of the reference's light, and the move is judged by it. Each room,
its signed error and its pixels' mean difference, before → after (`build/bounce-rooms.sh`'s
references, `gi.compare`).

| Room | `Low` | `Medium` | `High` |
|---|---|---|---|
| Cornell box | +10%, 18 → +9%, 16 | +8%, 15 → +7%, 14 | +11%, 15 → +9%, 14 |
| Thin walls | +6%, 6 → +9%, 8 | +6%, 7 → +9%, 9 | +6%, 7 → +9%, 9 |
| Corridor | −21%, 21 → −21%, 21 | −21%, 21 → −21%, 21 | −21%, 21 → −21%, 21 |
| Window | +8%, 32 → −8%, 24 | +10%, 33 → −6%, 24 | +17%, 39 → +3%, 28 |
| Red walls | −1%, 1 → −1%, 1 | −1%, 1 → −1%, 1 | −1%, 1 → −1%, 1 |
| Strip | −15%, 46 → −26%, 42 | −24%, 46 → −30%, 43 | −15%, 44 → −23%, 42 |
| Grazing floor | −8%, 13 → −8%, 10 | −5%, 13 → −4%, 8 | +13%, 19 → +10%, 13 |
| Carried lamp | −5%, 12 → −4%, 9 | −4%, 12 → −4%, 9 | −4%, 12 → −3%, 9 |

The pixels' differences sum from 149, 148 and 158 to 131, 129 and 137; the strip's room reads 11
points further under, its ceiling come down to +9%, and the thin room 3 over. Moved to a quarter of
the spacing they sum to 135 and 145 at `Low` and `High`, and moving only probes inside a mesh or
touching one reads the same as moving every probe nearer than a tenth; with the move, a lean of a
quarter sums to 134, 129 and 128 and of three quarters to 136 and 148 at `Low` and `High`, and the
lean stays half, its signed errors the smaller. A closed room whose ceiling lies in a plane of
probes has those probes holding light a tenth of their spacing below it and a probe in the open at
its spot (`GlobalIlluminationTests`). Global illumination costs 0.481 to 0.484, 0.633 and 0.738 ms
where it cost 0.469 to 0.472, 0.620 and 0.722, timed one after the other twice.

The world's probes take the indirect light at their rays' hits from the probes around each hit
that a march through the field reaches (`bouncedSeenAt`), where the screen's probes and the model
pass weigh the probes by how far each one's rays reached (`bouncedAt`), which the trace binds and
did not read. Read through the reach, the trace's hits cost global illumination 0.455, 0.595 and
0.686 ms where the marches cost 0.482, 0.631 and 0.736, and the rooms read within a point or two but
the thin room, +15% and its pixels 14 where +9% and 8, and the corridor, −11% where −21%, which the
twentieth of a probe's weight the reach keeps for one it does not see lends it from the probes in
its walls; and a closed room with a lamp that casts shadows under its floor takes 42.9 levels of the
lamp's light in a channel, where the marches hold it to 2.5 under its bound of 8
(`GlobalIlluminationTests`). The marches stay.

D closes the measurement of global illumination. `BounceRoomsTests` draws `shaders_bounce_rooms`'
eight views at 160 by 90 at each quality and holds each view's difference from its reference, its
pixels' differences in linear light summed over the reference's light, both averaged to 80 by 45,
within 15% over what it read on the development GPU, the references path-traced with 4096 paths a
pixel and checked in under `References/bounce`, 352 KB, the test skipped where the GPU traces no
rays. The views read, at `Low`, `Medium` and `High`, the Cornell box 0.170, 0.153 and 0.166 of its
light, the thin room 0.091, 0.084 and 0.087, the corridor 0.260, 0.259 and 0.256, the window's
0.299, 0.271 and 0.286, the red walls 0.019, 0.024 and 0.019, the strip's 0.511, 0.492 and 0.479,
the grazing floor 0.103, 0.108 and 0.124, and the carried lamp's 0.123, 0.118 and 0.122. In
`shaders_cornell_box` at 800 by 450 global illumination costs 0.37, 0.49 and 0.69 ms of the GPU,
`High` with the field at four cascades, and its world and screen probes take 1.45, 3.87 and 8.06 MB,
with each probe's own light, share and place and its rays' sums now counted by `gi.state`
(docs/materials-light-and-shadows.md). The trace's binding of the probes' reach, which it reads
nowhere since its hits march, is gone.

The guide (docs/materials-light-and-shadows.md) has each quality's GPU time and memory in
`shaders_cornell_box`, and what the reflections cost in `shaders_reflections`. Two things are left.
The screen's probes blend every probe around what their rays meet, since a trace to each cost 0.10
to 0.15 ms there and leaked 3 levels of a lamp's light without it, and a moving mesh takes part in
global illumination as the boxes of its joints or its parts the field holds it as, in its color and
its emission, which a glow light carries where the mesh is small enough to be one, still or moving.
A render target that draws meshes through a camera has screen probes of its own, on
the depth at half its size of the meshes it draws that cast shadows that its occlusion pass draws
(`AmbientOcclusionRenderer.DrawTarget`, `ModelRenderer.DrawDepth` for its id), probes traced, blended and held as the window's on that depth with a history of their own, let go
the frame after one the target is not drawn in (`GlobalIlluminationRenderer.DrawTarget`, before the
target's pass), and its buffer says to read them first (`TargetIllumination`). The `targets` node
runs after `global_illumination` for that, before the window's `shadows`, so a target reads this
frame's world probes. Two views of `games/Sumo` at 640 by 720 take 1.14 ms of the GPU at `Low` in
`targets` where they took 0.62 with the world's probes alone, and a target's room reads within a
tenth of a level of the window's (`GlobalIlluminationTests`), where it read some 60 levels apart. A
probe capture reads the world's probes alone, its buffer given the window's probes and its cascades
with the screen's probes and reflections off, and a target's glossy surfaces reflect the probes and
the environment alone. Where the window draws no mesh the field is placed around the first target's
camera and holds the targets' meshes (`SceneField.Gather`).

The light went on settling for a dozen frames and more after the camera moved, as the voxel game
found in a closed white room at night lit by one emissive block on its floor. Still, the picture
changes nothing, and drawn at 320 by 180 at `High` through the game's field, the frames after a walk
of four blocks over 20 frames changed 0.72, 0.50, 0.36, 0.26 and 0.19 levels, and after a quarter
turn in one frame 3.48, 2.07, 1.55, 1.09 and 0.84 (`GlobalIlluminationTests`). Two causes, each of
which the other's mend leaves standing. A screen probe's ray that met nothing took each world
probe's light from the one texel of its octahedron the ray fell in, and the normal a probe rebuilds
from the depth wavers a degree or two off its surface's, so a ray near a texel's border flipped to
the next as the camera moved; on a wall square to the world's axes half the 16 rays lie on such
borders, the hemisphere's 4 by 4 falling on the edges of the octahedron's 8 by 8. The 5 by 5 filter
made the flips the blotches the walls showed, the frame before's light averaged them while the
camera moved, and once it stopped the light drifted from that average to the one pattern that stood,
a fifth of the way each frame. The hold within twice the spread of the light around never caught it,
since that spread is the flips' own. Read between the four texels around each ray, the light changes
smoothly with the ray's way. And the world's probes' rays read the indirect light of the frame
before at their cascades' corners of this frame, where the faces had been gathered at the frame
before's, so once a cascade moved with the eye, by a probe's spacing as its middle passes each
spacing, each probe took the faces of a probe a step or more beside it, and the light past the
first bounce, fed from those faces each frame, took ten frames and more to find itself; the cascades
lie a third of their width ahead of the eye, so a turn moves every one. Read at the corners they
were gathered at, the walk's frames after change 0.24, 0.17, 0.13, 0.09 and 0.07, and the turn's
0.18, 0.13, 0.10, 0.08 and 0.06; with the texels alone the turn's fifth reads 0.69, and with the
corners alone the walk's reads 0.19. A test holds each fifth frame under 0.12. The slide through the
Cornell box loses its crawl with the flips, as above, 0.33 levels a frame to −0.03 and unheld 1.61
to 0.03. The four texels cost global illumination some 0.04 ms in `shaders_cornell_box` at 800 by
450, 0.405, 0.534 and 0.735 ms at `Low`, `Medium` and `High` where it took 0.367, 0.494 and 0.696,
measured as the guide measures it, by `./e3d command profile`'s `global_illumination`. Against the
path-traced rooms the Cornell box reads 0.203, 0.180 and 0.183 of its light where it read 0.170,
0.153 and 0.166, the strip's 0.466, 0.473 and 0.448 where 0.511, 0.492 and 0.479, and the carried
lamp's 0.119, 0.103 and 0.109 where 0.123, 0.118 and 0.122, the others within a hundredth, the eight
views summing 4.59 where they summed 4.62 (`BounceRoomsTests`, each bound moved to 15% over its
view's reading). The corners change no room's reading. What drift is left lies on the floor before
the emissive block in patches a tile wide, where some of a probe's 16 rays meet the small bright
block and the rest miss it, as the world's probes show lobes around a small emitter.

Small emissive surfaces are lights inside global illumination (`GlowLights`, `glow.slang`).
The voxel game found a glowstone on its floor drawing eight lobes on the floor around it at `High`,
its pool ending two blocks out, and seen from forty blocks no pool at all. Measured on the engine
first, the cause was the probes' horizon and not the field's hold of the block or the first
cascade's directions. The world's probes stand at odd block coordinates, so the lowest layer above a
floor lies level with the block's top, whose upward faces the floor reads through the lean, and the
layer under them lies inside the floor; with the screen's probes off the floor beside the block read
nothing at either cell, and the block lifted a block off the floor lit it with no lobes. So the
floor took the block's light from the screen probes' sixteen rays alone, twelve of them 18 degrees
above the horizon at fixed azimuths, whose gaps of 26.6 and 36.9 degrees met the block's 28 at two
blocks at some angles and not others, and their reach of two blocks was the pool's edge. Sixty-four
rays took the pool at a block and a half from 0.119 to 0.048, the sixteen having taken the block for
a whole texel each where they met it, a set turned 22.5 degrees left the lobes, and the first
cascade at 256 directions changed nothing.

An emitter whose box is no longer than twice the first cascade's spacing is carried as a light, its
box in the world, its emission and its mesh's surface over its box's, the 64 nearest the eye, each
reaching as far as it lights a surface by a 300th of its own light; emitters square to the axes that touch and
emit the same light are one light of the box around them, the faces they press together left out of
its surface. A mesh of many emitters, as Ore draws its ore, is cut into its parts, its triangles
joined where they share a corner (`GlowLights.PartsOf`), and carried where each part is, a light
each, naming the faces of its box its triangles lie on, two bits an axis packed with its share
(`glowShare` and `glowFaces` in `glow.slang`), so a block showing its top and one side emits from
those alone, where spread over six faces it lit the ground before its side by a third; a part flat
as one face is a hundredth of its size thick about it. The field and the ray scene mark such a mesh
whole, so its parts past the 64 nearest light nothing a probe carries to the ground around them,
where taken whole the mesh lit it through the probes' rays; Ore holds 69, `gi.state` counting them.
Its light at a point is that of the faces of its box the point lies before, in closed form within
four of its half diagonals, Lambert's sum over each face's edges clipped to the point's horizon by
Heitz's fit of the arc, and past them each face as points, cut along its longer side into pieces
about as long as its shorter, four at most, or a face about square into quarters, within 1.6% of the
closed form there; as one point a face read 7% over it, a block's, and 11%, a rod's 2 by 15 by 2
sixteenths, which stepped the floor's light around the voxel game's end rod by 7 to 9% where the
forms met, and cut so the rod's floor reads a path-traced reference within 2% to 1.6 blocks, past
which its reach fades it, and bends nowhere (`GlowLightsTests`). How much of it a point sees is
marched through the field, at each step the way's clearance from the nearest surface against the
cone the light spans there, so a shadow's edge is as soft as the light is wide, as a distance field
gives a penumbra, a surface counted only where it lies nearer than the point's own plane and the
light's own box, and inside a surface the share read by stepping out of it along the point's normal
and, where the field's slope there leans across the way, across it toward the nearest face, the
nearer way out kept, once after the march at the step that lay deepest inside, and at each step
bounded by the way to the nearest face, which the way out is no shorter than, the march ending by
its own condition where the bound leaves nothing. Each way out ends where it left the surface, the
step that overshot taken back by the distance read past it, so the depth under an edge goes to
nothing as the way grazes it and meets the share outside. Ended at the step's end, a way that grazed
an edge was at least half a cell under it, and in the voxel game's room of a lamp of four glowstones
beside a pillar of two columns, the wall behind the pillar rose by 22 to 24% of its light in 20
pixels in every band of rows, the step's place moving by up to 17 pixels at the pillar's top and
foot, where a path-traced reference of 1,024 paths rises smoothly. The frame now rises by 5 to 7% in
any 20 pixels there, the dark side 0.95 of the reference where 0.78, the 27 cases of
`shaders_bounce_rooms` within 0.0003 of their shares, the glowstone room's walls a point nearer the
reference, and the GPU time of global illumination and of the model pass the same
(`GlowPillarTests`). The cost is a penumbra that follows the probes' points more behind a wall one
cell thick, whose depth under its top is read from the field's distance there, a turn of five pixels
moving the floor's light behind it by 5.4% where 2.2% (`GlowPenumbraTests`). Read at each step by a
loop inside the march's own, or the march left by a break inside a wall, it lost the device on the
development GPU in a closed room with a lamp inside seen from outside, an MMU fault through the
constant cache (Xid 31) for which the validation layer's GPU-assisted checks found no read out of
range, and a test holds the room (`GlowLightsTests`). The screen's probes march to the middle of
each light in reach first, and to the halves of each face of each light that gives the probe's
surface an eighth or more of the light it sees by those marches, halved across the axis that rises
most from the surface, or the longer where neither rises more, and keep a byte of each such light
and the fainter ones' light by their middles' marches summed. Taken of the lights' light unhidden, a
block hidden behind a wall raised the sum and sent a lamp the floor sees whole to the fainter ones
at every probe, and at Low the floor beside the lamp read 0.0599 with the block lit and 0.0619
without, where its reference reads 0.0645, and taken of the light seen it reads 0.0620 with the
block lit (`GlowTierTests`). Under a row of three emissive blocks touching under a ceiling, one
light, with a block
floating under its middle, the face halved along its short side was marched at two points on its
middle line, both behind the block from the floor under the whole row, and a march passing inside
the block's side read as deep as the block is tall, so the floor three blocks under the block read
0.74 of a path-traced reference and beside it 1.09, where 0.98 and 1.07 with the longer side halved
and the way out taken across (`GlowLightsTests`). Each half counts by its own light as a point, its
area by the two cosines over the square of its distance. Weighed by the box's half size along the
face's normal in place of the face's area, alike for a cube, four emissive blocks two by two weighed
the side a pillar beside them hid at a quarter of its due against the face it left open, so the wall
past the pillar read 0.07 to 0.19 more of the light seen past it than a path-traced reference, and a
red wall in the voxel game 1.2 to 1.3 of its reference; weighed by area, within 0.03
(`GlowLightsTests`), and the red wall 0.90 to 0.98. Each marches from a point of its tile that moves
from frame to frame, the middles of the tile's four by four cells in the order of Bayer's matrix, so
a round of sixteen frames marches from each texel of the half-sized depth under the tile once, while
the probe's tiers and its rays stay at the tile's middle. A pass over the half-sized depth
(`gi_screen_glow.slang`) takes each texel's light from the four probes around it, where they marched
from, weighed by how near each is, how alike its normal is, how near its distance from the eye is to
the distance the texel's plane lies at along its way, and how near that plane the depth lies a third
and two thirds of the way to it, so a probe on the floor past a wall does not lend the floor before
the wall what it sees; where none of the four is so, the four of the four by four around that count
most. The texel's normal is taken along each axis toward the side whose next two texels go on in a
line, so a texel at a wall's foot takes the floor's. The pass blends the light with what the texel
held the frame before where its surface was, from the texels of the frame before as far from the eye
whose normal lies within 60 degrees of the texel's, kept beside each texel's state. A texel holds
its light as a share of its own surface's rough light, and taken by their distance alone, the texels
of a wall at a corner lent the floor along it the wall's share, a line of light along the ninth
room's corners a texel apart, the corner 37% over the floor and the wall beside it at 800 by 450
where 4% under (`BounceRoomsTests`). Within 25 degrees, a surface's own texels at 160 by 90, two
pixels wide and their normals taken from a wavering depth near its edges, lost their blend too, and
the ninth room's view read 0.0506 where 0.0502. The blend is a running mean over the first round and
a thirty-second
of each frame's after it, an eighth while the view moves, a moving view's blend counting as one
frame's so the mean starts anew where it stops. The blend is dropped where no texel of the frame
before held the surface, where a light that reaches it has a place whose light the frame before did
not have there, the lights kept in their places from frame to frame (`GlowPlaces`), or where, after
a round, the frame's light lies further from it than half again the furthest the frames' light had
lain, that furthest let go by a sixty-fourth a frame. A blend younger than a round is dropped as
well where the field's cascade under the texel was built again in the frame, within the box around
the meshes that came or went in it, which the view's bytes carry, since before the field holds a
wall the probes see a lamp past it. Held whole in the blend, those first frames left a penumbra
straying from where it settles by 6.3% two rounds after an app began and under 1% only after 110
frames, and with the young blend dropped by 0.5% (`GlowPenumbraTests`). What a texel keeps is, of
the light near it that gives it the most, within twice its box's half diagonal, its share of that
light's rough unhidden light, half its box's surface over the square of the distance from the box
(`glowLightRough`), which the model pass scales by the same worked out at the pixel with the pixel's
own normal, so a lamp's light falls away at each pixel as it does across the lamp's thickness, and
the other lights' light as it is. The model pass reads the two by two texels around a pixel, each
weighed by how near it is, how alike its normal is and how near its distance from the eye is to the
pixel's plane's there. A pixel whose like texels no probe holds, as a sliver of floor between two
lamps, marches to the middles of the four brightest, one on a light's own surface takes no other's,
and a view with no screen probes marches, where the device traces no rays, from each point of its
depth to the faces' halves of the four brightest, as the probes do, but for a half that gives the
point under a 200th of the glow light it takes before shadow, for which the halves of the light that
are marched stand (`glowLightShown`). At
Sponza's three views with the lamps on such halves were 17 to 30% of a pixel's and took 20 to 36% of
its steps, and leaving them moved each view's light at High by less than a second run of the tree
before moves it. A quad's helper lanes, which the GPU runs beside its drawn pixels for
their derivatives and which show no pixel, march to no glow light (`helperLane`), since
a wave runs until its longest march ends and nothing after the sum takes a derivative of
it. Drawn both ways in one frame each of Sponza's three views was equal to the bit, and
with the lamps on `hdr_scene` fell by 14% at view 1, 4% at the door and 11% at the
gallery. A probe's ray's hit marches to the middles of the two brightest, so the walls a
lamp lights reflect its light on. A light gives nothing to a point within half a cell of its box
whose normal leads out of it, the light's own surface, since a hit lies anywhere within a fraction
of a cell of a face and the field's normal tilts near its edges, so part of the face rose above the
hit's plane and lit it. On lavapipe the block's faces lit themselves and added 0.018 to the floor
two blocks off, 0.044. The field marks the cells such an emitter paints, so a ray that meets it
leaves its light out (`surfaceGlowUncarried`), and a reflection keeps it. A probe's reference
(`gi.probe`) leaves it out where a path first meets the emitter, as the probe's rays do; counted,
the rays of twelve probes around four emissive blocks read 44 to 70% under it at one bounce, and
within 12% of it left out, all but the dimmest, which reads 37% under. The shaders hold one march
and one closed form for each place that reads the glow lights, a reflection's hit shaded once
whether met on the screen or in the field, and their loops are kept from unrolling, since unrolled
and inlined at each of the model pass's calls they made its compile on lavapipe 0.9 s for every app
where it took 0.23 before them, and the Windows job's tests ran out their time; 0.32 so, the
Rendering tests on lavapipe here 280 s where 261 before the glow lights. A frame with no glow lights
draws with a build of the model pass that leaves them out (`NO_GLOW_LIGHTS`, read as `Glowing` in
`lights.slang`), and a frame without global illumination with one that leaves it out and the traced
reflection with it (`NO_BOUNCE`, read as `Bouncing`), picked each frame by the count the frame's
lights hold and whether global illumination is on (`ModelBuild`). The fragment stage is 253,212
bytes of SPIR-V whole, 124,660 without the glow lights and 55,228 without global illumination, each
in a program's cache from `e3d shaders`, which compiles each set of the variants a shader names and
`NO_BOUNCE` alone, since that build traces no rays. lavapipe compiles a pipeline's variants on a
thread of its own as it first draws with them, and the device's last wait waits for them, so with
Mesa's cache off an app that draws a lit cube without global illumination took 1.3 to 1.4 seconds
after the first in one process, where it took 2.1 to 2.5 with the build without the glow lights and
3.9 to 4.1 whole, its last wait 0.8 to 0.9 seconds where 1.6 to 1.8 and 2.9 to 3.1. A program's own
model shader that imports `modelpass` is built whole.

Which of a light's faces send is read in the field once a frame (`glow_faces.slang`), a workgroup a
light and a thread a point, four points a face at the middles of its quarters, each marched out
along the face's normal a cell at a time, as far as the face's longer side and a cell, reading the
field at the middle of the cell it lies in, where no blend of the cells around mixes a surface's
inside with the light's own face beside it. A cell within a quarter cell of the light's box is
passed over, one as far from a surface as from the box steps on, one a quarter cell or more inside a
surface buries the point, and any other ends the march open; a march the field's band cuts short, or
in cells wider than the face's shorter side, reads nothing. Three points buried of four close a
face, two open keep it, and otherwise it keeps what it was. The faces closed come out of the mask
the light carries (`glowFaces`), which every closed form and the screen probes' share
(`glowLightShown`) read, so a probe's hit and a surface alike take no light from the faces of a lamp
set into a wall, and a light with no face open lights nothing. A light's faces are decided again
only where its place is new, it is undecided, a build of the frame changed the field within its
reach, a finer cascade holds it than decided it, or its box changed size, and kept in a uint a place
between, so a still room's lamps keep their faces frame to frame and through a shift of the field. A
mesh of one part with depth names the faces its triangles lie on as a mesh of many parts does, a
flat one both its sides alone, and blocks that touch and emit alike join into a light that sends
from each member's face lying on the union's side, at their surface over those faces'. A lamp a cell
from a wall reads its face toward the wall closed, the march's second cell lying in the wall, and a
lamp half sunk in the floor keeps its sides whole, two points of four above the floor, the errors
the cells' size leaves. A probe in a closed room of blocks, its own hits held against a path-traced
reference whose paths bounce once past them, reads a lamp flush in a wall 0.940 of the reference,
one standing on the floor 1.058 and one hung in the air 1.046, where the voxel game's built room
read 2.2 times its reference by a lamp set in its wall (`GlobalIlluminationTests`). The pass is
timed apart as `gi_glow_faces` where `gi.passes on` asks.

Past the lights a place marches, the rest at a point are gathered by their way from it across the
surface's plane into as many groups, a quarter of the plane each where four are marched, each
group's light summed as each light's is and shadowed by one march to its brightest (`glowLightsAt`
in `gi.slang`), so a point lit by more lights than are marched takes them all for twice the marches
at most. A light reaches as far as it lights a surface by a 300th of its own light, a share kept
whatever its brightness, so the bounce rooms' box lamp of 6 reaches as far as it did at a fiftieth
of a unit and a dimmer light no less far than a bright one of its size (`GlowLights.Faint`). A
closed room lit by six emissive blocks, each a sixth as bright as the one that lights it in its
other reading, took 0.39 of its path-traced reference's light where the one's took 0.96, 0.82 with
the reach a share alone, and takes 0.92 (`GlowLightsTests`). In the voxel game's room of forty
glowstones at hour 23 at High at 1280 by 720 the stone read 12 to 23% under a path-traced reference
and reads within 2%, for global illumination at 1920 by 1080 of 3.99 to 4.14 ms at Low where 3.60 to
3.67, 6.84 to 7.03 at Medium where 6.11 to 6.16 and 10.76 to 10.79 at High where 9.59 to 9.70, the
scene pass the same, and on lavapipe at 640 by 360 of 318 to 322 ms where 280, 373 to 384 where 314
to 319 and 398 to 403 where 380 (`gi.reference` at 512 paths a pixel, `gi.compare`, `./e3d command
profile`). The model pass compiles on lavapipe as long as before, three glow tests with Mesa's cache
off taking 88 to 97 s where 85 to 92.

Read in linear light from straight above, the game's glowstone on a floor lights the floor 0.257,
0.100, 0.045, 0.023, 0.013 and 0.0055 at one to four blocks in a path-traced reference, where the
engine read 0.126, 0.101, 0.068, 0.034, 0.012 and nothing, its eighth harmonic 0.17 and 0.35 of the
light two and two and a half blocks out at `High`; carried, every ring from 0.8 to 4.2 blocks reads
0.96 to 1.05 of the reference at every quality and both cells, the eighth harmonic 0.005, and the
same from five to eighty blocks up (`GlowLightsTests`). Hit or miss, a shadow had no edge and ran in
the field's cells, and a stack of four blocks threw a ring; counted, the floor and the block's own
faces darkened the falloff in rings, 0.83 to 1.02 of the reference with dips of a tenth. Past a wall
half as high as the block, a block and a quarter off, the floor reads the reference's light to
within a tenth of it, where one march to the block's middle read it dark to five blocks, and four
blocks stacked two by two light the floor around them within 2% of the reference. Against the
path-traced rooms the Cornell box's panel and the strip are such emitters. The Cornell box reads
0.141, 0.129 and 0.117 of its light where it read 0.203, 0.180 and 0.183, the strip's 0.256, 0.248
and 0.270 where 0.466, 0.473 and 0.448, the others as they were, and a ninth room, an emissive block
on a white floor in a dark room with a low wall beside it and four more stacked, 0.052, 0.048 and
0.045 where it read 0.200, 0.193 and 0.171 (`BounceRoomsTests`). Taken from texels of half the
window's size, which at the rooms' 160 by 90 are two pixels wide beside a strip six hundredths of a
block thick, the strip's read 0.275, 0.267 and 0.290 and the ninth 0.060, 0.055 and 0.050, where at
1280 by 720 they read 0.163 and 0.020 against 0.162 and 0.018 with each pixel's own. On the
development GPU the Cornell box's panel costs global illumination 0.21 to 0.26 ms and the model pass
0.04 to 0.05 at 800 by 450, and a dark room of emissive blocks at 1280 by 720 at `High` costs them
0.33 and 0.02 ms for one block, 0.97 and 0.11 for sixteen and 2.63 and 0.14 for sixty-four, where
the probes' marks read at each pixel cost 0.28 and 0.04, 0.85 and 0.22, and 2.35 and 0.30 in the
same session, and before that 0.26 and 0.03, 0.70 and 0.14, and 1.78 and 0.30, where marching to
each face of every light, and from each pixel at an edge, cost sixty-four 5.3 and 2.3, and a room of
sixteen eleven blocks square, its lamps two and a half apart, 0.68 and 0.25, where the lights of a
sixteenth of the light read at each pixel cost them 0.89 and 0.47; in the voxel game's own room, its
lamps two apart and the eye a block over the floor, the model pass's share was 0.30 ms, 0.40 with
the glow lights' code as `0f5cdbcf` compiled it, the same with the land around it drawn to two
columns as to eight, and the room's global illumination and model pass take 1.89 to 1.96 and 0.47 to
0.56 ms whole, where with the marks read at each pixel they took 1.72 to 1.74 and 0.74 to 0.90
(`./e3d command profile`'s `global_illumination` and `hdr_scene`, against `gi.glow off`).

Across a lamp's penumbra behind a wall half its height, a turn of one to eight pixels at 640 by 360
moves the floor's light along it by 0.36 to 0.89% of it on average, where a pixel that marches
itself moves it by 0.69 to 0.91%, the probes' points blended at the probes by 1.6 to 2.7%, and the
probes marching from their tiles' middles by 3.1 to 7.9%; at 320 by 180 by 3%, where at the tiles'
middles by 15 to 18%, and the line holds within 0.8% of its light over a round of the points
(`GlowPenumbraTests`). A lamp placed shows in its first frame, all its light there and its penumbra
one point of a round, 7.7% from where it settles, and within 1% a round on; the floor behind a wall
taken away takes the lamp's light in the frame the wall goes. After a turn of two to six pixels a
frame stops, the 99th part of the picture's pixels changes by 0.8% of its mean light in the frame
after and by 0.3% fifteen frames on, and a frame of a slow turn differs from the one before by 0.1%
of the light more than where each pixel marches. In the first frames of an app, before the field
holds what stands between, every point sees the lamps, and a texel under a shadow lets that go over
some hundred frames, which the tests draw past. A frame with no glow light skips the pass, which
cost a frame of an app of a cube 0.09 s on lavapipe at 320 by 180.

**The glow lights with the screen's probes left out, read on 2026-10-21.** A program that leaves the
screen's probes out (`SetGlobalIlluminationScreenProbes`) left each pixel to march to every glow
light in view itself, a cost that grows with the lights; the Cornell box's model pass took 1.01 ms at
800 by 450 where 0.30 with the probes, and 2.24 at 1280 by 720, the strip's room 1.13 where 0.29,
`games/Ore` at night, sixty-four lit, 5.65 where 0.61, and the voxel game 12.9 with forty glowstones
in view where 1.8. While a glow light is lit, the screen's probes now stand for the glow lights
alone, placed and marching to them once a tile as they do, with no ray traced, filtered or held, and
the glow pass makes the depth's texels from them, which a pixel reads at a cost the lights do not
change (`GlobalIlluminationRenderer.GlowOnly`). The model pass is back to 0.29 and 0.63 ms in the
Cornell box, 0.29 in the strip's room and 0.53 in Ore, for 0.12 ms more of global illumination in
the Cornell box than with nothing of the screen's, and Ore's whole global illumination 1.73 ms where
3.61 with the probes. Every view with a glow light reads as far from its reference as the march
did at both sizes, the Cornell box 0.083 at `Low` and 0.089 at `High`, the strip's room 0.116 and
the emissive block's 0.057 and 0.056, and the stepped penumbrae the march left on Ore's ground are
gone, the probes' tiles showing nowhere on its ore. A pixel still marches to a glow light's face
halves itself where the screen's probes are traced and left unread (`gi.screen off`) and
where no texel around it holds a point like its own, and there a shadow's edge steps and tears where
the probes' texels read it smooth. Under a glowstone on a stone with a pillar of two stones three
blocks east, seen from above at 1280 by 720 at `High`, the penumbra's contours break at the
shadow's edges under the toggle, run smooth with the probes left out and waver a little with them
read. The voxel game's capture of stepped penumbrae on 2026-10-21 took the toggle's path.
![Ore's ground beside a block at night, with the screen's probes, marched at each pixel, and with probes standing for the glow lights alone](assets/cascades/glow-only-ore.webp)

**The screen's probes by quality, read on 2026-10-25.** `SetGlobalIlluminationScreenProbes` left
the flat API, and the quality carries the probes in its place, so a game gives its player no switch
of their own. `Low` leaves them out, every surface reading the cascades' light alone and the glow
lights read from probes standing for them alone (`GlobalIlluminationRenderer.GlowOnly`), as the
call's off read them, and `Medium` and `High` stand them as before. `gi.screen off` and the
global illumination window's box leave them out whole at any quality for reading, those standing
for the glow lights with them. In the voxel game's room of forty glowstones at hour 23 at 1280 by
720 with `High`'s cascades, the scene pass took 2.24 ms with the probes, 1.2 ms with the probes
standing for the glow lights alone, and 13.3 ms with each pixel marching to the lights, which is
what the toggle's frame costs. The bounce rooms at `Low` read 0.099, 0.117, 0.270, 0.227, 0.019,
0.202, 0.051, 0.062 and 0.058 of their light from their references, where with the probes 0.115,
0.078, 0.226, 0.308, 0.020, 0.207, 0.069, 0.113 and 0.058, the thin walls and the corridor further
with nothing under the probes' spacing, and the Cornell box, the window, the grazing floor and the
carried lamp nearer.

**Every screen layer off by default, read on 2026-11-26.** No layer read from the window's depth
and the frames before lights a pixel unless a setting puts it in, so the world's probes alone light
every pixel at every quality. `gi.screen on` puts the screen's probes in, at `Medium` and `High`
traced and at `Low` standing for the glow lights alone, and `gi.screen_reflection on` the glossy
reflection's march through the window's depth and its read of the frame before's picture, whose
copy is not kept without it. The screen's cascades stay off. A glossy surface's reflection is
traced through the field alone, its hit shaded from the world's probes with no history. Each pixel
marches to every glow light in view itself, the cost the voxel game's room of forty glowstones read
above, 13.3 ms where the probes standing for the glow lights took 1.2. The occlusion pass, the
contact shadows and the blur of light under skin are not light read from the frames before and
stay as their own settings set them.

**The glow lights, the asks and the gather at the depth's points, read on 2026-12-25.** The window's
depth holds a point at every second pixel each way. At each of them the split cascades' finest
probes are asked for (`gi_split_ask`), their light is gathered (`gi_split_gather`) and the share of
its four brightest glow lights' light that reaches it is found (`gi_split_glow`). A pixel works out
each glow light's light before shadow by its own place and normal and takes the mean of the shares
of the points about it that lie on its plane and face as it does (`glowGathered`). A pixel with no
such point, 0.4 in 100 of Sponza's at the first view, 0.3 in the gallery and next to none at the
door, marches the field once to each light it keeps, and so does every pixel of a surface the depth
does not hold whole, one that casts no shadow or is seen through (`OffDepth`), at every quality
(`GlowOffDepthTests`).

Where the device traces rays a point finds its share by rays to places on the faces of the light's
box it sees, dealt by what each face gives it and each weighed by what its place gives
(`GlowPointShadows`). The places are drawn in toward each face's middle by the root of the light's
own surface over its box's (`glowShare`), as a ball's surface is about half its box's. Four rays go
to a light past eight of its half diagonals and eight to a nearer one, turned over each two by two
points, and nothing of them differs from frame to frame. A ray starts at the point moved toward the
eye by the depth's step at that distance, since far from the eye that step is as long as the start's
millimeter. Elsewhere a point marches the field to the faces' halves.

Against a trace of 16,384 paths a pixel at 1920 by 1080, over squares of 8 pixels on the surfaces
the trace holds under 0.05, Sponza with the lamps on lies 0.172, 0.130 and 0.167 of its light away
at the first view, the door and the gallery at `High`, where a march from each pixel lay 0.496,
0.240 and 0.503. With `gi.rays off` it lies 0.524, 0.244 and 0.516 away, as a march from each pixel
does. The whole frame takes 52.4, 32.0 and 49.1 ms at `High`, where it took 98.1, 44.2 and 90.5, and
at 3840 by 2160 145.5, 94.0 and 135.0 ms, where it took 268.3, 135.6 and 259.0. With the lamps off
it takes 33.6, 22.8 and 32.0 ms at 1920 by 1080, where it took 37.1, 26.6 and 35.0. On a slow walk
through each view with the lamps on the longest of 120 frames at 1920 by 1080 takes 57.1, 43.4 and
55.9 ms, where it took 103.0, 58.4 and 103.4.

**The split's rays by the probes in view, read on 2026-12-26.** The points of the window's depth
that ask for the split cascades' finest probes send the trace's rays too, so what the trace costs
follows the probes in view and hardly the pixels that see them. The points of one probe send it at
most 32 rays a frame together, one along each of its ways, 128 in the 16 frames after it is taken,
and 256 where their first ray goes along a way whose light a change let go. Points that would send
more each send their share of that bound, the fraction by a draw of the point and the frame
(`traceSeenRays`). A small view has few points for each probe, so its points take as many turns as
bring it to the rays of a view of 1920 by 1080, up to one turn for each of the four pixels a point
stands for, each turn held to its share of the bound (`raysEach`).

Each cascade traces its own stretch of a ray. Every stretch is traced from the ray's own start and
begins a hundred thousandth of its distance before the stretch below ends, so a face right where two
of them meet is met by one of them (`meshHit`).

The store is told each change of light (`ToldLights`). A way that a change may reach lets its light
go and takes the frame's rays, and a change of the sun, the sky, the gain or a setting that a hit
reads reaches the whole field. The record of each light is replaced only once its change is told, so
a slow dimming is told by its sum. A light counts as changed by a hundredth of its brightest channel
and a place by a hundredth of a unit.

A lamp or a glow light is told by the range its light held of late (`LightOfLate`). The range is
kept over two spans of at least 32 frames and at least half a second each, and the light is told
once it lies past the range it was last told with by a quarter of the width of those spans and by a
hundredth at least. A light that stands within a hundredth for a whole span is told once more where
it changed since. One that comes on, goes out or moves is told at once and its range starts over. A
flicker is thus told by its first swings, and the probes hold its mean. The scene field takes two
meshes that differ in their light alone, both carried as glow lights, for one, so a flickering lamp
builds none of its cells again (`SceneFieldPlan.SameLight`).

With the lamps on the frame at `High` takes 36.9, 16.4 and 34.0 ms at 1920 by 1080 at the first
view, the door and the gallery, where a ray from every pixel took 52.5, 31.9 and 48.8, and 71.8,
32.7 and 64.7 ms at 3840 by 2160, where it took 145.0, 91.6 and 131.5. With them off it takes 25.8,
12.4 and 23.4 ms from 34.4, 22.7 and 31.9 at the smaller size and 38.9, 22.1 and 34.1 from 81.1,
58.9 and 70.3 at the larger. The longest frame after the lamps come on takes 50.5, 28.0 and 44.3 ms
from 106.9, 83.6 and 105.4, and 96.8, 43.4 and 82.7 from 358.8, 286.5 and 361.9. A lamp that
flickers by 0.05 or by 0.3 is told once, costs 0.5 ms over the still frame at the first view 600
frames after it starts, and leaves no more grain than the same lamp standing still.

Against a trace of 16,384 paths a pixel at 1920 by 1080, over squares of 8 pixels on the surfaces
the trace holds under 0.05, the lit views lie 0.171, 0.132 and 0.167 of its light away, where they
lay 0.172, 0.130 and 0.166. After a cut to another view the light comes up a few percent dark and
fills in over about a second.

The probes can rest once their light has settled (`gi.split_rest on`, off unless set). Each way then
sends no rays until a change is told or a point comes into view, and with the eye still the frame
takes 30.1, 13.9 and 27.7 ms at 1920 by 1080 with the lamps on, 300 frames after the view was set.
It stays off since a room lit through a narrow gap comes to rest darker than its probes read it
awake. Of the research scenes veach-ajar, lit through a door that stands ajar, rests at 0.94 of that
light and at 0.89 in its darkest twentieth, and every other room read lies within 0.03 of it.

**The screen's probes' spacing by the window's height, read on 2026-10-25.** Every 8 pixels at
`High` whatever the window, 3840 by 2160 placed nine times the probes of 1280 by 720, and in the
voxel game's room of forty glowstones global illumination took 8.3, 13.7, 17.8 and 35.9 ms at 1280
by 720, 1920 by 1080, 2560 by 1440 and 3840 by 2160 offscreen on the development machine's GPU,
about 3 of it the world's probes, and the Cornell box 3.3, 3.8, 4.5 and 7.2. Past 1080 pixels high
the tile grows with the height (`GlobalIlluminationRenderer.TileAt`), every 11 pixels at 2560 by
1440 and 16 at 3840 by 2160 at `High`, and the room reads 8.3, 13.1, 12.4 and 13.3 ms, the Cornell
box 2.4, 3.7, 3.1 and 3.7. A render texture's probes take the window's tile. The nine rooms, each
traced at 1920 by 1080 with 256 paths a pixel and read in 96 by 54 blocks, read as far from their
references at 3840 by 2160 as at 1920 by 1080, 0.040, 0.087, 0.162, 0.221, 0.007, 0.086, 0.049,
0.039 and 0.018 where 0.040, 0.087, 0.163, 0.223, 0.007, 0.085, 0.051, 0.040 and 0.019, and every 8
pixels at 3840 by 2160 0.040, 0.087, 0.160, 0.221, 0.007, 0.084, 0.047, 0.039 and 0.018. Another
session's tests shared the GPU through the readings, which may have raised the times alike.

**The thin walls at Low, read on 2026-10-25.** With no screen probe standing, every pixel read the
world's probes by their reach (`probeSees`), judged from 0.3 of the probes' spacing off its surface,
and by the foot of a wall a tenth of a unit thick, under the field's cell of 0.15, that point lay
within the wall's cells, as far from a probe beyond the wall as the probe's rays reached, so the
probe read as seen and the bright lamp outside the bounce rooms' thin room lit the floor and the
walls inside along each foot in triangles, the floor there 0.303 of linear light with the lamp
outside and 0.196 without. Marching each pixel to its probes through the field (`bouncedSeen`)
took the triangles away and cost the scene pass 0.46 ms more at 1920 by 1080, and marching where
another surface lies nearer the judged point than the pixel's own took 2.5 ms more in the voxel
game's room of forty glowstones, its blocks' corners everywhere. A pixel marches where that other
surface is thinner than a cell, the field a cell through it outside again (`byThinWall`), 0.5% of
the room's pixels and 0.75% of seed 1's spawn, the scene pass 0.25 to 0.57 ms more there, and the
thin room's floor reads 0.207 with the lamp outside and without it alike. The rooms at Low read
0.103 and 0.107 where 0.099 and 0.117 for the Cornell box and the thin walls, the rest as before. A
speck where the thin room's right and back walls meet its floor stays, as it does with every pixel
marching, Low's remainder.

**The world's probes' march at High, read on 2026-10-25.** A pixel the screen's probes stand around
on no surface like its own read the world's probes by marching the field toward each of eight
(`bouncedSeen`), for the thin room's corner, which the reach let read the lamp outside. In the
voxel game's cherry grove at High at 1920 by 1080 that was 9.1% of the pixels, its leaves, grass and
far blocks, and the march took 3 to 5.7 ms of the scene pass, nearly all the world's probes' cost
there, the pass 7.7 to 7.9 ms with no read of them at all. Such a pixel marches by a wall thinner
than a cell alone (`byThinWall`), and the grove's scene pass read 10.53, 10.57; 11.13, 10.84; and
10.00, 9.66 ms where 13.07, 13.08; 12.11, 12.11; and 15.41, 15.35 in three rounds side by side,
other programs holding part of the GPU, and an earlier round 10.25 and 10.33 where 12.29 and 12.61.
The frames are alike to the eye, the bounce rooms read as before at every quality, and the thin
room's corner holds, where with no march at all it read 2.17 times its wall. A pass gathering the
world's probes at half the window's size, read first, saved nothing, the march and not the gather
being the cost.

**Surfaces that let light through, read on 2026-10-25.** The voxel game's rain forest floor at noon
read near black under its canopy, the field holding the leaves solid, so no sky light reached the
floor through the probes. A material's `LightThrough` sets the share of light that passes a unit of
a surface's depth, which the field's colors carry in their alpha (`lightThroughPaint` in
`scenefield.slang`). A ray of the cascades or of the screen's probes that meets such a cell marches
through the surface half a cell a step (`lightThroughDepth` in `lightthrough.slang`), keeps the
share for each unit of depth and takes the rest of the surface's light, crossing up to four
surfaces. A surface crossed before a cascade's interval begins is the cascade below's, so the ray
keeps its share for its probe's own faces alone, in the distances' second channel, which adds 0.12
MB to Low's probes, 0.37 to Medium's and 0.56 to High's; taken off its light, the floor under a slab
read the sky's light halved twice. Under a slab a unit thick letting half through a unit a floor
takes 0.36 of the sky's light the solid slab holds back at Low and 0.40 at High two units under it,
where the slab's depth along each way gives 0.36, the rays at a slant crossing more of it, and under
one letting all of it through 0.99, as the reading below has it. A frame where no surface drawn lets
light through traces with `gi_trace.slang` built with `NO_LIGHT_THROUGH`. With the ray's light
written as the crossing writes it, summed over what the ray met and set after, the trace cost global
illumination 7% more at Low in the bounce rooms even with the crossing compiled out, 0.594 ms where
0.553, and with it written at the hit as before 0.554 and 0.555 where 0.552 and 0.551. The screen's
probes shade what a ray meets in two places, the surfaces it crosses and the one it stops at in one
and what lies past its reach in the other, where they shaded in three, which takes 0.16 to 0.60 ms
off High in the bounce rooms, the Cornell box 1.59 and 1.60 ms where 1.91 and 1.92 at 800 by 450 and
2.09 and 2.06 where 2.62 and 2.66 at 1920 by 1080, the thin walls' room 1.10 where 1.26 and 1.29 and
1.74 where 1.93 and 1.92, the frames within 2 of 255 of what they were, and the Cornell box at
Medium 1.50 where 1.82, the least of twelve readings each with other programs on the GPU.

**What a canopy lets through past the screen's probes' reach, read on 2026-10-25.** Under a slab of
leaves thirty units across five units up, letting half through a unit, the floor at High took as
little of the sky's light as under a solid one, 0.0089 where 0.0077 in linear light, while at Low it
took 0.035 where 0.015. Two things held the light back. A ray of the cascades that crossed the
leaves had its reach set where it first met them, so the merge's read toward where the probe above
met a surface and the screen's probes' test of which world probes see a point both took the leaves
as a wall; with the reach set where the ray stopped, past the leaves, the slab two units up read
0.36 at Low and 0.40 at High where 0.23 and 0.29. And the merge passed over each probe of the
cascade above that the field hid from a probe, which a canopy did for every probe of the cascade
above standing over it, so a cascade under the canopy took nothing from above it and the screen's
probes, reading the cascades' light past their reach of four units, read black; seen past the leaves
(`seesPastLeaves` in `lightthrough.slang`), a floor under a canopy five units up takes 0.31 of the
sky's light the solid one holds back where the canopy's depth along each way gives 0.38, and 0.004
without. The floor under the picture's canopy of leaf blocks letting 0.6 through reads 0.041 at High
where 0.007 solid. The bounce rooms read as before, 0.553 to 0.556 ms at Low and 1.60 to 1.66 at
High in the Cornell box at 800 by 450 against 0.553 to 0.555 and 1.61, the merge's added read only
where the field stops its march. In the voxel game's cherry grove, its leaves unmarked, global
illumination took 1.21 to 1.51 ms at Low at 800 by 450 where 1.22 to 1.44 before this item and 1.46
to 1.48 at 1920 by 1080 where 1.47 to 1.49, and at High 2.85 to 3.21 where 3.28 to 3.33 and 3.35 to
3.38 where 4.24 to 4.60, the screen's probes shading in two places, the scene pass alike. Where
leaves fill much of the view, the canopy over the eye at 800 by 450, crossing them takes global
illumination from 0.60 ms to 1.10 at Low and from 1.53 to 2.49 at High.

**A canopy's many faces crossed for less, read on 2026-10-26.** A voxel game's cut-out leaves keep a
face against each neighbor, so a ray through a canopy crosses a face a block, up to four, and each
was shaded where the ray crossed it, with a march to the probes it sees, the sun's shadow and the
glow lights each time. In the voxel game's cherry grove at seed 1 at 1920 by 1080, crossing its
leaves took global illumination 2.55 to 2.70 ms at High and 1.48 to 1.65 at Low against the rays
stopping at them as at solid ones (`gi.through off`), at High about 1.6 ms in the cascades'
rays, 1.1 in the screen's probes' and 0.2 in the merge, the crossing left in one stage at a time. A
build crossing one leaf at most took 1.7 ms of it at High, shading the surface the ray stopped at
past the leaf 0.8 of that, the march past it the rest, and the march through the leaf's depth too
little to read. The first surface letting light through that a ray crosses stands for every one it
crosses, shaded once after the march for the share of the ray's light they take together, and the
surface the ray stops at is shaded once for the share that reaches it, in `gi_trace.slang` and
`gi_screen.slang` alike, so a ray is shaded twice at most and never in the march. Crossing the
grove's leaves takes 1.95 to 2.06 ms at High and 1.06 to 1.08 at Low, at High 1.4 in the cascades'
rays, 0.46 in the screen's probes' and 0.13 in the merge, and the canopy over the eye above 0.39 ms
at Low and 0.70 at High where 0.48 and 0.95. What is left is the march past the leaves, which a ray
that meets nothing pays as well; a bound of one crossing took 0.2 ms more off at High and at Low and
one of two 0.05 to 0.1, and cutting the march through a canopy once the ray kept under a
thirty-second of its light took nothing, so neither is kept. The grove's picture at High differs by
0.2 of 255 on the whole and by 0.1 to 0.6 on its floor under the trees, the floor under a canopy of
leaf blocks two deep
(`A_Floor_Under_A_Canopy_Of_Leaf_Blocks_Takes_The_Sky_Light_Their_Faces_Let_Through`) takes the same
share of the sky's light to four places, 0.30 at High two and a half units under it, 0.17 at Low and
0.23 at High five and a half under it, and the bounce rooms, where nothing lets light through, take
0.75 ms at Low and 2.08 to 2.16 at High at 1920 by 1080 where 0.81 and 2.19 to 2.31, their frames
differing between the two no more than between two runs of either. The path-traced reference holds
every surface solid, so no reference reads the light through the leaves, and the references the
tests hold read as before.

**Light through against the path-traced reference, read on 2026-10-31.** The reference crossing
what lets light through as global illumination's rays do (item 136), the floor under the canopy of
leaf blocks two deep and twenty a side letting half through, read at 640 by 384 at the point its
test reads, takes this share of the sky's light the solid canopy holds back:

| | Reference | High | Low |
|---|---|---|---|
| Two and a half units up | 0.17 | 0.28 | 0.18 |
| Five and a half units up | 0.21 | 0.25 | |

High lets 65% more through than the reference two and a half up, and the test's bounds hold what
global illumination read. Under the solid canopy there the floor read 0.0096 in linear light at High
where the reference 0.0061, and under the leaves 0.0396 where 0.0237, where the reference holding
them solid read 0.0061 too. In the voxel game's cherry grove at seed 1 at 1280 by 720, the game's
shading off, the crowns' tops read in the frame as in the reference crossing the leaves, 0% where
-9% against the one holding them solid, the floor under a crown -8% where +5%, and each pixel's
difference in red 0.058 where 0.140 on the mean; its grass and petals, which the field leaves out,
are in the frame alone.

**The second cascade inside a corridor, read on 2026-10-31.** The corridor's walls by its open end,
where the sun's patch lies, are past the first cascade's reach, its field cascade beginning at x
79.2 with the eye at 87.5, so they read the second cascade, and its spots there at z of 1.2 and -1.2
lay inside the walls, 1.0 to 1.3 out, and were moved out through the nearer faces to 1.54. Those
walls took no light past the first bounce, and the corridor's probe of the first cascade read
nothing on any face where a path-traced reference of 256 paths a way read 0.015 to 0.125. With the
lamp that lights the thin room's wall 30 units off through the opening switched off, a light past
the field's edge the reference sees and the field does not, the probe's first bounce read 62% over
its reference and every bounce 65 to 92% under, the light past the first bounce lost. A spot of a
cascade above the first that stands in or beside a wall between a space narrower than its spacing
along two axes and a wider one goes into the narrow one, through the wall's farther face, the second
cascade's probes there standing at z of 0.66 and -0.66, the two by the opening 16 and 3% under a
path-traced reference of the light arriving at them from every way and the next one in 30% under.
The corridor at 800 by 450 against a reference of 1,024 paths a pixel:

| | Walls | Ceiling | Floor | Distance to the reference |
|---|---|---|---|---|
| `High`, before | −67%, −69% | −52% | −54% | 0.0039 |
| `High`, after | −67%, −67% | −42% | −48% | 0.0032 |
| `Low`, before | −72%, −73% | −62% | −49% | 0.0041 |
| `Low`, after | −54%, −53% | −44% | −46% | 0.0039 |

Every other view of `shaders_bounce_rooms` read the same distance at both qualities but the strip's
room at `High`, 1.0% further, where the Cornell box's and the strip's rooms' views at `High` move by
up to 1% with the trace's text changed alone, a line of comment or a barrier more, the compiled
code's own spread; global illumination took 1.79 to 1.83 ms in the corridor at 1920 by 1080 at
`High` where 2.23 to 2.24, the second cascade's rays meeting its walls sooner than the open air
outside, and 2.39 to 2.42 in the Cornell box where 2.38 to 2.43. Moving the first cascade's probes
so as well took the Cornell box's view at `Low` 1.4% further from its reference, and moving them
into a space narrow along one axis alone the strip's room's 0.3%. Moving a probe the field's normal
leaves within its clearance to the most open point within its reach took the window's room 5 and 16%
further at `High` and `Low`, the grazing floor 15%, and the wheat room's pixels under 0.6 of its
reference from 2,475 to 2,895, so it is not kept. That room's dark round patches stand under probes
of the first cascade over the middles of its half-unit squares, their faces within 13 to 21% of the
reference, and the placement leaves them, 2,475 pixels. The voxel game's rain forest pocket at seed
1 at noon with the game's shading off reads its leaves' sides two to four times its reference
crossing the leaves, so they take the light that reaches them, and every region of the view reads
against it as before with the placement.

**A cascade's rays carried past their interval, read on 2026-10-31.** A probe of a cascade below the
last that sees none of the probes of the cascade above around it outside every mesh has no probe to
give it what lies past its interval, so its rays go on to the field's edge and bring the light of
what they meet there, and one that meets nothing brings nothing. With the second cascade's probes
placed in the corridor, this took its walls at `High` from 67% under its reference to 60 and 62%,
its ceiling from 42 to 38% and its floor from 48 to 45%, its view 25% nearer the reference where 18%
with the placement alone, `Low` as the placement left it, and every other room as it was, global
illumination 1.83 to 1.87 ms in the corridor at 1920 by 1080 at `High` where 1.80 to 1.81 and the
Cornell box alike. Alone it changed no room. Bringing the sky where a ray met nothing, as the last
cascade's rays do, lit the closed room of `CascadeEdgeTests` through the cascades not yet built in
its first frames at 0.060 in linear light, over twice what its floor settles at.

**Probes that see little of the cascade above, carried too, read on 2026-11-04.** A probe that sees
the probes above it standing outside every mesh for under a quarter of their weight is carried as
well. Under the vault of Sponza's vestibule, a passage narrower than the spacing of the cascades
above, whose probes stand in its stone, the first cascade's probe by the vault read its face toward
the atrium 85% under a path-traced reference of one bounce, its rays that way taking the light past
their interval from the few probes above it sees. Carried, the door view at noon reads 0.889 of its
reference's light where 0.700, its first bounce 0.790 where 0.663, and its pixels' difference 0.467
of its light where 0.527, the other seven views' within 0.003 of before, and global illumination
takes 3.12 to 3.21 ms of the GPU in the atrium at High where 3.10 to 3.16, under the powersave
profile. A probe five units into a passage a unit wide off a sunlit court, in Sponza's cells, read
its face toward the court as nothing where the reference reads 0.025, and reads it within a quarter
of it now (`GlobalIlluminationTests`). The bounce rooms' strip room reads 0.241, 0.243 and 0.236 of
its light off its reference at Low, Medium and High where 0.230, 0.234 and 0.226, the grazing
floor's up to 0.005 further, the carried lamp's 0.010 nearer at Low and 0.005 further at Medium, and
the rest within 0.002 (`BounceRoomsTests`), a carried ray's one traced sample standing where the
merge averaged the probes above, which moves a closed room by a hundredth and a walled passage by
its whole light. Carried under half the weight, the door read 0.983 of its reference's light but its
pixels 0.482 off, the light landing in the wrong places, and the lion 0.04 brighter, and under an
eighth the vestibule read as before (`gi.compare`'s frames, `./e3d command profile`).

**The probes' rays through the GPU's own rays, read on 2026-11-04.** At `High`, where the device
traces rays, a build of the trace sends the world's probes' rays through the window's meshes as the
GPU's ray tracing holds them, each hit lit as a probe's hit in the field is from the face's own
normal and color, which `gi.meshes on` takes and which stays off until it reads every view at
least as near a path-traced reference as the field. A copy that lets light through is crossed as the
reference crosses it, each next face looked for from just past the one entered, since a block's far
face and its neighbor's near face lie in one plane, and kept by its share for the depth its ray runs
inside it, the first such face and the one the ray stops at shaded for their shares as the field's
crossing shades them. Looked for from past the far face, a canopy two blocks deep read as one and
let 0.42 of the sky's light it held back through where a path-traced reference takes 0.21. A slab
letting half the light through a unit lets 0.437 and 0.426 of it through at `High` two and a half
and five and a half units over the floor where the field lets 0.427 and 0.422, the prototype's 0.52
against the field's solid slab gone, the canopy 0.135 and 0.212 where the reference takes 0.17 and
0.21 and the field 0.155 and 0.248, and leaves past the screen's probes' reach 0.424 where 0.382
(`GlobalIlluminationTests`). Taken, Sponza's lion view at 8:00 reads 0.826 of its reference's light
where 1.139 and its pixels 0.441 off where 0.636, its view at noon 0.261 off where 0.275, the door's
at 8:00 0.512 of its light where 0.977 and at noon 0.488 off where 0.466, the nave's at 8:00 0.951
of its light where 1.053, the other views' pixels within 0.02 of before, the bounce rooms' window's
room 0.250 off where 0.228 and the rest within 0.004, and global illumination's time in the atrium
and the nave at 8:00 within its spread (`gi.compare`'s frames, `./e3d command profile`).

**Each hit's probes read at its surface, read and mended on 2026-11-04.** A probe's hit reads the
faces of the probes around it, and a probe off a surface sees the surfaces beside it more squarely
than the surface does, so in a closed room the probes hold more light than arrives at the surface a
hit lies on and each bounce through the hits takes the excess on (The gain past the first bounce,
below). The gather sums each face a second time as the surface it is read for sees the light, the
surface the probe's own ray along the face's opposite way met within its interval, each merged
direction carried to the point its ray met and seen from the surface's, its texel's share of the
sphere scaled by the distances squared and turned by the cosine its patch shows the surface over the
one it shows the probe, a patch the probe met from behind or along its face giving none (`cubesAt`
in `gi_ambient.slang`). The patch's normal is its rays' normals' mean, which the trace keeps for
each texel as it shades the hits (`hitNormals` in `gi_trace.slang`), where the field's normal taken
six times a texel by the gather took global illumination 0.3 ms more in all. A hit moves each face
toward its light at the surface by how far the probe stands ahead of the hit along its normal
against how far the face's ray went, and a probe behind the hit's plane is read as before
(`towardSurface` in `probelight.slang`), for the world's probes' hits and the screen's probes'
alone, the model pass unchanged. At `High` at 320 by 180 the closed white rooms of 4, 8 and 16 under
a lamp read 0.99, 1.11 and 1.11 of their references' light past the first bounce where 1.11, 1.26
and 1.23, their first bounce as before and their pixels 0.043 to 0.084 of their light off where
0.084 to 0.172, and without the turn the room of 4 read 0.92 (a scratch test against the runtime
reference, `BounceReference`). The bounce rooms' thin room reads 0.060, 0.045 and 0.042 of its light
off its reference at `Low`, `Medium` and `High` where 0.108, 0.093 and 0.092, the corridor up to
0.011 nearer, and the strip's room 0.264, 0.268 and 0.260 where 0.241, 0.243 and 0.236, its first
two bounces 9 to 12% under its reference as before and the light past them, 44% of the reference's,
24 to 25% under where 17 to 19%, the shortfall each bounce through the probes takes on, which the
gain had made up for, the rest within 0.005 of before (`BounceRoomsTests`, a scratch test against
references of two bounces). Sponza's other views' light moves by 0.012 of their references' at most,
the door's 0.908 of it at 8:00 where 0.973 and 0.852 at noon where 0.887, its pixels nearer, 1.054
and 0.465 of its light off where 1.082 and 0.468, where a patch met from behind or along its face
kept its share read 0.960 and 0.865 with its pixels 1.077 and 0.466 off (`gi.compare` against
references of 1024 paths a pixel). Global illumination takes 3.20 to 3.28 ms of the GPU in the
atrium at `High` at 8:00 and noon where 3.00 to 3.16 under the powersave profile, the hits' reads
about 0.07 ms of the difference and the second gather and the trace's normals about 0.05 each, each
left out alone (`./e3d command profile` with the frames unlimited), and the world's probes 15.89 MB
where 12.27 (`gi.state`).

**A hit on another surface than the faces', read and mended on 2026-11-04.** A probe's face holds
its light at the surface its own ray along the face's opposite way met, which may lie far beyond the
surface a hit reading the probe lies on. In the bridge's bay and aisle at `High`, cells of 0.125
with the field around the eye, the probes 4 apart of the third cascade sent that ray through an arch
to the bay's back wall 9.8 and 13.8 units off, their +x faces reading 3.4 to 4.9 times their own
light there and 1.14 to 1.51 of the reference traced by that wall, and a hit on the pier beside the
arch 1.85 ahead of such a probe moved a fifth of the way toward that light. A hit a spacing or more
in front of the faces' surface keeps their own light, the move scaled by how far within a
spacing of that surface it lies (`towardSurface` in `probelight.slang`). The pier's face by the wall
it continues reads 37.6% and 36.6% over its reference from eyes at z 7 and 7.3 where 39.2% and
38.2%, the aisle's probes' +x faces 1.31 to 1.37 of their references where 1.34 to 1.39, and 3.0%
and 2.3% with the field centered ahead where 3.3% and 2.5%. The closed rooms, the bounce rooms and
Sponza's sixteen views move by 0.005 of their light at most (a scratch test against the runtime
reference, `BounceReference.MeasureProbe` at 256 paths, `BounceRoomsTests`, `gi.compare` against
references of 1024 paths a pixel). The rest of the aisle's excess around the eye is the third
cascade's faces within a spacing of their surface reading 11 to 14% over their own light there,
through light that lies past the first bounce for 99% of it.

**The sun's contact shadows within the shadow map's reach, read and mended on 2026-11-04.** Sponza's
gallery at noon read 0.471 of its light off a path-traced reference per pixel, 62% of that in three
sunlit regions, the parapet's top and the foreground column's base and capital, which read 0.38 to
0.43 of the reference's light at every bounce and at one alike, their brightest pixels 0.35 to 0.48,
the screen's probes changing nothing there. The sun's contact shadows darkened them, a ray toward
the sun dark by how near a surface it passes as a share of how far along it is (`sunReaching` in
`ao.slang`), which a ray grazing the column and the arches, whose field surfaces stand up to a cell
outside the meshes, took for a shadow the base never falls in, where the shadow map holds the sun's
light whole. With the contact shadows past the map's reach alone, the default since, the gallery at
noon reads 0.290 and the three regions 0.83 to 0.93, a map of 4096 texels changing nothing. Of
Sponza's sixteen views nine read nearer their references, the gallery at noon by 0.181, the atrium,
the arcades, the lookup and the gallery at 8:00 and the arcades and the balcony at noon by 0.012 to
0.022, and the nave and the lookup at noon by 0.002 and 0.003. Six read further by 0.002 to 0.009,
the lion at noon by 0.009, the balcony at 8:00 by 0.006, the door at 8:00 by 0.004, and the nave at
8:00 and the atrium and the door at noon by 0.002, and the lion at 8:00 reads as it did. The bounce
rooms' window's room reads 0.121 where 0.225, the rest within 0.007, and the ambient occlusion's
pass, which traces the contact shadows, takes 0.067 to 0.070 ms either way (`gi.compare` against
references of 1,024 paths a pixel, `./e3d command profile`).

**The screen's probes' flicker at a slant, read and mended on 2026-11-04.** Held still, Sponza's
atrium at noon flickered at the arches' undersides, the columns' sides and the window reveals,
surfaces seen at a slant, 4,924 pixels at 800 by 450 spreading past 2 levels of 255 over 60 frames
and up to 17, none with the screen's probes left out, at 1920 by 1080 and in a window alike. The
places a probe's rays leave from in turn, sixteen across its texels, see light far apart at such
surfaces, and the running mean held over sixteen frames leaves a ripple of about a sixth of that at
the places' cycle, the rays sent from one place a tile every frame reading 10 pixels, sixty-four
frames kept 2,923 and the history left out 137,510. The filter keeps each probe's last whole cycle
of places beside the running mean, gathered from the cycle's first frame (`gi_screen_filter.slang`),
and its mean stands in for the probe's light while the kept light lies within four times what the
change rule allows, the cycle canceling there, 10 pixels past 2 levels. Every probe's cycle begins
again through the sixteen frames after the window's lights differ from the frame before's by more
than a hundredth or the field is built again as meshes came or went, the running mean showing until
a cycle gathered wholly after them, so a lamp moved in the bounce rooms' carried lamp's room comes
within a twentieth of the screen's probes' light 6 frames after and a wall moved beside it 5, as
before. Begun only where the field changed within twice the probes' reach, the floor five and a half
units under a roof made to let all the sky's light through kept the solid roof's light, which the
last cascade's rays carry from past that reach, and begun at the change alone, a closed room built
about an eye under the open sky read 0.0033 of the open floor's light in its walls where 0.00007,
the light bounced off them the frame before still falling as the first cycle gathered. Held to the
change rule alone, the cycle fell back on the frame's noisy blend at the edges, 1,893 pixels, and
held loose it kept the moved lamp's old light some forty frames. The bounce rooms' strip room read
7,705 pixels past 2 levels and reads 1, and the turn reads as it did, 82 at the frames' change's
99th part. The whole cycle is the rays' own mean, which the running mean's clamp to each frame's
blend pulls toward the typical frame, so Sponza's door at 8:00 reads 0.030 of its light further from
its reference per pixel, its vault's probes reading over already, and the other fifteen views within
0.007. Global illumination at High at 1920 by 1080 in the atrium takes 4.36 to 4.42 ms where 4.33 to
4.40, and the screen's probes 7.25 MB with the cycle's four images (`./e3d command record` every
frame, `gi.show filtered`, `gi.compare`, `./e3d command profile`, `gi.state`). A view the frame
before's reads each probe's history and cycle where it stands (`earlierIn`), since ten thousand
units from the world's origin the frame before's matrices put a probe's point back off its place,
which the history's clamp hid, and the cycle's means, read again so each frame, went off their
probes, a house's shadow in `GlobalIlluminationTests`' far desert village black on lavapipe, 4,718
pixels of the land where 3,985 at the origin, and 3,912 so.

**Light from the cells a shift brings in, read and mended on 2026-11-05.** Flown down Sponza's
atrium at noon at 5.4 units a second with the exposure held, the arches at its far end flashed lit
for about five frames each time the second cascade's corner moved its two units, and the first
cascade's at each unit, 14 frames of 200 at 400 by 225 lighting over ten tiles of eight pixels at
once and twice as many as the frames around, 812 tiles in all, alike with the screen's probes, the
light past the first bounce or the history left out. A shift moves its cascade with its build's
first part and holds the slab it brings in empty until its last, which the triangle budget spreads
over frames, so the rays through those cells went on past the walls they stand for to the sky and
the courtyard. The plan says which cells wait (`SceneFieldPlan.Unbuilt`), the field's info carries
them, and every pass reads a point among them in the next cascade out, which holds the meshes there
(`fieldCascade`), so the walk has no such frame. 188's flight down the atrium reads 41 at the
frames' change's 99th part in the median and 53 at most where 41 and 52, and global illumination
at High at 1920 by 1080 in the atrium reads within the runs' spread, 4.49 to 4.51 ms where 4.40 to
4.67 in the last of three rounds, another program's tests sharing the GPU. A closed corridor walked
down at 64 triangles a frame rose to 2.45 times the frame before's light in a frame a slab waited,
and rises 1.31 at most (`CascadeEdgeTests`, the walk's frames by `./e3d command record`,
`./e3d command profile`).

**A shifted cascade moved with its build's last part, read on 2026-12-23.** The empty slab is gone,
and with it the plan's word on which cells wait and the field's info that carried it. A shift's
parts are splatted for the cascade's new corner into the working buffers, as a whole build's are,
while the passes read the cascade at its old one, and the last part moves the cells the cascade
keeps, resolves the slab and moves the corner, so no cell of the window is ever unbuilt
(`SceneFieldTests.Shifts`). The slab is resolved a cell wider on the side of the cells kept, since a
cell is resolved beside its neighbors and the layer outermost before the shift had none past it, and
a foot of a double-sided sheet there keeps the sheet's plane once the cascade has moved on
(`CascadeEdgeTests.Shift`). The eye lies further off the cascade's middle until the last part. On
three walks through Sponza, five hundredths of a unit a frame for 400 frames at 1920 by 1080 and the
default triangle budget, each held against the same walk with every slab built in its frame, the
share of the pixels off by over a tenth is 0.0067 in the mean where it was 0.0070 down the atrium,
0.0377 where 0.0357 along the gallery and 0.2129 where 0.2097 toward the door, and in the worst
frame 0.071 where 0.069, 0.296 where 0.320 and 0.910 where 0.908. Two equal walks down the atrium
differ by 0.0066 in the mean.

**White pixel outlines, read and mended on 2026-11-05.** Sponza's atrium at noon at 1920 by 1080
showed a dotted white row along the foot of each door, 80 pixels at the view's two doors standing
over the median of the five by five around them by 40 levels of 255 and half again, none with global
illumination off and 461 with the screen's probes left out, alike with the occlusion, the bloom, the
contact shadows, the glow lights and the screen's filter left out, where a path-traced reference
holds no such row. At the four samples a pixel the window draws with, a pixel a triangle covers some
samples of is shaded at its middle, past the triangle's edge, where the normal went on turning as
its vertices' turn, and at a door's bevel turning down, global illumination read light for a surface
facing the floor, the screen's probes taking a probe on another surface and the world's reading the
faces turned down. The model pass reads the normal where the samples the triangle covers lie
(`centroid` in `ModelVertexOutput`), and the doors hold 45, the view's pixels so standing out 1,333
where 2,444, the lion's 484 where 756 and the balcony's 1,252 where 1,908, the rest the text over
the view, the sunlit edges of the arches and cornices, which the reference holds too, and the
fountain's detail. In another shot of the atrium standing out 2,128, reading the normal so leaves
1,329, the point, the way to the eye and the coordinates read so as well 1,246, the point with the
way to the eye alone 2,037 and the coordinates alone 2,054. A strip three pixels tall whose normals
turn 150 degrees across it read 18 pixels past its vertices' normals and reads none
(`OffscreenRenderTests`, `./e3d shot`, `gi.reference`).

**The vault's carried rays, read and mended on 2026-11-06.** In Sponza's door view at 8:00 at High
the vault of the vestibule read 92% under a path-traced reference at its cascade-1 probe and 74% at
its cascade-0 one, its light the sunlit court's past the arch's edges, which no texel's middle met
and the carried rays' fixed ways missed. A carried probe's rays move through sixteen places within
their texels' quarters, a place a frame, as the screen's probes' do, and the merge keeps their cycle
as the screen's probes keep theirs (205), the mean gathered from the cycle's first frame shown as it
grows and the last whole cycle's once one has been gathered since the lights or the field changed,
the small emitters carried as lights among the lights compared, and the gather takes the probe's own
light as its mean since the change. Through the field alone the moving rays passed beside an arch's
edge thinner than its finest cells, which the meshes hold, and the vault read 98% over and the door
1.196 of its light at 8:00, so at High on a device that traces rays the carried rays meet the meshes
through the device's rays, and elsewhere every ray keeps its middle and the cycle's images are
stand-ins of a texel. The vault's two probes read 7% and 21% under where 92% and 74%, the lion's
pixels at 8:00 0.436 of its light off where 0.637, the door's 0.948 where 1.014 and its light 0.833
where 0.879, the gallery's pixels 0.346 where 0.377, the bounce rooms' room 3 1.031 of its reference
where 0.824, its pixels 0.274 where 0.239, and the other views within 0.03. Global illumination at
High in the atrium at 1920 by 1080 takes about 0.15 ms more, 0.05 for the cycle and 0.1 for the
carried rays' queries, 4.54 to 4.68 ms where 4.34 to 4.63, and the world probes 29.89 MB where
15.89. The probes carried with their rays moving held 3.3 to 6.8% of the world probes' texels in
Sponza at High by the view, every one of them in the first three of its five cascades, since the
last counted and the far carry none, so the cycle's images are whole in those three alone, and the
world probes take 21.89 MB, the cycle 6 MB where 14, with global illumination at 4.58 to 4.69 ms
where 4.65 to 4.73. At Medium the carried rays moving through the field with a hit within half a cell brought the
door from 1.853 to 1.722 of its light at 8:00 and left the lion at 1.256, so Medium keeps its
middles (`gi.probe`, `gi.compare`, `./e3d command profile`, `gi.state`).

**The views under their references after the vault, read on 2026-11-06.** At 8:00 at High the
door view read 0.846 of a path-traced reference's light and the lion 0.867, split by source with
the sky's light on and off (`SetEnvironmentLight`) against references of every bounce, of one and
of none. The door's sun lacked 2.3 times the shortfall, its first bounce 0.62 of the reference's
and the light past it 0.38, and its sky's excess hid most of it, its first bounce 4.2 times the
reference's and the light past it 1.9. The sun's lack is the vestibule's floor, whose probes take
their light from above from second-cascade probes, the one carried reading within 2% and the
three with fixed middles 96 to 98% under. Their open ways toward the court's sunlit side are
handed nothing by probes above that stand in pockets, the third cascade's with every way met
within 1.4 units and the fourth's under the arcade's ceiling, which the merge reads as dark and
the probes below count as seen. The sky's excess is the merge's parallax at the vestibule's arch,
the coarse probes seeing past it where the fine probe's way meets its underside past its own
interval, 0.00325 along one way where the reference reads 0.0000302. The lion's lack is the same
parallax the other way, its sky's first bounce 0.757 of the reference's, the coarse probes meeting
the arch along a way the fine probe sees the sky along. Passing those probes over in the merge
mends the lion, 0.941, but lit the floor under a solid canopy from the probes at its edge, its
share of the sky's light 0.137 where 0.156 and the reference's 0.17, since read as dark the
probes above that meet a roof stand in for the fine ray's own occlusion past its interval. A
smaller part was the probes' own hits taking a twentieth of the light of probes they do not see,
those under the floor's slab by the main door, in the open under the building, so the probe above
it read 60 times the reference in its downward face. The hits take the probes they see alone as
the model pass does (`probelight.slang`), the door reading 0.822 and its pixels 0.937 of its light
off where 0.955, the lion 0.851 and 0.429 where 0.439, at noon the door 0.881 and the lion 0.966
within 0.003 of before, global illumination at High in the atrium at 1920 by 1080 4.65 to 4.70 ms
where 4.70 to 4.71 in the round the desktop alone shared the GPU, the rule adding no read
(`gi.probe`, `gi.screenprobe`, `gi.compare`, `field.march`, `./e3d command profile`,
`.github/assets/readings/2026-11-06-item-210-door.webp`).

**The probes above that see past what a ray meets, mended on 2026-11-07.** A probe above stands a
spacing from the probe below it and may see past a surface that the lower probe's ray would meet
beyond its interval, or meet one that ray passes. Where the cascade above's interval ends at twice
the lower one's, the lower ray marches on past its interval to that end through the field, across
surfaces that let light through, and each probe above whose own hit along the way lies off where the
march met a surface, by two of its cells or a quarter of the way, or that met one where the march
met none, is passed over, those that agree taken alone, and the light from beyond is none where none
agrees and the march met a surface (`gi_merge.slang`). A probe under a hall's roof whose rays toward
its opening meet a lintel past its interval read 51% over a path-traced reference with the sky the
probes above saw under the lintel, and 4% under marched so. At High the door view read 0.777 of its
light at 8:00 where 0.822 and 0.904 at noon where 0.881, the lion 1.005 and 0.990 where 0.851 and
0.966, the pixels' difference 0.892, 0.431, 0.372 and 0.262 of the light where 0.937, 0.454, 0.429
and 0.272, and global illumination took 4.67 to 4.78 ms in the atrium at 1920 by 1080 where 4.65 to
4.71. The door at 8:00 falls as its sky's excess past the arch goes and its sun's lack under the
pockets above the vestibule stays. The cascade whose above is the last counted is not marched, its
march running to the field's edge, where 99% of the ways that take the cascade above have a probe
above that sees past it, for 0.05 to 0.1 ms more and the views within 0.012. On lavapipe with Mesa's
cache off, five of global illumination's tests took 514 s where 533 before it (`dotnet test`). Left
are those pockets, which hand the vestibule's floor none of the court's sunlit light, and a hit on
the main door's threshold, a block 0.1 high and thinner than the finest cells, whose normal the
field turns down, so the hit takes the light of the probes under the floor and the probe above it
reads 43 times the reference in its downward face at noon. Turned to face the ray, that face reads
2.15 times, but before the march the end wall facing the court rose from 1.91 to 2.97 of the
reference at 8:00 with it (`gi.probe`, `gi.compare`, `field.march`, `./e3d command profile`).

**A carried probe's reach held still, mended on 2026-11-07.** A carried probe whose rays move
through their sixteen places wrote the reach its rays found that frame, which met a surface along a
way in some frames and saw past it in others, so the march's agreement passed it over in some frames
and not others, and by the door view's end wall at 8:00 a second-cascade probe's face toward the
court went between 0.000602 and 0.0000258 at irregular times with the view held. Such a probe's
texel keeps its middle way's hit through the field, up to its interval's end, in place of its rays'
mean (`gi_trace.slang`), so the reach the merge, the gather and the screen's probes read of it holds
still. That probe reads 0.000604 to 0.000605 over ten readings 50 frames apart, and over eight
frames the end wall's pixels move within 1.02 of each other at their 95th percentile where 1.76 with
the march and 1.38 before it, the door's within 1.01 where 2.05 and 2.24. The door view reads 0.747
and 0.917 of a path-traced reference's light at 8:00 and noon, the lion 1.026 and 0.995, the pixels'
difference 0.923, 0.433, 0.374 and 0.263 of it, and global illumination at High in the atrium at
1920 by 1080 takes 4.77 to 4.80 ms where 4.71 to 4.79 in the same quiet round (`gi.probe`,
`gi.compare`, `./e3d command profile`).

**A carried probe's share of the sky and mark held still, mended on 2026-11-08.** Recordings of
Sponza's balcony view held still, F2 held at 15 pictures a second, read by `build/flicker.py` moved
0.03 to 0.17% of the pixels by 12 levels or more a picture, with one picture about twice a second
moving 0.8% by 12 and 0.31% by 25, and after the hour's change 0.6 to 1.7% for over two seconds,
along the right wall's steep edge, the arches' edges and undersides and the columns. Read every
frame offscreen at the head, the balcony at 7:00 moved 0.151% by 12 on a cycle of sixteen frames and
0.006% at most by 25, the larger pictures of the recordings not seen, and nothing moved with the
carried rays held on their middles, little with the surfaces' reflection of the indirect light left
out, 0.011%, the probes' along the mirror way alone carrying it, and cascade 2 alone most of it. A
carried probe whose rays move kept its light's mean over its cycle (205) but wrote its share of the
sky and its mark of what its rays met, the merged light's alpha, from each frame's places, so the
cascade below took the sky and the light through its texels in some frames and not others, and the
faces and the ways the gather builds took it on. The merge keeps the share and the mark over the
cycle as it keeps the light, in an image of four half floats a texel beside the cycle's own
(`gi_merge.slang`), 9 MB at Sponza's High where 6. Held still, the balcony moves 0.001% at 7:00 and
17:00 where 0.151 and 0.069, the atrium 0.000 where 0.035 and 0.126, the lion 0.003 where 0.012 and
0.045, and the door 0.008 as before, some 30 pixels by its frame that no part left out stills. After
the hour's change from 7:00 to 8:00 the balcony settles in 32 frames where 35, the frames after
still where they moved 0.09% every few. Under a slab whose edge the carried rays cross, every
texel's share of the sky holds within 0.001 from frame to frame where it went between 0.05 and 1
(`GlobalIlluminationTests`). The door view reads 0.335 and 0.882 of its reference at 8:00 and noon
where 0.336 and 0.882, that reference traced with the lamps lit, the lion 0.987 and 0.984 where
0.986 and 0.983, the bounce rooms as before but the corridor, 0.978 where 0.970, and the merge takes
0.222 ms in the atrium at noon at 1920 by 1080 where 0.210 to 0.218, on powersave-bazzite
(`gi.compare`, `./e3d command profile`).

**The cycles eased after a cut, read and mended on 2026-11-09.** Sponza drawn offscreen at 1/48 s
a frame at 7:00, metered, switched from the balcony view to the door view and back a second later,
darkened the door view from a mean of 70 of 255 to 3 in steps at the 4th, 18th, 34th and 50th
frames after the switch, 36, 23 and 51% of the pixels moving by more than 24 levels at the first
three, the last three sixteen frames apart, and stepped the balcony view on its return, with the
exposure held as well. A carried probe's light (205) and a screen probe's stand-in each showed the
last whole cycle's mean and took the next whole at a cycle's first frame, and the light past the
first bounce reads the light shown, so after a cut the light settled a cycle at a time and stepped
at each. With the screen's probes' history left out the door view settled within 28 frames and
stepped at none past its twentieth, and with the screen's probes left out the world's probes alone
stepped at four frames. The builds of a cut, the eye having moved each cascade past a shift, hold no
changed box and begin no cycle again, and built whole in the cut's frame, Sponza's 4.1 million
triangles took 132 to 308 ms of the development GPU, so the field is still built over frames.
The light shown now eases from the whole cycle before the last to the last across the cycle after
it, the merge's light with its share of the sky and the screen's filter's stand-in, each keeping
the cycle it eases from in an image of four half floats a texel (`gi_merge.slang`,
`gi_screen_filter.slang`), 3.1 MB at Sponza's High. Between the cuts the largest change of the
frame's mean from one frame to the next is 3.9 levels where 27, the door view falling by about a
level a frame, and the merge and the filter take as long as before within their readings' spread,
0.24 to 0.44 ms and 0.03 to 0.10 at 800 by 450 on powersave-bazzite. One drop remains seven frames
after a cut, 32% of the pixels, the finest cascade arriving at its new place, whose probes hold no
light from before it to ease from (239). A lamp dimmed by 0.6% a frame in the walk's room, less than
a change of the lights, dimmed the view by 0.07 levels a frame and by 0.95 at each cycle's first
frame, and dims it by 0.07 to 0.12 every frame (`GlobalIlluminationTests`). The columns' bands under
a turn at the atrium lie in the screen's probes' tiles and move with the picture (240). Of the
pipelines a frame waited on, the log names each by its shaders and its time. Run with an empty user
cache, Sponza made a pipeline of `model.slang` in 2.1 s at its 238th frame, before any input, and five
of `model_streams.slang` and `model.slang` in 3.9 to 4.4 s each at its 838th, among the views, the
hours and the keys the run went through, and a second run reading the pipelines the first wrote made
none in 1,000 frames. A part of global illumination left out or put back begins the cycles again, as
a change of the lights does, since eased in it showed over two cycles. The light past the first
bounce reads the light shown, so a room lit by its bounces settles a cycle later for each, the bounce
rooms' seventh view at `High` 0.093 of its light from its reference 98 frames after it was built and
0.041 after 198, where it read within 0.06 at 98 (`./e3d command record`
every frame, `field.state`, the `gi.` settings, `gi.show filtered`, `./e3d command profile`).

**Sponza's lamps lighting their surroundings, read and mended on 2026-11-09.** At 20:00 with the
lamps on, the door and gallery views read 0.03 of the light a path-traced reference at 16,384 paths
a pixel reads, the bulbs and their glass left out, though the bulbs' own pixels read alike, 77
behind the glass where the reference reads 116. A glow light's reach lay where a surface takes
a 300th of the light it emits, its own size's measure, 2.7 units for a bulb 0.07 to 0.09 units
across, and the vestibule's lamp hangs 3.3 units over its floor. With the reach ten times as long,
every region of the door view read within -54% and +42% of the reference. A glow light now reaches
at least as far as a surface takes a 300th of what one half the first cascade's probe spacing from
it takes, 8.7 units in Sponza, which the door view reads at 0.95 of the reference and the gallery at
1.31, and at a whole spacing 1.10 and 1.49 (`GlowLights.cs`). The screen's probes march to every
lamp in reach, so their pass takes 2.7 ms where 1.3 at 800 by 450, and 3.7 at a whole spacing
(242). The example's bulbs, the pack's one material, are a material a lamp at 300 times the pack's
emission, two thirds of them between 2,400 and 3,000 K and a third between 4,000 and 5,500 K, drawn
from a seed. At 3,000 the lamps lit only what lay within the old reach, which the meter brought up
under them as pools, and at 1 the views read black but for the bulbs. Under the meter, 1.5 and 2.5
stops under left the frames a little darker alone, so the evening keeps the meter as it is, and the
bloom as it is, the halo soft against the lit walls. A bulb a tenth of a unit across four units
over a floor lights the point under it within a fifth of its lower face's closed form, where it lit
none of it (`GlowLightsTests`; `gi.reference`, `gi.compare`, `./e3d command profile`).

**The glow lights' marches at a ray's hit, read and mended on 2026-11-09.** With 241's floor every
lamp of Sponza's 23 lies in reach of every probe and every ray's hit, and the screen's probes took
2.5 to 2.7 ms where 1.3 at 800 by 450 in the gallery at 20:00. Marching a probe's fainter lamps only
over a share of its glow light, the rest taken at the marched ones' mean visibility, or in turns of
four and eight by tile and frame scaled by the turn, changed neither the time, 2.56 to 2.65 ms, nor
the light, the door at 0.953 to 0.956 of its reference and the gallery at 1.31 to 1.35, and taking a
lamp past sixteen of its box's half diagonals as one point took 5% off within the readings' spread.
The time lay at the hits, each marching its two brightest lamps and two groups of the rest, which
every hit of every probe's ray did once every lamp reached it, with none marched the screen's probes
taking 1.51 ms and the first three cascades' traces 1.54 where 2.54 and 2.60. A hit now marches its brightest lamp and the rest as one group shadowed as its brightest is
(`probelight.slang`), alternated twice under the GPU's lock (N 7.9) at 2.09 and 2.10 ms in the
screen's probes where 2.64 and 2.61 and 2.32 in the first three traces where 2.79, the door at 0.954
and the gallery at 1.316 of their references as with two, and Ore at night from its hill at 1.010 of
its reference where 1.009, its screen's probes at 3.52 and 3.50 ms where 4.29 and 4.27 and its first
two traces at 2.41 where 2.66, on powersave-bazzite. Held still in the gallery at 20:00, 0.043% of
the pixels move by 12 levels or more from one frame to the next where 0.044%, at most 0.079% as
before, so which lamp is brightest at a hit does not move the picture (`gi.passes`, `./e3d command
profile`, `gi.reference`, `gi.compare`, `./e3d command record` every frame). Wick's house reads its light at `Low` offscreen and four wicks, so it stands for no
torch-lit cave, and the voxel game's lies outside this repository.

**The screen's probes at a thin shaft's edges, read and mended on 2026-11-10.** At the atrium's left
shaft at noon every face of the octagon holds probes, and of the shaft's 13,000 pixels 6.4% have
four probes like their surface for under a quarter of their weight, the silhouette's edges and the
joins between faces, which the read normalized to the whole and so lit with the wall's light behind,
the silhouette reading 2.6 to 3.5 of a path-traced reference. Turned half a tile a frame about the
eye (`sponza.turn`), a frame carried into the next by the turn (`build/flicker.py --turn`), the shaft
moved past 4 levels on 4.5% of its pixels on the mean and 18.8% at most, against 0.9% and 2.1% with
the screen's probes off. Probes standing at a cell of their tile that moves from frame to frame
brought the turn to 3.5% but moved a still view's pixels a level a frame on 56% of them, and a
probe's rays alone leaving from the moving cell gained nothing, so neither stands. A pixel now takes
the world's probes' light by as much as its like probes fall short of a quarter of the weight
(`modelpass.slang`), and one by a wall thinner than a cell reads the world's probes it sees through
the field, as one with no like probe does, since the reach takes the world's probes beyond such a
wall for seen and a thin room's corner read the lamp outside. The shaft moves on 2.6% and 5.6%, the
frame on 7.9% where 9.0% against 5.2% with the probes off, a still view as steady as before, and held
still the silhouette reads 1.9 to 2.3 of the reference and the inner columns 1.40 to 1.76 where 1.40
to 1.93. The bounce rooms' views at `Medium` and `High` read as near their references or nearer, the
seventh at `High` 0.031 where 0.041. The model pass takes 6.80 and 6.58 ms where 5.67 and 5.81 at
800 by 450, the GPU alone, on powersave-bazzite, most of it the march at the pixels by a thin wall.
Those pixels keeping the screen's light instead take it to 5.97 and 6.44 where 5.65 and 5.80, and
the shaft to 3.4% and 8.3%. What still moves in a turn lies along the far arcade's ground floor, as
vertical streaks fixed in the window (`./e3d command record` every frame, `gi.reference`,
`gi.compare`, `./e3d command profile`).

**The far cascade's band as a walk moves it, read and mended on 2026-11-10.** The voxel game's
clouds, drawn over its grove with no field cells of their own, lost about 15 levels in the frame a
walk moved the far cascade, and settled at a light that depended on where the cascade lay. A
surface past the counted cascades takes the far cascade's probes' light blended toward the light
past them across the far cascade's outer band of eight cells, and that band was weighed in the
cascade's own grid, whose corner moves a snap of eight cells at once (`SceneFieldPlan.SnapCells`).
A block over open ground 46 units ahead along a walk, inside that band, took 0.50 more light in the
frame the far cascade moved and kept it, and blocks 30 to 58 units ahead took 7% to 50%; above the
band's reach none. The far cascade's band is now weighed around the eye, its outer side half a snap
inside the cascade from the eye, which the cascade's middle stands no further from, and a cell's
width at the cascade's sides holds it to the cascade while one waits to follow the eye
(`farHold` in `cascades.slang`). The same blocks step 1% to 4% at the move and follow the walk
smoothly (`GlobalIlluminationTests`). What remains is the far cascade's probes' own light after a
move, every probe traced again in that frame. A block inside the far cascade, past its band, rises
5% for three frames after the move and falls back to 2% under where it stood, and one in its upper band
dips 1.8% for two frames, which an ease from the light the cascade held before would reach.

**A cut's builds, read and mended on 2026-11-10.** A cut from Sponza's atrium to its door at noon,
the exposure held, read the door's frame at a mean of 8.8 for the five frames before the finest
cascade it moved past arrived, about 70 times the 0.13 it settles at, then 2.4 until the twentieth
frame, and after a step to the right light it rose to 1.0 at the fortieth and fell back by the
sixtieth. The cascades the cut went past were built under the triangle budget over frames, the
view lying meanwhile in coarser cascades that hold none of the vestibule's walls and give it the
court's sky. With the screen's probes left out the world's probes stood at 5.5 until the
twenty-second frame and then at the light settled, and with the screen's probes' kept light left
out the rise was gone, their first whole cycle gathered from the frames before the world's probes
stepped right and eased in. The carried probes' cycle begun again once the settling frames end
took the door to its settled light at the seventy-seventh frame, a settling of two cycles for the
screen's probes changed nothing, and the screen's first whole cycle eased from itself took it to the
seventy-second. Each frame now takes every cascade and
the triangle budget at its most raise while a cascade the eye went past by its whole box waits for
its build, or where the eye goes in one frame, its way along the three axes added up, as far as a
cascade is wide (`SceneFieldPlan.Builds.cs`), and the door reads 2.6 in the cut's frame and its
settled light from the fourth on, with no rise. Sponza's slowest frame in the 40 after a cut takes
25 to 40 ms where 15 to 18, the field's build up to 22 ms of the development GPU on
powersave-bazzite, for the frames the build lasts; a walk's shifts keep the budget
(`SceneFieldTests`). A far cascade
moved by a snap keeps the budget too, so its probes' own light after the move stands as 245 left it.

**The vestibule's end wall, read on 2026-11-07.** In the door view at 8:00 at High the wall facing
the court read 1.55 of a path-traced reference's light, the door in it 2.08 and the side wall facing
-z 1.35. With the surfaces' reflection of the indirect light left out (`gi.specular off`)
against a reference traced without the first face's specular, the end wall's excess is its diffuse
light, the sky's share of it 6.4 times the reference's at 8:00 and noon and the sun's under, and the
side wall's its reflection, 6.36 times, sun read along the mirror way. A fifth of the end wall's
pixels read over twice the reference and nearly half under three quarters, the high ones ringing the
door, and three quarters of its sky's excess lies at the door's foot, where the screen's probes meet
the frame before's pixels a quarter unit off and read back the light the probes by the door's
threshold already hold. That probe's downward face reads 43 times the reference at noon, its rays
meeting the floor under the threshold, a block 0.1 high, where the field's normal turns down and the
hit gathers the probes under the floor, which see the ground in the open below the building. Turned
to face the ray at every hit, or where the field a cell further along the ray is open, that face
reads 2.15 times, but the end wall rises to 2.61 and 2.48 and the door view's pixels' difference to
0.974 and 0.996 where 0.925, since the vestibule's own probes are over along the court's ways: the
second cascade's carried probe there reads a sunlit face 2.2 times its reference, its cycle
over-reading a sliver, and the merge's agreement, which a quarter of the way holds, hands it to the
probes below as the light of a dark edge half a unit from it (`gi.probe`, `gi.screenprobe`,
`gi.compare`, `field.march`).

**The screen's hits lit by the depth's normal, mended on 2026-11-07.** A screen probe's ray that
stops on a surface the window's depth holds lights its hit by the normal the depth gives there, as
the probe takes its own, where it took the field's (`gi_screen.slang`). The field turned that normal
down on the main door's threshold, so the hits there took the light of the probes under the floor,
and the screen's probes at the door's foot read it back up the wall. In the door view at 8:00 at
High the floor's edge at the door's foot reads its sky past the first bounce 3.97 times the
reference's, where before item 210's mends it read 29.3, and the end wall 2.15 where 4.58. The door
view reads 0.600 of a path-traced reference's light at 8:00 and 0.900 at noon where 0.746 and
0.917, the lion 1.019 and 0.989 where 1.031 and 0.994, and the pixels' difference 0.813, 0.394,
0.361 and 0.261 of the light where 0.923, 0.433, 0.374 and 0.264. The door's light at 8:00 falls as
the threshold's light stops covering the vestibule's lack of the sun under the pockets above it,
its sun's first bounce 0.501 of the reference's and the sun past it 0.282
(`.github/assets/readings/2026-11-07-item-212-door.webp`). The bounce rooms read within 0.002 of
before at every quality, and held, the door view moves within 1.001 over eight frames 50 apart, its
pixels within 1.02 at their 95th percentile. A closed room's wall above a threshold 0.1 high on a
floor 0.1 thick over a lamp read 5.05 times its light without the lamp at High and 4.29 at Medium,
and reads 2.02 and 2.08, where Low, which has no screen's probes, reads 1.51, the world's probes
seeing the lamp through the thin floor (`GlobalIlluminationTests`). Global illumination at 1920 by
1080 at High, summed over its passes in quiet readings, takes 4.59 to 4.62 ms in the atrium at noon
where the base takes 4.59 to 4.61, 3.86 to 3.92 at the door at 8:00 where 3.95 to 3.99, 2.66 to
2.69 in the Cornell box where 2.62 to 2.71, and the corridor, the strip's room and the grazing floor
within the base's spread, under powersave-bazzite (`./e3d command gi.passes on`, then `profile`). A
trial that lit the depth's hits through a second copy of the shading took the screen's probes in
the atrium from 1.91 ms to 2.8 to 3.3, so the normal is chosen before the one shading.

The pocket mark, a probe of the cascades above whose texels meet a face within their interval for
three quarters of them or more passed over by the probes below, which are then carried, took the
door at 8:00 to 1.214 of its light and its pixels' difference to 0.721 with this mend, and its
vestibule's probes from 78 to 97% under the reference to within 55%. At High it took the bounce
rooms' corridor from 0.161 of its light off its reference to 0.241, the strip's room from 0.255 to
0.299 and the grazing floor from 0.046 to 0.069, past its bound, where at Low and Medium it brought
the corridor nearer, 0.224 and 0.208 where 0.253 and 0.242. At seven eighths and fifteen sixteenths
the rooms read alike, so what carrying does at High is read before it lands (`gi.compare`'s
frames, `gi.probe`, `BounceRoomsTests`). With the probes' rays lighting what they meet by its
gloss, the door view at 8:00 reads 0.550 of the light of a reference traced with every face's
gloss, where without the gloss it read 0.600 of a reference with the first face's, the same lack
under the vestibule's pockets seen against the reference that holds every face's gloss, which the
mark parked here would take.

**The side wall's specular and the carried cycle's quantization, read on 2026-11-08.** In the door
view at 8:00 at High the vestibule's side wall facing -z reads 1.83 of a path-traced reference's
light, its diffuse 0.65 and its specular 9.19 times the reference's, which is 14% of the reference's
light there, and with the sky off 2.15, 0.47 and 11.37, the sun read along the wall's mirror way
from the probes' light along the court's way (`probesReflected`). Read only from the probes whose
own hit along the mirror way agrees with a march through the field from the wall, four spacings out,
as the merge's agreement passes probes over, the specular reads 8.26 and 10.12 and the end wall's
1.97 where 1.19, so the probes that agree carry the excess, and the wall's figure is kept as the
parallax's echo in the specular. Its source is the carried cycle's quantization. A carried probe's
rays move through sixteen places in each texel, so a sunlit sliver under a sixteenth of a texel that
one place meets is weighed a whole sixteenth, and the second cascade's probe at 18,2,-2 reads its
sunlit way 2.2 times the reference. Moved by an offset lattice each cycle, the places took that
probe from about +74% on its face toward the court to -68 to +42% from cycle to cycle and -9 to +2%
blended over four cycles, but the held door view moved within 1.041 and 1.024 where the fixed places
hold it within 1.003, and the bounce rooms' grazing floor at High read 0.0996 of its light off its
reference against its bound of 0.06. So the fixed places stay, their bias steady, recorded and not
mended (`gi.probe`, `gi.compare`'s frames, `BounceRoomsTests`).

**Each ray's own reach, mended on 2026-11-08.** The cascades of 8 a side send four rays a texel, and
the gather laid out their reach at sixteen by sixteen directions from each texel's mean, one
distance for the four directions its quarters stand for. In the wall foot's closed room, walls 0.3
thick in cells of 0.5, with a board three units past the lamp outside lit by it, the room's inside
read by its probes alone, the screen's off, read 0.0195 in linear light across the view at Low and
Medium and 0.0197 at High, where a path-traced reference takes none, the floor 0.0509 and the wall
facing -z 0.076 at Medium. The trace keeps each ray's own reach beside the reach, two by two in each
texel (`rayReach`), and the gather lays it out in place of the mean. A carried probe whose rays move
keeps each quarter's middle way's hit through the field, as its texel's middle stands for a texel of
one ray, so its reach holds still on the fixed probes' ways. The view reads 0.0016 at every quality,
the floor 0.0033 and the wall 0.0065, and without the board 0.00013 where 0.00147. The merge reads
the reach of a probe above along a texel's middle way, which lies on the corner four of its cells
meet at where the cascade above sends four rays a texel, so it reads the mean of the four there, as
before, since read from the one cell past the corner the probe in the lintel's hall read its face
toward the opening 0.032 where a path-traced reference takes 0.081, and with the mean 0.077 as
before, the floors under the slabs letting light through as before. Read while the merge took the
one cell, at High the texel's middle for a carried probe's four directions left the view at 0.0038,
and each moving ray's own reach at 0.00045, a reach that moves each frame. The wall foot's floor
with the lamp outside reads 1.003 of its light without it where 1.015, the bounce rooms' thin wall's
foot 0.992 where 1.007 and at Low 1.000 as before, and the lamp march's probe's hits 0.0477 in each
channel as before. Past the direct light the bounce rooms read against their every-face references,
the reading before in brackets, the Cornell box 0.982 (0.982), the thin room 1.033 (1.034), the
corridor 0.891 (0.823), the window's room 1.030 (1.030), the red walls 1.587 (1.583), the strip's
room 0.824 (0.824), the grazing floor 1.027 (1.029), the carried lamp 0.964 (0.964) and the emissive
blocks 0.859 (0.859). The world probes take 10.35 MB in the bounce rooms at High where 9.28, 0.50 MB
of it the rays' own reach and 0.56 MB the reach itself counted at its sixteen a side, which the
count took at eight. Global illumination at High at 1920 by 1080 takes 4.73 to 4.95 ms in the atrium
at noon where 4.54 to 4.75, 3.99 to 4.13 in the door view at 8:00 where 3.79 to 4.00, and 2.44 to
2.57 in the thin room where 2.37 to 2.46, in quiet readings alternated between the two. By its
passes in the atrium each cascade's trace takes 0.01 to 0.07 ms more, those of 16 a side that store
none of the rays' own reach as well as those of 8, and the merge 0.02 for its four reads. The
trace's share stays with the quarters' march left out and with the texel's first lane storing all
four, and goes with no store of it in the shader, so the store's presence in the build carries it.
The rule's limit is the reach's cell, some 13 degrees across, a sixteenth of the octahedron's side,
which holds one distance for every way in it (`GlobalIlluminationTests`, `BounceRoomsTests`,
`gi.compare`, `gi.state`, `./e3d command profile`).

**A crossing taken once, read on 2026-10-31.** The cascades' intervals overlap, the first's
reaching twice as far as the second's begins, and a slab that straddled the first's end was crossed
twice, the first cascade's ray taking the part of it within its interval and handing on what it
kept to the second, whose probe crossed the whole slab again. So the floor five and a half units
under a slab a unit thick and twenty across letting half through a unit (item 100's) took 0.347 of
the sky's light the solid slab holds back at `High` where a path-traced reference takes 0.418, and
0.378 at `Low`, while a march over the read-back field along the same ways kept within 3% of the
share to the power of the depth crossed, so the march was not the fault. Each surface is crossed by the cascade in whose interval
the ray enters it, the ray marching on past its interval's end to where it leaves the surface or to
where the cascade above takes it over, measured from where the probes above that the merge blends
stand on the whole (`hi` in `gi_trace.slang`). The cascade above keeps the part entered before the
cascade below's interval ends for its probe's own faces alone (`lo`, from the end that
`IlluminationTrace` carries in its free slot), and a screen probe's ray crosses whole what it
enters within its reach and takes the light past it from where it leaves it. Of the sky's light the
solid slab holds back, the floor takes, the reading before in brackets:

| | Reference | High | Low |
|---|---|---|---|
| Two and a half units up | 0.368 | 0.389 (0.403) | 0.368 (0.359) |
| Five and a half units up | 0.418 | 0.418 (0.347) | 0.425 (0.378) |

Three other forms were read on the same table, each further from the reference at one row or more,
`Low` five and a half up 25% and 13% over in two and `High` 11% under in the third. Under item
136's canopy of leaf blocks two deep, the floor two and a half units under it takes 0.18 at `High`
where 0.27 and the reference 0.17, from the screen probes' rays crossing whole what they enter,
and `Low` 0.17 as before. Five and a half units under it `High` takes 0.32 where 0.24 and `Low` 0.24 where 0.12,
against the reference's 0.21. `High` read over `Low` there before as after, 0.12 then and 0.08
now, which is `High`'s own. Measuring the boundary from each probe above, the light kept blended by
the merge's weights, read the leaf blocks at `High` 0.34 and the slab at `Low` 0.39 five and a half
up, so the part each probe above took for neither or for both is not that excess, and it is not
kept. Where leaves fill much of the view, the canopy over the eye at 800 by 450 letting 0.6
through, global illumination takes 2.88 to 2.95 ms at `High` where 2.77 to 2.79, the least of six
reads in each of two runs with no other program on the GPU under tuned's `powersave-bazzite`, and
1.27 at `Low` and 1.89 to 1.93 solid at `High` as before.

**A sparse crown's density, read on 2026-11-08.** The field holds a leaf block's share of the light
a unit of its depth lets through in the cells inside the block, and a ray crosses it only as far as
it runs inside one (`lightThroughDepth` in `lightthrough.slang`), so a coarse cascade's cell over a
crown whose blocks stand apart is crossed as leaves only where a block stands. A gray floor lit by
an ambient sky alone under a crown of leaf blocks three deep and twenty by twenty-two across, three
and a half units up and letting half the light through a unit, read with the eye under it against a
path-traced reference, reads with every place of the crown filled 0.0337 at `High` and 0.0304 at
`Low` where the reference takes 0.0270, 25% and 13% over, with 35% of the places filled 0.0712 at
`High`, 0.0711 at `Medium` and 0.0653 at `Low` where 0.0676, within 5%, and with 15% filled 0.0960
at `High` and 0.0937 at `Low` where 0.0898, within 7%. A sparse crown is held no denser than its
blocks, so the share stays the material's and no density is kept cell by cell. The dense crown's
excess at `High` is the leaf-block canopy's above, over its reference as there.

**An ambient light's reflection under a roof, read on 2026-11-01.** In item 100's slab scene, a gray
floor lit by an ambient light alone, the floor two and a half units under a solid slab twenty
across read 0.074 in linear light at `High` and 0.071 at `Low` where a path-traced reference takes
0.006, and 0.110 and 0.098 five and a half under it where 0.032. With the merge of the cascades
left out it still read 0.067, and in the open 0.070, so the light was no cascade's. It was the
ambient light's reflection, which the model pass took whole whatever the probes saw, while its
diffuse share gives way to theirs, and which at the floor's roughness of 0.5 seen at 19 degrees
reflects 0.15 of the light. The reference brings the sky to a surface by its diffuse share alone,
so the open floor reads 0.217 in the frame where 0.153 in the reference, the reflection the frame's
alone, and at a roughness of 1, the reflection 0.011, the floor reads 0.162 in the open and under the slab 0.0085
at `High` and 0.0048 at `Low` two and a half up and 0.046 and 0.033 five and a half up, the probes'
own. The reflection is now taken as far as the indirect light reaching the surface holds the light
the ambient light sends it in the open, so under the slab at a roughness of 0.5 the floor reads
0.0109 at `High` and 0.0068 at `Low` two and a half up and 0.062 and 0.045 five and a half up, and
the open floor as it was. Taken by the share of the sky the probes see along the mirror direction,
as the environment's reflection is, it stepped by 4.7% to 8% at the field's edge, the faces of an
open plain's probes reading half the sky toward the horizon, and read a slab letting all the light
through as a roof, the last cascade's rays counting no sky past the leaves. The bounce rooms, lit
by the sun alone, read as before, `Low` alike to the pixel and `High` within 0.2 of 255 on the
mean. What remains under a solid roof is `High`'s own, 44% over the reference at a roughness of 1
at both heights, its screen's probes 0.006 of it five and a half up.

**Sponza's shade against its references, read on 2026-11-01.** In physical units at the values of
the HDRP pictures its last three views are matched against, `scenes_sponza`'s frames read means of
9, 1 and 9 of 255 at the gallery, the door and looking up where the pictures read 73, 57 and 82, the
door's as bright as the gallery's there, which a camera held at one exposure value gives neither,
so the pictures were exposed view by view, as the automatic mode their camera allows between EV -1
and 14 does. The path-traced reference read Sponza's stone as metal, its materials giving a
metallic of 1 and the metal in their maps, so it took no light off the stone past the first face
and read the shade black. The scene field's copies take their roughness and metallic as the
material's times the map's average, green and blue, as they take their color times the texture's,
and the reference then reads the door's frame at 0.00051 in linear light where the frame reads
0.00049, the sky alone 0.00001 where 0.00004, and the gallery's 0.0042 where 0.0112, the court's
walls in the sun there a sixth as bright as the frame's in patches the shape of meshes. Those were
a dirt decal Sponza lays over its walls, blended at 0.35, which the field and the reference held as
a solid of its color. A draw blended at less than half of it is left out of the field as a decal or
a pane of tinted glass is seen through, and the reference then reads the three views' frames at
0.0128, 0.00058 and 0.0092 where the frame reads 0.0114, 0.00050 and 0.0097, within 13% of it.

**Sponza's views without the fog, read on 2026-11-02.** The path-traced reference holds no fog, and
`scenes_sponza` laid its matched scene's fog over every view until this item took it out, the sun
it scatters toward the eye laid over the dark walls behind it, so a reading against the reference
takes the fog off. Metered
at `High` at 800 by 450, each of its eight views at 8:00, 12:00 and 15:00, its linear light over
the reference's of every bounce with the first face's specular share, in the brightest fifth of the
reference's pixels and in the rest, reads the shade 0.92 to 3.56 with the fog and 0.86 to 3.45
without it, the atrium's at 15:00 2.40 and 1.33. Without it twenty views of the twenty-four read
the shade 0.86 to 1.81, the gallery at 8:00 and 12:00 3.45 and 2.27 and the door and the lookup at
8:00 2.22 and 2.17, and the brightest fifth 0.17 to 1.45. The shade's excess is the first bounce's,
since with the sky's light, the fog and the light past the first bounce left out the six views
read at 15:00 against a reference of one bounce read the shade 1.24 to 2.19. Its warm tint against
the reference, red 1.22 to 1.35 times its share and blue 0.58 to 0.66 at 8:00 in the atrium, the
lion, the nave and the lookup, and 1.22 and 0.66 in the nave at 15:00, is the sky's light reading
short in the shade beside the sun's bounce, since with the sky's light and the light past the first
bounce left out the nave and the balcony at 15:00 read it within 6%. `SetBounceGain(2)` lifts the
shade of the balcony, the door and the lookup at 15:00, read with the fog, 1.40, 1.66 and 1.43
times, and their metered means of 255 from 101, 103 and 89 to 103, 110 and 96, and at 1 the views
read to the digit as before it (`gi.reference` at 1024 paths a pixel, `gi.compare`, its PFMs read
by pixel).

**The feet of Sponza's walls, read and mended on 2026-11-02.** The feet of the walls and columns
read brighter than the walls above them, in a glow rising toward the floor, as at the dark doors of
the atrium and the lookup, and at their brightest in the pixels where they meet the floor. Low by
the atrium's right wall at 15:00 with the fog off, the wall's lowest 35 pixels read 1.66 times the
path-traced reference where the wall above them reads 0.54. Left out in turn, the screen's probes,
the ambient occlusion and the fog leave them as they read, the probes' diffuse light takes them to
1.07 and the reflection to 0.58, and of the reflection the probes' along the mirror way alone, the
traced reflection and the environment's leaving them as they read. The mirror way at a wall's foot
runs down to the floor, and the probes under the floor, which the foot does not see, lent it their
light along that way at the twentieth of their weight a probe the surface does not see keeps,
where below Sponza's floor that way meets the ground the example's sky holds under the scene, white
and in the sun. Taken less the share of the sky the probes' faces saw, as the diffuse read takes
it, the foot read 1.14, a face spreading a hemisphere the floor above closes half of. The
reflection takes the probes the surface sees alone where they hold a twentieth of the weight or
more, and below that the light reaching the surface in their place, as at a wall's lowest pixels,
whose point off the wall lies in the floor's cells and sees none of them, which read 0.014 to
0.017 in linear light where the reference reads 0.00014 to 0.00027 with the old blend kept there.
The foot then reads 0.64, as it reads with no reflection from the probes at all. Each wall's and
column's foot, its lowest 20 pixels in each column of the picture where it stands on a floor, over
the rest of its surface, against the reference, reads at 15:00 1.24 where 1.34 in the atrium, 1.18
where 1.34 in the gallery, 1.35 where 1.85 by the lion, 1.41 where 1.66 in the nave, 1.33 where
1.46 in the door's vestibule and 1.13 where 1.26 looking up, the arcades and the balcony within
0.01, and the shade of the views 1.01 where 1.21 in the nave and 1.39 where 1.81 looking up, their
brightest fifth within 0.01. The Cornell box's feet read 1.12 before and after, its regions as
before within 0.01. What stays is the diffuse read's light at a wall's lowest pixels, where the
probes it sees are none either, 0.003 to 0.015 where the reference reads 0.0002 to 0.0004
(`gi.reference` at 1024 paths a pixel, `gi.compare`, its PFMs read by pixel,
`.github/assets/readings/2026-11-02-item-186-feet.webp`).

**The probes a surface does not see, read and mended on 2026-11-02.** Flown through at 8:00, a
column of Sponza's nave read a dark band at its foot under a lit part, the line between them
speckled pixel by pixel. From low by the nave's end with the fog off, against the path-traced
reference, the lit part read 11.8 times the reference and the band 2.6. Left out in turn, the
sun's light and the reflection leave the band and its line as they read, and the probes' diffuse
light takes both, whose blend of the eight probes around a pixel kept a probe the pixel does not
see at a twentieth of its weight, less its faces' share of the sky. What such a probe's faces
gather past the sky's share is the light beyond what hides it, a sunlit court's, or the floor's
underside lit by the ground the sky holds under the scene. Taking the probes the pixel sees alone
where they hold a twentieth of the weight, and the blend of them all below that, the lit part
reads 1.35 and the band 1.87, the line gone, and at Low, where every surface reads the world's
probes, the foot of a closed room's wall whose floor the probes under it see lit from below reads
55.6 of 255 where 139.3, the wall above it 67.3. The views at 8:00 move by 0.05 at most but the
lookup's shade, 1.59 to 1.38, and at noon by 0.03 at most, their brightest fifth within 0.01. The
reflection on the column's foot where its texture is glossy stays, 0.000346 in linear light where
the reference's is 0.000004, and the floor's reflects a ninth of the reference's, 0.000013 where
0.000119, which are the probes' reflection's own (`gi.reference` at 1024 paths a pixel with and
without the first face's specular share, `gi.compare`, its PFMs read by pixel, the global
illumination tests, `.github/assets/readings/2026-11-02-item-188-column.webp`).

**The field's side inside the building, read and mended on 2026-11-02.** From beside a column of
the nave at 8:00 looking at the lion's end, the camera held at its own exposure and the fog off,
the end wall read 34.6 times the path-traced reference, and as much with the sun's light left out,
so the light was indirect. The probe before the wall took its light from the east along the nave
in the cascades above, 0.030 where the reference reads 0.001, since the field lay around a point
half the way to what the view looks at, west of the camera, and its last cascade ended at x 17.25,
the main door and the building's east end past its side, where a ray that leaves the field takes
the sky, the morning sun's there. A far cascade of 100 units holds the whole building from anywhere
in it, and the wall reads 15.1, the view 1.90 where 3.65, the rest the merge of the coarse
cascades, whose probes stand 8 units apart in the court and the nave alike (Where the method
stops). Holding the last cascade fixed on the building's middle in its place reads the same to the
hundredth. From x -4 and -5.5 along the atrium at noon the niche at the lion's end reads dark, as
from -1 and -2.5, where it read white. The eight views at 8:00 and noon move by 0.03 at most, and
the far cascade costs 0.37 ms of global illumination and 0.23 ms of the scene pass at 800 by 450
in the nave under the powersave profile, its probes 12.27 MB where 8.99 (`gi.reference` at 1024
paths a pixel, `gi.compare`, `gi.probe` at 256 paths a way, `./e3d command profile`).

**A jump between views, read on 2026-11-02.** From the door view to the lion's at noon, metered,
the frame reads 43.1 levels of 255 from the frame settled after it at the first frame, 24.9 at the
fifth, 10.9 at the tenth and 2.6 at the twentieth. With the camera held at its own exposure it
reads 10.7, 1.8 and 0.2 at the first, third and fifth, so most of it is the metering following
from the door's dark vestibule at its pace, and the rest the screen's probes keeping their frames
of rays, which a view of another place starts over, no light of the door's passing their checks.
Taken all the way on the jump's frame, which the field and the probes had not settled into, the
exposure reads 29.7 at the fifth and 3.9 at the eightieth, rising from too little at its pace;
taken all the way across the six frames after, 34.9 and 4.9; followed eight times faster for half
a second, 17.8 at the fifth and 8.9 at the tenth; and the screen's probes taking nothing of the
frame before at the jump read 50.4 at the first, where 43.1, so none is kept (`./e3d shot` at each
frame after `sponza.view`, the mean difference from the frame settled 400 frames after).

**The probes' rough reflection, read on 2026-11-02.** From low by the nave's end at 8:00 with the
fog off, the frame's reflection, the frame less the frame drawn with the indirect light's specular
share at none, against the reference's, traced with the first face's specular share less traced
without it, reads 0.14 on the floor, whose light is two fifths reflection in the reference, and up
to 34 times on a column's faces turned back toward the camera, the probes' reflection along the
mirror way giving all of it and the traced reflection and the environment's none. Taken at each
material's map's average roughness, as the reference takes it, they read 0.15 and 33, so it is not
the maps', and the far cascade leaves them as they read. It stays to be read by its own cause
(`gi.reference` with and without the specular share, `gi.compare`, its PFMs read region by
region).

**The sky past the probes above, read and mended on 2026-11-03.** At 8:00 a probe above the floor
of Sponza's atrium took the light from above 51% under the path-traced reference and the light
from the east 75% under, warm where the reference's is the sky's blue, and the second and third
cascades' probes by the floor took their light from above 70 and 78% under, though the coarsest
cascade's probe above the roof takes the sky's within 2%. That cascade's probes stand eight units
apart, at z -4 and 4 under the galleries on either side of the atrium's opening, which is 5.6
units wide, and none in it, so the finer cascades' rays up the atrium that met nothing within their
intervals took the dark undersides of the galleries those probes see. A ray that met nothing whose
probes above see no sky along its way, their merged share of it under a twentieth of their weight,
is traced on from its interval's end to the field's edge, and where it meets nothing there it
brings the sky, the merge giving what lies past it as before where it meets any surface, a closed
room's wall or a canopy's leaves. The probe above the floor then reads its light from above as the
reference does, every way 3% under where 57%, the probes up the atrium within 12%, the shade's
blue at 8:00 0.81 to 0.91 of the reference's share where 0.59 to 0.67 and at noon within 3%, and
the floor's reflection 1.21 of the reference's where 0.14. Carried on outright, a ray that met
the canopy's leaves past its interval crossed them itself, and the floor under them read 0.119 of
the light the solid canopy holds back where 0.141; weighing the probes above by their reach toward
the ray's way past its interval, a twentieth for one that met a surface short of it, read the
floor's probe's light from above 68% under. Global illumination at High at 1920 by 1080 takes 3.87
ms in the atrium where 4.22 and 3.58 in the nave where 3.45 under the powersave profile, within
the GPU's noise. A court 5 units wide between galleries roofed 6 up, whose last cascade's probes
stand 16 apart, takes 0.297 of the open floor's light where 0.223, a long slot's view factor
0.38, and the floor under a solid canopy whose near edge is 5 units off takes the sky below its
edges, 0.0020 where 0.0000 at Low. The views' shade at 8:00 rises against the reference, the
atrium's 1.48 to 1.96, the lion's 0.90 to 1.97, the nave's 1.00 to 1.51 and the lookup's 1.38 to
1.98, and at noon by 0.04 to 0.17, and the atrium's reads 2.01 with the screen's probes left out,
so the world's probes, which match the reference where they stand, are read over at the surfaces,
the gradient (The gain past the first bounce, above), which the missing sky had hidden
(`gi.probe` at 256 paths a way, `gi.reference` at 1024 paths a pixel, `gi.compare`, `./e3d
command profile`, `.github/assets/readings/2026-11-03-item-189-views.webp`).

**The sun at the probes' far hits, read and mended on 2026-11-03.** At 8:00 at one bounce, against
references of one bounce, the views' shade read 1.62 to 3.52 times the reference's, while the 457
probes of the first cascade in the lookup matched it over all their faces at 1.07, the brightest
three quarters of their faces within 9%, the next quarter 1.50 and the darkest 34 times over a
reference near black. Traced on to the field's edge with nothing merged, the shade read 1.77 to
3.29, so the merge's parallax was not the cause. The field's first hits meet the meshes' along
nearly every way, 1.8% of them reaching past 4 units where the mesh's stop within and 2.5% the other
way, but the sun reached the hits 4 to 8 units out 19% more than the meshes' along the same ways and
those 8 to 16 out 27% more, in cells of a quarter and half a unit. A hit was taken a cell and a half
off its surface along its normal before the shadow map was read, since the field's surface lies
within half a cell of the mesh's, so a floor's hit in cells of half a unit stood 0.75 over it, and
under a sun 20 degrees up every shadow a low wall cast on it shortened by 2.1 units. A probe over
such a shadow read its face toward the floor 56% over a reference of one bounce. Taken a texel and a
half of the map's cascade off along the normal and a cell toward the sun, which reads the map at the
same place and only nearer the sun, the probe reads within 1%, the sun at the far hits 15 and 21%
over the meshes', the darkest quarter of the faces 27 times and the next 1.34, the shade at 8:00
2.53, 2.48, 1.58 and 3.24 in the atrium, the lion, the nave and the lookup where 2.66, 2.51, 1.62
and 3.52, at noon 1.13 to 1.33 where 1.24 to 1.50, and at 15:00 1.40 to 1.99 where 1.47 to 2.03.
Taken by the texel alone the shade fell further, but the hits a little behind their surface shadowed
themselves, and the door's vestibule at 15:00 read its brightest fifth at 0.63 of the reference
where 0.87. Traced through the device's rays at `High`, which meet the meshes themselves, the shade
at 8:00 reads 2.39, 1.86, 1.41 and 2.58 for under 0.1 ms more, a step that waits on a form of the
crossing of what lets light through traced the same way. The rest of the shade's excess lies in how
the surfaces read probes that match the reference where they stand (`gi.probe`, `gi.reference` at
1024 paths a pixel, `gi.compare`, `BounceReference.MeasureProbe` over the cascade's probes through
`./e3d eval`, `./e3d command profile`,
`.github/assets/readings/2026-11-03-item-142-lift-views.webp`).

**The screen's probes in every cascade, read and mended on 2026-11-03.** With the probes' far hits
moved toward the sun, the shade at 8:00 still read 2.53, 2.48, 1.58 and 3.24 in the atrium, the
lion, the nave and the lookup against references of one bounce, while the first cascade's probes
matched the reference where they stand and traced to the field's edge with nothing merged the views
read as over. The excess lay in a few surfaces black in the reference, the lion's niche at the
atrium's end holding 29% of the atrium's shade's light over the reference and a doorway's wall in
the lookup 34% of its. They had no screen probe, since the screen's probes stood in the world's
first two cascades alone, so the model pass lit them from the third and fourth cascades' probes, 4
to 8 units apart, which stand in the open before the recess and see the sunlit walls it does not.
The screen's probes now stand in every cascade, each taking the light from beyond its rays from the
finest cascade holding where a ray ends, and past the second their rays reach as far as the probes
of the cascade holding them are apart, since reaching 2 units the niche's rays read the probes 4
apart along their way from where those stand, past the floor the rays would meet, and its probe read
0.0409 where the reference reads none. A hit of a probe past the second cascade takes its indirect
light from the probes it sees through the field, since weighed by their reach, whose slack the
coarse probes outside passed, the far end of a closed corridor took 0.309 of the open one's light,
where now 0.052 and 0.183 before. The shade at 8:00 reads 1.89, 2.41, 1.40 and 2.49, the niche 8% of
the atrium's excess and the doorway's wall 14% of the lookup's, at noon 1.11 to 1.24 where 1.13 to
1.33, and at 15:00 1.23 to 1.66 where 1.40 to 1.99, the brightest fifth as it was. The bounce rooms
hold within 0.2% of their light. The Cornell box's back wall, which lies in the second cascade's
outer band, where the screen's probes faded to the world's, reads 3% over the reference of every
bounce where 12% under. Global illumination at `High` at 1920 by 1080 takes 4.24 and 4.25 ms in the
atrium where 3.58 and 3.65, and 3.85 and 3.83 in the nave where 3.41 and 3.45, under the powersave
profile (`gi.screenprobe`, `gi.reference` at 1024 paths a pixel, `gi.compare`, `./e3d command
profile`, `.github/assets/readings/2026-11-03-item-142-far-views.webp`).

**The far screen probes' cost, read and mended on 2026-11-03.** In the voxel game's cherry grove at
seed 1 at 1920 by 1080 at `High`, as the game sets it, with the screen's probes and a far cascade to
the land drawn, global illumination took 8.9 ms where the screen's probes standing in the first two
cascades alone took 7.15, 1.05 of the difference the far probes' hits marching to the probes they
see and 0.65 their longer reach, and without the screen's probes it takes 4.8. The grove's walls are
blocks, which the probes' reach holds, its slack a cell, so a far probe's hit marches only where the
surface is a wall thinner than a cell, the point a cell behind it in the open, and the grove takes
7.95 ms, the closed corridor's far end 0.062 of the open one's light where 0.052 marched at every
hit, and Sponza's views and their cost as they were. With the game's source as of 2026-10-25 the
grove took 2.3 ms at that day's commit and at this one alike, so the rest is the game's choosing,
its screen's probes and its far cascade (`./e3d command profile`, `gi.screen off`).

**`Low`'s third cascade, read and mended on 2026-11-03.** At `Low` Sponza's atrium at noon at 1920
by 1080 read 1.67 times a path-traced reference of every bounce over the whole view, a mean
difference of 0.86 of its light, where `Medium` and `High` read 1.10 and 0.29. `Low` traced two
cascades, 16 units across in the example's field, and past them a surface took the light from beyond
the probes, a sky over a ground, so the atrium's far half took the sky's light as though it stood
outdoors, the far blocks' sides 8 to 350 times the reference. With a third cascade of 8 by 8
directions it reads 1.18 and 0.37, for 1.89 ms of global illumination where 1.65, and with a fourth
1.13 and 0.32 for 2.18 ms, past the 2 ms `Low` keeps at that size. The bounce rooms' Cornell box and
room four take 0.05 to 0.26 ms more at their three sizes, the voxel game's grove about 0.5 at 1920
by 1080, and the slab's underside at `Low` reads 0.0156 where the reference reads 0.0170
(`gi.reference` at 256 paths a pixel, `gi.compare`, `./e3d command profile`).

**Each quality's budget, read and set on 2026-11-03.** On the development GPU with the frame rate
unlimited under the powersave profile, the cascades, the screen's probes and their gather take under
2 ms at `Low`, 3 at `Medium` and 4 at `High` at 1920 by 1080, and at 3840 by 2160 at most half again
as much, the screen's probes held near 1080p's count past it. Without the glow lights Sponza's
atrium at noon takes 1.56, 2.85 and 3.83 ms at 1920 by 1080 and 1.57, 2.94 and 4.04 at 3840 by 2160,
and the bounce rooms' Cornell box and room four 0.78 to 2.22 and at most 1.07 times that at 3840 by
2160. The glow lights' pass has a line of its own, 0.3 to 0.4 ms at 1920 by 1080 whatever their
count, Sponza's 23 lights 0.29 to 0.42 and the Cornell box's emitters 0.38. It worked out each texel
of the window's depth at half its size and took 1.07 to 1.37 ms at 3840 by 2160, global illumination
growing 1.54 to 1.76 times from one size to the other, and its texels are held at 540 rows past 1080
(`GpuScreenProbes.GlowTexelAt`), so with the glow lights the rooms grow 1.03 to 1.07 times and the
atrium 1.0 to 1.05, and a glow room's frame at 3840 by 2160, averaged two by two, differs from its
frame at 1920 by 1080 by 0.12 to 1.30% of its light where 0.08 to 1.18%. The voxel game's cherry
grove, as the game sets it with the screen's probes and a far cascade, takes 4.49, 6.79 and 8.05 ms
at 1920 by 1080 and 5.61, 8.01 and 9.33 at 3840 by 2160, the game's to weigh (`./e3d command
profile`, `gi.glow off`).

**The floor's color, read and mended on 2026-11-03.** At noon the pixels of Sponza's views lit by
the sun read 1.41, 0.96, 1.46 and 1.17 times a path-traced reference of one bounce in the atrium,
the lion, the nave and the lookup, and at 8:00 0.88 to 0.90, all of it the floor, which read 1.52
and 1.50 in the atrium's and the nave's sunlit fifth where every other surface lit by the sun read
0.91 to 1.11. The frame and the reference take the same sun. The reference takes a mesh's color as
its texture's average, as the field does, and the store took that average from about 4,096 pixels at
a fixed stride as they lie row after row, which in a texture 1,024 wide is the same four columns in
every row, and in the floor's tiles those lie on the grout, so the floor's color read 0.069 in
linear light where its texels' mean is 0.106. Read on a grid of 64 along the rows and the columns,
the floor reads 1.07 and 1.05 at noon against references drawn again, the sunlit fifth 1.05, 0.93,
1.04 and 1.03, and the reference's floor under the sun alone reads 0.160, 0.126 and 0.095 where the
sun's light on it times the floor's color is 0.138, 0.107 and 0.080, the rest its first face's
specular share. With the floor's color in the field too the shade reads 1.63, 2.09, 1.12 and 2.37 at
8:00, 1.02 to 1.12 at noon and 1.02 to 1.54 at 15:00 against the new references. Every reading of
Sponza in this file since item 148 took the floor at two thirds of its color in the reference and
the field, and is read with that (`gi.reference` at 1024 paths a pixel, `gi.compare`, the store's
averages through `./e3d eval`, `.github/assets/readings/2026-11-03-item-190-floor.webp`).

**The fog in dark rooms, read and mended on 2026-11-03.** With the fog `scenes_sponza` had set
switched on, it added 62% to the darkest quarter of the vestibule's pixels at 15:00, 151% to the
lookup's at 8:00, 106% to the atrium's at noon and 65% to the nave's at 15:00, and its light in the
vestibule came from its cells' read of the world's probes alone, the sun's adding nothing there. The
cells read the probes as a surface reads them, the point taken three tenths of the probes' spacing
up and down before the probes were judged to see it, 2.4 units where they stand 8 apart, past a low
roof or floor, so a sealed room in the third cascade had its fog scatter 0.436 of light where the
same room open to the sky scattered 0.428. Read for the air, from the probes around a cell that see
its own point by their reach, and nothing where none does, the sealed room's fog scatters 0.0012 and
the open room's 0.035, which with probes 2 apart seeing it from inside scatters 0.17 to 0.19 either
way, so a small room among probes 8 apart takes too little of its own light, the cost of the read.
Walls thinner than the field's cells there let the probes' own rays through, and the sealed room's
fog scattered 0.269 where the open room's 0.296 with walls 0.3 thick in cells of a unit, which is
the field's limit. The darkest quarters take 34%, 74%, 64% and 30%, the next 12%, 31%, 26% and 17%
where 17%, 56%, 30% and 87%, and the lit quarter as it was. `scenes_sponza` still sets no fog, since
the sun shows in it as an even haze rather than shafts, and takes its fog again when that is mended
too (`gi.compare`'s frames with the fog and without,
`.github/assets/readings/2026-11-03-item-187-fog.webp`).

**The sun in the fog, read on 2026-11-03.** The fog showed the sun as an even haze rather than
shafts, and read alone its sun adds 0.00001 to the lookup at 8:00 and 0.00002 to the vestibule at
15:00 at the 99th part of their pixels, specks at edges, while its light from the probes made the
haze, which the air's read of them above takes out of the dark rooms. The sun is scattered as it
should be. A white sun of 1 seen through fog of 0.02 a unit scattering alike every way, the eye
looking level into nothing, reads 0.0734 where a single scattering integrated over the volume's 128
units gives (1 − e^(−2.56)) / 4 pi, 0.0734 (`VolumetricFogTests`). At the density of the scene
`scenes_sponza` matches, 1/400 a unit at the ground thinning upward, its views cross little air the
sun lights, between walls 17 units high, so no shaft stands in them, and the matched scene's lookup
at 15:00 shows none either.

**The sky's share along the mirror way, read on 2026-11-01.** The environment's reflection is
scaled by the share of the sky the probes around a surface see along its mirror way, which an open
plain's probes, their faces seeing the whole sky up, half of it level and none down, read as half
toward the horizon, so a canyon's floor under a sky map, its reflection taken at that share inside
the field and whole past it, stepped by 8.2% at High where the field ended. Read against an open
plain's share along the same way, the floor holds within 6% from row to row, the closed rooms stay
dark, and `shaders_reflections` reads 2 levels in 255 brighter on the mean. The last cascade's rays
that crossed a canopy marked it a surface, so the merge counted no sky past it, and a floor under a
slab letting all the light through reflected 0.72 to 0.88 of the sky the solid slab held back. A
ray that kept half its light or more across what it crossed and met nothing is marked as the sky,
and that floor reflects over 0.9 of it at `Low` and `High`.

**`High`'s second cascade under a roof, read on 2026-11-01.** Under item 100's solid slab, the
floor's roughness 1, `High` read 0.0088 in linear light two and a half units under it and 0.046
five and a half under it where `Low` read 0.0051 and 0.033 and a path-traced reference 0.0059 and
0.032, and 0.0079 and 0.039 with its screen's probes left out, though both qualities had the same
two cascades of 512 probes and 256 rays each. `High`'s second cascade had 16 texels a side with a
ray through each texel's middle, where `Low`'s has 8 with a ray from each quarter's, and a probe of
the first under the slab took 0.31 along its level ways where the reference takes 0.17, the one ray
near the slab's edge seeing the sky past it where most of its texel meets the slab. Four rays a
texel of 16 a side read the floor at 0.0058 and 0.038 with the screen's probes left out, at 0.34 ms
more of global illumination in the bounce rooms at 1920 by 1080 at `High`, 0.9 in Sponza and 1.0
under the canopy over the eye, past the millisecond the change was given. 8 a side, as `Low`'s and
`Medium`'s, reads it at 0.0062 and 0.033, `Low`'s, at the cost it had, 2.36 to 2.45 ms in the
bounce rooms, 3.13 to 3.19 in Sponza and 3.12 to 3.18 under the canopy where 2.41 to 2.45, 3.14 to
3.23 and 3.16 to 3.28. The screen's probes add 0.0024 and 0.0118 to it, read next. A probe's own
light and all its rays brought were added up from the first of the four sums its rays leave in a
cascade of 8 texels a side, a band of sixteen texels of its sphere, which takes `Low`'s floor two
and a half units under the slab from 0.0051 to 0.0062.

**A roof in a field of four cascades, read on 2026-11-01.** The slab scene above holds two cascades,
whose last's short interval brings the sky from under the slab where its rays meet nothing, which is
most of `High`'s excess there. In a field of four, cell 0.15, the floor two and a half units under
the solid slab at a roughness of 1 read 0.0001 in linear light at `High` where a path-traced
reference takes 0.0069, and 0.0045 at `Low` (`gi.compare` at 640 by 384, the middle of the floor).
The last cascade's probes stand 9.6 apart, above the slab and under the ground, so the third's,
moved out of the slab to under it, see no probe above them and carry their rays to the field's edge,
where those out through the slab's open sides met nothing and brought nothing, as item 137 had a
carried ray do, since bringing the sky lit a closed room through the cascades not yet built in its
first frames. A carried ray that meets nothing brings the sky once every cascade is built with none
waiting (`SceneFieldPlan.Whole`), and the floor reads 0.0046 at `High` and 0.0045 at `Low`, five and
a half under as it was, the closed room dark in its first frames, the bounce rooms within 0.33 of
255 on the mean and Sponza's door view as it was. The slab's underside then read 0.048 at `High`
where the reference takes 0.0019, and `Low` read 0.063 before the change, both from the ambient
light's reflection, the underside's diffuse light 0.0022. The reflection was taken as far as the
probes' light on the face held the light the face takes in the open, the sky above it and below it a
ground of its own color, which a dark face turned down takes little of, so the floor's light under
the slab held it whole. Taken as far as the probes' light holds the ambient light itself, a floor's
reflection is as it was and the underside reads 0.0061 at `High` and 0.0081 at `Low`, its diffuse
light 0.0022 and 0.0029, the reference reflecting no indirect light. Under item 100's canopy, its
leaves letting 0.6 through, the leaves' undersides went from 16 to 38% over the reference to 7 to
22% under at `High` and from 28 to 52% over to within 10% at `Low`, and the trunks from within 2% to
12 and 13% under at `High` and from 7 and 20% over to within 6% at `Low`, the blue of each pixel
nearer and the floor as it was. Moving the coarse cascades' probes standing off a surface into a
space narrow along one axis past it, as the gap under the slab is, moved `Low` alone by 5% and is
not kept.

**The sky while the field builds again, read on 2026-11-01.** From Sponza's gallery view at 11:00,
`gi.compare` against a path-traced reference at the camera read the frame's linear light, in
thousandths, at 1.83, 1.12 and 1.17 and its blue less red at -0.65 for the 40 frames after a flight
stopped, then 1.93, 2.03 and 2.93 and +1.00 at rest, where the reference reads 2.16, 1.97 and 2.96
and +0.80, the shade turning blue within two seconds of the camera stopping and warm again with
each move. The probes' carried rays brought no sky while any build ran, a field with a build in
progress taken as not whole, though the passes read a cascade as it was last built until its build
ends. The field is whole once every cascade is built and no mesh arrives or waits to be built in
(`SceneFieldPlan.Whole`), so the carried rays bring the sky through a build the eye's move started,
and the gallery's frame reads +0.99 to +1.01 at 0, 1, 5 and 10 seconds after the flight stops,
each channel within 1.3% across them. Metered, its means move 4% from 1 to 10 seconds
as the exposure adapts at its speed of 1 toward the darker view, as the reference's camera does. The
atrium's view read the same before and after, the closed room stays dark in its first frames, and
the slab and the bounce rooms read as before.

**Cascades around the eye, read on 2026-11-01.** Each cascade lay around a point ahead of the eye,
0.35 of its width the way the camera looked, so a turn moved every cascade's middle to the other
side and built it again whole. In Sponza's atrium view a turn round, the right button held and the
mouse dragged 1,047 pixels over 30 frames, left 3.5 million triangles waiting and built for some 60
frames after at about 80,000 a frame, the view behind lit sky blue until its builds ended, the
cascades of the old view not holding it. The cascades lie around the eye with their corners on the
grid point of eight cells nearest it, so the eye stands 28 to 36 cells from each side, and a turn
builds nothing. A cascade so reaches half as far ahead. The far cascade keeps the cells it had,
sized at 0.85 of its width for its distance, and reaches about half that distance each way. Where a
camera looks on what it shows from afar, a program gives the point the field lies around
(`SetSceneFieldCenter`). `games/Wick` gives its player, the camera 9 meters over the floor and the
finest cascade, 16 across, otherwise holding the air, and its reference reads as before.
`scenes_sponza` and `scenes_bistro` hold the field three quarters of their finest cascade's width
ahead of the camera along its look (`SetSceneFieldAhead(0.75f)`), so the finer cascades hold what
each view looks at however the free camera turns. They gave the point half the way to what each
view first looked at, which stayed as the camera turned, so Sponza's atrium turned round had its
vestibule in the fourth cascade alone, taking the sky's light. Against a path-traced reference of
256 samples a pixel at 12:00, the mean of each pixel's difference over the reference's mean reads
within 3.0 points of the fixed point's at each of Sponza's eight views and within 0.2 at the
Bistro's six, and the atrium turned round reads 1.06 of the reference's light where the fixed
point gave 5.59. A cascade about the camera instead read up to 14.5 points further off, the
gallery's light 1.32 of the reference's. The slowest frame of a full turn a degree a frame went
from 18.5 and 16.7 ms to 25.0 and 26.3 ms over two turns, a turn building cascades as a walk
does. A free camera in a building wider than its third cascade has its far
rooms held by the fourth's probes, eight cells apart. `shaders_bounce_rooms` gives the middle of the
room each view looks into, as its tests do, which read within their bars, and the subsurface scene
the slabs' place, the camera five units off a cascade 9.6 across. The tests whose subject lay ahead
of the eye past where the cascades around it reach stand the eye nearer it, the canopy's floor read
three units off at 0.142, 0.175 and 0.232 of the sky the solid canopy holds back against the
reference's 0.17, 0.17 and 0.21, where it read 0.17, 0.18 and 0.32 from six units off.

**A cascade shifted as a clipmap, read on 2026-11-01.** A cascade the eye moved past its grid was
built again whole, every still mesh within its band splatted. One moved by less than half its
width keeps the cells it holds, its still distances, colors, faces, emission, second planes and
kept words moved on the GPU through a buffer of a cascade's cells, one axis at a time
(`GraphicsDevice.RecordSceneFieldShift`), and the passes read it at its new corner from that frame,
the field they read made the still one again and stamped again. The slab of cells the move brings
in is built alone, its triangles clipped to the slab's cells and a cell around them and its resolve
over the slab's cells alone, which keeps each cell's word itself (139's region builds), each mesh
costing the budget its triangles by the share of its bounds within the slab's band, an eighth of
them at least. The slab reads as nothing near from the shift until its build ends, which lies in
the cascade's outer band, and where the cascade is the last the field is not whole meanwhile, so a
carried ray brings no sky through it. A shifted cascade holds the field a build of the whole of it
at its new corner holds, to a hundredth of a unit at the default budget and at one of 64 triangles
over frames (`SceneFieldTests.Shifts`). In Sponza a walk of ten units along the atrium from its
end, a tenth of a unit a frame, splatted some 693,000 triangles over 16 of its 100 frames, where
building each cascade again whole splatted 2.57 million over 34, the frames alike to a tenth of a
level on the mean in the walk's middle and settled at its end.

**The field's build rate, read on 2026-11-01.** At the default budget of 32,768 triangles a frame,
a mesh at least, Sponza's first build of its four cascades, 3.75 million triangles, ended some 340
frames after the example opened at its 60 frames a second, 84,602 triangles in the frames that
splat its largest mesh, the frame then at 19.3 ms, 4.4 of them the field's on the CPU as each mesh's
triangles go to the GPU the first time and 0.9 on the GPU. Built again with the triangles there, a
frame of builds cost the field 0.7 ms on the CPU and 0.8 on the GPU. Where the frame waits for its
target frame rate, the budget is raised every 30 frames so the builds take half the wait, at what
the field's triangles cost of its time over the frames before, up to four times the budget given and
at most twice the budget before, and halved back where the frame waits none
(`SceneFieldPlan.Raise`), which `field.state` says. Sponza's first build then ends some 310 frames
in, its frames having little room, and a jump between its views, the lion's and the atrium's, builds
the field again in 5 to 15 frames where in 20 to 25, read with a raise of up to sixteen times, which
put the budget at 298,756 at most. A walk's shifts finish within their frames at the budget given,
and the walk splats as before.

**The far end of Sponza's atrium, read on 2026-11-01.** From the nave view at 13:00 the main door's
vestibule lies in the last cascade alone, whose probes stand eight units apart, and of the eight
around a wall by the door two stand inside, as dark as a path-traced reference has them, and the
rest under the floor and outside the door, where they see the sky, 0.10 to 0.37 in linear light. The
wall sees none of them and blended them by distance alone, reading 5.9 times the reference and blue,
and the dark doors there reflected the sky the same probes saw. A probe a surface does not see lends
it its light less the share the sky gave and none of its share of the sky, in the model pass's
gathers, and the wall reads 4.2 times the reference, a dark door in the atrium's view 7.0 times
where 72, the slab, the canopy and the bounce rooms as they were, the model pass taking 0.5 ms more
of its 15 at 1920 by 1080 in Sponza, within its noise of a few tenths. A closed corridor four units
wide whose far end the third cascade holds took 0.92 of the light of the same end open, and takes
0.22, the rest the light its probes see on its outer walls and the ground, which a surface that sees
none of them blends (`CascadeEdgeTests`).

**The screen's probes on thin two-sided walls, read on 2026-10-26.** In a room built as the voxel
game's wheat field, thin two-sided walls a block tall four to a block, half a unit apart, under the
game's sun at ten in the morning, the walls facing the eye and the sun read 44% over a path-traced
reference at High at 800 by 450 and those seen from their backs 18%, the second taking no screen
probe, since the model pass looked them up along the normal as given. Looked up along the normal
turned to the eye as the shading's is, the back of a two-sided face takes the screen's probes
standing on it, and the two kinds read 44% and 45% over close and 14% and 8% from further off. The
excess is the field's. It holds a two-sided face below zero within half a cell either side, so
between walls half a unit apart, two cells of a quarter, every cell reads a surface, and a screen
probe's rays, starting half a cell off their wall, are met within 0.11 of their start and take the
wall's own light, the probe under one pixel 255% over the reference along its ways
(`gi.screenprobe`). Three mends were read and none is kept. Leaving such a probe out for the world's
probes read the walls 15% over and drew the probes still traced among them as bright patches a tile
wide; having its rays read the world's probes along their ways read them within 1% of the reference
but let a closed room's thin walls take the light outside them; having its march pass a surface the
ray is leaving kept the rooms closed and read the walls 30% over. A narrower band for two-sided
faces, or a finer cascade where thin walls stand, is item 131's. The voxel game keeps its plants out
of the field, so its wheat does not show it. Held by its plane in the cells it is nearest (item
131), the walls read 2 and 5% under close and 8 and 10% under from further off, the probes'
marches alone reading the plane (`.github/assets/readings/2026-10-31-item-131-walls.md`).

**What the light looks like, read on 2026-10-18.** The examples that draw global illumination,
`shaders_cornell_box`, `shaders_bounce_rooms` in the room its capture shows, the lamp carried, and
in the thin walls' room and the emissive block's, `shaders_reflections`, and `games/Ore` where its
capture stands, by night and by day, were captured at the frames their captures take on the
development GPU and on lavapipe (Mesa 26.2.2), and each frame at `High` was measured against a
path-traced reference of 512 paths a pixel (`gi.reference`, `gi.compare`), whole and with each part
of global illumination left out in turn (the `gi.` settings). Lavapipe draws each fault below as the
GPU does, so each comes from the method and none from the device. Each picture is linear light drawn
through the reference's curve, clamped and encoded as sRGB, the frame first and the reference last,
from the frame's light that `gi.compare` writes beside its difference.

- **a. The ore's light on the ground beside it in Ore.** By night the ground before the ore block at
  the right lies in uneven patches with dark holes, where the reference's light falls off smoothly
  from the block's foot. Over that ground the frame's blocks of 16 pixels read 0.03 to 1.74 of the
  reference's light from the tenth percentile to the ninetieth, their mean 0.037 against 0.046, and
  by day the same patches lie on the stone as a pink stain. The world probes give the ground none of
  it, 0 with the screen probes left out, and the cliffs beside each ore lose the orange the
  reference puts on them. The first cascade's probe nearest the ground there stands at 22, 10, 30, a
  unit above it, and the block, a unit tall, sends its light to it level or from below, so the face
  a floor facing up reads holds 0.000 where the reference's probe holds 0.028 (`gi.probe`). The
  model pass reads the world probes only where no screen probe holds a pixel, so the screen probes
  alone light that ground, 16 rays from the middle of each tile of 8 pixels finding the block or
  missing it, and their 5 by 5 filter blends the tiles' steps into the patches. Mended by carrying
  such a mesh's parts as glow lights, each from the faces of its box it shows (above), the ground
  reads 0.0446 of the reference's 0.0455, its blocks of 16 pixels 0.95 to 0.99 of the reference's
  light, the cliffs beside the ore 0.111 of 0.112 where they read 0.093, and the whole frame 1%
  under where 3% (the pictures, the frame before, the frame now and the reference).
  ![The ground beside Ore's ore by night, the frame before the mend, the frame after it, and the reference](assets/cascades/ore-ground-cloud.webp)
- **b. Corners without their darkening.** In the Cornell box the back wall at the red wall's corner
  reads 0.76 of its light 50 pixels in, where the reference's reads 0.60, so the room looks flat at
  its edges. With the screen probes left out it reads 0.58, so the screen probes lift it, each
  tile's probe standing at its middle, up to 8 pixels off the corner, where more of the room lies
  open to it than to the corner. The world probes alone darken the corner as the reference does and
  draw faceted shapes along the ceiling's edge. Reading the light beyond the screen probes' rays
  where they end (c) leaves the corner at 0.77, its probe on the back wall reading the second
  cascade, whose probe nearest its rays' ends stands over the tall block and met a surface before
  its interval began in 182 of its 233 ways, and its rays meeting the red wall reading the light
  past the first bounce there twice the reference's. Four rays along each of the first cascade's
  texels (c) leave it at 0.77 too. Its probe's rays went 1.2 units, half as far as in the first
  cascade, as they had since a closed room near the field's side behind the eye took 0.0037 of the
  sky's light where 0.0007, and read the light beyond from the probe over the tall block, which
  holds that block's lamp-lit top and the ceiling under the lamp as met before its interval began;
  going 2.4, the corner's screen probe reads 5% over the reference across its hemisphere where 86%,
  and the corner 0.68 of the wall 50 pixels in where 0.77, the reference 0.60, while the closed room
  keeps 0.0004 of the sky's light at `High` and 0.0003 at `Low`, as it did (`gi.screenprobe`,
  `gi.compare`, CascadeEdgeTests, the pictures, the frame before, the frame now and the reference,
  at half the light). Global illumination costs 1.43 to 1.44 ms where 1.39 to 1.40 in the Cornell
  box at 800 by 450 on the development machine's GPU, and alike in the carried lamp's room and on
  lavapipe (`./e3d command profile`, the frames unlimited). What remains lies in the corner's own
  surfaces, its screen probe's rays meeting the red wall within 0.2 of the back wall reading 120 to
  139% over the reference across their ways, their light carrying 0.10 to 0.35 of green where the
  reference's holds 0.02, the field's color there blending the white wall into the red within its
  cells of 0.3, and the light past the first bounce there twice the reference's. The field paints
  each cell the color of its one nearest triangle, but a cell on the corner's diagonal lies as far
  from the red wall as from the white one and holds whichever painted it, and a hit's color blended
  the eight cells around it, those among them; nor does a cell's distance to the hit's plane tell
  those cells apart, since it is the same to either wall. Mended by keeping, beside each cell's
  color, the way its face looks, the eight bits the field's build already keeps in each cell's uint,
  a byte a cell, about 0.5 MB a cascade with the still meshes' copy, and blending a hit's color from
  the cells whose face looks within 60 degrees of the hit's normal alone, or from all eight where
  none does. The red wall's hits within a cell of the white wall send on 0.007 to 0.008 of green to
  0.43 to 0.45 of red of the lamp's light where 0.050 to 0.105 to 0.44 to 0.47, the wall's own color
  0.012 to 0.58, and read 12 to 31% over the reference across their ways where 24 to 139% over, the
  nearest of them 0.31 of luminance where 0.56 against the reference's 0.25, the corner's screen
  probe 5% under the reference across its hemisphere where 5% over, and the corner 0.66 of the wall
  50 pixels in where 0.68 (`gi.screenprobe`, `gi.compare`, the pictures, the frame before, the frame
  now and the reference, at half the light). The Cornell box's frame reads 1.003 where 1.004 and the
  small block's front 1.40, the carried lamp's room as it did, the bounce rooms test's views at 160
  by 90 within 0.001 of their light, and the world's probes near the box's walls 0 to 4 points of
  their faces' light from where they were, their hits beside the walls taking those walls' own
  colors (`gi.probe`); global illumination costs 1.47 to 1.49 ms where 1.45 to 1.48 at `High` and
  1.15 where 1.16 at `Low`, the reflections' scene pass alike (`./e3d command profile`, the frames
  unlimited). What remains at the corner's hits is the light past the first bounce, their red 1.36
  to 1.40 where the reference across their ways holds 1.07 to 1.11. Of it, the hits send on 0.45 of
  red of the light straight from the lamp and the panel, where the reference holds 0.33 of the
  lamp's and, by the frame's own less the reference's of no bounce, about 0.12 of the panel's, and
  0.91 to 0.95 of the light past the first bounce, where the reference's, less the panel's, is 0.63
  to 0.65, so that term carries the whole excess (`gi.screenprobe` at no bounce, one bounce and
  every bounce). A hit takes it from the world's probes around it, the second cascade's at -1.2,
  3.6, -1.2 nearest, whose face along the red wall's normal reads 6.16 of red where its reference
  reads 5.81, and the first cascade's nearest the corner, at -1.8, 4.2, -0.6, 6.00 where 5.56, each
  face gathered mostly from rays that met a surface before their interval began and none of it from
  the screen's rays (`gi.probe`). Read at the hit, they give it about 5.0 of red where the light
  reaching the hit in the reference is about 3.5, the light falling by two fifths from where the
  probes stand to the corner 1.3 to 1.9 units on, which a blend of probes 2.4 apart does not draw.
  With the screen's probes left out, the red wall reads 1.13 of the reference 30 pixels from the
  corner and 1.25 at 10, the model pass reading the same probes there (`gi.compare`), and the
  world's probes' own rays that meet the back wall under the ceiling in the corner read 1.5 to 2
  times the reference's light there, the same term at their hits.
  ![The Cornell box's back corner, the frame before a hit's color was taken from the cells facing its way, the frame after, and the reference, at half the light](assets/cascades/cornell-corner.webp)

  Scaling the light past the first bounce at a hit by the ratio of the hit's openness to the
  openness where the probes it reads stand was measured on 2026-10-19 and is not kept. Each openness
  was read from the field's distances along five cones about the hit's normal, one along it and four
  leaning 45 degrees toward the sides, each at four steps doubling out to the probes' spacing, the
  nearest surface at each step against the cone's width there, 0.7 of the step, read in the finest
  cascade with the width held within its four exact cells, and the cones weighed by their cosine to
  the normal. Read in the cascade whose exact cells cover the width instead, a thin wall reads half
  a cell thicker and an open wall's leaning cones close by a sixth. On the screen's probes' hits
  alone, the ratio held at one at most, the corner probe's red-wall hits read 0 to 38% over the
  reference along their ways where 26 to 54%, and 6 to 32% with the cones twice as long, and the
  small block's front 1.32 of the reference's light where 1.40. The corner over 50 pixels in reads
  0.645 where 0.660, the reference 0.601, because the corner is not over in the frame, the back
  wall's first 12 pixels from it reading 1.00 to 1.02 of the reference and the wall 50 pixels in
  0.93, so the figure is the wall further in reading under, and the factor lowers both. The open
  middle moves, the Cornell box's back wall to 0.969 of the reference where 0.977 and the carried
  lamp's room's floor to 0.972 where 0.988, the upper red wall falls to 0.898 where 0.903 and the
  wall's foot (d) to 0.197 where 0.200.

  Two faults show in the hits' figures. A hit whose cones a near wall closes reads that wall as
  shade, though that wall lights it, as one on the tall block's side facing the red wall reads 0.06
  open against 0.77 where its probes stand and loses nine tenths of its light where it read 64%
  under the reference already, since the field's distances say how near a surface is and not how
  much light it sends. And the probes' openness read at the mean of their places reads as low as
  0.07 where that mean falls beside the tall block, and read at each probe, weighed as its light is,
  it leaves the frame's figures alike. Held at 1.5 at most, the ratio raises the open middle by 1.2%
  and the far wall by 4%. On the world's probes' hits as well, it brings the probe of the second
  cascade near the corner, the first cascade's nearest the corner and the pocket's to 2, 10 and 9%
  over their references merged where 9, 16 and 16%, but lowers the Cornell box's back wall to 0.947,
  the carried lamp's floor to 0.904 and the wall's foot to 0.177, so the frame's open middle reads
  near the reference because the world's probes' excess offsets what the screen's probes' sixteen
  ways miss. The ratio costs 0.45 to 0.50 ms of global illumination's 1.15 to 1.50 at `High` and
  `Low` in the Cornell box on the development machine's GPU, two readings of five cones at every hit
  (`gi.screenprobe` with each hit's openness logged, `gi.compare` at 800 by 450, `gi.probe`,
  `./e3d command profile`, the frames unlimited).
- **c. The small block's front in the Cornell box.** Its face toward the open side reads 0.207 where
  the reference reads 0.125, 65% over, and unevenly, its blocks of 16 pixels 1.46 to 1.83 of the
  reference's, lighter at the lower left and darker at the upper right where the reference's face is
  even. With the screen probes left out it reads 0.120, 4% under, so they put the excess on it.
  Their rays toward the open side meet nothing within their reach and take the world's first cascade
  along their way, and with the merge left out the face reads 17% over and without the light past
  the first bounce 35% under. Those rays took the world's probes around the point they left the face
  from, which saw along each ray's way what the ray passed by, and read 97% over the reference
  across the ways they stand for; read around where they end, 3% over (`gi.screenprobe`, and
  `gi_screen.slang`'s `beyond`). Two faults of the screen's march came with it, a ray still behind
  the depth at its end counted as meeting nothing and one that went off the picture handed to the
  field past a floor it had crossed, each reading the dark under the floor once the light beyond was
  read where the ray ended. Global illumination costs 1.29 ms where 1.10 in the Cornell box at 800
  by 450 on the development machine's GPU, and 0.96 where 0.97 in the carried lamp's room
  (`./e3d command profile`, the frames unlimited). The face stays 1.65 times the reference's light,
  since a ray that read none of the floor's light under it now meets the floor in front of the
  block, where the light past the first bounce reads twice the reference's. The world's
  first-cascade probe in the pocket between the floor and the block, which lights the floor there,
  reads 85% over its reference in its upward face even of one bounce, where the probes beside it
  read 4% (`gi.probe 0.6 0.6 1.8 256 1`). Most of that comes along one way of its sixty-four, whose
  ray meets the emissive panel's underside 0.79 from the lamp and brings 13.8 where the reference,
  its paths spread over the way's texel, reads 5.6, a part of the face of 2.10 against 0.85, since a
  world probe traces each texel along its middle every frame and so takes a spot under a lamp for
  the whole texel (`gi.probe`'s list of ways). Mended by sending four rays along each of the first
  cascade's texels, one from the middle of each quarter of it, and taking their light together, the
  probe's upward face reads 18% over the reference where 93%, its faces 7 to 24% over where 13 to
  93%, and the block's front 1.39 times the reference's light where 1.65, its blocks of 16 pixels
  1.34 to 1.48 (`gi.probe`, `gi.compare`, the pictures, the frame before, the frame now and the
  reference). With the screen's probes left out the front reads 0.76 where 0.96, the first cascade's
  errors there no longer offsetting each other. Global illumination costs 1.36 to 1.46 ms where 1.27
  in the Cornell box at 800 by 450 on the development machine's GPU and 1.09 to 1.15 where 0.96 in
  the carried lamp's room, the scene pass alike, and on lavapipe the Cornell box's frame takes 152.5
  ms where 150.5, its pass 100 where 87, while Ore's frame by night stays 249 ms
  (`./e3d command profile`, the frames unlimited). In the bounce rooms test the sun through a window
  reads 0.329 of its light from its reference where 0.293 at `High`, the four rays catching more of
  the sun's patch on the floor, which lifts the room's light by 3 to 9%, the floor nearer the
  reference, 15% under where 18%, and the walls facing along z, already over, further over, 22%
  where 13%, and the grazing floor reads 0.098 where 0.101. The first cascade at sixteen by sixteen
  texels, a ray each, read the face 27% over and the front 1.40, at 1.38 ms where 1.29. Keeping
  instead, for each texel, what its ray brought straight from the lights at each of sixteen places
  in the texel, one a frame, and their mean, read 15% and 1.41 at no ray's cost, but a change at a
  place the texel had not yet been seen at since it last took a new light went unseen, the emissive
  box's first-cascade probe reading 0.063 of its walls' light where 1.0 the frame they began to glow
  and then 64% over as its share rose, so those are left out, the way to the rest of the bias once
  the second cascade's term (b) is mended. Where the screen's probes stand in the second cascade,
  its probes 2.4 apart, no reading around the end of a ray 1.2 units long holds what the ray sees,
  which their rays going 2.4 mends (b).
  ![The small block's front, the frame before four rays a texel, the frame after them, and the reference](assets/cascades/cornell-small-block-front.webp)
- **d. A dark patch at the moved wall's foot.** In the carried lamp's room the floor at the green
  wall's right foot falls by 9% over 50 pixels, from 0.144 to 0.131, where the reference's rises by
  13%, from 0.156 to 0.176. It stays with the screen probes, the merge, the frame before and the
  glow each left out, so the world probes' blend on the floor draws it.
- **e. Patches across the far wall in that room.** The wall right of the moved one lies in blocks of
  16 pixels from 0.84 to 1.14 of their mean ratio to the reference, and from 0.85 to 1.12 with the
  screen probes left out, so the world probes' blend across the wall draws them too. Its light was
  0.84 of the reference's over the wall's middle, and with the light beyond the screen probes' rays
  read where they end (c) it is 1.00, the room's frame 0.989 of the reference's light where 0.944
  (`gi.compare`). The patches stay, the wall's blocks from 0.85 to 1.12 of their mean where 0.94 to
  1.12 in the same box before, since the rays now carry the world probes' blend from where they end
  where they carried one set of probes' light across the whole wall. Two rays of the wall's screen
  probe that pass the thin green wall's end within two of the march's steps behind the depth there
  were taken for meeting the face of it the eye sees, dark, where the reference meets the lit floor
  and wall beyond, and the probe read 51% under the reference along its ways (`gi.screenprobe`).
  Taken as met only where the depth does not leap between the ends of the step the ray crossed it
  in, they go on past the wall and the probe reads 2% over, and the wall reads 1.06 of the reference
  where 0.99, its blocks from 0.77 to 1.19 of their mean where 0.82 to 1.13, since its sixteen ways'
  reading over the wall's light is no longer covered by those rays' reading under it (above); the
  room's frame reads 0.989 where 0.978 and the floor at the moved wall's foot 0.201 where 0.187, the
  reference 0.213. The Cornell box reads as it did, the small block's front 1.39 and the corner
  0.68, and the bounce rooms test's views at 160 by 90 move by 0.008 of their light at most, the
  thin walls' by 0.002 and the strip's by 0.002 nearer, at no cost in the illumination pass or the
  reflections' worth measuring, 0.01 ms (`gi.compare`, `./e3d command profile`; the pictures, the
  frame before, the frame now and the reference).
  ![The carried lamp's room, the frame before the screen's march judged an edge by the depth's leap, the frame after it, and the reference](assets/cascades/room-wall-foot-and-far-wall.webp)
- **f. The lamp outside through the thin walls' corner.** Where the two thin walls meet, a tick a
  few pixels long reads 3.25 times the wall beside it, where the reference reads 1.10, and with
  global illumination off the room is dark and the tick gone. With the screen probes left out a
  bright line runs the corner's length and along the walls' feet, 3.35 times the wall at the tick,
  so the world probes there take the lamp's light from outside through the walls, and the screen
  probes hide it but where a tile does not hold the corner's pixels. The tick lies where the right
  wall meets the front wall at the lamp's height, a pixel no screen probe on a surface like its own
  stands near, which read the world's probes as `bounced` does, and the point their reach judges it
  from lies in the front wall's cells, so a probe beyond that wall reads as seen. Mended by reading
  such a pixel's world probes through the field (`bouncedSeen` in `lights.slang`), the tick reads
  1.02 of the wall beside it, faded across a cascade's outer band as `bounced` fades, at a cost to
  the model pass of 0.07 ms in that room at 800 by 450, 0.31 where 0.24, from 185 pixels' groups,
  and 0.09 in the Cornell box, 0.27 where 0.18. Where the world's probes alone light the corner,
  past the screen's probes' reach, their band still reads 1.41 where the reference reads 0.96, read
  from those probes, whose own rays take none of the lamp's light (the reach's slack, below; the
  pictures, the frame before, the frame now, the frame now with the screen's probes left out, and
  the reference).
  ![The thin walls' corner, the frame before the mend, the frame after it, the frame after it without the screen probes, and the reference](assets/cascades/thin-walls-corner-leak.webp)

**A value that is not a number at the screen's probes, read on 2026-10-24.** The voxel game's
desert village of seed 1, seen at a field of view of 40 degrees with its 56 torches carried as
glow lights, drew 215,459 of its pixels black at `High`, 596,201 six hundred frames on and 320 with
the screen's probes' history left out. The cause is one. A surface's normal at a screen probe and
at a glow texel is the cross of its steps along the two axes of the window's depth, each step from
the texel's point to its neighbor's, and far from the world's origin, at a far texel, the
neighbor's point read back from the depth is the same point as the texel's, so a step is exactly
zero, the cross has no length and the normal made from it is a value that is not a number. It came
in three places, the glow pass's normal at each of its texels and the screen pass's normal at each
probe and its glow lights' normal, the last two taking the shorter of the steps on either side and
so the zero one. Every light worked out from such a normal is a value that is not a number, which
the glow pass's blend of the probes around a texel takes into its neighbors' light and its frame
before's carries into the next frame, so frame by frame it spreads into every texel around until
the land is black; in a copy of the game's build with the glow pass marked where its normal was
one, 171 of the black pixels were those texels, and with the three normals mended none is black.
Where the cross has no length or none a float holds, the normal faces the eye (`surfaceNormal` in
`gi.slang`), and the view draws no pixel black, after 240 frames, after 840 and at a field of view
of 70, where 303. An engine scene built to it, sand, houses and 56 torches under a low sun seen at
40 degrees, draws 26,258 pixels black at 640 by 360 drawn 10,000 units from the origin where 6,570
at it, the houses' shadows, and 6,917 with the normal facing the eye (`GlobalIlluminationTests`).
The window's blend of the probes, the frame before's light at each and the glow pass's frame
before take a light a float does not hold as none and write one as none (`lightHeld` in
`gi_screen_filter.slang`), so a fault anywhere that gives one darkens a probe for a frame where it
had spread to every probe around and every frame after. A probe a test feeds one for three frames
leaves 6,132 pixels black after it as before it, where without the guard 6,751.

**The screen's probes ray by ray, read on 2026-10-19.** `gi.screenprobe <x> <y>` reads the window's
screen probe under a pixel as the screen's pass wrote it for the frame, into a buffer written for
that probe alone, each of its sixteen rays where it was met, on the screen, in the field or past its
reach in the world's cascade, with its light and the light of what it met without the indirect
light, against the light a path-traced reference sends along the same way from where the rays start
and over the ways of the hemisphere the ray stands for, its cell. A probe's rays turn with its
normal alone, so it settles on its sixteen ways' light, and the reference along them and over their
cells tells a fault of the rays' reads from one of their ways. Inside a closed box of emissive walls
each ray reads within 13% of the reference and the probe 5% under it (`BounceReferenceTests`). In
the Cornell box 300 frames on, the probe on the small block's front reads 43% over the reference
along its ways, 52% over it across their cells and 64% across the hemisphere. Its eleven rays past
their reach read 97% over their cells, one toward the box's upper left 430%, and the four meeting
the floor in front of the block 72 to 100% over theirs, the light past the first bounce at the three
nearest it 0.80 to 0.86 of red where the reference's is about 0.31 to 0.49. One more meets the floor
0.17 under its top and reads none of its light, since the field's march picks up where the screen's
lost the ray, inside the slab. The probe on the back wall 0.13 from the red wall stands in the
field's second cascade, its cells 0.3 and its rays reaching 1.2, and reads 112% over its cells. Its
rays past their reach read 116% over theirs and those meeting the red wall 88%, the three within 0.3
of the back wall taking 0.10 of green where the reference's direct light holds 0.006, the field's
color there blending the white wall into the red. A ray past its reach took the world's probes
around the point it left the surface from, not where it ends, so a probe 1.2 or 2.4 off saw along
the ray's way what the ray itself passed by, which (c) mends. A probe's sixteen ways also read
what the hemisphere holds unevenly, the reference along them 22% over its whole on the block's
front, 26% under on the back wall, 21% under on the carried lamp's room's floor before the moved
wall and 46% over on its far wall, and the window's filter blends tiles of the same ways.

**The screen probes' sixteen ways, read on 2026-10-19.** A screen probe's ways are set by its normal
alone, so every probe on a floor sends the same sixteen and the window's filter blends like with
like. Over fourteen probes in the Cornell box and the carried lamp's room at 300 frames, the
reference along a probe's ways lies from 39% under to 149% over the reference across its hemisphere,
the Cornell box's floor furthest, and the probe's own light from 33% under to 46% over, its rays'
reads erring as often the other way, since the light from beyond a ray is a texel's and not its
way's (`gi.screenprobe`). Four mends were measured and none kept, by the small block's front, the
back corner against the wall 50 pixels in and the whole frame in the Cornell box, 1.39, 0.68 and
1.005 of the reference before, and by the far wall's patches, its level and the whole frame in the
carried lamp's room, 0.82 to 1.13, 0.99 and 0.978 before (`gi.compare` at 800 by 450). The ways
turned each frame among sixteen places in their texels, each tile a step of its own, read 1.21, 0.67
and 1.016, and 0.90 to 1.10, 0.89 and 0.968, but the 99th part of a still view's pixels changed by
1.7 to 4.4% of its mean light from one frame to the next and some by 10 to 31%, where with the ways
still they change by 0.04% at most. Turned for each tile and held, sixteen places laid so that every
four tiles by four hold each once, they read 1.20, 0.64 and 1.016, and 0.89 to 1.07, 0.90 and 0.968,
a still view as calm as before, but at the 160 by 90 of the bounce rooms test the views moved from
their references, the thin walls' by 0.020 to 0.029 of their light, the strip's by 0.011 to 0.039,
the grazing floor's by up to 0.023 and the window's by up to 0.021, five of the test's bounds passed
by 0.001 to 0.024, and the wick's reference frame differed in 3.2% of its pixels where 2% are
allowed; four places laid two by two read 1.22 and 0.67, and 0.91 to 1.09 and 0.90, and moved the
strip's view by 0.110 and the thin walls' by up to 0.039. Thirty-six ways where sixteen read 1.22,
0.66 and 1.012, and 0.93 to 1.05, 0.92 and 0.973, as calm, at a cost to global illumination of 2.43
ms where 1.43 in the Cornell box and 1.70 where 1.09 in the carried lamp's room on the development
machine's GPU (`./e3d command profile`, the frames unlimited). Under every mend the far wall's level
falls to 0.89 to 0.92 of the reference, the sixteen ways' reading over it having covered its rays'
reading under it, among them rays that pass behind the thin green wall near its end within the
depth's thickness, which the screen's march counts as meeting the face the eye sees, dark, where the
reference meets the lit floor and wall beyond, a fault of the march's thickness, mended since (e).
Measured again on the same day with the screen's hits behind thin walls (e) and the corner's color
(b) mended, against references of 2048 paths a pixel at 800 by 450 and the bounce rooms test's at
160 by 90, each view's distance to its reference taken as the test takes it, its pixels' differences
summed over the reference's light, over blocks of 4 pixels at 800 by 450, both candidates widen four
views at both sizes. The thin walls' widens by 0.022 to 0.032 at 160 by 90 and 0.024 to 0.025 at 800
by 450, the strip's by 0.009 to 0.070 and 0.011 to 0.017, the grazing floor's by 0.012 to 0.030 at
`High` and `Medium` and 0.012 to 0.019 at `High`, and the window's by up to 0.021 and 0.009 to
0.020. At 800 by 450 they narrow the Cornell box's by 0.006 to 0.014, the corridor's by 0.006 to
0.011 and the carried lamp's room's by 0.015 to 0.018. At `High` the far wall reads 0.93 and 0.94 of
the reference where 1.06, its blocks of 16 pixels 0.87 to 1.07 and 0.94 to 1.04 of their mean where
0.77 to 1.19, the wall's foot (d) 0.208 and 0.210 where 0.200 against 0.215, and the small block's
front 1.20 and 1.22 where 1.40, and at `Low` the wall's foot reads 0.179 with the ways turned for
each tile where 0.192. Where a view widens, walls that read over the reference with the fixed ways
read further over, the thin room's walls 8 to 9% over where 5%, the strip's side walls 22% where
13%, the grazing floor's walls 19 to 25% where 3 to 10% while its floor reads 3 to 4% over where
10%, and the window's ceiling 23 to 26% where 0%, so the sixteen ways' reading under on those walls
covers the excess of the world's probes' own hits (b), and neither candidate is kept while that
excess stands. The thirty-six ways cost 2.47 to 2.48 ms of global illumination where 1.45 at `High`
and 2.09 to 2.11 where 1.11 to 1.17 at `Low` in the Cornell box (`gi.compare`, BounceRoomsTests with
its bounds at zero, `./e3d command profile`, the frames unlimited).

**The screen probes' ways placed by tile, read on 2026-10-20.** With (j) and (h) mended, against the
same references, the ways turned for each tile and held, as above, and the thirty-six ways widen the
same three views at both sizes and agree within a point or two on their regions. At 160 by 90 at
`Low`, `Medium` and `High`, the ways placed by tile widen the thin walls' view by 0.013, 0.019 and
0.022, the window's by 0.020, 0.006 and 0.018 and the grazing floor's by 0.003, 0.011 and 0.028, and
narrow the strip's by 0.018, 0.005 and 0.026 and the carried lamp's room's by up to 0.014; at 800 by
450 at `High` and `Low` they widen the thin walls' by 0.025 and 0.023, the window's by 0.006 and
0.012 and the grazing floor's by 0.015 and 0.009, and narrow the Cornell box's by 0.016 and 0.014,
the strip's by 0.020 and 0.013, the carried lamp's room's by 0.029 and 0.024 and the corridor's by
0.011 and 0.007. Split over 28 screen probes in the window's room and 24 on the voxel game's birch
trunk at noon (`gi.screenprobe`), the light the rays bring reads 26 and 33% over the reference along
the same ways from the texels' middles and 28 and 35% from the places, and the reference along the
ways reads the hemisphere's 15 and 41% under from the middles and 2 and 5% under from the places, so
the probes read the hemisphere 12 and 16% over where 0 and 25% under. The sixteen fixed ways'
reading under had covered the rays' reading over, which is two terms of the method. In the window's
room the world's probes read the reference 10 to 28% over across their ways merged with the cascades
above where 9% under to 24% over by their own rays, a way past the first cascade's interval taking
the light a coarser cascade's probe sees along it from where it stands, the sunlit floor or the
window, 0.27 to 0.42 where the reference along it reads 0.015 to 0.26, the merge's parallax; in the
thin room they read 9 to 12% over by their own rays, no way taking the cascade above, the gain past
the first bounce, since they read the same with the lamp outside switched off (the reach's slack,
below). By the angle from the normal, the rays near the surface's plane read their
texels' reference within 1% in the window's room, so neither the screen's march nor the field reads
a grazing way over. On the trunk the patches go, its blocks of 16 pixels reading 1.02 to 1.31 of the
reference, mean 1.17, where 0.58 to 0.97, mean 0.76, and the thirty-six 1.13 to 1.76, mean 1.41. The
ways are kept placed by tile under the covered-fault principle, the two terms named, the grazing
floor's bound in the bounce rooms test taken to 0.09 and the thin wall's end's and the small block's
probes pinned anew (BounceRoomsTests). A still view changes by 0.04% at most in its 99th part from
one frame to the next, where 0.03%, and global illumination costs nothing more, the same sixteen
rays.

**The merge's parallax, read on 2026-10-20.** A probe whose ray met nothing within its interval
takes the light along that way of the eight probes of the cascade above around it, each of which
sees from where it stands what lies along the way, so a probe above standing elsewhere lent the
light of a surface the ray itself would not meet. Each probe above is read toward the point of the
ray nearest where its own ray along the way met a surface, by the reach the gather writes for each
of its eight by eight ways, and along the way itself where its ray met nothing (`gi_merge.slang`).
At the Cornell box's pocket the first cascade's probe's upward face takes from the cascade above
1.61 times the reference's light where 2.71 (BounceRoomsTests) and its face toward −x 1.29 where
2.63, at no cost worth measuring, global illumination within 0.03 ms of what it was at both
qualities in the Cornell box and within 0.04 in the window's room. The bounce rooms' views narrow at
both sizes, the window's by 0.013 to 0.019 at 160 by 90 and 0.015 to 0.025 at 800 by 450, the
grazing floor's by 0.008 to 0.015 and 0.008 to 0.013, the strip's by 0.005 to 0.009 and 0.007 to
0.016 and the carried lamp's room's by up to 0.005, but the thin walls', which widen by 0.004 to
0.005 and 0.003 to 0.005, their walls thinner than a cell reading a point further over at `Low`.
Marching instead from the ray's point twice the spacing out to each probe above's as far out, a
texel's own sight of each in place of the probe's, the bilinear fix, took the pocket's upward face
to 2.16 at 0.24 to 0.29 ms more at `High`. The small block's front (c) reads 1.20 and 1.10 of the
reference at `High` and `Low` where 1.18 and 1.13.

**The reach's slack beside thin walls, read on 2026-10-20.** Nine of the thin room's world probes,
beside its right wall, at the wall's foot and corners, in its middle and by its far wall, take none
of the light of the lamp outside that wall. One beside the wall reads 0.267 by its own rays where a
path-traced reference reads 0.242, and the same with that lamp switched off (`entity.set 4
Light.Intensity 0`), as the reference does, their 10% over being the gain past the first bounce
(`gi.probe`). The frame takes it on the wall's inner face, 1.153 of the reference where 1.072 with
the lamp off, the reference reading the wall alike either way, and in blocks of 20 pixels 50 to 62%
of the reference's light along the wall's foot, 20 to 30% along the ceiling, 15 to 22% at the front
wall's corner and 1 to 2% in its middle (`gi.compare` at 800 by 450). The screen's probes' hits
within 0.4 of the wall take it past the first bounce, the rays of a probe by the corner reading
0.338 where 0.206 with the lamp off against the reference's 0.183, their own light alike
(`gi.screenprobe`), since they read the world's probes through `bouncedAt`, which weighs each by its
reach with a slack, and over half the spacing a probe 0.55 beyond the wall, its rays reaching the
wall's far face, read as seeing them. Over an eighth of the spacing, a cell of the probes' cascade,
the wall reads 1.098, its foot 1.050 times its light with the lamp off where 1.279
(BounceRoomsTests), and the thin walls' view narrows by 0.012 to 0.017 at both sizes. Of the wall's
2.6 points left, the twentieth of a weight `bouncedAt` keeps for a probe it does not see carries
0.8. With the screen's probes left out, the corner by the front wall reads 3.53 times the wall
beside it where 1.01 with the lamp off, and 2.85 over an eighth, the twentieth cut to nothing taking
it to 2.81, so the model pass's read of the probes there lends it the lamp's light by a further way.
The corridor's widens by 0.011 to 0.017, its walls 78 to 79% under the reference where 67 to 70%,
since the sunlit probes beyond its walls 0.3 thick lent them light that covered part of their own
reading under, a term of its own. The Cornell box's back wall reads 1.043 where 1.033 and the
grazing floor's wall facing −x 1.122 where 1.094, the dark probes behind those walls having covered
part of the gain past the first bounce. It costs nothing, global illumination 1.94 ms at `High` in
the Cornell box where 1.94 to 1.99 on the development machine's GPU, and the reflections move by
0.01% of their light in `shaders_reflections` and 0.09% in `models_reflection_probe` (`./e3d command
profile`, the frames unlimited). Marching from the screen's probes' hits to the probes they see
(`bouncedSeenAt`) read the wall 1.085, widened the corridor's view by 0.028 to 0.040 and cost 0.25
to 0.42 ms more.

**The corridor's far light, read on 2026-10-20.** The corridor, sixteen units long, 2 wide in walls
0.3 thick and open at its −x end where the sun comes in, holds no world probe of the second cascade
or above. The second cascade's spots there, 2.4 apart, fall at z ±1.2 inside its walls, and each is
moved out through the face nearer it to z ±1.54, outside, where the sun lights it, and the third
cascade's stand outside too. The merge, which marches to the probes above, sees none of them through
the walls, so the first cascade's probes along the corridor take nothing past their interval and
read nothing at any bounce, where a path-traced reference reads 0.011 to 0.027, and a screen probe
on its wall 13 units in reads nothing where the reference reads 0.008 along its ways (`gi.probe`,
`gi.screenprobe`). Its walls read 78 to 79% under the reference, its ceiling 69% and its floor 66%
(`gi.compare` at 800 by 450). A screen probe's ray past its reach whose world probes hold nothing
along its way goes on through the field, as far as four times its reach and within the cascade it
starts in and the next coarser one, and takes the light of what it meets, and the walls read 67 to
69% under, the ceiling 55% and the floor 55%, the corridor's view narrowing by 0.017 to 0.023 at
both sizes and every other view holding to the third digit. It costs 0.21 to 0.25 ms in the
corridor, where its rays march, nothing in the strip's room or the emissive block's, 0.01 in the
Cornell box and 0.04 in the window's room at `High`, and in Ore 0.00 to 0.13 ms by day and by night
alike at `High` and `Low`, where marched on to the field's edge it cost 0.13 to 0.19 for walls 66 to
68% under and a ceiling 52% (`./e3d command profile`, the frames unlimited). Marched into the
coarser cascades, it passed walls 1 thick in cells of 2, and a closed room at the field's side
behind the eye took the sky's light, its pillar's face 0.029 of an open floor's light where it holds
under 0.002 (CascadeEdgeTests). A probe whose spot lies in a wall moved through its farther face
where no other probe covers that side brought the second cascade's probes at two of the four spots
along the corridor inside, which read nothing, their ways along it reaching the third cascade
outside, and widened the view by 0.002 to 0.006. A world probe's ray traced on where its probe sees
no probe above narrowed it by 0.004 to 0.005 at 0.02 to 0.06 ms in every room, and beside the
screen's march it lit the probes a little and so stopped the march. What stays under is the light
past the first bounce at probes that hold nothing.

**The light past the first bounce at the world probes' own hits, read on 2026-10-19.** Seventeen
faces of eleven world probes were read against the reference by bounce and by where their ways were
met, the faces the walls take their light from beside the walls the sampling term's candidates lit
further over and near the Cornell box's walls (`gi.probe`, each face by where its ways were met). A
probe's first bounce, the light its hits send on of what reaches them straight from the lights, is
its light with `gi.again off` against the reference of no bounce past the probe's hits, which
lights each hit as the lamps light it, and the light past the first bounce is the rest of each. The
Cornell box's panel, carried as glow lights, lights a hit as a light of the engine's own and in the
reference's second segment, so its light was read alone, the lamp switched off
(`entity.set 1 Light.Intensity 0`), and the lamp's taken as the whole less the panel's. In every
room the light past the first bounce reads over the reference. The lamp's light at the Cornell box's
two probes near the back corner reads 2 to 8% under at the first bounce on the faces the red wall,
the back wall and the ceiling take, but 17% under on the second cascade's downward face, and 20 to
39% over past it; the thin room's wall reads 0 to 2% over at first and 14 to 15% past it, the
window's ceiling 8 and 31% and 26 to 30%, and the grazing floor's walls, read in the second cascade,
whose probes stand 0.24 from them, 21% under and 21 to 23% over. So the excess grows with the bounce
count, a gain at each bounce through the probes' own hits, which the reference's light past the
first bounce, split into its second bounce and the rest, puts at 1.08 to 1.09 a bounce in the thin
room, 1.12 to 1.13 on the grazing floor's walls, 1.14 to 1.16 under the window's ceiling and 1.12 to
1.27 in the Cornell box, where the openness ratio on the world probes' hits (b) brought the three
probes from 9, 16 and 16% over to 2, 10 and 9%. The excess past the first bounce comes along the
ways that met a surface, within their interval or before it began, 74 to 100% of the faces' weight,
the second cascade's probe in the Cornell box 27 to 43% over through those met before their interval
and the first cascade's 24 to 40% through those within, while the ways that take the cascade above
read under in the Cornell box and 8 to 27% over on the grazing floor's walls. The panel's light at
those two probes reads from 18% under to 6% over at the first bounce and 5 to 12% over past it. Two
places carry an excess at the first bounce instead, and through the cascade above. The pocket's
probe reads 3 to 19% over at first and 16 to 22% past it, its ways that take the cascade above 78 to
202% over at first and 67 to 131% past it, and the strip's room's two probes 204 to 209% over at
first and 23 to 31% past it, their ways in the cascade above 483 to 2521% over at first where their
own hits read 14 to 57%. There the excess stands at the first bounce, in the probes' own gathering
through the merge (`gi.probe` with 256 paths a way at no bounce, one and every bounce,
`gi.again off`).

**The gain's cause and three mends of it, read on 2026-10-19.** A hit's read of the probes around it
was recomputed from their faces with `gi.again off`, the blend `bouncedSeenSum` takes without
its march, against the reference's irradiance from one bounce traced from the hit's own point and
from each probe's place, weighed as the read weighs them, the Cornell box drawn without its panel so
its lamp alone lights it. Of the three causes a gain could have, the constant that turns the faces
into a hit's light holds, a white floor under a sky of 1 reading 1.00 of the reference and the probe
over it 1 to 2% over on its faces. Nor is it the wall's own light read back, the probes' faces
reading the reference at their own places within 3% under and 7% over on the red wall and the white
ones alike, and the red wall's excess the smaller. It is the gradient, the probes standing where 11
to 64% more light arrives for the hit's normal than at the hit, 11% at the thin room's wall, whose
hits read the first cascade's probes 0.7 to 1.2 off, and 15 to 61% at the Cornell box's back wall
and 2 to 24% at its red wall, whose hits read the second cascade's, its planes 1.1 behind the back
wall and 1.3 before it, and 61 to 64% at the grazing floor's walls. 0.3 off the wall, where the same
probes are read, the excess falls, the thin wall's from 13% to none and the back wall's corner's
from 56 to 30%. Three mends were measured and none kept, by the rule that no view's distance to its
reference widens at 800 by 450 or at 160 by 90 (`gi.compare`, BounceRoomsTests with its bounds at
zero). Probes whose spot lies within six tenths of the spacing behind the surface nearest them, with
the eye across its plane, moved through it along its normal to stand before it, the blends weighing
each probe by a tent about where it stands, cross as meant, those behind the Cornell box's walls and
ceiling standing 0.2 to 0.3 before them, and a still view keeps calm, but the grazing floor's view
widens by 0.017 to 0.034 and three others by 0.003 to 0.008, the gain at the faces barely falls, the
Cornell box's from 1.14 to 1.27 a bounce to 1.09 to 1.19, and the corner's hits read worse, 60 and
70% over where 22 and 56%, since a concave corner's light rises steeply within 0.3 of its walls,
where the probes come to stand. Reading the probes with no lean (`Lean`) takes the gain to 1.03 to
1.08 a bounce in the thin room, under the window's ceiling and in the strip's room, 1.00 on the
grazing floor's walls and 1.05 to 1.17 in the Cornell box, the pocket's alone unchanged at 1.12 to
1.13, the window's view narrowing by 0.012 to 0.066, the strip's by 0.033 to 0.045 and the wall's
foot (d) reading 0.219 where 0.200 against 0.215, but the grazing floor's view widens at `Low` by
0.074 and 0.082. Its far wall lies in the outer band of `Low`'s last cascade, and `probesHold`,
which blends the probes toward the ambient light past that cascade, takes its point by the same
lean, so with none the wall took a closed room's absent ambient light, 46% under where none with the
screen's probes left out. With `probesHold` keeping a lean of half the spacing, the view still
widens at `Low` by 0.048 and 0.055 and at `Medium` by 0.032, its room reading 15% under where 9%,
its floor 17% where 10%, while at `High` it reads 2% under where 8% over. So at `Low` the gain
covered that room's own shortfall, and taking it out leaves the shortfall standing (`gi.probe` and
`gi.screenprobe` with 256 paths a way, `gi.compare`, BounceRoomsTests).

**The gain past the first bounce, read again on 2026-11-02.** At `High` at 800 by 450, each room's
light past the first bounce, the frame's with every bounce less the frame's with
`gi.again off`, over the reference's with every bounce less one, each with the first face's
specular share, reads 0.93 in the Cornell box, 1.14 in the thin room, 0.29 in the corridor, 1.14 in
the window's room, 0.68 in the strip's, 0.98 on the grazing floor, 0.97 in the carried lamp's and
0.04 around the emissive blocks, and the world's probes read alike through `gi.probe` with every
bounce against `bounces 0`, 1.15 in the thin room, 1.09 in the window's, 0.82 in the Cornell box and
1.00 on the grazing floor, their first bounce within 3% where no glow light lights them. The gain is
the gradient read before. A probe's hit reads the probes standing in front of its surface, the layer
behind its plane left out, and the reference's light arriving at the floor of a white room 4 units
across under a lamp, facing up, reads 0.784 at the floor, 0.846 at the first layer 0.6 above it and
0.990 at 1.8, and in a room 8 across 0.363, 0.407 and 0.608, so each bounce takes on 8 to 12%, the
rooms' light past the first bounce reading 1.08 to 1.10 and 1.14 to 1.18 alike in every band of how
far a probe's ray went. A hit's read, the light past the first bounce its ray brought times pi over
its color, against the reference's light arriving at the hit, reads 1.07 to 1.11 in the room 4
across and 1.15 to 1.23 in the room 8 across, and 0.81 to 0.92 on an open L of a floor and a wall
under the lamp, its corner no worse than the rest, so the gradient changes its sign with the room,
the probes off a surface holding more light than at it in a closed room and less where the surfaces
open out, and a room that reads its reference holds both. Taking the light back to the surface's
plane by its change to the next probe along the normal fed on itself on the grazing floor, past the
first bounce 0.98 to 1.53. Taken back only where it rises away from the surface, by a quarter at
most, the white rooms read 1.01 to 1.02 and 0.93 to 0.99, the thin room 1.06, the window's 1.07, but
the Cornell box 0.84, the grazing floor 0.89, the carried lamp's 0.89 and the strip's 0.63, the
rooms that read their references losing their excess and keeping their shortfall, and
BounceRoomsTests reads the grazing floor 0.068, 0.062 and 0.081 at `High`, `Medium` and `Low`
against its bounds of 0.06, 0.06 and 0.05, and 0.081 with its far cascade against 0.05. Taken both
ways within a quarter, the L reads 1.01 to 1.17 and the grazing floor 0.062 to 0.075. None is kept
(`gi.probe` with 256 paths a way, `gi.compare`, BounceRoomsTests, the reference traced from a point
of a scratch test's choosing). The glow panel of the Cornell box lights the probes' hits 0 to 18%
under the reference at its first bounce, and their light with every bounce 7 to 15% under with the
lamp off.

**`Low`'s first bounce in the grazing floor's room, read and mended on 2026-10-19.** The grazing
floor's room reads 9% under its reference at `Low` and 8% over at `High`, where the Cornell box, the
thin room and the carried lamp's room read alike at both, within a point. It lies within reach of
`Low`'s last cascade, whose rays from 2.4 to 9.6 met a surface in all 64 ways of each probe read
there, the floor and the ceiling three units apart meeting even the long ones, and with
`probesHold`, its blend toward the ambient light, held at 1, the room reads 8% under where 9%. With
`gi.again off`, against a reference of one bounce, the room reads 5% under at `Low` and 1%
over at `High`, the light past the first bounce giving the rest of the difference, near the
reference at `Low`'s world probes and 12 to 37% over at `High`'s (the gain, above). Read at one
bounce under four pixels of the room, the screen's probes read the light beyond their reach from 44%
under the reference to 9% over along their ways at `Low` where `High`'s read 23% under to 83% over,
while their hits in the field and on the screen read within 3% at both. The tile is not it, `High`
at 16 pixels and `Low` at 8 moving the frame at one bounce by a point at most, nor a third cascade,
which at 8 texels a side leaves `Low` as it reads. `Low`'s second cascade, of 8 texels a side with
one ray through each, is, since with 16 a side `Low` reads as `High` does, the light beyond reach
33% under to 80% over and the frame at one bounce 1% under. One ray through a texel a sixty-fourth
of the sphere wide takes a bright spot or misses it for the whole texel, which the first cascade's
four rays a texel mended (c). Mended by sending four rays a texel in any cascade of 8 a side, so
every probe sends 256 (`RaysAt`), the room reads as its reference at one bounce at `Low`. `High` is
unmoved to the last digit of every view at both sizes. At `Low` the grazing floor's view narrows by
0.018 at 160 by 90 and 0.037 at 800 by 450 and the Cornell box's by 0.003 to 0.004, the thin room's
and the carried lamp's moving by 0.002 at most, and the views it widens widen to `High`'s own
figures for their rooms, the window's to 0.356 at `Low` and 0.340 at `Medium` where `High`'s is
0.324 at 160 by 90 and to 0.303 where `High`'s is 0.311 at 800 by 450, its walls 21 and 16% over at
`Low` where 6 and 8%, `High`'s 22 and 19%, the strip's to 0.266 and 0.255 where `High`'s is 0.250,
and the grazing floor's at `Medium` to 0.105 where `High`'s is 0.099, so the one ray a texel covered
at `Low` the walls the gain lifts at `High`, and the bounce rooms test holds those views at the new
figures. Global illumination costs 1.18 to 1.20 ms where 1.13 to 1.14 at `Low` and 1.34 to 1.40
where 1.30 to 1.31 at `Medium` in the Cornell box on the development machine's GPU (`gi.screenprobe`
with 256 paths a way at no bounce past the hits, `gi.compare` at 800 by 450, BounceRoomsTests,
`./e3d command profile`, the frames unlimited).

**The reads at no lean measured again, on 2026-10-19.** With the second cascade of `Low` and
`Medium` sending four rays a texel, reading the probes with no lean, `probesHold` keeping a lean of
half the spacing as its own, narrows the window's view by 0.053 to 0.055 at every quality at 160 by
90 and by 0.066 at 800 by 450, and the strip's by 0.041 to 0.050, at `Low` and `Medium` as at
`High`, takes the wall's foot (d) to 0.214 at `Low` and 0.219 at `High` where 0.195 and 0.200,
against 0.215, and the gain at the faces to 1.00 to 1.17 a bounce where 1.08 to 1.27, the pocket's
unchanged. A still view keeps calm, its 99th part changing by 0.03% at most from frame to frame, and
when the field stamps the carried lamp's room's moved wall, about 380 frames after it moves, the
room steps to its settled light in one frame and keeps it, as it does without the change. But the
grazing floor's view widens at `Low` by 0.044 at 160 by 90 and 0.069 at 800 by 450, its room 12%
under where 4%, and the carried lamp's room's by 0.002 at 800 by 450, while the grazing floor's
narrows at `Medium` by 0.030 and at `High` by 0.044 to 0.045, its room 2% under where 8% over. At
the room's walls the probes stand alike at both qualities, the plane nearest the far wall 0.24 off
it and the next 2.4, the reference at their places 61 to 64% brighter than at the wall, and with no
lean a hit there reads the near probe. At `High` that probe holds the reference at its place within
1% and the hit reads 6 to 14% under; at `Low` it holds it 7 to 15% under, its face toward the room
35% under at the first bounce where `High`'s is 21%, since that face looks 11.8 across the room and
its near-level rays end at the last cascade's reach of 9.6 with nothing past them at `Low`, where
`High`'s third cascade lends that light, and the hit reads 23 to 27% under. So the reads keep their
lean, and the widening names the light beyond `Low`'s last cascade at a probe's own face
(`gi.compare`, BounceRoomsTests, `gi.probe` with 256 paths a way at no bounce, one and every
bounce).

**The last cascade's rays to the field's edge, on 2026-10-19.** The last cascade's interval ends at
the field's edge, the diagonal of its coarsest cascade, where it ended at four times its spacing, so
a ray across a room wider than that goes on until it meets a surface or leaves the field, and takes
the sky only where it leaves. In a closed room sixteen units long at `Low` the last cascade's probes
sent the rays of 16 of 1,536 texels into mid-air, which took the sky, and send none
(CascadeEdgeTests). In the grazing floor's room at `Low` the probe at the far wall reads its face
toward the room 22% under the reference at the first bounce where 35%, `High`'s 21%, and the three
probes there read the light past the first bounce 11 to 36% over where from 11% under to 30% over,
as `Medium`'s and `High`'s read it, 7 to 37% over. The room's frame reads 7% over where 4% under,
`High`'s 8%, and its view 0.104 of its light from its reference at 160 by 90 where 0.074, `High`'s
0.099 and `Medium`'s 0.105, and 0.086 at 800 by 450 where 0.053, `High`'s 0.088, so `Low` reads the
room as `Medium` and `High` do, the gain uncovered there as in the window's and the strip's rooms
(above), and the bounce rooms test holds the view at the new figure. Every other view at `Low`, and
every view at `Medium` and `High`, reads as it did to the last digit. Global illumination costs 1.24
to 1.26 ms where 1.16 to 1.17 in the Cornell box, 0.98 to 1.03 where 0.90 in the carried lamp's room
and 2.63 where 2.48 to 2.52 in Ore's landscape at `Low`, 1.36 where 1.33 to 1.34, 1.00 where 0.97
and 2.96 to 2.99 where 2.82 to 2.84 at `Medium`, and 1.47 to 1.48 where 1.44, 1.12 where 1.09 and
3.05 to 3.10 where 3.04 to 3.11 at `High`, the rays that leave a room going on to the field's edge
(`gi.probe`, `gi.compare`, BounceRoomsTests, `./e3d command profile`, the frames unlimited).

**The probes read with no lean, on 2026-10-19.** A hit and a pixel read the probes around them at
the surface itself, where they read them half a spacing off it along the normal (`Lean`), which kept
a surface in a plane of probes from reading the probes inside it before such probes were moved into
the room, and read the probes before a wall standing where 61 to 64% more light arrives than at the
wall, which every bounce took on (the gain, above). The blend toward the light past the probes
(`probesHold`) keeps its lean. With the last cascade's rays reaching the field's edge, the grazing
floor's view reads 0.075 at `Low` and `Medium` and 0.055 at `High` at 160 by 90 where 0.104, 0.105
and 0.099, and 0.046 and 0.043 at `Low` and `High` at 800 by 450 where 0.086 and 0.088; the window's
0.301, 0.287 and 0.270 where 0.356, 0.340 and 0.324, and at 800 by 450 0.236 and 0.245 where 0.303
and 0.311; the strip's 0.209 to 0.216 where 0.250 to 0.266, and 0.104 and 0.105 where 0.150 and
0.149; and the thin room's and the corridor's by up to 0.007 nearer. The gain at the faces is 1.00
to 1.17 a bounce where 1.08 to 1.27, the pocket's unchanged at 1.12 to 1.13, and the wall's foot (d)
reads 0.214 at `Low` and 0.219 at `High` where 0.195 and 0.200, against 0.215. The carried lamp's
room reads 0.002 to 0.003 nearer its reference at 160 by 90 and 0.002 further at 800 by 450 at both
qualities, 0.071 where 0.069 at `High`, its red wall's pixels 0.095 from the reference's in red
where 0.111 and its wall facing -z 0.039 where 0.067 coming nearer, and its floor 9% under where 7%
and its far wall further over, its level 1.075 of the reference's where 1.061, which is the sampling
term's, the sixteen ways' reading over the wall that the lower read had offset. The measure repeats
exactly, the head's frames at 800 by 450 read twice in one run alike to the last bit, so a
difference of 0.002 is the change's. A still view keeps calm, its 99th part changing by 0.04% at
most from frame to frame, and when the field stamps the carried lamp's room's moved wall the room
comes to its settled light over two frames, 18.8% and then 3.8% of its mean light at the 99th part,
where in one, 17.9% and then 0.3% (`gi.compare`, BounceRoomsTests, `gi.probe`).

**The strip's room, read on 2026-10-19.** The two world probes beside the strip read their faces 204
to 209% over the reference at the first bounce, nearly all of it one texel's own rays and none of it
the cascade above's. A probe's ray passes through the strip, 0.06 thick, which the field holds about
its middle, and meets the wall 0.02 behind it, which the strip lights from no distance, where a
path-traced reference's path stops at the strip and leaves its emission out, the strip reaching
surfaces as a light of its own (`GlowLights`). The Cornell box's pocket carries an excess at the
first bounce of another kind, the merge's parallax, the probe above that carries most of one way's
weight standing 1.28 off and meeting the ceiling 1.6 from the lamp, where the pocket's own way meets
it 2.7 from the lamp and a quarter as bright. A hit given none of a light whose box its ray passed
through within a cell before it, a slab test cast back along the ray (`glowLightPassed`), takes the
strip's probes to 5 and 9% over at the first bounce and leaves the strip's room 14% under its
reference, where it read level. The light the strip gives a hit reads 28% under at the floor, 30% at
the ceiling and 38 to 39% directly above and below the strip, against the strip's light in closed
form, Lambert's over its six faces. The march that tells how much of a glow light a hit sees
(`glowLightSeen`) runs from the hit to the box's middle against a cone as wide as the box's mean
half side, 0.35 for the strip, and from above or below the strip it runs along the wall the strip is
mounted on within a cell, the wall inside the cone taken for something between. A cone as wide as
the box across the way toward the surface each step passes, its support along the field's normal
there, 0.03 toward the strip's wall and 0.5 for a cube toward a face, takes the floor to the closed
form, the ceiling to 10% under and the side walls to 10 and 21%, a few hits in the ceiling's back
corners staying 35% under. Measured on `33fd0804` against references traced anew at 2048 paths a
pixel, it moves the strip's view alone, 0.221, 0.216 and 0.212 at `Low`, `Medium` and `High` at 160
by 90 where 0.216, 0.213 and 0.209, and 0.108 at `Low` and `High` at 800 by 450 where 0.104 and
0.105, the room 1% over where level. With both changes the room reads 12 to 13% under, its walls and
floor 16 to 17%, and the term both uncover is the method's (below), so both are taken under the
covered-fault principle, the cone first. Its slope is read by forward differences, three reads of
the field, which take the ceiling to 8% under and the side walls to 8 and 20% where central
differences' six took them to 10, 10 and 21%, the rays from the back wall's screen probe that meet
the ceiling right over the strip to 4% under where 35% (`BounceRoomsTests`), and the strip's view
within 0.001 of the six's. Global illumination costs 1.64 to 1.68 ms where 1.49 to 1.50 at `High`
and 1.51 to 1.52 where 1.28 at `Low` in the Cornell box, and 1.29 to 1.30 where 1.24 and 1.17 to
1.18 where 1.11 to 1.15 in the strip's room, as with six reads. On `fb1d1f95`, with the cone, the
slab test takes the two probes' faces toward the strip to 7 and 10% over at the first bounce where
211 and 206%, and past it to 17 and 23% under where 14 and 7% over, and the strip's view to 0.234,
0.245 and 0.244 at 160 by 90 where 0.222, 0.216 and 0.212, and to 0.130 and 0.136 at `Low` and
`High` at 800 by 450 where 0.109. Every other view reads as it did but the emissive blocks' room at
`High` at 800 by 450, 0.0213 where 0.0209 over blocks of 4 pixels, one block's lit side 0.4% darker
where a screen probe's rays cross a neighbor's box.

That term is the light the strip puts on the wall it is mounted on, which lies within a fifth of a
unit of the strip. The wall takes 7.8 of the strip's light half a hundredth above it, 0.8 a fifth
above and 0.11 half a unit above, and the floor's probes' four rays a texel, through the same
middles of its quarters at every probe of a row, meet the wall half a unit above the strip. Along
the floor probe's two texels toward it the strip's light in closed form averages 0.56 and 0.61,
0.33 of it within half a cell of the strip and 0.16 more within a fifth, where the four rays bring
0.08 and 0.11, so the floor's probes nearest the back hold their upward face 40 to 44% under and
the ceiling's their downward face 24 to 32%. With the strip half a unit off its wall the room reads
within 2% of its reference with or without either change, its side walls 7 to 8% under, and the
floor's probe 21% over where 40% under (`gi.screenprobe`, `gi.probe`, `gi.compare`,
BounceRoomsTests, `./e3d command profile`).

Four things seen are not the cascades'. The emissive blocks of the ninth room seem to stand in a
wide soft light, yet the floor below the small one reads within 4% of the reference's light from its
foot to 140 pixels down, 0.394 against 0.400 at the foot, and 7 to 11% under it beside the block's
edge; the frame's tonemap draws the block's light of 2.6 orange where the reference's curve clamps
it white, which leaves the floor beside it brighter than the block's color reads. No spokes show
around either block seen from above. The bands down the rooms' walls in the 8-bit pictures are the
steps of a smooth gradient, each column of 8 pixels of the thin walls' back wall lying 0.19% from
its neighbors' mean as the reference's does, and the far wall of the carried lamp's room 1.12%
against 1.08%. The dark ring along a sphere's terminator (REVIEW.md, Decision 27) belongs to
subsurface scattering, which `shaders_subsurface` draws without global illumination, and its capture
still shows a dark crescent inside the wax sphere's lit side. And `shaders_reflections`'s reference
draws its mirror floor and its metal spheres as rough, so it judges the wall alone, 10% under; the
noise of a wide penumbra shows in none of these frames apart from a's patches.
![The wax sphere of shaders_subsurface, its terminator](assets/cascades/subsurface-terminator.webp)

**A glow light's near field at a probe's hit, read on 2026-10-24.** A light thinner than a cell,
such as the strip of `shaders_bounce_rooms` or a torch on a wall, lights the wall it stands against
within a few hundredths of a block of its box, a patch one probe's ray meets and the next probe's
misses. A hit within a cell of a light's box takes the light as its mean over a square a cell wide
about the hit on its plane, at the middles of the square's four quarters (`glowLightsAt`). The
strip's view reads 0.207, 0.217 and 0.201 at `Low`, `Medium` and `High` at 160 by 90 where 0.207,
0.233 and 0.213, and 0.093 over blocks of 4 pixels at 800 by 450 at `Low` and `High` where 0.101
and 0.109, every other view within 0.001 at both sizes, the Cornell box 0.00006 further at `Low`
over blocks of 4 pixels, and global illumination's GPU time within 0.05 ms on the development
machine's GPU (`gi.compare` against references of 2048 paths a pixel, BounceRoomsTests with its
bounds at zero, `./e3d command profile` with the frames unlimited). Taken at a cell's distance from
the box instead, the hit moved straight away from it, the strip's view read 0.259, 0.263 and 0.279
at 160 by 90, the strip's light on its own wall lost, which the reference has.

**Where the method stops, read to 2026-10-24.** Six terms of the radiance cascades as the engine
draws them stood unmended, the last mended on 2026-10-30, each named by its cause in the readings
above. Every form read against one was out by the rule that no view's distance to its reference
widens at 800 by 450 or at 160 by 90 (`gi.compare` against references of 2048 paths a pixel,
BounceRoomsTests with its bounds at zero), or cost more than it gave, or left the term as it was.

- **The gain past the first bounce.** A hit reads the probes around it where 11 to 64% more light
  arrives for its normal than at the hit itself, the light rising away from the surface the hit lies
  on, so each bounce through the probes' own hits gains 1.08 in the thin room and up to 1.27 in the
  Cornell box, the world probes 8 to 16% over their references (`gi.probe`). Moving the probes
  behind a surface through it widened the grazing floor's view by 0.017 to 0.034, reading them with
  no lean widened it at `Low` by 0.074 and 0.082, its room's own shortfall uncovered, and scaling
  the light past the first bounce by the hit's openness against the probes' moved the open middle
  and cost 0.45 to 0.50 ms. Mended in the closed rooms on 2026-11-04 by each hit reading its
  probes' faces at its surface (Each hit's probes read at its surface, above).
- **The probes' spacing against near occlusion.** A hit beside a block reads probes standing 0.6
  above it, where the block hides little, so the floor before the Cornell box's small block takes
  3.4 to 3.6 times the reference's light past the first bounce and the block's front reads 1.20 of
  its reference at `High`. An occlusion at the screen's probes' hits, from short marches or the
  field's distances, brought the front to 1.02 to 1.15 but widened the corridor's, the strip's and
  the carried lamp's views, a near wall that lights a hit counting as shade, at 0.14 to 0.64 ms, and
  weighing the blend toward the probes a hit sees changed nothing at the front, the floor seeing the
  same probes, at 0.26 ms.
- **The coarse cascades' absence inside a space narrower than their spacing.** The corridor, 2 wide
  in walls 0.3 thick, holds no probe of the second cascade or above, their spots in its walls moved
  out through the faces nearer them, so its first cascade's probes hold nothing at any bounce and
  its walls read 67 to 69% under, the march of its screen probes' rays (the corridor's far light,
  above) mending the first bounce of the far light alone. Moving such a spot through its farther
  face brought probes inside whose rays meet the walls before their interval begins and widened the
  corridor's view by 0.002 to 0.006, and tracing the first cascade's rays on where they see no probe
  above lit its probes to 86% under where 100%, the view moving by 0.005 at most, at 0.01 to 0.06
  ms. Since 2026-10-31 a spot of the cascades above the first, in or beside a wall between a space
  narrower than the spacing along two axes and a wider one, goes into the narrow one through the
  wall's farther face (`placed` in `scenefield.slang`), and a probe of a cascade below the last that
  sees none of the cascade above's carries its rays on to the field's edge, which takes the
  corridor's walls to 54 and 53% under at `Low` and 60 and 62% at `High`, its view 5% nearer its
  reference at `Low` and 25% at `High`, every other room as it was (the readings below).
- **The faces' read of light that runs along a surface.** A surface reads the probes' faces along
  its normal alone, so light running along a corridor, which its probes hold in the faces toward its
  ends, reaches its walls and floor only where a surface faces it, the mid-corridor probe's face
  toward the open end 0.020 against the reference's 0.125 and its other faces 87 to 93% under. No
  form is read against it alone.
- **A further way to the thin walls' corner.** With the screen's probes left out, the thin room's
  corner by its front wall reads 2.85 times the wall beside it with the lamp outside and 1.01 to
  1.03 with it off, where with the reach's slack at half the spacing it read 3.53, and cutting the
  twentieth of a weight `bouncedAt` keeps for an unseen probe takes it to 2.81, so the model pass's
  read of the probes there lends it the lamp's light by a way not yet named. The screen's probes
  cover it, the corner reading within its test's bound with them.
- **A bright patch narrower than a probe's texel read by a few fixed rays.** Of a screen probe's
  sixteen rays, fixed for its tile, one crosses each of its texels, and where a texel holds a
  bright patch far narrower than it, one probe's ray meets the patch where the probes beside it miss
  it, so the probe reads far over its hemisphere's light and its neighbors under, and the window's
  filter spreads the difference over its 5 by 5 probes into round spots 20 to 40 pixels across that
  stand still from frame to frame. The screen's probes make the spots, and with them left out
  (`gi.screen off`) the surfaces read smooth. Three forms of it are read. A torch or a lantern
  carried as a glow light lights the wall it stands against within a few hundredths of a block of
  its box. In a plank room seven blocks across and four high with a lantern under its ceiling and two torches on its walls, field cell 0.25, at `High` and 960 by 540, a
  ceiling probe reads 0.643 over its hemisphere where a path-traced reference reads 0.079, its ray
  through a torch's patch bringing 1.42 where the reference along it brings 0.659, its neighbors
  read 43 to 46% under (`gi.screenprobe`), and the room shows 8 spots by the voxel game's measure,
  the luminance less a Gaussian blur of 20 pixels counting spots of 40 pixels or more at 4 levels
  or more over it. Three forms were read against it in that room and in the bounce rooms
  (`gi.compare` against references of 2048 paths a pixel, BounceRoomsTests with its bounds at
  zero). The tiles' places in their texels turned each frame, sixteen frames holding each place
  once, took the room's spots to 5 at the same distance from its reference, but over the mean of 16
  frames at 160 by 90 widened the thin walls' view by 0.006 to 0.016, the corridor's at `High` by
  0.004 and the strip's at `Low` by 0.003, and a still view's pixels changed from one frame to the
  next by 4.2 to 5.2% of its mean light at their 99th part in the Cornell box and by 2.6 to 3.3% in
  the carried lamp's room, where with the places held they change by 0.03% at most, as the sixteen
  ways' reading (above) found. A hit taking a glow light at a cell's distance from its box at
  nearest took the spots to 6 and 7 and widened the strip's view by 0.030 to 0.066 at 160 by 90 and
  by 0.068 to 0.071 at 800 by 450. A hit within a cell of a light's box taking the light's mean over
  a cell's square about it (a glow light's near field at a probe's hit, above) took them to 7, the
  round spots on the wall and the ceiling standing as before. Each held global illumination's GPU
  time within 0.1 ms. A point light a third of a block under a ceiling lights the ceiling over it
  as brightly. In `games/Blockout`'s hall, whose lamp is a point light 0.3 under the ceiling beside
  an emissive panel joined to it, three screen probes on the far wall 48 pixels apart read 0.40,
  0.40 and 0.46 at `High` where the path-traced reference over their hemispheres reads 0.57 to
  0.61, the texel of each toward the lamp reading 0.94 to 1.06 in the reference over its whole and
  0.07, 0.23 and 0.39 along its one way, by whether that way meets the bright ceiling about the lamp
  (`gi.screenprobe` at 1280 by 720). The sun on a floor under a window is the third, narrower than
  a texel of a probe on the room's far wall. The noise seen in the bounce rooms 3 to 6 is the
  term's still spots. At `High` at 800 by 450, by the voxel game's measure over the frame's middle,
  the sun's room holds 9 spots with the screen's probes and 6 without and the strip's room 16 and
  7, its walls smooth without them as the references are, and the corridor's and the red walls'
  views hold their scenes' own edges, 7 and 5, either way. Two frames 60 apart hold the same spots,
  and a still view's pixels change from one frame to the next by 0.03% at most (above). As the eye
  moves the spots shift, forming again where the moved probes' tiles meet the bright patches. In the
  voxel game's plank room with a hanging lantern and two torches on its walls at night, at `High`
  at 1280 by 720, the eye stepping half a block over 40 frames changes each frame by 0.27 to 0.30
  sRGB levels on the mean with the screen's probes and by 0.31 to 0.35 with them left unread, one
  frame with them by 0.73, and either way the light holds still the frame the eye stops
  (`voxel.flicker`). Before the step and after it, the ceiling's spots stand at other places on it
  while the lantern and the torches move by their parallax alone. Mended on 2026-10-30, each
  probe's rays moving on to the next of the sixteen places each frame and the probe keeping sixteen
  frames of its light where its surface was before the window's filter blends it, fewer where the
  kept light lies further from this frame's blend of its like neighbors than three times the
  blend's own error, so a roof of leaves made to let light through is followed within thirty
  frames. At `High` at 800 by 450 the bounce rooms' spots by the same measure went from 11, 6, 9,
  10, 4, 17, 24, 6 and 4 to 5, 4 to 5, 8, 5, 4, 4 to 5, 16 to 17, 5 and 4, and the plank room's at
  960 by 540 from 5 to 2, the lantern and its glow. A still view's pixels change from frame to frame
  by 0.07 to 2.6% of its mean light at their 99th part where by 0.17% at most, the strip's room the
  most, and the plank room by 0.021 sRGB levels on the mean where 0.002. As the eye steps or turns
  the probes add what they added before or less, the step 0.014 levels a frame over the probes left
  unread where 0.016, so the probes stay on the window's tiles, their kept light following the
  surface through the frame before's camera, with no grid of their own in the world. The rooms'
  views at 160 by 90 moved by 0.020 of their light at most, 8 of 18 nearer their references and 6
  further by 0.012 at most, the thin walls at `Medium` the most (`BounceRoomsTests`), and global
  illumination took the plank room at 1920 by 1080 2.70 to 2.75 ms where 2.61 to 2.69.

## 5. Render targets and post processing

The window and every render target are drawn at `Config.Samples` samples a pixel, 4 by default,
rounded down to what the device can multisample color and depth at. With more than one sample a
pass draws into a multisampled color image and depth image and resolves the color into the frame
image or the target's sampled image when it ends, and a target's depth too. A pipeline rasterizes
at the samples of the pass it is made for, and the shadow map's depth-only pass stays at one.

`BeginTextureMode(target)` redirects the calls that follow into an offscreen image, which a later
draw can sample. A target is a color image in the swapchain's format and a depth image in its
depth format at the window's samples (`GraphicsDevice.CreateRenderTarget`), so its pass is the
window's and the same pipelines draw into both. Draw list batches and model draws carry the
target they were recorded for, and `TargetsNode` draws each target used in the frame, before the
window's pass, clearing it first and leaving its color image ready to sample. The color image is
registered in `GpuTextures` under the target's texture id, so `DrawTexture` samples it like a
loaded texture.

A target loaded with formats draws into up to four color images at once, as a G-buffer is drawn
into, each with its multisampled image and resolve, in eight-bit RGBA, half floats or floats. The
pass describes them by value (`VulkanRenderPass.More`), so two targets of the same formats share
their pipelines, and a pipeline names each format and blends each alike, leaving an image past the
outputs its fragment stage writes (read from its SPIR-V) as it is, so the model pass's and the
immediate pass's own shaders draw into such a target and fill only its first. The images past the
first are textures of their own under ids of their own, retired with the target as its depth is.

A target's depth is kept to sample as well, under a texture id of its own (`RenderTexture2D.Depth`).
With one sample the depth image drawn into is stored and sampled. With more, the pass resolves the
multisampled depth into a single-sampled image by each pixel's first sample, the one depth resolve
every device has. The multisampled depth is stored even so, because NVIDIA's driver resolves
nothing from a depth that is not.

The window's scene is drawn through the HDR frame every frame the window shows one, a mesh, a
particle or a shape drawn inside `BeginMode3D` (`BloomRenderer`, `Rendering/PostProcess`). A frame
of 2D alone is drawn straight into the window, where it looks the same. Two nodes run between
`probes` and `main_pass`. `hdr_scene` draws the window's models and its draw list up to its last
batch with depth or through a 3D camera, the 3D shapes inside `BeginMode3D`, into a half-float
target the size of the window at the window's samples, cleared to the clear color. The frame holds
its light sRGB-encoded, as the eight-bit window does, and carried on past 1. The window's view of
the model pass writes it so (§4), and the 2D colors and the clear color go in as they are. The
scene's blending and multisampling are done on encoded light, then, as raylib's are and as the
window's were, a shape keeps its color, and a shader of the program's own returns its color encoded
wherever it draws. Such a shader drawn into the frame has the color it writes held to what an
eight-bit frame keeps of it before blending, its alpha between 0 and 1 and no channel below 0, light
past 1 kept (`ShaderProgram.HeldToEightBits`, a GLSL.std.450 FClamp put into its SPIR-V before each
store of the color), so a raylib shader whose gamma correction raises its alpha past 1 blends as
raylib's frame blends it. A render texture's own formats are left as the program wrote them.

Where a pass reads the scene's light, bloom, an exposure that follows the scene, the depth of field
or motion blur, the traced reflections of global illumination, or the window's particles,
`hdr_scene` then decodes it texel for texel into a half-float image of one sample (`decode.slang`),
writing the scene's resolved depth into that image's depth, and draws the window's particles over
it, so their emission adds up in linear light. Each of those passes reads this image. The scene is
decoded before any filter reads it, since a filter across an edge before decoding would dim what is
bright beside what is dark. `bloom` halves the decoded light five times, down to a thirty-second of
the window, with Jimenez's thirteen-tap filter, keeping on the first step only the light past the
threshold, eased in over a tenth of it. It then adds each level back onto the one above through a
tent, so the first level holds the light spread over every size (`bloom.slang`).

With `SetBloomScatter` the chain spreads the light as Unity's HDRP spreads its bloom. The first step
keeps the light past the threshold eased in over half of it, the threshold measured after the
exposure, divided here by the exposure set and the key and multiplied on the GPU by two to the
adapted luminance, which `exposure.slang` writes before the chain, so the bright pass reads the
texel the composite reads. The chain halves the window to the log2 of its longer side less 2
levels, as HDRP's does, eight at 1280 by 720, where the engine's bloom stops at five, the levels
past five being made for every window and read by the scattered chain alone. On the way up each
level is laid over the one above by its alpha, the scatter, so it takes that share of the level
above's place, and the composite mixes the first level into the exposed light as HDRP's uber pass
does, the light past the threshold giving way to it by the intensity, `lerp(c, c - past(c) + bloom,
intensity)`, which keeps the frame's light where the engine's bloom adds to it.

The scattered chain's first step holds the light under 256 times white after the exposure, the
white before it passed beside the threshold and multiplied by the adapted luminance as the
threshold is, and under 60,000, below half floats' last value. Held at 256 before the exposure, as
the engine's own bloom still holds it, a metered night lifting the scene some fifteen stops let the
moon bloom at some 1,900 times white and whiten the frame, and the sun at 9:00 did the same in
Sponza's court looking up. HDRP holds its bloom's light after the exposure too, at 65,472 by
default, which a scene its exposure keeps near 1 does not reach, so 256 is the stricter hold, kept
for the half floats and the moon. A sphere 64 times white after the exposure blooms alike at 1,024
before an exposure of a sixteenth and at 64 before none (`BloomTests`).

`main_pass` draws the composite first, over the whole window, the scene decoded or the decoded image
read as it is, with the first level added at the intensity over the number of levels, tonemapped and
encoded (`composite.slang`). The engine's curve gives way to a clamp in a frame where no light past
white comes about, with no light, sky, probe, global illumination, particle, bloom or exposure, so a
world drawn as raylib draws one keeps a color near white as it is (`BloomRenderer.Bends`). The
models node draws nothing more, and the interface node draws the batches after the split over it, so
a game's interface is never bloomed or tonemapped and keeps raylib's colors, and ImGui after it as
before. The targets are made the first frame the window shows a scene and again when the window's
size changes, and those they replace are destroyed four frames later, as are all of them the first
frame it shows none.

On the development GPU with the frame rate unlimited, `./e3d command profile` gives the GPU's time
for each node, the median of seven readings of a second each, before the window's scene took this
path whatever the effects and after.

| Frame | Before | After |
|---|---|---|
| `shaders_bloom` with bloom off, 800 by 450 | `models` 0.037 ms, `main_pass` 0.010 | `hdr_scene` 0.069, `main_pass` 0.013 |
| `shaders_bloom` with bloom on | `hdr_scene` 0.064, `bloom` 0.034, `main_pass` 0.019 | 0.071, 0.027, 0.016 |
| `models_loading`, no light | `models` 0.033, `main_pass` 0.049 | `hdr_scene` 0.102, `main_pass` 0.010 |
| `shaders_cornell_box`, global illumination on | `hdr_scene` 0.095 | 0.111 |
| `games/Wick`, 960 by 540, global illumination on | `hdr_scene` 0.234 | 0.258 |

A frame with every effect off pays some 0.02 to 0.035 ms for the target's clear and resolve and the
composite, and one that decodes its scene some 0.01 to 0.02 ms more. `textures_bunnymark` draws no
scene, and `build/raylib-bench/run.sh`'s ramp held 465,168 and 437,806 sprites at sixty frames a
second after against 478,849 before, its runs' spread, and `models_stress`, whose entities go
through the frame now, 646,168 and 584,628 against 615,398. The frame's target takes 44 bytes a
pixel of the GPU's memory at four samples, its multisampled half-float color and the color and the
depth resolved, 16 MB at 800 by 450 and 91 MB at 1920 by 1080, the bloom chain's levels some 3 bytes
a pixel more and the decoded image 12 where a pass reads it. It draws into the window's own
multisampled depth (`GraphicsDevice.CreateRenderTargetOnWindowDepth`), which the window's pass after
the composite clears and draws nothing into with depth, so a frame holds one multisampled depth and
not two, and a target made before the window's depth was made again, as a swapchain made again at
the same size makes it, is made again too (`WindowDepthGeneration`). With one sample the target has
a depth of its own, the window's being none to sample. `nvidia-smi` gave `shaders_bloom` with its
bloom off at 1920 by 1080 278 MiB with no such frame, 405 MiB with the frame's own multisampled
depth and 374 MiB with the window's lent, the 31 MiB the 16 bytes a pixel of that depth.

The composite carries the effects of `FrameEffects` too, `SetExposure`, `SetTonemap` (the engine's
curve, Narkowicz's fit of ACES, a cut at 1, or one of Bevy's eight), `SetColorGrading` (saturation
and a tint in linear light after the curve, contrast about the middle once encoded) and
`SetVignette`, with `SetLiftGammaGain` before the curve (HDRP's lift, gamma and gain on the
exposed light, the light times the gain plus the lift raised to one over the gamma, each worked out
from its trackball by `FrameEffects.LiftGammaGain` as HDRP's `PrepareLiftGammaGain` works it out),
all in the composite's push constants, eight vectors of four floats, the 128 bytes every device
gives. One of them carries the chosen curve's numbers, the engine's knee and its strength, the
numbered curve's four, or a table's share and size. With `SetFxaa` the composite draws into an
eight-bit target the window's size instead, and `main_pass` draws that through FXAA (`fxaa.slang`,
the console form of Lottes's, over the encoded colors) before the interface. `FrameEffectsTests`
reads each from a frame.

`SetTemporalAntialiasing` moves the window's camera by a part of a pixel each frame, eight places of
Halton's sequence in bases 2 and 3 in turn (`TemporalJitter`), after the projection where
`BeginMode3D` and the window's camera entity make it, never a render texture's or a stereo view's.
`CameraExtract` keeps the move in `WindowView.Jitter`. The window's depth for the occlusion, the
screen's probes and the reflections is drawn through the camera without it, and the sun's cascades
are fitted to that camera, so the light those passes work out holds still under the move, and the
model pass takes the move back out of a pixel's place where it reads them (`screenPlace`, from the
lighting block's `ambientOcclusion.zw`). Once the scene is decoded to linear light with its
particles, `TemporalRenderer` resolves it against two half-float histories the window's size
(`taa.slang`). A pixel's light is its 3 by 3 neighbors' weighed by a bell about a third of a pixel
wide around where its middle lay before the move, and the history is found through the frame
before's camera without its move, held to the box of those neighbors' colors in YCoCg, widened by a
quarter of its size where the pixel held still, and started again where the frame before saw
something a twentieth nearer, by the depth the resolve writes beside each history. Where the pixel
held still and the frame before saw the same surface all around it, each depth within a twentieth,
the box is a twentieth of the pixel's luma wide either side at least, so a room's light that steps
by a few hundredths as its probes are traced is blended over the frames, while an edge or what
moved away, whose depths around differ, is held to the box alone. The blend takes
one over the frames the pixel has held its history for, kept in the history's alpha, down to a
thirty-second where it holds still and an eighth or more where it moves, the more the faster. Both
are done on light brought under 1 as it will be shown, its luma times the exposure the composite
works out from the frame before's adapted one, so the edge of a bright light is the mean of what is
seen and not of the light. A second pass copies the result back into the decoded frame, which the
reflections keep and bloom, the exposure and the lens read, and motion blur reads the cameras
without their moves.

In `shaders_bounce_rooms` at High, forty frames of each still view shot one after another through
`./e3d shot`, the change of a pixel's luminance from one frame to the next over its mean reads at
its 99th part 1.26 to 1.29% in the Cornell box without it and 0 to 0.06% with it, 1.65 to 2.42 and 0
in the window's room, and 1.53 to 1.54 and 0.07 to 0.30 in the strip's room, whose ceiling's light
steps by some 4% as its probes are traced, five runs without and three with. In the corridor it
reads 3.15 to 3.30 without and 2.73 to 4.79 with, the lit side of the far door's frame, a few pixels
wide, taking each move of the camera into its light in some runs. In Sponza's arcades at 15:00,
against `gi.reference` at 4,096 paths a pixel through `gi.compare`, a pixel's difference from the
reference less its mean over the 5 by 5 around it averages 22.5% of the edge's step along the
reference's edges without it and 19.0% with it, and the picture keeps 62% of the fine detail one
drawn without it shows, as a box filter over the pixel does. A jump of the camera by 2 m in the nave
reads 10.5% brighter on the walls in its first frame against 4.8% without it and settles in five
frames against three, the history holding what was lit as seen from 2 m off until the blend lets it
go. It costs 0.24 ms at 1920 by 1080 on the development GPU under the powersave profile,
`gpu.hdr_scene` of `./e3d command profile` in the Cornell box reading 1.89 against 1.65.

`SetVolumetricFog` fills the air in front of the window's camera with fog (`VolumetricFogRenderer`),
a volume of half-float cells, one for each tile of sixteen pixels of the window by 64 slices of the
distance from the eye to the camera's far plane or 128 units where that is nearer, each slice a
share of the way that grows with its distance from a thousandth of it, so a slice is about as deep
as a tile is wide. The `fog` node, after the window's shadow pass and ahead of `hdr_scene`, lights
each cell's middle (`fog_scatter.slang`), by the sun through the shadow map drawn this frame, its
nine depths compared as the probes' hits compare them (`SunShadowMap` in `gi.slang`), turned toward
the eye by Henyey and Greenstein's phase, and by the light from all around, the world's probes'
irradiance up and down of the probes around it that see its middle, averaged, where light bounces
and the ambient lights where it does not, times
the fog's extinction there, its density thinning above its height by e every one over its falloff
units. It then sums each column of cells from the eye (`fog_integrate.slang`), each slice's light as
it fades through the slice, as Hillaire sums Frostbite's, so a thick slice gives no more light than
its fog scatters. The decode pass lays the sum over each pixel by its distance (`decode.slang`, the
fog's set its second), the cells read between their middles, a pixel nearer than the first slice's
far edge taking that slice in proportion and the sky the whole volume, so every pass after it,
bloom, the exposure, temporal antialiasing and the reflections, reads the scene in fog. Particles
are drawn over it unfogged. `scenes_sponza` set the fog of its matched scene's volume profile, a
mean free path of 400 units at the ground thinning by e every 7.24 up, the scale height HDRP gives a
maximum height of 50, and a phase of 0.5, until item 186 took it out, the fog lighting the air of
the dark rooms that the light reaching them leaves dark and showing the sun as an even haze rather
than shafts. In its lookup at 15:00 the fog takes 0.26 to 0.27 ms of
the development GPU at 1920 by 1080 under the powersave profile, `gpu.fog` of
`./e3d command profile`, and `gpu.hdr_scene`, whose decode reads it, holds within its noise.
`VolumetricFogTests` reads that a block 80 units off loses 38 levels of its gray to 0.02 of fog
where one 4 off loses 3, and that fog thinning above its height leaves the top of a wall clearer
than its foot.

Bevy's eight curves are worked out as `bevy_core_pipeline` 0.19.1's `tonemapping_shared.wgsl` works
them out, its matrices written as dot products, so a picture tonemapped here is the one Bevy draws.
AgX, Tony McMapface and Blender's filmic look the light up in Bevy's own tables, KTX2 cubes of 32,
48 and 64 texels a side in half-float RGBA or RGB9E5, which `build/bevy-luts.py` carries from Bevy's
crate with their Zstandard swapped for zlib, so `TonemapTables` reads them with .NET's `ZLibStream`.
The first frame a curve with a table is chosen uploads its table as a 3D texture
(`GraphicsDevice.CreateVolumeTexture`), sampled linearly and held at its edges as Bevy samples it,
at the composite's binding 3, where a texel stands in for the other curves, and the composite's sets
are kept by the image they read and the table. `TonemapTests` draws SHARED.md's ramp, 1024 by 8
pixels from a 4096th to 256 in eight colors, through each and holds it to a model of each curve and
table on the CPU and to BevyCSharp's picture of it, copied from BevyCSharp's commit 64ec311 under
`References/tonemapping`, within two levels of 255 for a curve and four for a table, every one
within one level of both on the development GPU.

`SetTonemapLookup` reads a table from a KTX2 file through the same reader and chooses
`Tonemap.Lookup`. `build/unity-lut.py` writes such a file from the strip of squares an HDRP table is
drawn as, read by ImageMagick as half floats and laid out red fastest, then green counted up the
strip, then blue across its squares. The composite looks the light up as HDRP's external
tonemapping does, encoded as ARRI's LogC for an exposure index of 1000, and the table's share takes
the light's place. A table loaded anew is uploaded the first frame it is drawn and the one it
replaces is retired. `TonemapTests` holds the ramp through the Sponza example's table, after a gamma
of w 0.225, to a model of HDRP's lookup within four levels, and the table's corners to the strip's.

`SetAutoExposure` makes the exposure follow the scene, in two passes of `exposure.slang` before the
bloom chain, which keep the log2 of luminance since an eye adapts by ratios and a mean of logs is not
pulled up by one lamp. The first measures the decoded light into a target of 64 by 64, each texel the
mean of sixteen taps over its part of the frame. The second, one texel, weights those toward the
middle of the picture, four times as much there as at the edges, holds the mean between the
luminances the exposure's bounds bring to a mid gray of 0.18, and moves the value of the frame before
toward it by one less e to the minus the speed times the seconds since, or all the way on the first
frame. Two such texels take turns, each frame writing one from the other, and the composite divides
0.18 by two to the value it reads and multiplies the exposure by that, so nothing is read back.
`SetAutoExposureSpeeds` moves the value at one speed where the measured luminance lies above it and
at another where it lies below. `SetAutoExposureHistogram(low, high)` has the second pass bin the
measured texels' log luminance by their weights into 64 bins of half a stop from -16 to 16 and take
the weighted mean of what lies between those shares of the weight, counted from the darkest, each
bin standing for its middle, as HDRP's histogram metering does.

**Sponza's grading against its references, read on 2026-11-01.** The HDRP project the last three
views were drawn in grades its frames by a global volume holding the AgX Powerful look from the
Tonemaps package of Unity Essentials, a gamma of w 0.225, and a bloom of intensity 0.25, threshold
0.333 and scatter 0.7. It exposes them by HDRP's default profile, the automatic mode,
center-weighted, between EV -1 and 14, three times as quick toward light as toward dark. A night
volume holding a histogram metering between EV 4 and 14 and a look of its own,
`AgX - Low Contrast - Night.exr`, takes a weight of the camera's distance from the origin over
100,000 in play, and any weight past 0 switches HDRP's modes and textures to the volume's. The night
look's white is 242 of 255 where the pictures hold 1,762 pixels at 250 or more, so the volume stood
at the weight of 0 the scene file holds when they were drawn, and the default profile's automatic
mode exposed them. `scenes_sponza` sets those values, the metering's stops log2 of 12.5 over 120
over 0.18, -0.79, as HDRP's calibration of 12.5 brings a mean to 12.5 over 120. At 15:00, each view
settled for 1,500 frames, its three views, the balcony, the door and looking up, read means of
126.8, 120.3 and 114.4 of 255 where the pictures read 85.8, 59.1 and 104.3, and where the frame read
104.8, 109.5 and 102.7 under Bevy's AgX before. Of that, the gamma brings 13.9, 16.4 and 14.9, the
bloom 9.4 at the balcony and 3.7 looking up and takes 3.2 off the door, and the look reads 2.3
brighter than Bevy's AgX at the balcony and 3.9 and 4.8 darker at the door and looking up. HDRP's
histogram between 40% and 90% in the automatic mode's place reads 113.2, 118.0 and 100.5. The look
brings the door's red over blue to 1.58 where the picture reads 1.60 and Bevy's AgX gave 1.26. The
balcony's and the view up's stay at 0.70 and 0.47 where the pictures read 1.13 and 1.15, the color
of the sun and the sky on the stone, which is the Atmosphere module's to give (item 170). With the
look and the gamma inverted along the gray axis, the pictures' light weighted toward the middle
reads 1.0 to 1.35 stops under the frame's at the balcony and looking up and 2.1 to 2.4 under it at
the door, weighted alike, by a cone or by the bell the frame meters with. A meter settled on HDRP's
target puts the two alike, so the pictures were exposed that far under what their own meter gives
once settled, which no setting of the frame's accounts for.

Through the scene's air (item 170), its planet, molecules, aerosols' albedo and ozone held as HDRP's
Earth sets them, its aerosols spread over 12 km and a white ground as its profile holds, read by the
Atmosphere module in its twelve bands, and with the example's sun set outside the air to 120,000 lux
times the sine of its height at 5,633 K as the scene's own script sets it, the sun reaches the
ground at 4,214, 4,974 and 4,993 K at the scene's heights for 8:00, 12:00 and 15:05, 16.55, 51.40
and 53.97 degrees, where the module's three colors gave 4,062, 4,903 and 4,924 and HDRP's own
transmittance gives 4,055, 4,903 and 4,924. Its lux there, 21,909, 79,440 and 82,660 where 22,580,
80,190 and 83,410, lies 10 to 12% over HDRP's on an assumption no reading of the scene itself has
settled, that Unity's color of a temperature has its brightest channel at 1 where the engine's has a
luminance of 1, and the sky lights a level floor with 2,135, 11,186 and 11,854 lux where 2,060,
10,770 and 11,410 (the Atmosphere module's `Sun` and `SkyLight` through that air). The example's sun
path leans 6 degrees and stands 44.7 degrees high at 15:00 where the scene's stands 54, which waits
for the module's clock. Held at one exposure on both, EV100 9.5 at the balcony and the door and 8
looking up, the whole frame read alike, the module's twelve bands move the frames little from its
three colors, the balcony's, the door's and the view up's red over blue 1.12, 1.72 and 1.04 where
1.11, 1.76 and 1.04 and their means 71.8, 45.3 and 77.1 where 71.6, 45.4 and 76.6, and the pictures
read the same way give 1.13, 1.32 and 1.16 at means of 68.2, 50.0 and 75.8
(2026-11-19-sponza-sky-move-pair.webp). The figures read before, 1.24, 2.84 and 1.31 through the air
and 0.67, 1.81 and 0.62 before it against the pictures' 1.13, 1.60 and 1.15, were read another way
and are not set beside these. The shade's blue is gone, and the door's vestibule, lit by the light
off the walls alone, warms past the picture's with each bounce off the warm stone.

`SetDepthOfField` and `SetMotionBlur` are passes of their own after the bloom chain, into half-float
targets the window's size that the composite then reads in place of the scene, both reading the
decoded light and the HDR target's resolved depth unfiltered and working back to the world through the inverse of the window's
camera (`WindowView`, which `CameraExtract` sets from `MeshEntityDraws.WindowCamera`). The depth of
field (`dof.slang`) gives each pixel a blur from its distance to the eye against the focus, and
gathers 32 taps on a golden-angle spiral out to the widest blur, a tap counting once its own blur
reaches past it and a tap behind the pixel counting no wider than the pixel's own, so a blurred
thing in front spreads over what is sharp behind it and not the other way. It reads color unfiltered
too, and a pixel's distance is the nearest of the 3 by 3 texels round it, since multisampling leaves
a thing's edge pixels its color and the depth of what is behind, which spread as faint copies of the
edge otherwise. Motion blur (`motion_blur.slang`) puts each pixel's point through the camera of the
frame before (the inverse view-projection times last frame's, one matrix in the push constants), and
averages twelve taps along the way it moved, scaled by the amount and held to a tenth of the
picture, taking the fastest of eight movements around it so a near thing's edge smears over the
background beside it. With `objects`, the mesh entities whose world matrix differs from the frame
before's, which `MeshEntityDraws` finds in ranges of 4096 on threads of their own, are drawn by
`velocity.slang` into a half-float image of the HDR frame's size, each mesh's as one run of
instances of its world now and then, a fragment dropped behind the scene's depth, and the blur reads
that movement in place of the camera's where it is written. A model drawn with `DrawModel` and a
skinned mesh's limbs blur by the camera alone, and a frame after others drawn without the HDR frame
blurs nothing. In `models_stress`, where every entity turns each frame, the frame held about 425,000
entities at sixty frames a second with it on and about 700,000 with the camera's alone.

`SetAmbientOcclusion` turns on the `ambient_occlusion` node, after `window_depth` and before every
pass that lights the window's meshes (`AmbientOcclusionRenderer`). `window_depth` draws the depth of
the window's batches that cast a shadow into a depth target half the window's size, wherever the
occlusion, the sun's contact shadows or the screen's probes read it, through the shadow pass's
pipelines, whose depth-only pass is the same at any size, pushing each batch's own camera; the
batches are gathered and their instances written in `model_batches` before it, once a frame for
every pass that draws them, so the profile gives the gather, the depth and the occlusion each apart.
On the voxel game's hills at eight columns in a Release build the gather took 1.3 to 1.5 ms of the
CPU, the depth 1.16 ms of the GPU, and the occlusion with the sun's contact shadows 0.08 ms of it,
by `./e3d command profile`. `ao.slang` then puts each texel back in the world through the inverse
view-projection, takes its normal from the nearer neighbor along each axis, and integrates the light
from all around that reaches it, weighed by the cosine, over the horizons along two slices through
the eye's way, as Jimenez, Wu, Pesce and Jarabo's ground-truth ambient occlusion has it, each slice
stepped four times a side out to the radius held to three tenths of the picture, the steps closer
together nearer the texel, and a surface fading out of a horizon from 0.385 of the radius to the
radius, as XeGTAO has it. The slices turn by interleaved gradient noise and the frame's number, and
a pass into one of two half-float histories keeps 0.9 of what each texel's point held the frame
before, found through the frame before's view-projection where the depth along the view there is
within 5% of the point's. Two passes then blur it across and down, nine taps each, weighed by how
near each tap's distance from the eye is to the pixel's. Where light does not bounce the field's
occlusion is read too, and where it does it is left out, since the cascades hold what it closes off,
and in Sponza's door view it took each surface's light 11 to 41% under what the horizons alone leave
and the pattern of nine surfaces of ten further from the reference's (`build/region-pattern.py`).
The lights' set binds the result at binding 9 for the window's view, and the window's lighting
buffer says to read it, so `lit` multiplies its material occlusion, which scales the ambient,
environment and probe light and the light global illumination gathers alone, by the occlusion at
half the fragment's position. In Manor's rooms Alchemy's term, which the horizons replaced, took
0.08 ms of the GPU and 0.16 ms of the CPU. The window's occlusion may be worked out by the circular
occluders instead (`SetAmbientOcclusionMethod`, `CircularOccluders`), Isheden's CORTAO taken at its
commit 420b168 under `Shaders/cortao`, three compute stages recorded ahead of the first pass: a
prepass packing each texel's distance along the view and its normal in view space into an image of
eight levels, one texel of four kept at each level after the first, a main pass reading 8 or 16
points of those levels around each texel as circles facing their normals and tracing sixteen rays
over its hemisphere against them through CORTAO's occluder table, and CORTAO's own filter. The
normal each stage reads is taken from the depth, as the horizons take theirs, since the engine
draws no buffer of normals, and the first pass reads the result in place of the horizons, which the
history and the blurs then take as they take the horizons'. The bent normal is written beside the
occlusion and read by nothing yet. A render target that draws meshes through a camera of its
own has the same worked out at half its size in the `targets` node before its pass
(`AmbientOcclusionRenderer.DrawTarget`), the sun's contact shadows with it, bound at binding 9 for
its view, whose buffer says to read it as the window's does, and let go the frame after one the
target is not drawn in. The two views of `games/Sumo` at 640 by 720 take 0.775 ms of the GPU in
`targets` with it on where they take 0.678, the medians of three runs of seven readings of `./e3d
command profile` with the frame rate unlimited, and 1.15 where they take 1.05 with global
illumination at `Low`, whose screen probes stand on the same depth. A probe's faces are drawn
without it.

Against the path-traced reference with the first face's specular share, `shaders_cornell_box` at
`High` with `SetAmbientOcclusion(1, 0.5)` reads its red wall's light within six pixels of its edges
at 0.930 of its light 24 pixels in or more, as the reference does, where 0.967 without it, its green
wall's at 0.819 where 0.843 and the reference's 0.816, and its back wall's at 1.079 where 1.117 and
the reference's 1.084, its floor's at 0.866 as before and as the reference's, each wall's light 1 to
5% lower, and with a radius of 1 the red wall's reads 0.892, past the reference's. In
`scenes_sponza`'s door view at 15:00, whose surfaces read 21 to 69% under the reference without it,
the spread of the frame's light over the reference's, each smoothed within its surface and its level
divided out, narrows on nine of its ten largest surfaces by 0.4 to 11%, block 1's underside from
0.498 to 0.444, and each surface's level falls 4 to 15% (`build/region-pattern.py` on what
`gi.compare` writes). `scenes_sponza` turns it on at that radius, four of its field's cells. At 1920
by 1080 at `High` it takes `ambient_occlusion` 0.220 ms of the GPU in the door view and 0.235 in the
nave's, where the sun's contact shadows alone take 0.154 and 0.170 and Alchemy's term with the
field's occlusion took 0.275 and 0.314, three runs of each within 0.002 (`./e3d command profile`).

A material's `SubsurfaceRadius` scatters its diffuse light under its surface over the window's
frame, as Jimenez's separable screen-space scattering does (`SubsurfaceRenderer`). The material's
profile, the share of the radius each color travels and the radius, keys its batches, so a batch
holds one, and once the scene is decoded the window's batches that scatter, opaque or masked and
drawn with the model pass's own shader, are drawn again by `subsurface.slang`
(`ModelRenderer.DrawSubsurface`) into three half-float images of the window's size at one sample,
their diffuse light, which `litLight` in `modelpass.slang` works out apart from the specular, their
profile, which a vertex buffer of one element a batch gives the call, stepped per instance with a
stride of 0, and the light that comes through them from a light behind, an ear's or a leaf's. The
light reaching the far side, facing away along the normal, falls with the thickness it crosses,
each of red, green and blue by e to the minus the thickness over its share of the radius, times the
surface's color, nothing past three of the widest share. The thickness toward the light is marched
through the scene's distance field from a little under the surface until the march leaves the mesh,
where the field's finest cascade holds the point, and past that cascade the sun's shadow map gives
it, the depth from the face the map holds nearest the sun to the point; the field is bound to the
model pass where it is built though light does not bounce, the probes' images left empty there. A fragment is kept only where the scene's depth, its first sample's, lies
within two pixels' change of its own, so a marked surface hidden by another leaves its pixels
unmarked. `subsurface_blur.slang` then spreads that light, with the light that came through,
across into an image of its own and down onto the decoded frame, seventeen taps each way out to the radius, each color by a Gaussian a third
of its share of the radius wide, the radius turned into pixels at the pixel's distance from the eye,
a tap left out where it is unmarked or lies farther from the eye than the radius from the pixel,
and the pass down adds the spread light less the pixel's own diffuse light, which the frame held
where it held none of what came through, so an unmarked pixel is never touched. The window's particles are drawn over the frame after, in a pass that keeps its color and
depth. In `games/Manor` at 1280 by 720, every one of its 139 materials scattering over 5 cm takes
`hdr_scene` 0.95 to 1.02 ms of the GPU where it takes 0.42 to 0.46, and one of them 0.65 to 0.70,
the medians of seven readings of `./e3d command profile` with the frame rate unlimited, the
materials marked through `./e3d eval`. With the light that comes through, its 172 materials now
scattering over 5 cm take `hdr_scene` 1.294 ms where they took 1.185 without it and none 0.47, the
medians of seven readings again, the engine packed with each (`build/pack.sh`). A thin slab lit
from behind reads on its front (136, 102, 83) by a lamp measured through the field and
(180, 162, 150) by the sun measured through its shadow map, where a slab 1.2 thick and an unmarked
one read the ambient light's 39 (`SubsurfaceTests`).

`SetSubsurfaceQuality` sets three tiers. At `Low` the marked images and the spread across are
half the window's size and the spread down onto the frame reads them there, nine taps a way; at
`Medium` the window's size and nine taps; at `High`, the default, seventeen. The scatter pass reads
the scene's depth where its vertex falls in clip space, so a fragment of the half-size images reads
its own place. In `games/Manor` at 1280 by 720, every one of its 172 materials scattering over
5 cm, `hdr_scene` takes 0.722, 1.138 and 1.243 ms where it takes 0.470 with none scattering, the
medians of seven readings, the engine packed; `shaders_subsurface`, which draws wax, skin and
marble spheres and a leaf and a slab of wax lit from behind, takes 0.09 to 0.15 ms more than with
none at each, its readings moving by 0.05 ms between runs, its frame too light to hold the GPU's
clocks. `SubsurfaceTests` holds the lit sphere's softened terminator at each tier.

Drawing that example found four things in the light through, each mended. A march begun at the
drawn surface left at once where the field's surface lay a little inside it, and a sphere's
shadowed side took the sun's light in bands, so the march first finds where it enters the mesh the
field holds, within a cell, and measures to where it leaves, the exit placed between its last step
inside and the first outside. The field's cells of 0.15 against skin's reach, three of its radius
of 0.06, drew scallops along a sphere's terminator, so the field measures only where its cells are
half the reach or less, the sun's shadow map past that. The map read texel by texel speckled the
shadowed side and stepped the band along the terminator, so its depth is the mean of nine samples
a texel apart, each blended between the four texels about it. And the light cut to nothing at
three of the widest share, a twentieth of it, ended in a ragged edge where the measured thickness
wavered across that line, so it fades as e has it. The scene's distance field had held the
example's spheres as spiky blobs too, the fault `8524102e` mended.

A material says how thick its parts are at most (`SubsurfaceThickness`, glTF's
`KHR_materials_volume` thickness through Assimp's `$mat.volume.thicknessFactor`), carried with the
batch's profile as a second attribute of the scatter pass's fifth binding, and the scatter pass
takes the lesser of it and the thickness measured, or it alone where neither the field nor the
sun's map can measure. The field holds a sheet drawn as one a cell thick, half a cell either side,
so a leaf of one sheet let the light through as a slab of 0.15 would; and toward a lamp that casts
no shadow where the field is coarse nothing measures it at all. `shaders_subsurface` draws its leaf
as one sheet two millimeters thick by its material, and `SubsurfaceTests` holds a sheet with a lamp
behind it and no field dark without a thickness, (39, 39, 39), and lit through with five
centimeters of it, (138, 96, 62). It holds the cap too, the same sheet in a field of 0.15 cells,
which measures it a cell thick and lets none of the lamp through, (39, 39, 39), lit through with two
millimeters given, (146, 146, 145).

Where the field is coarse, a spot or point light that casts shadows measures the thickness from its
own map as the sun does, the mean of nine depths a texel apart about the point in its square of
the map or its face of the point map (`spotTile` and `pointFace` in `lights.slang`, which its
shadow lookup shares). From the light, a point's clip coordinates through the face's
view-projection are the light's plus its distance times the way's, so the depth read gives the
distance at which the way met the face nearest the light in one division, whatever the near and
far planes the face was drawn with, and the thickness is the rest of the way to the point
(`lampThickness` in `subsurface.slang`). `SubsurfaceTests`' slabs lit from behind read the thin one
(152, 113, 76) through a point light's map and a spot light's alike, (141, 65, 41) through the field
and (184, 145, 104) by the sun, and the thick one the ambient alone.

A sphere lit from its side showed a dark line along its terminator with a bright one six degrees
past it, skin's 117 against the shadow's 39 and as bright as the lit side six degrees before, and
the far side of wax through the field lit again, 70 at 120 degrees and 88 at 148. A few degrees
past the terminator the point lies at the sphere's edge as the light sees it. The map's mean of
nine depths took in the empty map beyond the edge, and the field's march along the surface found no
mesh within a cell and took it for a sheet, so either read the sphere no thicker than nothing and
the light came through whole. The map's mean takes only the depths in front of the point, and a
light that casts shadows measures through its map wherever it has one, the field kept for a lamp
with none. A field that stood as a sheet where its march found nothing within a cell, and gave way
to the map past it, left the pixels either side of that decision measured two ways and dashed a
line of light across the example's marble sphere. A march still in the mesh at the reach returned
the reach, so the far side kept a twentieth of the light through however thick, which fades out
between half the reach and the reach, smoothly in the thickness. And the light through fell as e to
the minus the thickness over the travel, which from the true chord across the sliver past the
terminator still rose to a hump ten degrees out above the lit side's light before it; it falls as
the Gaussian the spread uses for each color, a third of its travel wide, as Jimenez derives the
light through a part from its profile, so wax's light falls 84, 69, 60, 54, 50, 47, 43 from 88
degrees to 100, half its light at the terminator by some 93 degrees and a tenth by 100, and skin's
edge runs at the terminator 0.04 of a degree from its neighbors' mean around it where its light
through's ran 0.41 off in the map's texels (`SubsurfaceTests`). A Burley profile of a third of
wax's reach over the same sphere falls to half by 98 degrees and a tenth by 118, its tail longer
than one Gaussian's, which a sum of Gaussians in the spread would follow.

The spread and the light through stay out of render textures and of a reflection probe's faces. A
render texture is drawn in eight bits with the curve and the encoding at the end of the model pass,
so it holds no linear frame to add the light under a surface into, and bringing one in would give
each texture the half-float frame and the composite the window has. A wax sphere lit from its side
reads in a render texture as an unmarked one does, (44, 44, 44) at its terminator and (39, 39, 39)
four degrees past it, where the window reads (69, 61, 53) and (54, 43, 39), the same frames drawn
into both at 640 by 480. A probe's faces are 64 pixels of half floats, where wax's reach of 0.3
seen from three units off spans some three pixels, before the faces are filtered for each
roughness, so only a mirror's reflection of a scattering surface close to its probe would show it.

Render targets drawn with `BeginTextureMode` stay eight bits, with the curve and the encoding at the
end of the model pass. A shader of the program's own returns its color encoded in either, so it
reads the same in the window and in a render texture, with every effect on or off, but for light
past the curve's knee, which the window bends after blending and a render texture before.

## 6. What a frame costs

The frame profile (`FrameProfile`, in `Core/Profile/`) averages over about a second of frames how
long each stage of the schedule and each system in it took, the renderer's extract, begin, prepare,
graph and end steps, each prepare system, and each graph node on the CPU and, through timestamp
queries, on the GPU. A program on the flat API runs its own code outside the stages, which shows as
`program.update` (between frames) and `program.drawing` (between `BeginDrawing` and
`EndDrawing`), and the wait for the target frame rate as `wait`. `e3d command profile` returns all
of it, and `SetProfileValue` adds a program's own numbers to it.

Two examples grow what they draw until a frame takes longer than a sixtieth of a second, then
narrow in on the largest count that held to within about 3 percent (`StressRamp`):

- `textures_bunnymark --stress`, raylib's bunnymark as the benchmark, 32 by 32 sprites of one
  texture bouncing around the window, each a `DrawTexture` call.
- `models_stress`, cube entities in four materials turning on a grid, under a sun with a shadow and
  two point lights, beside eight skinned arms, each its own model on its own frame.
  `E3D_STRESS_ARMS=0` leaves the arms out.

A run, repeatable from the terminal:

```sh
dotnet build -c Release 3DEngine.Examples
./e3d open 3DEngine.Examples/bin/Release/net10.0/3DEngine.Examples models_stress --offscreen
./e3d command profile        # until "limit" is above 0
./e3d stop
```

Taken on 2026-10-04 on the development CPU and the development GPU (driver
615.71.09, Linux 7.2), Release build, offscreen at 800 by 450 with 4 samples a pixel, at the count
each search ended on. Times are milliseconds a frame.

| | bunnymark | stress, 8 arms | stress, no arms |
|---|---|---|---|
| Count that holds 60 a second | 121,613 sprites | 1,687 entities | 8,004 entities |
| Frame | 17.5 | 20.4 | 14.7 |
| Program's update | 5.4 | 0.1 | 0.1 |
| Program's drawing calls | 9.4 | 0.0 | 0.0 |
| Schedule's stages | 2.7 | 20.3 | 14.5 |
| `MeshEntityDraws` | | 0.4 | 1.8 |
| Prepare | 1.4 (immediate upload) | 16.3 (`GpuMeshesPrepare`) | 0.1 |
| Graph, CPU | 0.1 | 2.5 | 11.7 |
| Model pass, CPU / GPU | | 2.1 / 1.4 | 10.3 / 1.8 |
| Shadow pass, CPU / GPU | | 0.3 / 0.2 | 1.3 / 0.6 |
| Immediate pass, GPU | 4.0 | 0.0 | 0.0 |

The count with arms moved between about 1,700 and 4,700 from run to run, because the arms' cost
varied more than the entities' did.

The same runs after the three changes below.

| | bunnymark | stress, 8 arms | stress, no arms |
|---|---|---|---|
| Count that holds 60 a second | 186,473 sprites | 32,416 entities | 27,614 entities |
| Frame | 16.7 | 17.3 | 16.6 |
| Program's update | 3.0 | 0.6 | 0.5 |
| Program's drawing calls | 10.4 | 0.0 | 0.0 |
| Schedule's stages | 3.3 | 16.6 | 16.0 |
| `MeshEntityDraws` | | 7.5 | 6.3 |
| Prepare | 2.0 (immediate upload) | 0.0 | 0.0 |
| Graph, CPU | 0.1 | 7.8 | 8.4 |
| Model pass, CPU / GPU | | 4.7 / 1.4 | 4.8 / 1.2 |
| Shadow pass, CPU / GPU | | 3.1 / 1.6 | 3.6 / 1.2 |
| Immediate pass, GPU | 5.1 | 0.0 | 0.0 |

A search ends within about 3 percent of where a frame leaves the budget, and runs differ by more
than that, so the arms' count above the one without them is noise rather than a gain.

The largest costs as they were measured, in order, each with what changed:

1. **An animated mesh's vertices go into a buffer created for them each frame.** `UpdateMeshVertices`
   queues the skinned vertices, and `GpuMeshes` creates, allocates and maps a vertex buffer for them
   and retires the previous one, which is destroyed four frames later. Eight small arms cost 16.3
   ms of the frame, about 2 ms each, which leaves the entities almost nothing.
   **Changed.** A mesh whose vertices are replaced moves into a ring of five vertex buffers kept
   mapped, more than there are frames in flight, and each update is written into the next. The
   same run afterward held 9,338 entities with the eight arms in place of 1,687, and
   `GpuMeshesPrepare` fell from 16.3 ms to under 0.05 ms. At that count the model pass records
   for 8.8 ms, the shadow pass for 1.5 ms and `MeshEntityDraws` takes 2.1 ms, which is cost 2.
2. **Each mesh entity is a draw of its own on the CPU.** The model pass binds the material's set at
   its offset in the factor ring, binds the vertex and index buffers, pushes the transform and
   draws, once per entity and once more in the shadow pass, so 8,004
   cubes of one mesh cost 10.3 ms of recording and 1.3 ms of shadows, while the GPU draws them in
   1.8 ms. `MeshEntityDraws` adds 1.8 ms walking the entities and building their draws.
   **Changed.** Draws sharing a mesh and its maps are one instanced draw in the model and the shadow
   pass, their transforms and factors read per instance, a draw's sRGB color decoded through a table
   and its set found by its texture ids. The same run afterward held 27,614 entities without the
   arms in place of 8,004, and 32,416 with them, the model pass recording 4.8 ms and the shadow pass
   3.6 ms for 27,614 draws, one call each, since the cubes and the ground share a mesh and no maps.
   What is left is gathering and writing each instance. The largest cost at that count is
   `MeshEntityDraws` at 6.3 ms, about 230 nanoseconds an entity spent reading its components,
   encoding its linear albedo as sRGB bytes with three powers for the draw to decode again, and
   adding its draw to the list under a lock of its own, parts that cost about the same when timed
   one by one. **Changed after.** `MeshEntityDraws` keeps each albedo's encoding, adds the frame's
   draws under one lock, and checks an entity's mesh against the one before it. The same run held
   34,217 entities in place of 27,614, at about 190 nanoseconds an entity. What it spends is reading
   the mesh, material and global transform of each entity and copying a `ModelDraw` of about 200
   bytes twice, into its own list and into the draw list. **Changed after.** Each entity's draw is
   kept from frame to frame and built again only when its material compares unequal to the one it
   was built from, its mesh changed, or a texture was still loading. Timed alone over 34,000
   entities pinned to one core, the system took 7.4 ms in place of 11.2 ms. A comparison of the
   material stands in for change marks, which an `Add` replacing the material would not set.
3. **Each sprite costs about 77 nanoseconds in `DrawTexture`** (9.4 ms for 121,613), then 1.4 ms to
   upload and 4.0 ms on the GPU. The example's own movement loop takes 5.4 ms, much of it in
   `GetScreenWidth` and `GetScreenHeight`, which it calls for each sprite as raylib's does and
   which look up a resource each call.
   **Changed.** The flat API keeps each resource it reads until the world's resources change
   (`World.ResourceVersion`), the draw list keeps its open batch's count in fields where it
   compared and copied a whole batch on every shape, and an unturned sprite skips its sine and
   cosine. The same run afterward held 186,473 sprites in place of 121,613, with the movement
   loop at 3.0 ms and `DrawTexture` at about 55 nanoseconds a sprite (10.4 ms). What is left of
   it is the draw list's lock, which a system on a worker thread needs, and six vertices of 24
   bytes for each quad, since the immediate pass drew without an index buffer. The GPU takes 5.1
   ms for them and the upload 2.0 ms.
   **Changed after.** The immediate pass draws by index, so a quad is four vertices and six indices,
   120 bytes in place of 144. Measured one run after the other on a machine busy with other work,
   the search ended at 133,774 sprites without the indices and 127,018 with them, which is within
   what such a run varies by. `DrawTexture` took about 84 nanoseconds a sprite in both, so writing
   the two vertices was not its cost, and the upload took 11.7 nanoseconds a sprite in place of 14.5.
   **Changed after.** Timed alone, recording a quad took 57 nanoseconds, of which the lock, taken
   and released, was about 30. The draw list now takes it only while a schedule runs a batch of
   systems on several threads, the one time two threads can record at once, and a quad writes its
   four vertices through one span and its six indices straight into the open batch, without the
   loop over offsets the other shapes go through. Timed alone, a quad took 18 nanoseconds and a
   `DrawTexture` 24 in place of 44. Run one after the other on 2026-10-04, the search ended at
   154,043 sprites before, 170,258 with the lock alone left out and 243,226 with both, where the
   drawing calls took 11.7 ms, about 48 nanoseconds a sprite with the example's loop, the upload
   3.0 ms and the GPU 6.3 ms.
4. **The shadow pass wrote every instance again for each cascade.** Measured again later in the
   day on the same machine, after point lights and a fourth tile had been added, the run without
   arms held 22,811 entities, with the shadow pass recording for 6.4 ms, the model pass for 4.9 ms
   and `MeshEntityDraws` taking 4.6 ms. Each of the three cascades wrote all 160 bytes of each
   draw's instance, its transform through that cascade's light, so a frame wrote three times what
   the model pass did.
   **Changed.** The shadow pass has a vertex stage of its own in `shadow.slang`, whose instance
   holds the world matrix, and the material's color and cutoff for a masked surface, in 80 bytes,
   and which reads the light's view-projection as a push constant. The frame's shadow instances
   are written once and drawn through each cascade, spot tile and point face. Both passes read the
   draw list by reference, where they copied each draw of about 200 bytes for each call. The same
   run afterward held 45,923 entities in place of 22,811, with the shadow pass recording for 2.4
   ms, the model pass for 4.4 ms, and `MeshEntityDraws` at 8.4 ms, about 180 nanoseconds an entity,
   the largest cost again.
   **Changed after.** The shadow pass draws the window's own batches and instances, which the first
   of the two passes in a frame gathers and writes, and its vertex stage reads the world matrix,
   color and cutoff from the model pass's 160-byte instance. Timed alone over 46,000 entities,
   `MeshEntityDraws` spent 3 ms of its 8 building each parentless entity's matrix from its
   `Transform` by multiplying three matrices, which `ToMatrix` writes out directly, and copying each
   draw into a list of its own before the draw list, where it writes the opaque ones in place under
   the list's lock. It took 4.5 ms in place of 8.0 ms. The same run afterward held 66,859 entities
   in place of 45,923, with `MeshEntityDraws` at 8.0 ms and the shadow pass, which gathers and
   writes the window's instances, recording for 7.1 ms, about 120 and 105 nanoseconds an entity.
5. **Each mesh entity was a draw of about 200 bytes, sorted into batches again by the pass.**
   `MeshEntityDraws` copied each entity's kept draw with its world matrix into the draw list, and
   the first pass of the frame looked up each draw's material set, joined it to its batch and
   wrote its instance from it.
   **Changed.** An opaque entity's instance is written whole by `MeshEntityDraws` into an
   `InstanceGroup`, one for each mesh, set of maps, sides and alpha mode, which the draw list
   carries beside its draws and the pass copies as it is and draws as one batch. An entity keeps
   12 bytes naming a look, one for each mesh and material in use, which holds the draw, the
   instance's factors and the group, so the material each entity is compared with is in the
   cache. Measured one run after the other on a machine busy with other work, the run without arms
   held 145,873 entities in place of 72,937, with the shadow pass recording for 1.9 ms in place of
   7.4 ms and `MeshEntityDraws` at 12.0 ms, about 82 nanoseconds an entity, most of what a frame
   costs. Timed alone over 100,000 entities, reading the entity's `Transform` or `GlobalTransform`
   and making its matrix took about 30 nanoseconds of that and writing its instance about 18.
   **Changed after.** Past 4,096 entities `MeshEntityDraws` records them in chunks of that many on
   threads of their own, each into buffers of its own, padded so that no two chunks count into
   one cache line, which at first left each chunk ten times slower than alone. An entity that
   needs a mesh uploaded or a look built is recorded after the chunks. Timed alone over 100,000
   entities it took 3.2 ms in place of 7.7. The run without arms afterward held 266,673 entities,
   with `MeshEntityDraws` at 5.2 ms, about 20 nanoseconds an entity, the program's own loop turning
   each entity at 5.6 ms, and the shadow pass recording for 5.8 ms, most of it copying 43 MB of
   instances into the ring. The GPU took 8.0 ms for the shadow and 4.5 ms for the model pass.
   **Changed after.** Past 16,384 instances the groups' segments are copied into the ring on
   several threads, each into its own range of the mapped buffer. The run without arms, measured
   again first at 266,673 entities as before, afterward held 307,699, with the shadow pass recording
   for 2.3 ms in place of 5.3 ms. The GPU then took 9.8 ms for the shadow and 5.3 ms for the model
   pass, 15.1 ms of the 16.7 a frame has, so drawing fewer instances, by culling what each cascade
   and the camera do not see, raises the count next.
6. **Every view drew every instance.** The camera, each cascade, each spot tile and each point
   face drew all of a group's instances, though the example's camera backs away to keep its grid
   in view and so leaves the grid past the 150 units the sun's cascades reach.
   **Changed.** `MeshEntityDraws` gives each group the sphere around its mesh, and the threads that
   copy a group's segments into the ring find the box around each block of 64 instances, each
   instance's sphere moved by its world matrix and grown by its largest scale. A view draws the
   runs of blocks that its four side planes do not leave out, a call a run, so a block wholly
   beside a view costs it nothing. Near and far are left out of the test, so neither a depth
   convention nor a shadow box's reach toward the light can leave out a block the view draws.
   The run without arms afterward held 321,375 entities in place of 307,699, the GPU taking 0.5 ms
   for the shadows in place of 9.8 ms and 6.2 ms for the model pass. The frame is now the CPU's,
   the program's loop turning every entity the largest part of it.
7. **Each instance carried its camera.** The model pass's instance held the world matrix through
   the camera, 64 of its 160 bytes, which `MeshEntityDraws` multiplied out for each entity, and
   which the shadow pass, pushing the light's matrix, did not read.
   **Changed.** The batch pushes the camera's view-projection, the vertex stage multiplies the
   world position by it, and works the eye out from it, so an instance is 96 bytes and the same
   through every view. Run one after the other on 2026-10-04, the run with arms held 410,266
   entities in place of 379,495, and the GPU took 5.1 ms for the model pass in place of 6.4.
   **Changed after.** `MeshEntityDraws` gathers the entities once a frame, where it gathered
   them again for each camera, and each camera's groups hold the same instances under a template
   with the camera's view-projection, so a camera drawing into a render texture costs its
   translucent entities' sort and not a pass over every entity.
8. **A plain draw was drawn whole by every view.** Item 6 culled the groups of mesh entities, and
   a `DrawMesh` or `DrawModel` was still drawn into the camera's pass, the occlusion's depth and
   each cascade wherever it lay. The voxel game built on the engine, which lives in its own
   repository, [Voxel-Sandbox](https://github.com/EggyStudio/Voxel-Sandbox), draws its world as some
   1,800 meshes a frame and cannot leave out the ones it does not see, since the scene's field
   gathers the frame's draws and a mesh left out of a frame leaves it. On seed 1's hills at 1280 by
   720, standing at the spawn facing north at hour 10 with eight columns drawn around the player,
   the frame took 25.5 ms, the GPU 14.2 ms for the shadows, 4.9 for the scene and 4.8 for the
   occlusion's depth, over 9,181 calls, 1,836 in each of the camera's pass, the depth and the three
   cascades, averaged over 600 frames after `profile.reset` by `./e3d command profile` on the
   development GPU, the Debug build.
   **Changed.** `GpuMeshes` keeps the box around each mesh's positions, unknown for a skin the GPU
   poses, and a batch of plain draws is in blocks of 64 as a group is, each around its draws' boxes
   placed by their world matrices (Arvo), so a section of blocks keeps a box as tight as its own. A
   batch with a shader of the program's own is not, since its vertex stage may move what it draws
   past the box, unless the program says the stage keeps the positions (`SetShaderKeepsPositions`).
   Each pass makes its planes once for the matrix it draws through and passes over a
   batch it sees none of before binding its buffers, and a light's pass adds its near and far
   planes, which item 6 left out. The shadow shader writes the position as the light's matrix gives
   it and no pipeline clamps depth, so a block past either is clipped whole whether drawn or not,
   and the cascade's box reaching four of its radii toward the light holds every caster that can
   shadow it. The same scene afterward took 11.9 ms a frame, the GPU 2.3 ms for the shadows, 1.4 for
   the scene and 1.2 for the depth, over 1,825 calls, 424 the camera's, 423 the depth's, and 17, 90
   and 871 the cascades', the CPU 1.29 ms for the shadows in place of 1.78 and 0.70 for the scene in
   place of 1.53, and no pixel of the frames moved by more than one level in 255. `models.draws`
   gives the last frame's calls by pass. At six columns the frame went from 14.3 to 8.4 ms and the
   shadows from 6.8 to 1.8.
   The game's sections came to be drawn with its terrain shader, whose vertex stage unpacks each
   vertex's normal from its stream and keeps its position, and were drawn whole in every pass again.
   Said to keep its positions, on the default world at the spawn at noon at 1280 by 720, the frames
   unlimited, the engine's Debug build, the calls at eight columns went from 2,899 to 886, 631 to
   225 the camera's, 569 to 223 the depth's and 563, 565 and 571 to 25, 58 and 355 the cascades',
   the frame from 11.7 and 13.4 ms to 7.6 and 8.6, the GPU's shadows from 3.3 and 3.2 ms to 1.3 and
   1.2 and the scene from 3.6 and 3.7 to 2.1 and 2.2, and at sixteen columns from 10,352 calls to
   2,001, the frame from 42.3 and 42.5 ms to 26.4 and 29.7, the shadows from 18.8 to 2.8 and 2.9 ms
   and the scene from 11.1 to 5.6, two readings each, and no pixel moved by more than one level in
   255.
9. **A mesh was drawn whole wherever a view saw any of it.** Item 8 left out the blocks a view's
   planes leave out, and drew a block they cross to its last triangle. Sponza (`scenes_sponza`) is
   405 meshes, each over part of the building, and at 1920 by 1080 at `High` at its first view the
   camera's passes drew 2,652,748 of its 3,746,852 triangles a frame and cascade 0 972,031.
   **Changed.** `GpuMeshes` keeps a mesh no skin poses in runs of 1,024 of its triangles in the
   order its indices hold them, each with the box around the positions it reads, and the runs in
   groups of eight, each around its runs' boxes. A batch of one such draw whose box is known is
   tested by its block's box first, drawn whole where the view holds the block and left out where
   the block lies outside. Where the view's edge crosses the block, the view's planes are placed in
   the mesh's space by its world matrix, those the mesh's box lies wholly inside are left out, a
   group inside the rest is drawn whole, and a group they cross is drawn as the runs they keep, runs
   that follow each other in the indices taken as one call. A run is left out only where every
   triangle of it lies past a plane the pass clips by, so the picture is the one drawn whole. Read
   on the Release build at the first view, the door and the gallery, the mean of three runs before
   and two after taken in turn, the camera's triangles went from 2,652,748, 288,919 and 2,653,210 to
   2,317,709, 224,412 and 2,339,515, cascade 0's from 972,031, 436,066 and 882,885 to 430,889,
   146,950 and 385,900, and cascade 1's from 2,522,051, 1,583,866 and 2,438,775 to 2,305,875,
   1,154,650 and 2,150,838. The GPU took 1.83, 1.37 and 1.78 ms for the shadows where 1.85, 1.43 and
   1.87 and 0.72, 0.10 and 0.73 for the window's depth where 0.79, 0.11 and 0.80, and the frame took
   89.36, 80.41 and 84.53 ms where 89.47, 80.50 and 84.65. At the first view the parts' draws took
   2.4 and 4.0 ms of the CPU a frame in the two runs, over 1,007 meshes in seven passes, 218 of them
   crossed, with 3,136 runs tested.

**Meshes in the device's own memory, read on 2026-11-01.** Intel's Sponza (`scenes_sponza`), 3.75
million triangles over 2 million vertices in 405 meshes, took 35.3 ms of the GPU for its shadows at
1280 by 720 at 15:00, the frame 58.9 ms, the scene's pass 13.0 and the window's depth 7.6, the
cascades drawing 90, 342 and 406 of its meshes and the fill all 406. The fill alone took 10.7 ms,
and the cascades' tiles at 512 took what they took at 2048, so the passes waited on their vertices,
about 10 ms for each that drew the whole building, with the GPU at 2,505 MHz. A mesh's buffers were
made in memory the CPU writes, which on a GPU of its own is the computer's, so each pass read the
building's 110 MB of vertices and indices across the bus. Copied once into the device's own memory
(`CreateFilledBuffer`), the shadows took 2.16 ms, the window's depth 0.43, the scene 9.1 and the
frame 14.3, and from the gallery and looking up 1.88 where 32.9 and 33.6, every pixel of the three
frames within 36 of 255 of what it was and 0.04% of them more than 8 apart, which the field's
probes move from frame to frame. The scene's pass is the frame's largest after it, 4.4 ms at 640 by
360 and 14.7 at 1920 by 1080, its pixels' cost. A device whose own memory is the CPU's, as
lavapipe's is, takes such a buffer written in place, since staged there each mesh stood twice
until its upload was done, and the leak test's hundred apps on lavapipe read 500 MB of resident
memory at the thirtieth where 438 written in place, as before the meshes went to the device's own
memory, and on Windows rose 112 MB between the fiftieth app and the sixtieth (Verdict 97). A skin's buffers went the same way, its rest, joints,
weights and morphs, which the pose's dispatch reads every frame, and its posed vertices, which every
pass draws, and the pose took 0.180 ms of the GPU where 0.226 in `models_stress` with 64 skinned arms
at 1280 by 720, and 0.008 where 0.011 in `models_animation_gpu_skinning`, the frames' other passes as
they were. So did the field's pool of the corners it builds from, written on the CPU and copied in
from the first corner added, and a build of Sponza's field took what it took, 144 to 149 ms a frame
where 141 to 148 under `field.rebuild`, so its reads of the pool are not what a build of it costs.
The device's memory types are written to the log as it starts, each with its heap, and on the
development GPU a buffer the CPU writes takes type 2, in the computer's memory, where type 4 lies on
the device and is seen by the CPU too. The buffers the CPU writes each frame stay in type 2, since
`models_stress` at 20,000 entities at 1280 by 720 drew its scene 1 to 8% slower and its shadows 1
to 11% slower with them in type 4, and the CPU wrote them 2 to 5% slower, in three rounds taken in
turn. The ray scene's corners, which the CPU writes once for each mesh and the builds of its ray
structures read, take type 4 where the device offers its own memory whole, and grown they are
copied on the GPU where the CPU copied them, reading memory it writes through uncached, so the
frame that builds Sponza's structures once `High`'s rays are turned on took 0.47 to 0.51 s of the
CPU where 1.4 to 1.6 s, 0.62 to 0.68 s with the copy alone, its passes as they were. The copy, and
the one that packs the corners again once half of them are given back, are recorded with the
frame's own commands, so neither frame waits for the GPU, and the CPU writes no corner under them
until that frame is done. The buffer doubles as often as a mesh does not fit, and a mesh that
leaves gives its corners back for the next that fits in them.

### Beside raylib

Measured on 2026-10-04 on the same machine, in a hidden 800 by 450 window with no frame rate cap,
each with `StressRamp`'s search, by `build/raylib-bench/run.sh`. raylib at commit `30fa673`, built
in C with `-O2` and its SDL3 backend, drawing through OpenGL 3.3, against this engine's Release
build at `9a9d681c` through Vulkan.

| | raylib | 3DEngine |
|---|---|---|
| Sprites, `textures_bunnymark` | 141,882 in each of three runs | 212,822 to 243,226 over three |
| Cubes turning each frame | 6,403 in each of two runs | 294,024 to 314,537 over two |

raylib draws each cube with `DrawModelEx`, unlit, one call each. `models_stress` lights its
entities by a sun with a shadow and two point lights beside eight skinned arms, and batches them
into instanced draws itself. raylib's counts repeat exactly, and this engine's move by a tenth from
run to run, with the runtime's compiler and collector in the frame.

## What the engine needs

### The device

- **Dynamic rendering** (Vulkan 1.3 core), done, so a pass is a call rather than a render pass
  object with framebuffers to keep in step with the swapchain. A device without it, or without
  synchronization2, fails to start with a message saying so.
- **Synchronization2**, done, so barriers name their stages and accesses in one structure.
- **Buffers and textures carved out of blocks** (`GraphicsDevice.Memory`), done, since drivers
  limit the number of allocations, often to 4,096. Each memory type has blocks of 64 MiB, buffers
  and images in blocks of their own so Vulkan's granularity between them never applies, a block
  the CPU sees mapped once for good, and a request past half a block given one of its own. The
  engine carves them itself rather than taking the Vulkan Memory Allocator, which DESIGN.md §8
  does not list.
- **A swapchain rebuilt on resize** without a device wait every frame.
- **Descriptor pools counted from their layouts** (`GraphicsDevice.MakeDescriptorPool`), done,
  since MoltenVK refuses a set past its pool's counts where Mesa's drivers allocate it and the
  layer only warns. A pass's pool holds the sets of each stage it dispatches, by type from their
  bindings, and the shared sets come from pools by the shape of their layouts, so a binding added
  to a shader reaches its pool with no count written for it. The layer's warning on a set past its
  pool is counted with its errors, so a test fails on one wherever the layer runs. A frame that
  fails waits for the device before it ends, since the renderers keep what they let go for a count
  of frames and a frame not submitted would otherwise shorten it.

### Debugging

- **Object names** through `VK_EXT_debug_utils` (`GraphicsDevice.Name`), done for the shadow
  maps, the environment map and sky, reflection probes and their faces, the model instance ring,
  textures and render textures by their id, so a capture shows them by name. Each render graph
  node's commands are a labeled region, by the node's name, wherever the instance has the
  extension, with validation or under RenderDoc. Mesh buffers and pipelines have no names.

## Order of work

Normals and lights, Assimp's models with their materials, dynamic rendering with synchronization2,
shadow cascades with point and spot shadows, bloom and FXAA, the scene's distance field, light that
bounces as Radiance Cascades whose rays march the field or meet the meshes through the GPU's own,
and tonemapping as a full-screen pass over every frame that shows a scene (§5) are built, in that
order, and nothing of the order is left.

## References

The sources of the methods the renderer's comments name, each given once here.

| Method | Source |
|---|---|
| ACES's curve fitted for each channel (`Tonemap.Aces`) | Krzysztof Narkowicz, "ACES Filmic Tone Mapping Curve", 2016, https://knarkowicz.wordpress.com/2016/01/06/aces-filmic-tone-mapping-curve/ |
| ACES's reference and output transforms fitted between two color matrices (`Tonemap.AcesFitted`) | Stephen Hill's fit, as `ACES.hlsl` in MJP's BakingLab carries it, https://github.com/TheRealMJP/BakingLab |
| AgX (`Tonemap.AgX`) | Troy Sobotka, https://github.com/sobotka/AgX, its table as Bevy carries it (THIRD-PARTY-NOTICES.md) |
| The Filmic view transform (`Tonemap.BlenderFilmic`) | Troy Sobotka's Filmic Blender, https://github.com/sobotka/filmic-blender, its table as Bevy carries it |
| Tony McMapface (`Tonemap.TonyMcMapface`) | Tomasz Stachowiak, https://github.com/h3r2tic/tony-mc-mapface, its table as Bevy carries it |
| The somewhat boring display transform (`Tonemap.SomewhatBoring`) | Tomasz Stachowiak, as Bevy's `tonemapping_shared.wgsl` carries it |
| The split sum, and its analytic fit for mobile | Brian Karis, "Real Shading in Unreal Engine 4", SIGGRAPH 2013, and "Physically Based Shading on Mobile", 2014 |
| A sample's light weighed by one over one more than its luma in the temporal blend (`taa.slang`) | Brian Karis, "High Quality Temporal Supersampling", SIGGRAPH 2014 |
| Irradiance as nine spherical harmonic coefficients | Ravi Ramamoorthi and Pat Hanrahan, "An Efficient Representation for Irradiance Environment Maps", SIGGRAPH 2001 |
| GGX's distribution of visible normals | Eric Heitz, "Sampling the GGX Distribution of Visible Normals", Journal of Computer Graphics Techniques, 2018 |
| The rational fit of a polygon edge's arc over its sine (`glow.slang`) | Eric Heitz, Jonathan Dupuy, Stephen Hill and David Neubelt, "Real-Time Polygonal-Light Shading with Linearly Transformed Cosines", SIGGRAPH 2016 |
| Ground-truth ambient occlusion (`ao.slang`) | Jorge Jimenez, Xian-Chun Wu, Angelo Pesce and Adrian Jarabo, "Practical Realtime Strategies for Accurate Indirect Occlusion", SIGGRAPH 2016 |
| The horizons' falloff from 0.385 of the radius (`ao.slang`) | Intel's XeGTAO, https://github.com/GameTechDev/XeGTAO |
| Interleaved gradient noise, and the bloom's downsample of thirteen texels | Jorge Jimenez, "Next Generation Post Processing in Call of Duty: Advanced Warfare", SIGGRAPH 2014 |
| Separable screen-space subsurface scattering (`subsurface_blur.slang`) | Jorge Jimenez and others, "Separable Subsurface Scattering", Computer Graphics Forum, 2015 |
| The air's light scattered twice or more (`atmosphere_scatter.slang`) | Sébastien Hillaire, "A Scalable and Production Ready Sky and Atmosphere Rendering Technique", EGSR 2020 |
| The fog's light summed as it fades through a slice (`fog_integrate.slang`) | Sébastien Hillaire, "Physically Based and Unified Volumetric Rendering in Frostbite", SIGGRAPH 2015 |
| The circular occluders (`CircularOccluders`, `Shaders/cortao/`) | Daniel Isheden's CORTAO, https://github.com/theagentd/CORTAO, taken at its commit 420b168 (THIRD-PARTY-NOTICES.md) |
| The tonemapping reference pictures under `3DEngine.Tests/Rendering/References/tonemapping` | BevyCSharp's `BevyCSharp.Tests/references/tonemapping` at its commit 64ec311, drawn by Bevy 0.19.1 |

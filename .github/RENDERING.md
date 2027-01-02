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

A live program loads the kernels of global illumination again as their files are saved
(`LiveKernels`). A save is a form, files laid over a copy of the shaders the program was started
with. The kernels that import one of them are found by the search the cache's key follows
(`KernelForm`), then compiled and made into pipelines on workers, and the next frame takes them all
before it records a pass of the light, the old pipelines freed once no frame in flight reads them.
A kernel that does not compile, or whose bindings, push constants or shared constants differ from
what C# fills, leaves every kernel as it is.

`gi.forms` lays the forms of a list the same way (`LightForms`), each alone over the shaders the
program was started with, a constant given a value by its file laid over with the declaration's
value replaced. It makes the pipelines of the split's build the frames draw with, and those of the
other build once a frame turns to it, since the driver's compiles are most of a form's wait. What is
saved while a list is read is built after its last form.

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

A material's alpha mode says what its alpha means, as glTF's does. Opaque ignores it. Mask cuts the
surface out where the color times the texture is below the cutoff and leaves the rest solid, in the
opaque batches. Blend, the default for a material the program makes, lets what is behind show
through. The mode reaches the fragment stage in the instance's emission `w` (below zero for opaque,
the cutoff for mask, zero for blend), read by `alphaTested`. In a draw whose instances each keep one
side (constant 4, `sideByInstance`) `w` names the side instead. A tint with alpha on a model whose
file says opaque blends it, as raylib's tint fades a model.

A masked material's alpha is read two of its texture's levels finer than its color, in `baseColor`,
which the model pass, the depth drawn ahead of it and the shadow maps all call, so they cut alike.
It is read by `SampleGrad` over a quarter of the steps the texture coordinate takes from a pixel to
the next, which is two levels finer by definition. By a level bias of two, a macOS run showed 0.132
of a far pattern's pixels where the other devices show 0.26. `OffscreenRenderTests.Coverage` writes
the level each kind of read has to its output. A texture's smaller levels blur the alpha toward its
mean. Cut there, a far tree's leaves run together
in blots where the mean lies over the cutoff and are gone where it lies under it. At Bistro's
corner, with the light kept in the voxels of the scratch tree, the green of a tree's light rose from
0.0093 to 0.0136 with the finer alpha, where the path-traced reference has 0.0135. With the split it
rose from 0.0028 to 0.0039, since the split gives the inside of the tree too little light. In the
voxels' light the green steps by 0.0065 from a pixel to the next, by 0.0058 in the same view drawn
at twice the size and scaled down, and by 0.0040 in the reference of 1,024 paths. On a short walk
past the tree its pixels change by 21.2 of 255 from a frame to the next, where they changed by 18.3
and where the walk drawn at twice the size and scaled down changes by 20.7. The other way tried
keeps the smaller levels and raises their alpha. It drew the tree thicker and strayed further from
the doubled walk's change from a frame to the next, 24.1 for 22.7. Bistro's frame at rest took 56 to
57 ms for 60 at the walk's start and 92 to 94 for 94 at the corner. On a walk up to the tree the
model pass took 104 and 109 ms where it took 99 and 102, most of it for leaves hidden behind others.
`OffscreenRenderTests.Coverage` draws a far pattern finer than a pixel, and its shadow.

The window's scene pass draws the depth of each opaque batch of the pass's own shader before any
color, and the color draw takes only the fragments whose depth equals it, so a surface hidden behind
another is not lit. A solid batch's depth has no fragment stage. A masked one's is cut by
`model_depth.slang`, or by `model_depth_streams.slang` where its mesh has a color or a second
texture coordinate at each vertex, since the vertices' alpha cuts as well. Without the second one
such a mesh was colored with no depth drawn first. Bistro's leaves have a color at each vertex, so
each leaf behind another was lit and marched to the glow lights. With the split the model pass took
21.0 ms at rest at the walk's start and 45.3 at the corner, and takes 9.4 and 19.1. On the walk up
to the tree it took 104 to 109 and takes 24. A program's own shader, which may place its fragments
where it likes, a translucent batch, points and a batch that writes no depth are drawn once, each
fragment lit as it comes. `ModelOrderTests` counts the depth draws by the kind of mesh.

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

The pipeline blends by alpha and writes depth, so a draw that lets what is behind it show must come
after that. A draw is translucent when it blends and its color has alpha below 255 or its base color
texture has a pixel neither clear nor solid (`TextureStore.IsTranslucent`, found when the pixels are
uploaded). It stays out of the opaque batches and is drawn after all of them, in the order the
program recorded it, batched only with the draws beside it that share its mesh and set.
`MeshEntityDraws` records its translucent entities after the opaque ones, from the farthest from the
camera to the nearest. Within one mesh the pipeline draws the triangles in the order the mesh lists
them, and as each writes its depth, a near pane listed before a far one hides it. A translucent draw
with both sides whose mesh is not flat (`GpuMeshes.Entry.Flat`) is therefore drawn by its back faces
and then by its front ones, the order turned round where the draw's matrix mirrors the mesh. One
with no copy beside it takes two draws, by a pipeline that culls its front faces and then by one
that culls its back ones. Copies that share a mesh and set take one draw together, each standing
twice in the instances, one that keeps its back faces and then one that keeps its front ones, and
the fragment stage drops the fragments of the other side (`keepSide` in `modelpass.slang`), so
mirrored copies share the draw as well. A dropped fragment still starts its stage, so a thousand
copies in one draw cost the GPU less than two thousand draws and one mesh alone costs it more. The
stages of a program's own shader can't be told to drop a side, so there each copy takes the two
draws. three.js draws such a surface by its two sides as well, in two draws (`forceSinglePass` in
its `WebGLRenderer.js`). This orders a convex shape's faces, as a lantern's glass or a bubble's.
Where two front faces of one mesh lie one behind the other the mesh's order still says which shows,
and so it does for a single-sided mesh. A flat mesh has nothing to order within itself, so each of
its copies stands once. `DrawMeshInstanced` records see-through copies from the farthest from the
eye to the nearest (`FarthestFirst` in `E3D.Models.cs`), copies equally far as they are given, and
those with a program's own shader in the order given, which its `SV_InstanceID` counts. In the Intel
Sponza the lanterns' panes face away from their bulb, so the bulb lights the panes on the lantern's
far side for the eye. The mesh of the lantern by the door lists a near pane first, and drawn once
its panes read about a hundredth of the traced light. Drawn twice they read 0.95 of it. The
gallery's lantern lists its far panes first and reads 0.96 of its trace either way.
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
the copy of the window's scene (§5) or after a target's meshes into the target, depth
tested and not written, added or laid over by alpha. The square is a round dot, or the texture
tinted where the emitter has one, whole or the frame of a sheet the share of the life gone picks,
mixed with the next frame by how far the life is through its own where the emitter blends them, the
branch on the emitter's setting so both samples are taken where every pixel takes them. The look's
last value packs whether it is lit and textured, the sheet's columns and rows and whether they blend
into an integer a float holds exactly, since the push block has no room left. A lit particle goes
through `litForFrame` as a rough surface facing the camera and an unlit one through `toFrame`, so
both follow the view's output flag, and an additive cloud adds up in the window's linear frame as
emitted light does.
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
probes' and the glow lights' places, the field's corners and eye, the ray scene's copies and the
fog's eye and height. A matrix from a place to clip space is handed as the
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
occlusion's scale of a unit against the picture's height and its history's depth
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
cascade's cell (`SceneFieldPlan.Move`). Global illumination moves its probes' corners, the boxes
of what changed, the lights' places the frame before and the glow lights' keys
(`GlobalIlluminationRenderer.Move`), and the passes read the cameras their histories were made
through moved (`WindowView.Moved`), the temporal resolve's, the motion blur's and the occlusion's.
The reflection probes' places and captures move, the particles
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

The pass lights in linear space. The window and the render targets stay UNORM and hold sRGB-encoded
bytes, so the immediate pass, text and every opaque 2D color stay byte for byte as raylib draws
them, and the window's scene goes through a half-float frame of linear light first (§5). A texture
image can also be viewed as sRGB, and the model pass samples a base color through that view, so the
sampler decodes it before filtering. A draw's color bytes are decoded in the shader, and normal and
metallic-roughness maps are read as linear, as glTF has them. A light's color and intensity are
linear. A model shader of the program's own returns its color encoded, as `lit` gives it and as
`toDisplay` gives one it works out itself, and the pass's own stages write theirs through
`litForFrame` and `toFrame`, which leave the light as it is for the window's frame.

The sum goes through a tonemap that leaves the brightest channel alone up to 0.9, bends it smoothly
toward 1 past that, and scales the other two channels with it. A sum past one keeps its hue where a
clamp per channel turns it white, and a color below the bend is unchanged. A world with no light
entities and no environment draws its models unlit, so a color near white keeps its shade as
raylib's does. Where the curve runs depends on the view, which a flag in its lighting buffer,
`output`, tells `toDisplay`, `unlit` and `toFrame`. The window's view, `output.y`, writes its light
into the HDR frame as it is, held under 60,000 so no blend meets an infinity, and the curve runs
once over the frame in the composite (§5), after the frame's blending, from the module `color.slang`
both import. For a program's shader `toDisplay` encodes that light with no curve, carried on past 1
(`linearToSrgbPastWhite`), and it is decoded as the shader's color is written. A render target's
view, neither flag, has eight bits to hold its light, so its curve and encoding run at the end of
the model pass. A reflection probe's faces, `output.x`,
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
directional light also gives. A sun 53, 21 and 9 pixels across is drawn within 1% of the light of
a plain disc of its angle.

At night the same draw adds the moon, the stars and the Milky Way by their luminance from the Sky
module (`DaySky.Night`). The moon lags the sun by the clock's elongation (`SkyClock.MoonPhase`),
at the equator as the day sky's sun is, and follows the sun's yearly path, its lean the arc sine
of the sine of the day's tilt times the cosine of the elongation, so a full moon stands opposite
the sun and a new one with it. Its disc is the module's 0.518 degrees across, its sunlit part at
`Moon.LitLuminance` for its phase angle through the air along its way and its dark part at the
earthshine, the terminator found on the sphere the pixel sees. Over both parts lies NASA's map of
the near side, a gray picture 512 pixels across the disc (`Shaders/moon/near_side.png`, written by
`build/moon-map.py`), its north toward the sky's and the same face always toward the eye. The
picture holds shares of its mean over the disc, so a full moon 52, 21 and 9 pixels across is drawn
within 1% of the light the module gives a plain one. It is loaded with the stars at the first draw
of a sky with air, and a sky without air loads neither. The edge of both discs is found from the
difference of the pixel's way and the disc's, where the cosine of the two ways had drawn a sun 9
pixels across with 1.036 of its light. The ways opposite a disc's give the same places on it and
are left out, so a moon rising on one horizon draws none of itself on the other. A pixel whose
middle lies past the moon's edge takes the face inside it, where the cosine and a face half lit
past the edge had drawn a plain disc with 0.989 of its light at 52 pixels and 0.950 at 9. The phase
angle is worked out from the angle between the ways to the two bodies, so the moon's light on the
ground is that of the face it shows. Once the sun is 12 degrees down the light is the moon's,
`Moon.At` through the path the sun's light takes (`DaySky.AirLightAt`), and the sky's image adds the
module's night luminance under it, 2.26e-4 candelas a square meter in the module's color of the
night sky (`AirSky.Night`). The Bright Star Catalogue's 9,096 stars go to the GPU once as a storage
buffer sorted into a cube of 32 cells a side (`DaySky.StarGrid`), and `sky.slang` sums each star of
the pixel's cell and the eight about it on the same face as a Gaussian 0.8 of the pixel's angle
across holding its illuminance, the band's profile under them (`Night.GalaxyLuminance`), both dimmed
by the air's optical depth at the zenith over the sine of the height, held at twenty times it. A
star within a pixel of a face's edge loses the part of its spread across it. The pixel's angle is
the longer of its two steps and a star's angle from the pixel's way the chord between them, where
the length of `fwidth` had made the pixel 1.4 to 1.9 times its angle and `acos` of the ways' dot had
given the angle in steps of 3.5e-4 radians, a third of a pixel 4 degrees across. Sirius lands on a
frame 4 degrees high with 0.9991 of the illuminance its magnitude gives through the air and 0.1683
of it in each of the four pixels about its corner, a Gaussian of 0.8 of a pixel giving 0.168, and
the moon's disc is its half degree across (`DaySkyNightTests`). The sky's draw carried no storage
buffer at first, so the model pass bound its stand-in of 16 bytes in the stars' place, and with no
robust access the cells' ends read past it ran loops long enough to lose the device on the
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
They are lit by the window's lights and shadow maps at the exposure of a probe's faces
(`ModelRenderer.MirrorLights`), with the voxels' light and an occlusion of their own where the
voxels light the window and with no ambient occlusion elsewhere, into a half-float target at half
the window's size with a depth of its own, cleared to the window's clear color in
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
its leaves fights another.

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
first. It is read only by a march that has left the counted cascades, which meets the hills and
buildings it holds before the sky. It holds a wall thinner than a cell as thin as the last counted
cascade holds one (`field_resolve.slang`), since half its own cell would hold thin ground as a slab
rising past the eye.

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
levels at 1280 by 720 at `High`, where a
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

**Where the cascades lie and how fast they build.** Each cascade lies around the eye, which stands
28 to 36 cells from each of its sides, so a turn of the camera builds nothing (`SceneFieldPlan`).
`SetSceneFieldCenter` gives a point in the eye's place, for a camera that looks on its scene from
afar, and `SetSceneFieldAhead` holds the field ahead of the camera along its look by a share of the
finest cascade's width, three quarters of it in `scenes_sponza` and `scenes_bistro`.

The builds of a frame splat 32,768 triangles at most unless the program says otherwise. Where the
frame waits for its target frame rate the budget is raised so the builds take half the wait, up to
four times what was given, and halved back where it waits none (`SceneFieldPlan.Raise`). After a
cut, where the eye goes past a cascade by its whole box, every cascade may build in each frame and
the budget stands at its most until the builds are done (`SceneFieldPlan.Builds.cs`). A walk's
shifts keep the budget given.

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
a cascade shifted as a clipmap takes in its slab alone (above). An emissive bar of lava five units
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

`SetGlobalIllumination` lights surfaces by the light other surfaces send them, worked out each frame
with nothing baked. The method is the split radiance cascades of the RadianceCascades module
(`rc_split.slang`), which the engine binds to its own scene in `gi_split.slang` and records in
`GlobalIlluminationStages.Split.cs`. `GlobalIlluminationRenderer` runs them in the
`global_illumination` node after the window's occlusion and before the render targets. The module
owns the store, the order of the passes and the math of a ray, a merge and a gather. The engine
gives it the points the eye sees, what a ray meets and how that is lit, the sky and the changes of
the scene.

`Low`, `Medium` and `High` run the same passes with the same store. `Low` and `Medium` march the
rays through the scene's distance field. `High` traces them against the window's meshes where the
device traces rays (`GpuRayScene`, `meshrays.slang`) and marches the field elsewhere.

**The store.**

Probes stand on a grid a quarter of a unit apart in the finest of six cascades, and twice as far
apart in each cascade after. A probe of the finest cascade holds 32 ways around the sphere and each
cascade after holds four times as many. The finest interval reaches 1.6 of its spacing, and each
after goes on from there four times as far. Only the probes something asks for exist. They are kept
in a hash table and in a pool for each cascade (`GpuSplitStore`, `SplitStoreShape`), 16,384 slots in
the finest, 1,079 MB in all. The buffers are cut so each binds within the 128 MiB every Vulkan
device allows.

The store has an origin of its own that follows the eye by whole repeats of the probes' keys, so a
probe keeps its key and its light as the eye moves. In a frame where the origin steps, the probes
kept are moved first (`moveSplitOrigin`). Every place but the eye is handed in against the eye, so a
place near it rounds alike however far it lies from the world's origin. The store holds the points
within 63.5 units of the eye along each axis. Past them, and until the scene's field is whole, a
surface takes the light from all around alone, which fades in across the outer eighth.

**The passes of a frame.**

The window's depth holds a point at every second pixel each way (`WindowDepth`). In order, a frame
empties the table and counts the probes by age, keeps those asked for lately as far as each pool has
room, asks for the finest probes about each point, gives those asked for their slots from the
nearest to the eye outward (`takeSeenProbes`), asks for each coarser cascade from the one below,
traces the points' rays, takes the seeds the hits asked for and traces their rays, keeps each way's
light, merges the cascades from the coarsest down, keeps each finest probe's light facing 72 normals
for the hits and 130 for the gather, gathers at the points, and finds the glow lights' share at the
points. Each is a dispatch of a kernel of `gi_split.slang`, or one a cascade, and the file is built
four times so that the shading of a hit is compiled only where a pass traces for light. `gi.passes
on` times them apart.

The points that ask for a probe send its rays, so the trace costs by the probes in view and hardly
by the pixels. The points of one probe send at most 32 rays a frame together, 128 while the probe is
under 16 frames old and 256 along ways whose light a change let go. Points that would send more each
send their share by a draw of the point and the frame. A view smaller than 1280 by 720 has few
points for each probe, so its points take more turns, up to one for each of the four pixels a point
stands for (`raysEach`). A way keeps the mean of its last 256 rays.

Each cascade traces its own stretch of a ray. Every stretch is traced from the ray's own start and
begins a hundred thousandth of its distance before the stretch below ends, so a face where two meet
is met by one of them (`meshHit`). A ray skips the face it leaves and meets the one it goes into,
which sends back no light, so a normal map that leans a ray into its own surface lets no light
through. A later stretch of a marched ray may begin beside a face the ray leaves, as low over a
floor, within the band the march takes for a hit. It goes on past that face (`fieldLeaves`), which
would else end it at once and send back no light.

The probes a cut leaves behind stay until their pool runs short, and the merge and the facings work
on them for as long as they hold light. The cells under
[Intel's Sponza at four window sizes](../docs/global-illumination.md#intels-sponza-at-four-window-sizes) hold that cost.

**What a ray brings back.**

A hit sends back its emission and the light that reaches it, by its color and its gloss toward the
ray (`hitOwnLight`, `litBy`). The sun reaches it where a ray toward the sun meets none of the
window's meshes, or where the rays march the field a march toward the sun meets nothing
(`IHitShadows.sunReached`). A lamp that casts shadows is looked for by a march of the field at every
quality, which stops half a cell or a quarter of a unit short of the lamp, whichever is more, so its
own fitting does not hide it. The hit's indirect light is what the store's probes about it hold,
each weighed by how much of it the hit sees, so each frame adds a bounce. A hit asks for the probe
it reads, and one that does not stand yet is seeded and traces rays of its own (`traceSeedRays`). A
ray that leaves the field or meets no mesh brings back the environment map's light or the ambient
lights'. A march cut short within the field ends where it stood, since read as one that left it
would light a closed room with the sky.

**The gather.**

Each point gathers the finest probes about it by the normal the model pass shades with, each weighed
by its place and by how much of the point its own rays see (`splitCornerSights`). The same sights
give the share of the sky along the point's mirror way (`splitSkyAlong`), and where none of the
probes holds a ray along it, as after a change let it go, the mean about that way. A point none of
whose finest probes stands, as where their pool is full, takes the light of the eight probes of the
next cascade about it, each by how much of it the point sees, and of the cascade after where it sees
none of those (`splitGatherAbove`). A probe the finest pool refuses asks for the one of the next
cascade over it in its place. A pixel takes the light of the point nearest it that lies on its own
surface, else of the nearest of the eight texels about it that took any (`windowGathered` in
`windowgather.slang`).

The model pass weighs the environment's reflection by the share of the sky along the mirror way. For
the rest of the way the gathered light, the lamps' with it, stands in for the scene the way meets,
times the closed form of the lobe for the surface's color, roughness and metal (`ambientReflected`).
The gathered light is a mean over every way, and how far it holds for the mirror way is said by one
number beside it, so light read along the way itself could take its place. A surface that is no
metal takes half the share its roughness says. A smooth pane beside a lamp would otherwise shine
with a light its mirror way does not lie on, and a rough wall in the shade would reflect the sky's
light, which the gathered light holds and a mirror way that meets the scene does not. A metal takes
all of it, since it scatters no light and is black without it. Where ambient lights stand for the
sky, the part of the gathered light their own reflection holds is left out. By day a street reads up
to two hundredths over the reference with it and its metals up to a fifth, a lamp post more, since
the light gathered under an open sky is brighter than the walls a mirror way meets there. By night
the bars before a lit window read about half the reference's light, with the split less.

A render target and each face of a reflection probe gather the same store
over their own depth, and their points ask for probes and send rays in the window's frame after.

**Changes of the scene.**

A way at rest or holding old light has to be told what changed. The boxes of the meshes each build of
the field took in or left out and the reach of each lamp and glow light that changed go to the
store, 16 at most, with the field's whole extent where the sun, the sky, the gain or a setting a hit
reads did (`GlobalIllumination.Changes`, `GpuSplitStore.ChangesOf`). A way whose rays may cross a box
lets its light go and takes the frame's rays. A build gives a box for each mesh, those that overlap
as one, so where two doors move at two ends of a hall the ways between them keep their light, but
for those whose rays reach a door. Past 16 the two boxes are joined whose common box has the least
surface past their own (`ChangedBoxes`).

Each light is held against what it was when last told (`ToldLights`), and told once a value of it
lies a hundredth of itself away, or a hundredth of a unit where it is under one, so a slow dimming
is told as its steps add up. A lamp or a glow light is held against the range its light had of late
(`LightOfLate`), kept over two spans of at least 32 frames and half a second. A flicker is thus told
by its first swings, and the probes hold its mean. One that comes on, goes out or moves is told at
once. The scene field takes two meshes that differ in their light alone for one where its cells lend
none of either's, each dark or carried as a glow light (`SceneFieldPlan.SameLight`), so a lamp that
flickers or is switched builds no cell again.

`gi.split_rest on` lets a way that has settled for 128 frames send no rays until its rays may cross
the box of a change or a point comes into view. It is off by default, since a room lit through a
narrow gap comes to rest darker than its probes read it awake.

**The glow lights.**

A small emissive surface is met by few rays, so the 64 that send the most about the eye are carried
as lights (`GlowLights`, `glow.slang`). Each is the box about it, and its light at a place is the
closed form of those faces of the box that look into the open, which `glow_faces.slang` reads from
the field. A pixel works out the light of the four brightest in its reach by its own place and
normal, and takes the share of it let through from the points about it on its own plane
(`gi_split_glow`, `glowGathered`). At `High` where the device traces rays a point finds that share
by four rays to places on the faces, eight where the light is near, turned over each two by two
points. A card its texture's alpha cuts out lets through the part of its faces cut away, a number a
copy read from the part of the texture its mesh shows (`SceneFieldRenderer.CoverOf`). A ray ends
where the parts of the cards it met come together under a level of its own (`meshPassed`), and the
levels lie evenly from 0 to 1, so the rays bring that part of the light between them. Elsewhere the
point marches the field, which holds the whole card as solid. Nothing of either differs from frame
to frame. A pixel with no such point takes the share of the points among the sixteen about it that
stand within a cell of it, those that face as it does before any other (`glowGatheredNear`). With
none so near it marches the field itself, as does every pixel of a surface the depth does not hold
whole.

A ray's hit takes every glow light in its reach by the same form, those under a 32nd of the largest
as one point (`gi.points`). With `gi.march off` the rays take the emitters' own light and no pixel
is lit straight, which flickers where an emitter is no wider than two of the finest spacings.

A light has two reaches (`GlowLights.Reach`). A ray's hit takes it to where its light falls to a
300th of what it gives four cells of the field from it. A pixel and the points about it take it no
further than the eye can see it (`GiLights.glowSeen`), to where its light on a white surface falls
to a 1,024th of white as the screen shows it, and not at all where that lies within the light's own
box. The exposure is the one set, or where it follows the scene twice the one the scene had a few
frames before, read back from the texel it is held in (`BloomRenderer.MostExposure`), and the most
that was set until one is read. The first reach does not follow the exposure, so no store that keeps
light between frames is told of a change as the exposure moves. The light fades to 0 at either
reach, so a lamp grows out of nothing at dusk. A point of the depth that no light reaches says so in
the shares it writes, and a pixel about it takes no light of theirs and marches to none
(`glowGathered`).

**The light swept through the field.**

A second method waits beside the split behind the internal `SetSweptLight`, off by default. It
carries the light from cell to cell of the scene's field along 96 ways, one cascade of the field a
frame from the coarsest to the finest (`gi_sweep.slang`, the module's `rc_sweep.slang`,
`SweepTurns`), with the lamps' light worked out at each cell (`SweepLamps`). A view reads the cells
about each point of its depth. It holds no probes and sends no rays from the view.

**The light in the voxels.**

A third method waits behind the internal `SetVoxelLight`, off by default, which `gi.voxels on` turns
on as a program runs. The still meshes are cut into the cells of seven boxes about the eye, one
within another, the finest with cells a sixteenth of a unit wide and the widest 2,048 units across,
each cell holding the faces that pass through it (`gi_voxel_fill.slang`, `VoxelScene`,
`GpuVoxelStore`). A box follows the eye by regions of 64 cells, and the side that comes in is filled
beside it before it steps (`VoxelBoxes`). Cells of light on the surfaces the eye sees send rays
through that store and keep what they find, and each point of the window's depth takes the light of
the cells about it (`gi_voxel_light.slang`, `GpuVoxelLight`, the module's `rc_voxel_light.slang`).
The rays of a cell leave from four places of its side, so a cell that stands in a groove of a front
is not lit by what the groove alone sees. The point is read by the way of its own face, which the
image of the view's normals holds in its alpha (`facecode.slang`). While the method is on the split
holds no store and none of its passes runs, and no ray is traced through the window's meshes.

A point the store holds no cell of light for takes the light of the points near it that face its
way, and none where there are none (`windowGatheredAbout`). The light from beyond the probes never
stands in for it, so a closed room shows no sky where the store has too few cells.

What moves is not cut into those boxes. A mesh with its look is filled once in a space of its own
when it is first drawn moving, and each place it is drawn at is a copy, which the rays walk through
beside the boxes (`VoxelMovers`, the module's `rc_voxel_copies.slang`). The light about a copy that
moves is found again, by up to 32,768 rays a frame, so a mesh's shade and the light it sends back go
with it. Once a mesh has come to rest and the boxes are filled with it, its copy goes. The cells of
the light on a copy are not those of the store, so in the frame in which one comes or goes the
pixels ask for theirs before all other passes, and they are made and lit in that frame
(`VoxelCopies.Swaps`). While anything moves every pass of the light has work in each frame, so the
light takes longer than in a still world.

A figure that a skeleton bends is cut into parts that go with one bone each, and each part is such a
thing (`VoxelFigures`). The bones are merged up the skeleton into sixteen parts at most, the one
that holds the least area first, so the fingers go with the hand. A triangle whose corners go with
two parts is in the one that most of them go with. In both it would stand twice at rest, and the
light of a cell on the one would end inside of the other. The meshes of one model drawn at one place
are one figure, and figures of one model share the parts, so a crowd fills them once and a walk
fills nothing. The parts are filled as they rest, so a surface between two bones stands where
the one or the other takes it and not where the skin blends the two. A shape that morphs stands as
it rests. So does cloth, or any other mesh whose vertices a program moves itself, until it is
uploaded again.

By night at Bistro's corner the light takes 4.9 ms on the development GPU while one such figure
walks, 5.6 with four and 6.3 with sixteen, where it takes 3.9 with a cube that turns and 1.2 to 1.3
with nothing that moves. Most of what a figure adds goes to its rays and to `gi_voxel_light_renew`,
which tests the cells and their links against the boxes of the parts. The shaded ground about a
figure at rest in a pose holds the light it holds beside a still mesh in that pose, within 3 in 100.
While the figure walks the light comes behind. That ground then holds 0.98 to 1.07 of its light at
three steps of the walk, and up to 96 of some 2,100 small squares of the ground about the figure
hold less than 0.7. Most of those lie where its shade stood 20 to 60 steps before, and there the
lamps' own light is short and the bounced light hardly. Within its shade some squares are too bright
for the same reason.

Each pass of the light is a pipeline of its own, made from the whole of the kernel it stands in, and
the driver takes time and memory by the size of that kernel. So the light has four kernels
(`VoxelLightKernels`), one with the two passes that trace a cell's rays (`CELL_RAYS`), one with the
three that choose a cell's lamps (`CELL_LAMPS`), one with the pixels' pass (`CELL_PIXELS`) and one
with all the others. The passes that send rays, keep the pose of a copy, take that of a cell or ask
what shows at a pixel have a second pipeline, which reads the copies and is made from the same
kernels built once more (`MOVING_COPIES`). Those are asked for once the store is shown and made on
up to three threads of their own, so no frame waits for them and a mesh that moves once they stand
is read from its first step on (`GlobalIlluminationStages.ReadsCopies`). A device that is the
processor itself makes them when a mesh first moves, since the cores that make them draw the frames
too. Until they stand a mesh that begins to move stays in the store where it stood, and the rays
pass through one that moved from the start. With an empty driver cache that takes some 9 seconds and
with a filled one a few frames.

The sun, the sky and up to 256 lamps light the store. A lamp is a point light or a glow light, and
each keeps its place in the module's table from one frame to the next (`VoxelLamps`), since another
lamp at a place counts as one that moved and the light about it is found again. A cell keeps the
names of the lamps that give it the most and how much of each it sees, and draws some of the others
by their share. A pixel takes the glow lights with their shadows from the cells about it, so it
sends no ray to them and the model pass sums none of them. The edge of such a shadow is as wide as a
cell, and what is thinner than a cell or both small and moving casts none. A cell that comes new has
its lamps' light after some hundred frames. A point light's own light stays the model pass's, with
its shadow map, and the cells give what the lit surfaces send on. The spot lights do not light the
store.

The screen's occlusion darkens the bounced light a pixel takes from the cells and leaves the lamps'
light as it is, since the rays to a lamp have met what stands near the point. The two parts come
apart from the cells, so the pixels' pass reads the occlusion's map, darkens the one and adds the
other. A surface cut out by its alpha, as a leaf on a card is, takes both whole. The image of the
view's normals marks such a surface by the sign of its alpha. The model pass then lays the occlusion
over the gathered light no second time (`IIlluminationPasses.OccludesGathered`).

A render target drawn through a camera of its own and each face of a reflection probe take their
light from the same cells, each over its own depth as it is drawn (`RecordVoxelView`). The cells
their points do not find are made in the frame after with the window's. A view's cells are as wide
as the window's would be there, or as a texel of the view's depth where that is wider. The store
keeps 98,304 of them. At Bistro's corner the window takes some 30,000, a target of 960 by 540 pixels
that looks the other way 30,000 more and the faces of a probe 12,000, and the window's own light
stays the same within 1 in 100. The pass of that target takes 0.28 ms of the development GPU, where
the window's takes 0.83 for four times the points, and the rest of the light 0.23 as without it. A
cell that no view reads stays for 128 frames while under three quarters of the store's are taken,
for 48 under seven eighths and for 4 past that, so a target drawn in every 30th frame finds its own
again until the store is nearly full. Where the cells run short those farthest from the window's eye
go first.

The boxes lie about the window's eye, or where the window draws nothing through a camera about the
eye of the first view that does, so a view that stands far off reads coarser cells. Against the
window standing in the same place a target 33 units away holds 0.97 of the light by night and 0.96
by day, eight of ten small squares between 0.86 and 1.08, and one 200 units away 0.66 by night and
1.13 by day, the squares between 0.41 and 2.15. The circular occluders work out the window's
occlusion alone, so where a program has chosen them a target's bounced light differs from the
window's by the occlusion. At the corner by day it holds 0.98 of it in all, and with the horizons in
both the two are the same.

A probe's face is drawn once, and what its points did not find then would stay dark in it. So the
depths of its six faces are drawn first, a face a frame, and given to the light in each frame until
their points find all they ask for, 30 frames at most, and each face is then drawn over a depth of
its own frame (`ModelRenderer.ShowsFaces`). At Bistro's corner they are given for five frames in the
first pass of a capture and for three in the second, and the probe is ready after 33 frames, in
which the light takes 2.4 to 2.7 ms.

The view mirrored in a plane takes its light from the cells as a render target does
(`MirrorRenderer`). Its depth, its occlusion and its gather stand at the mirrored view's own size,
half of the window's each way, and it is kept between frames by the key it takes its lights by. Its
camera's near plane lies along the program's plane, so neither the eye nor the height of the picture
a unit away can be read off its matrix. The eye is the one the frame noted, the height is the
window's, and the way the view looks is read off the matrix without the division by its fourth
number, which is negative where the near plane leans behind the eye.

At Bistro's corner, mirrored in a plane laid over the street, it holds 0.996 of the light a target
at the mirrored eye takes by day and 0.999 by night, 98 of 100 small squares between 0.97 and 1.03.
The window beside it holds the light it has without the plane to 2 parts in 10,000. At 1920 by 1080
its light takes 0.2 ms, its depth and its occlusion 0.36 ms, and the pass that draws it about 0.1 ms
less than it does without them.

The fog takes the light from beyond the probes, and the glow lights do not light it. The window
takes that light too while the store is first filled and after a jump of the eye, and marches to the
glow lights through the scene's field then.

Five things of its picture stand open. By night the light of many lamps lies in blotches of their
colors on walls and floors, faint while the eye rests and far stronger for some frames after a walk.
Dark dashes run along ledges, by day and by night, and a dark smudge can stand under one. Along the
edges of bars and reveals some points find no cell of light of their own width, and take the light
of one four times as wide or of the points about them. And on a mesh that turns among many lamps a
face that has lately turned into view is darker by up to a tenth for some frames, in soft spots. A
mesh whose material shows both its sides shades itself on its curved parts, since a ray that leaves
a face there is stopped by the face beside it. A robot of 43 joints with such a material at Bistro's
corner by night holds 0.66 of the traced light on its own faces, with dark patches on open ones, and
0.62 as a still mesh in the pose. With a material of one side the still mesh holds 0.79. The ground
about the robot's lower half holds 0.78, and 0.77 about the still mesh.

**Reading it.**

`gi.reference` path traces the window's picture through the window's meshes (`gi_reference.slang`,
`BounceReference`), and `gi.compare` and `gi.difference` set a frame against it. Its rays pass a
masked copy where the texture's alpha cuts it out (`faceMet`), so a leaf painted on a card takes the
light that comes between its neighbors. The rays from the points to the glow lights pass it by the
part cut away. The split's other rays, the field and the shapes they are marched through take the
whole card as solid. `gi.split_cause` writes what each point's gather was read by
(`SplitCauses`), and `gi.state` says what runs. The page on [global
illumination](../docs/global-illumination.md) holds the times of every pass and the distance from
the reference at Sponza.

**Where the method stops.**

Each of these stands in the build. The guide's
[Where it falls short](../docs/global-illumination.md#where-it-falls-short) says what each means to a program.

- **The lantern by Sponza's door.** At `High` at 1920 by 1080 Sponza holds 1.027 of its reference's
  light at the first view with its lamps lit, 0.947 at the door and 0.989 in the gallery, and with
  them off 1.045, 0.872 and 0.998. The lantern by the door gives 0.81 of that view's traced light,
  and its panes hold about a hundredth of theirs, for a cause not yet read, where the view around it
  holds 0.99.
- **The bounce rooms.** Of the rows of `BounceRoomsTests` 10 are skipped, since the split reads over
  the bound set there before it, for a cause not yet read (`SplitHolds.OverTheGrid`).
- **Light through leaves.** The field and the solid copies hold a surface that lets light through as
  a solid one, so a ray ends there and the ground under it takes none of the light past it.
- **The mirror way.** The model pass reads the share of the sky along it. For the rest of the way the
  light gathered at the pixel stands in, so a mirror in a room shows no picture of it.
- **The air.** The fog reads the finest probes alone, since a coarser one's light starts past a wall
  near it, and they stand near surfaces, so air far from any scatters the sun's light alone.
- **A wall thinner than a cell.** The field holds it about its middle, and where it stands turned
  from the grid a march can pass it at a slant, so a little of a small lamp's light comes through.
- **What moves.** A moving mesh is held as boxes of its color and its light, and what a ray meets on
  it is a box where the field is marched.
- **Rest.** A room lit through a narrow gap comes to rest under its light awake, so `gi.split_rest`
  stays off.

## 5. Render targets and post processing

The window and every render target are drawn at `Config.Samples` samples a pixel, 2 by default,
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
target the size of the window at the window's samples, cleared to the clear color decoded.

The frame holds linear light carried on past 1, and the composite encodes it once. A see-through
surface leaves the share of the light behind it its alpha says, and a pixel at an edge holds the
mean of its samples' light. The model pass writes its light as it is (§4), the immediate pass
decodes its colors where it draws into the frame (`param(0).y` of `immediate.slang`), and half
floats bring every byte of an opaque color back as it was (`LinearFrameTests`). raylib blends the
encoded colors, so a see-through shape in 3D, or one in 2D drawn before the last 3D shape, differs
from raylib's, and a frame of 2D alone and what is drawn over the scene do not.

A shader of the program's own returns its color encoded wherever it draws. Drawn into the frame,
that color is held to what an eight-bit frame keeps of it before blending, its alpha between 0 and 1
and no channel below 0, light past 1 kept, and then decoded (`ShaderProgram.HeldToEightBits`).
Before each return of the shader's entry point its SPIR-V reads the output back, puts it through
GLSL.std.450's FClamp and the decoding `color.slang` has, and writes it again, whichever way the
shader wrote it. A raylib shader whose gamma correction raises its alpha past 1 so covers what is
behind it whole, as in raylib's frame. A render texture's own formats are left as the program wrote
them.

Where a pass reads the scene's light, bloom, an exposure that follows the scene, the depth of field
or motion blur, or the window's particles,
`hdr_scene` then copies it texel for texel into a half-float image of one sample
(`scene_copy.slang`), the fog laid over it where it is on, writing the scene's resolved depth into
that image's depth, and draws the window's particles over it. Each of those passes reads this image.
`bloom` halves its light five times, down to a thirty-second of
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

`main_pass` draws the composite first, over the whole window, the scene or its copy, with the first
level added at the intensity over the number of levels, tonemapped and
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
composite, and one that copies its scene some 0.01 to 0.02 ms more. `textures_bunnymark` draws no
scene, and `build/raylib-bench/run.sh`'s ramp held 465,168 and 437,806 sprites at sixty frames a
second after against 478,849 before, its runs' spread, and `models_stress`, whose entities go
through the frame now, 646,168 and 584,628 against 615,398. The frame's target takes 44 bytes a
pixel of the GPU's memory at four samples, its multisampled half-float color and the color and the
depth resolved, 16 MB at 800 by 450 and 91 MB at 1920 by 1080, the bloom chain's levels some 3 bytes
a pixel more and the scene's copy 12 where a pass reads it. It draws into the window's own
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
`CameraExtract` keeps the move in `WindowView.Jitter`. The window's depth for the occlusion and
global illumination is drawn through the camera without it, and the sun's cascades
are fitted to that camera, so the light those passes work out holds still under the move, and the
model pass takes the move back out of a pixel's place where it reads them (`screenPlace`, from the
lighting block's `ambientOcclusion.zw`). Once the scene is copied with its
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
seen and not of the light. A second pass copies the result back into the scene's copy, which the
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
nine depths about the point compared (`sunReaches`), turned toward
the eye by Henyey and Greenstein's phase, and by the light from all around, the light up and down of
the split cascades' finest probes about it, each weighed by the share its own rays let through
toward it, where light bounces
and the ambient lights where it does not, times
the fog's extinction there, its density thinning above its height by e every one over its falloff
units. It then sums each column of cells from the eye (`fog_integrate.slang`), each slice's light as
it fades through the slice, as Hillaire sums Frostbite's, so a thick slice gives no more light than
its fog scatters. The copying pass lays the sum over each pixel by its distance (`scene_copy.slang`, the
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
pulled up by one lamp. The first measures the scene's light into a target of 64 by 64, each texel the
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
scene's light and the HDR target's resolved depth unfiltered and working back to the world through the inverse of the window's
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
occlusion, the sun's contact shadows or the split cascades read it, through the shadow pass's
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
radius, as XeGTAO has it. A point met along a slice is put back from the middle of the texel its
depth was taken at, since a mirrored view's depth changes so fast across the picture that a place
half a texel away would lie off the surface. The slices turn by interleaved gradient noise and the
frame's number, and a pass into one of two half-float histories keeps 0.9 of what each texel's point
held the frame before, found through the frame before's view-projection where the depth along the
view there is within 5% of the point's. Two passes then blur it across and down, nine taps each,
weighed by how near each tap's distance from the eye is to the pixel's. Where light does not bounce
the field's occlusion is read too, and where it does it is left out, since the cascades hold what it
closes off,
and in Sponza's door view it took each surface's light 11 to 41% under what the horizons alone leave
and the pattern of nine surfaces of ten further from the reference's (`build/region-pattern.py`).
The lights' set binds the result at binding 9 for the window's view, and the window's lighting
buffer says to read it, so `lit` multiplies its material occlusion, which scales the ambient,
environment and probe light and the light global illumination gathers alone, by the occlusion at
half the fragment's position. A surface cut by its alpha (`cutByAlpha`), as leaves on cards are,
takes the gathered light without it, since the gather's rays have met the cards around it already,
and still darkens what stands beside it. At Bistro's corner at 13:41 a tree of such cards, whose
light all comes from around it, takes 1.6 times the light with the split cascades that it takes
under the occlusion. Where a view is lit by the voxel store the gathered light holds the
occlusion already, over its bounced part alone, and `lit` leaves it out there. In Manor's rooms
Alchemy's term, which the horizons replaced, took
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
illumination at `Low`. A probe's faces are drawn
without it.

Against the path-traced reference with the first face's specular share, `shaders_cornell_box` at
`High` with horizons reaching 0.25 of a unit reads its red wall's light within six pixels of its
edges at 0.930 of its light 24 pixels in or more, as the reference does, where 0.967 without it, its
green wall's at 0.819 where 0.843 and the reference's 0.816, and its back wall's at 1.079 where
1.117 and the reference's 1.084, its floor's at 0.866 as before and as the reference's, each wall's
light 1 to 5% lower, and with horizons reaching 0.5 the red wall's reads 0.892, past the
reference's. In `scenes_sponza`'s door view at 15:00, whose surfaces read 21 to 69% under the
reference without it, the spread of the frame's light over the reference's, each smoothed within its
surface and its level divided out, narrows on nine of its ten largest surfaces by 0.4 to 11%, block
1's underside from 0.498 to 0.444, and each surface's level falls 4 to 15%
(`build/region-pattern.py` on what `gi.compare` writes). `scenes_sponza` turns it on at a radius of
0.5, four of its field's cells. At 1920 by 1080 at `High` it takes `ambient_occlusion` 0.220 ms of
the GPU in the door view and 0.235 in the nave's, where the sun's contact shadows alone take 0.154
and 0.170 and Alchemy's term with the field's occlusion took 0.275 and 0.314, three runs of each
within 0.002 (`./e3d command profile`).

How high the picture is a unit from the eye is measured from the eye the frame noted
(`AmbientOcclusionRenderer.HeightPerUnit`), so the horizons reach as far as the radius says at any
angle and any near plane, and the light under a surface spreads as far as its material says. Against
the trace at Bistro's corner, over squares of four pixels at 1920 by 1080, the window by its
horizons stands off the trace's light by 0.068 of it by day with a radius of 0.25 and by 0.071 with
0.5 where the split cascades light it, and by 0.073 and 0.074 where the voxels do. By night it
stands off by 0.329 and 0.332 and by 0.324 and 0.325. A render target, the mirrored view and
Sponza's nave stand off alike with both, to 0.002. So the radius that suits is about half the size
of what stands close together, and it is half a unit unless set.

A material's `SubsurfaceRadius` scatters its diffuse light under its surface over the window's
frame, as Jimenez's separable screen-space scattering does (`SubsurfaceRenderer`). The material's
profile, the share of the radius each color travels and the radius, keys its batches, so a batch
holds one, and once the scene is copied the window's batches that scatter, opaque or masked and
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
model pass where it is built though light does not bounce. A fragment is kept only where the scene's
depth, its first sample's, lies
within two pixels' change of its own, so a marked surface hidden by another leaves its pixels
unmarked. `subsurface_blur.slang` then spreads that light, with the light that came through,
across into an image of its own and down onto the scene's copy, seventeen taps each way out to the radius, each color by a Gaussian a third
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
past the curve's knee, which the window bends after blending and a render texture before, and for a
see-through surface, which the window blends on linear light and a render texture on encoded color.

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
| The air's light scattered twice or more (the Atmosphere module's `SkyLane.cs`) | Sébastien Hillaire, "A Scalable and Production Ready Sky and Atmosphere Rendering Technique", EGSR 2020 |
| The fog's light summed as it fades through a slice (`fog_integrate.slang`) | Sébastien Hillaire, "Physically Based and Unified Volumetric Rendering in Frostbite", SIGGRAPH 2015 |
| The circular occluders (`CircularOccluders`, `Shaders/cortao/`) | Daniel Isheden's CORTAO, https://github.com/theagentd/CORTAO, taken at its commit 420b168 (THIRD-PARTY-NOTICES.md) |
| The moon's face (`sky.slang`, `Shaders/moon/near_side.png`) | NASA's Scientific Visualization Studio, "CGI Moon Kit", https://svs.gsfc.nasa.gov/4720/ (THIRD-PARTY-NOTICES.md) |
| The tonemapping reference pictures under `3DEngine.Tests/Rendering/References/tonemapping` | BevyCSharp's `BevyCSharp.Tests/references/tonemapping` at its commit 64ec311, drawn by Bevy 0.19.1 |

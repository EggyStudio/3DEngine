# Materials, light and shadows

A model's look comes from its material, which says what color its surface is and how it takes
light, and from the lights of the world, which may cast shadows. The surface follows glTF's
metallic-roughness model, so a model exported from Blender looks as it did there.

## A material

Each mesh of a model is drawn with a `ModelMaterial` from `model.Materials`. A material is a color
and a texture, which multiply each other, and how metallic and how rough the surface is. The
`models_skybox` example draws four spheres from a mirror to chalk:

```csharp
// Spheres from mirror to chalk, which reflect the sky drawn behind them.
var sphere = LoadModelFromMesh(GenMeshSphere(0.8f, 32, 32));
// ...
for (int i = 0; i < 4; i++)
{
    sphere.Materials[0] = new ModelMaterial(new Color(230, 230, 235)) { Metallic = i < 2 ? 1 : 0, Roughness = 0.05f + i * 0.3f };
    DrawModel(sphere, new Vector3(-3 + i * 2, 0.5f, 0), 1, Color.White);
}
```

`Metallic` is 0 for plastic, stone and wood and 1 for bare metal, and `Roughness` is 0 for a mirror
and 1 for chalk, 0.5 unless set. A metal takes the color of what it reflects, tinted by its own,
and a rough surface spreads its highlight wide and dim. The tint a draw call gives multiplies the
material's color, so one model is drawn in several colors without a material each.

A material is a value, so a material set before a draw is the one that draw uses, which is how one
sphere above is drawn four ways in a frame.

A material of a model file has its `Name` there, and two of a file stay apart even where they hold
the same values, so a game finds one and changes it alone:

<!-- compiled with:
Model house = default;
-->
```csharp
int door = Array.FindIndex(house.Materials, material => material.Name == "door");
house.Materials[door].Color = Color.Red;
```

## Maps

A material from a file usually carries maps, images that vary the surface across it. A program
sets them on a material of its own the same way.

| Property | Holds |
|---|---|
| `Texture` | The color, in sRGB |
| `NormalMap` and `NormalScale` | Bumps that light falls across, tangent space with up toward the top of the image |
| `MetallicRoughnessMap` | Roughness in green and metallic in blue, as glTF packs them, multiplying the two values |
| `OcclusionMap` and `OcclusionStrength` | Creases, darkening the light from all around |
| `EmissiveMap` | Where the surface emits its `Emissive` color |

```csharp
var crate = LoadModelFromMesh(GenMeshCube(1, 1, 1));
crate.Materials[0].Texture = LoadTexture("resources/crate.png");
crate.Materials[0].NormalMap = LoadTexture("resources/crate_normal.png");
```

A default texture in a map's place means none.

## Emissive and see-through surfaces

`Emissive` is the color a surface emits whatever lights it, as a screen, a lamp's
bulb or lava, with `EmissiveIntensity` to brighten it. It shows with no light at all, and lights
nothing else, so a lamp is an emissive model with a light placed inside it.

<!-- compiled with:
Model lamp = default;
-->
```csharp
lamp.Materials[0] = new ModelMaterial(Color.White) { Emissive = new Color(255, 200, 120), EmissiveIntensity = 2 };
```

`EmissiveIntensity` is a plain strength at the frame's full scale, 1 the color as the frame's
white whatever the camera. `EmissiveLuminance` is a physical one, the color's luminance in candelas
a square meter, seen through the camera `SetCameraExposure` sets as a light given in lux or
candelas is and in place of the plain strength, so a lamp's glass of 500 glows faintly beside
sunlit stone and lights the street once the camera is exposed for the night. `scenes_bistro` reads
its scene's emission so, as BevyCSharp reads the same pack's.

Light past white shows as white until bloom spreads it into the pixels around it, as a bright
light spreads through a lens. `SetBloom(intensity, threshold)` turns it on, 0 turns it off, which it
is by default, and the threshold, 1 unless given, is how bright a pixel has to be to bloom, so a
surface lit no brighter than white stays sharp. Text and shapes drawn after `EndMode3D` go on top
untouched. `shaders_bloom` runs it, with B turning it off and on. An emissive orb or a bulb casts a
shadow like any surface unless its material's `CastsShadows` is false, as `games/Summit`'s orbs'
are. A material's `BouncesLight`, true unless set, says whether global illumination holds the
surface, and a mesh with it false casts its shadow all the same, as
[The scene as a distance field](#the-scene-as-a-distance-field) says. A game that draws only what
its view can see, as the voxel game leaves out the rock over a cave, draws what it leaves out
between the view and the sun through a material with `ShadowOnly` set, which casts the shadow and
is seen nowhere, so the sun stays off the cave's floor. The scene's field holds it as any other
surface, since rock blocks light whether it is drawn or not, so the sky's light stays off the floor
too.

```csharp
SetBloom(0.8f);
```

`SetBloomKind(BloomKind.Scattered)` spreads the bloom as Unity's HDRP spreads it instead, each
level of its chain giving a share of its place to the wider level below, over as many levels as
halve the window to about 4 pixels, and `SetBloomScatter(scatter)` sets how far, from 0 for a tight
glow to 1 for a wide haze, 0.5 unless set. Its threshold is then measured on the light after the
exposure, the one that follows the scene too, and its intensity is the share of the light past the
threshold that the spread light takes the place of, so the frame keeps the light it had where the
engine's bloom adds to it. The threshold is in linear light, 1 for white. HDRP gives its intensity
`i` on a scale of powers of 2, which is 2 to the `i` less 1 here, and its threshold in sRGB, which is
decoded to linear light, and its scatter is this one, so the Sponza example sets its HDRP scene's
intensity of 0.25, threshold of 0.333 and scatter of 0.7 as:

```csharp
SetBloom(0.189f, 0.0907f);
SetBloomKind(BloomKind.Scattered);
SetBloomScatter(0.7f);
```

A material's `AlphaMode` says what the alpha of its color and texture does.

| Mode | Draws |
|---|---|
| `MaterialAlphaMode.Blend` | The surface laid over what is behind it, by its alpha, the default |
| `MaterialAlphaMode.Mask` | Solid where alpha is at least `AlphaCutoff` and nothing where it is below, as leaves and fences need |
| `MaterialAlphaMode.Opaque` | Solid everywhere, alpha ignored |

Leaves far away stay apart from each other, since a masked texture's alpha is read two of its smaller
levels finer than its color.

`DoubleSided` is false unless set, as raylib draws only a face's front, so a leaf or a flag that
shows from behind sets it, and a glTF file says for each of its materials. A see-through mesh with
both sides shows its far side through its near one, as a bottle or a lantern's glass does, since its
back faces are drawn before its front ones. Copies of it share one draw, in which each is drawn by
one side and then by the other and costs the vertices of two, so draw leaves with hard edges with
`MaterialAlphaMode.Mask`, which draws each once. With a shader of the program's own each copy takes
two draws, since that shader can't be told to leave a side out. Panes that lie one behind the other
and face the same way are drawn in the order the mesh lists them, and a near one listed first hides
the far one, so give each a mesh of its own and draw the farthest first.

## Light under the surface

Skin, wax, marble, milk and a leaf let light in, and it leaves them a little way from where it
entered, so the line between their lit and shadowed sides is soft and takes the color that travels
farthest under them, red in skin. `SubsurfaceRadius` is how far that light travels, in world units,
0 for none by default, and `SubsurfaceColor` how far each of red, green and blue goes, as a share
of the radius, white for all alike:

<!-- compiled with:
Model head = default;
-->
```csharp
head.Materials[0] = head.Materials[0] with { SubsurfaceRadius = 0.01f, SubsurfaceColor = new Color(255, 90, 60) };  // skin, a centimeter
```

The light such a surface scatters diffusely is spread over the window's frame, across and then down,
as far as each color travels at the surface's distance from the eye, and the light it reflects stays
sharp. A thin part lit from behind, an ear, a leaf, a candle's rim, shows on its front the light
that comes through it, less the thicker the part and the farther each color must travel, red
farthest. The thickness toward a light is read from the light's own shadow map where it casts
shadows, the sun's, a spot light's or a point light's, and toward a lamp with none from the scene's
distance field where `SetSceneField` builds one with cells half the material's reach, three times
its radius, or finer. `SubsurfaceThickness` says how thick the material's parts are at most, in
world units, which caps what the field or the map measured and stands in where neither can say, as
for a leaf drawn as one sheet, which the field holds a cell thick, and a lamp that casts no shadow
where the field is coarse. A glTF file's `KHR_materials_volume` thickness sets it. A pixel of any
other surface is left as it was, and the light does not cross from a near surface to one behind it.
A render texture and a reflection probe's faces draw the surface without it, and so does a material
with a shader of its own or one laid over by alpha. `SetSubsurfaceQuality` sets how finely it is
spread, and `shaders_subsurface` shows wax, skin, marble and a leaf, S turning it off and Q stepping
through the qualities. On the development machine's laptop GPU, with the frame rate unlimited, the
HDR frame's pass in `games/Manor` at 1280 by 720, every one of its 172 materials scattering over 5
cm, takes this, as `./e3d command profile` gives `hdr_scene`, and `shaders_subsurface` some 0.1 ms
more than with none at each.

| Quality | Spread | `hdr_scene` |
|---|---|---|
| None scattering | | 0.47 ms |
| `Low` | half the window's size, nine taps a way | 0.72 ms |
| `Medium` | the window's size, nine taps | 1.14 ms |
| `High`, by default | the window's size, seventeen taps | 1.24 ms |

A mesh entity's `Material` has the same `SubsurfaceRadius`, `SubsurfaceColor` and
`SubsurfaceThickness`, the color's shares from 0 to 1.

## Effects over the frame

Besides bloom, nine effects change how the scene is shown, each set by one call and each off until
set. The scene is drawn into a frame that holds light past white whether or not any is on, and one
pass brings that frame into the window, bending the light past white under it with the curve, so a
scene, and a shader of a program's own drawn in it, look the same whichever effects are on, but for
what each effect changes. What is drawn after `EndMode3D`, text, shapes and ImGui, goes over the
result untouched.

That frame and its pass cost some 0.02 to 0.035 ms of the development machine's laptop GPU with
every effect off, as `./e3d command profile` gives the GPU's time for `hdr_scene` and `main_pass`
with the frame rate unlimited, 0.082 ms where the models drawn straight into the window took 0.047
in `shaders_bloom` with its bloom off at 800 by 450. Bloom's chain adds about 0.03 ms (`bloom`).
Bloom, an exposure that follows the scene, the depth of field, motion blur, global illumination and
particles read the scene's light, and the frame is decoded for them once, about 0.02 ms more. The
frame takes 44 bytes a pixel of the GPU's memory at four samples, drawing into the window's own
multisampled depth, 16 MB at 800 by 450 and 91 MB at 1920 by 1080, where `nvidia-smi` gave
`shaders_bloom` 96 MiB more with it than with no such frame, its bloom chain's levels in that. A
frame of 2D alone, as `textures_bunnymark` draws, draws none of it.

| Call | What it does |
|---|---|
| `SetExposure(1.5f)` | Scales the scene's light before its curve, brighter above 1 and dimmer below |
| `SetAutoExposure(true)` | Makes the exposure follow the scene as an eye adapts, between a quarter and four times unless bounds are given |
| `SetAutoExposureEv100(-1, 14)` | Bounds it by the scenes it meters, the darkest and the brightest by their exposure values at ISO 100, against the camera's |
| `SetAutoExposureMetering(ExposureMetering.CenterWeighted, -0.79f)` | Weighs the picture it measures, the whole of it or its middle, and moves it by stops from a mid gray |
| `SetAutoExposureSpeeds(3, 1)` | Moves the exposure at a speed of its own where the scene brightens and where it darkens |
| `SetAutoExposureHistogram(0.4f, 0.9f)` | Measures only the light between the darkest 40% and the brightest 10% of the picture |
| `SetTonemap(Tonemap.AgX)` | The curve that brings light past white under it, the engine's own, which leaves colors under 0.9 as they are, Narkowicz's fit of ACES, `Aces`, a cut at 1, `Clamp`, or one of the eight Bevy offers, below |
| `SetHighlightKnee(0.8f, 1)` | Has the engine's own curve bend each channel past the knee toward 1 on its own, so a light bright in every channel goes toward white as a camera's film and a path-traced reference take it, on at 0.8 unless set and off at a strength of 0, colors under the knee shown as they are. The clear behind a lit 3D scene is bent with it where it is brighter than about 231, white to 247, and `Tonemap.Clamp` shows it as it was given |
| `SetTonemapCurve(0.9f, 1.3f, 1.05f, 1)` | A curve set by four numbers, as the BSL shader draws it, below |
| `SetTonemapShader(curve)` | Draws a shader of the program's own in the curve's place, below |
| `SetTonemapLookup("resources/agx_powerful.ktx2")` | Looks the light up in a table read from a file, as Unity's HDRP does, below |
| `SetLiftGammaGain(lift, gamma, gain)` | Lifts the shadows, bends the middle and gains the highlights before the curve, as HDRP's trackballs do, by colors or by three numbers, below |
| `SetColorGrading(1.1f, 0.8f, new Color(255, 240, 220))` | Contrast, saturation and a tint, 1, 1 and white leaving it as it is |
| `SetVignette(0.4f)` | Darkens toward the corners, from half the way out unless a radius is given |
| `SetFxaa(true)` | Smooths the jagged edges multisampling leaves, inside a surface and of thin lines |
| `SetTemporalAntialiasing(true)` | Moves the camera by a part of a pixel each frame and blends the frames, which smooths edges, highlights and the noise of global illumination, a little softer where the picture moves |
| `SetDither(false)` | Turns off the fine grain of blue noise that keeps a slow gradient in the dark from falling in bands a level apart, which leaves the bands; on unless set |
| `SetDitherStrength(1)` | How strong that grain is, from 0 to 1, a half unless set. A half is the calmest grain that leaves no band, 1 a grain two levels wide that strays as much at every level, and under a half the bands begin to come back, none at 0 |
| `SetDepthOfField(8, 2, 0.02f)` | Keeps what is 8 units from the camera sharp and blurs what is nearer or farther, to its widest 2 units either side |
| `SetMotionBlur(0.5f)` | Smears the picture along the way the camera moved since the frame before, as a film camera's shutter does |

The eight curves Bevy offers are choices too, named as Bevy names them and drawn as Bevy draws them,
so a picture tonemapped here is the one a Bevy game draws.

| Curve | Draws |
|---|---|
| `Tonemap.None` | No curve, each channel cut at 1, as `Clamp` does |
| `Tonemap.Reinhard` | Each channel over one plus itself, its hues shifting as they brighten |
| `Tonemap.ReinhardLuminance` | The color over one plus its luminance, which keeps a bright color's hue better |
| `Tonemap.AcesFitted` | Stephen Hill's fit of ACES, film-like and high in contrast, a bright red turning orange |
| `Tonemap.AgX` | Troy Sobotka's AgX, neutral and a little desaturated |
| `Tonemap.SomewhatBoring` | Tomasz Stachowiak's plain transform, to judge the others against |
| `Tonemap.TonyMcMapface` | Tomasz Stachowiak's, Bevy's default, neutral and keeping saturation in the highlights |
| `Tonemap.BlenderFilmic` | Blender's filmic view transform, to match a render made there |

AgX, Tony McMapface and Blender's filmic look the light up in Bevy's own tables, 3D textures read
the first time their curve is chosen. Reading one takes 0.4 ms of the CPU for AgX's, 1.6 for Tony
McMapface's and 2.4 for Blender's, the best of five reads warm, and they hold 256 KB, 432 KB and 2
MB of the GPU's memory. Looking the light up costs the pass that brings the frame into the window
about 0.002 ms more on the development machine's laptop GPU at 800 by 450, 0.015 ms against 0.013 to
0.014 for the engine's curve, as `./e3d command profile` gives `main_pass` in `shaders_bloom`.

`SetTonemapCurve(exposure, white, lower, upper)` chooses `Tonemap.Curve`, a curve set by four
numbers as the BSL shader draws it, which Complementary's shaders for Minecraft grade a frame by:
the light times its exposure, then c / (c^w + 1)^(1/w) with w the white curve, then c to the power
of the lower curve in the darks and the upper in the lights, mixed by c's square root, shown with a
gamma of 2.2, so the value the curve gives is the value the window shows. `SetTonemap(Tonemap.Curve)`
alone draws the shader's defaults, 1.4, 2, 1.2 and 1.5. The shader's saturation is
`SetColorGrading`'s, which works in linear light where the shader works on the value shown, so the
same number reads a little apart:

```csharp
SetTonemapCurve(0.9f, 1.3f, 1.05f, 1);
SetColorGrading(1, 1.05f, Color.White);
```

For a curve no setting gives, `SetTonemapShader(shader)` draws a shader of the program's own in the
curve's place, over a triangle covering the window. It imports `frame`, takes a `FullscreenOutput`,
and reads its input through `frameLight(uv)`, the scene's linear light with the bloom added and
times the exposure, and returns its output through `frameShown(color, uv)`, which grades, encodes
and vignettes a linear color under 1 as the window shows every curve's. Its own uniforms and
textures are set as any shader's are, and reach the frames drawn after them:

```slang
import frame;

uniform float strength;

[shader("fragment")]
float4 fragmentMain(FullscreenOutput input) : SV_Target
{
    float3 light = frameLight(input.uv);
    return frameShown(light / (1.0 + light) * strength, input.uv);
}
```

```csharp
var curve = LoadShader("resources/shaders/curve.slang");
SetShaderValue(curve, GetShaderLocation(curve, "strength"), 0.9f);
SetTonemapShader(curve);
```

`SetTonemapShader(default)` gives the chosen curve back, as unloading the shader does.

A frame graded in Unity's HDRP is matched by three calls. `SetTonemapLookup(fileName, share)` reads
a table from a KTX2 file and chooses `Tonemap.Lookup`, which looks the light up as HDRP's external
tonemapping does, encoded as ARRI's LogC for an exposure index of 1000, which takes 0 to about 55
into the table, the table giving linear light, of which `share` takes the light's place.
`build/unity-lut.py` writes such a file from the strip of squares an HDRP table is drawn as, an EXR
of 1024 by 32 for a table 32 a side, through ImageMagick. `SetLiftGammaGain(lift, gamma, gain)`
grades the light before the curve as HDRP's lift, gamma and gain trackballs do, each a color in x,
y and z, white for none, and an offset in w, 0 for none, or with three numbers, the offsets of
white trackballs, which move the light brighter with no hue. The light is multiplied by the gain,
has the lift added and is raised to one over the gamma, each worked out as HDRP works it out, so a
gamma of 0.225 raises the light to 1 over 1.225. The Sponza example grades as its HDRP scene's
profile does, by the AgX Powerful look from the Tonemaps package of Unity Essentials, written to
`resources/agx_powerful.ktx2`:

```csharp
SetTonemapLookup("resources/agx_powerful.ktx2");
SetLiftGammaGain(0, 0.225f, 0);
```

The `shaders_bloom` example gives each a key:

<!-- compiled with:
Tonemap curve = default;
bool vignette = false, graded = false, fxaa = false, bright = false, focus = false, blur = false;
-->
```csharp
if (IsKeyPressed(Key.T)) SetTonemap(curve = (Tonemap)(((int)curve + 1) % Enum.GetValues<Tonemap>().Length));
if (IsKeyPressed(Key.V)) SetVignette((vignette = !vignette) ? 0.6f : 0);
if (IsKeyPressed(Key.G)) SetColorGrading(1, (graded = !graded) ? 0.3f : 1, graded ? new Color(255, 225, 190) : Color.White);
if (IsKeyPressed(Key.F)) SetFxaa(fxaa = !fxaa);
if (IsKeyPressed(Key.E)) SetExposure((bright = !bright) ? 1.8f : 1);
// ...
if (IsKeyPressed(Key.D)) SetDepthOfField(8.3f, 2, (focus = !focus) ? 0.025f : 0);
if (IsKeyPressed(Key.M)) SetMotionBlur((blur = !blur) ? 0.6f : 0);
```

The depth of field and motion blur work from the depth of what is drawn inside `BeginMode3D`, so the
text and interface drawn after stay sharp. `SetMotionBlur(amount)` knows the camera's movement
alone, so a thing moving past a still camera stays sharp, and `SetMotionBlur(amount, objects: true)`
blurs each mesh entity along its own movement too, read from where its transform put it the frame
before. A model drawn with `DrawModel` has no frame before to read and blurs by the camera's
movement, and so do a skinned mesh's limbs, which move its vertices rather than its transform.

An exposure that follows the scene brings a dim room up and a sunlit field down, over a second or
so, as an eye does, and `SetExposure` then multiplies what it chooses. The `shaders_auto_exposure`
example rides a camera out of a tunnel lit by a few lamps into a field in the sun and back:

```csharp
SetAutoExposure(true, min: 0.3f, max: 6, speed: 1.5f);
```

The field is dazzling for a moment on the way out, and the tunnel dark on the way back in, until the
exposure catches up. `SetAutoExposureMetering` says how it reads the picture, the whole of it with
its middle counting four times as much as its edges, the default, or center-weighted, falling away
as a bell curve a fifth of the picture wide, so a bright sky at the edges moves it little, and the
stops it moves the picture by from a mid gray, -0.79 metering as a camera's reflected light meter
does and as HDRP's automatic exposure does with its calibration of 12.5. `SetAutoExposureSpeeds`
moves the exposure toward a brighter scene and toward a darker one at speeds of their own, as HDRP's
3 and 1 do, and `SetAutoExposureHistogram(low, high)` measures only the light between those shares
of the picture's weighted light, counted from the darkest, as HDRP's histogram metering does, so a
bright sky in the brightest tenth or deep shade in the darkest fifth leaves the exposure alone.

Each effect is read back as its setter left it, by `GetTonemap`, `GetTonemapCurve`,
`GetTonemapLookup`, `GetTonemapShader`, `GetExposure`, `GetAutoExposure`, `GetAutoExposureEv100`,
`GetAutoExposureMetering`, `GetAutoExposureSpeeds`, `GetAutoExposureHistogram`,
`GetColorGrading`, `GetLiftGammaGain`, `GetVignette`, `IsFxaaEnabled`,
`IsTemporalAntialiasingEnabled`, `GetDepthOfField`, `GetMotionBlur`, `GetBloom`, `GetBloomKind`
and `GetBloomScatter`, those of several values as a tuple named as the
setter's arguments are. `DrawPostProcessWindow()`, called between `BeginDrawing`
and `EndDrawing` as any ImGui window is, shows every one of them in a window of its own, a choice of
the curve with a slider for each number of the one set by them, a slider or a check for the rest,
each calling its setter at once, so the picture is tuned while it is looked at:

<!-- compiled with:
bool showEffects = false;
-->
```csharp
if (IsKeyPressed(Key.F7)) showEffects = !showEffects;
// ...
if (showEffects) DrawPostProcessWindow();
var (contrast, saturation, tint) = GetColorGrading();
```

## Lights

A world with no lights draws its models unlit, their color and texture as they are, as raylib
draws them, with a material's emission. The first light a program makes turns lighting
on, and a scene that should look lit from the start makes one, often a sun and a little light
from all around:

```csharp
CreateDirectionalLight(new Vector3(-0.4f, -1, -0.3f), Color.White, 0.65f);
SetAmbientLight(Color.White, 0.35f);
```

There are four kinds.

| Call | Lights |
|---|---|
| `CreateDirectionalLight(direction, color, intensity)` | From far away along a direction, as the sun |
| `CreatePointLight(position, color, intensity, range)` | Every way from a point, fading with distance, as a lamp |
| `CreateSpotLight(position, direction, color, intensity, inner, outer, range)` | A cone from a point, as a torch |
| `SetAmbientLight(color, intensity)` | Everything alike from all around, as the sky's light in shade |

Each returns a handle the program moves, turns or recolors later with `SetLightPosition`,
`SetLightDirection` and `SetLightColor`, and removes with `UnloadLight`. A point or spot light's
range is where its light comes smoothly to nothing, and 0 lets it reach every distance. Up to 16
lights light a frame.

The `shaders_shadowmap` example lights its scene with a dim sun and a lamp that circles between
pillars:

<!-- compiled with:
float t = 0;
-->
```csharp
// A dim sun for the shape of things, and a lamp circling between pillars, both casting
// shadows. Space turns the lamp's shadows off and on.
CreateDirectionalLight(Vector3.Normalize(new Vector3(-0.4f, -1, -0.3f)), new Color(120, 140, 170), 0.6f, castsShadows: true);
var lamp = CreatePointLight(new Vector3(0, 1.5f, 0), new Color(255, 200, 140), 12, castsShadows: true);
var shadows = true;
// ...
var lampAt = new Vector3(MathF.Cos(t * 0.6f) * 2.2f, 1.5f, MathF.Sin(t * 0.6f) * 2.2f);
SetLightPosition(lamp, lampAt);
if (IsKeyPressed(Key.Space)) SetLightCastsShadows(lamp, shadows = !shadows);
```

A light's color times its intensity is how bright a white surface facing it looks, so a sun of
intensity 1 lights white as white, and a lamp is brighter near it and dimmer away.

### Lights in physical units

A light may be given in the units a photographer or a lighting plan uses instead, a sun in lux, a
lamp in lumens or candelas, and the day sky's sun and sky in lux, all seen through a camera set as
one is, by its ISO, its shutter's time and its aperture:

```csharp
var sun = CreateDirectionalLight(new Vector3(-0.4f, -1, -0.3f), ColorFromTemperature(5600), castsShadows: true);
SetLightIlluminance(sun, 100_000);
var bulb = CreatePointLight(new Vector3(0, 2, 0), ColorFromTemperature(2700));
SetLightLuminousFlux(bulb, 800);
SetCameraExposure(100, 1 / 125f, 16);
```

| Call | Takes |
|---|---|
| `SetLightIlluminance(light, lux)` | A sun's lux on a surface facing it, about 100,000 at noon |
| `SetLightLuminousFlux(light, lumens)` | A lamp's lumens in all, over its sphere or its spot's cone, about 800 for a 60 watt bulb |
| `SetLightLuminousIntensity(light, candela)` | A lamp's candelas along its axis |
| `SetSkyDay(new SkyDay { SunIlluminance, SkyIlluminance })` | The day sky's sun's lux and its sky's on a level floor at noon, a clear sky giving 15,000 to 25,000 |
| `SetSkyDay(new SkyDay { Atmosphere = Atmosphere.Air.Earth })` | The air the day sky's sun and moon come through, as the Atmosphere module models it, their lux and color at the ground by their height and the sky's lux the air's |
| `SetCameraExposure(iso, shutterSeconds, aperture)` | The camera they are seen through, EV 15, a sunny day's, until set |
| `ColorFromTemperature(kelvin)` | A light's color from its temperature, 2,700 a lamp's warm white and 5,600 the sun's at midday |
| `SrgbToLinear(value)`, `LinearToSrgb(value)` | A channel between sRGB, as a color's channel over 255 is stored, and its light, by the sRGB curve, and `ColorToLinear(color)` and `ColorFromLinear(light)` the same for a color, its alpha as it is, so a threshold given in sRGB is decoded once rather than by a gamma of 2.2 |

The camera's exposure value at ISO 100 is log2 of the f-number squared over the shutter's time,
less log2 of the ISO over 100, and a white surface reads 1 at 1.2 times 2 to that many candelas a
square meter, so a sun of 97,050 lux seen at ISO 200, 1/200 s and f/16, EV 14.64, lights white as
white. The color gives the light its hue alone. A light given a plain intensity, by its creation or
by `SetLightColor`, is not seen through the camera, so plain lights and `SetExposure` keep their
meaning, and `SetExposure` and `SetAutoExposure` multiply what the camera gives, auto exposure
between 1/8 and 8 keeping it within three stops, or `SetAutoExposureEv100(lowest, highest)` bounding
it by the scenes it meters in the camera's own units. `scenes_sponza` lights Intel's Sponza so,
metering each view between EV -1 and 14 as it is played and holding the camera at ISO 200, 1/200 s and f/16
where M is pressed.

## Shadows

A light made with `castsShadows: true`, or turned on later with `SetLightCastsShadows`, darkens what
other models hide from it. The first directional light that casts shadows casts the sun's, out to
150 units from the camera and sharpest near it, and a low sun's long shadows are cast whole, a tree
at the far end of the field shadowing the ground at the camera's feet. `SetShadowDistance` brings
that in for a small scene, which sharpens it, or out for a wide one. Ten spot lights and twelve
point lights that cast shadows cast theirs too, a point light's all around it, those a camera sees
first, the window's or a render texture's, and then those whose light reaches a camera brightest,
weighed by how much of its picture each lights, so a level of a dozen torches shadows each and a
lamp lighting a wall across the view keeps its shadows over a brighter one lighting a corner. The
ones that matter most get the sharpest shadows. Past four, the first two spot lights and the first
four point lights keep their texels, and the rest share theirs at half the width.

Past the shadow distance the sun's shadows go on to the camera's far plane through a fill, one more
drawing of the scene's depth at the shadow map's tile size. Its texels are meters wide where the land
it covers is a few pixels of the picture, so hills and towers far off cast their shadows and the
ground beyond the distance is not lit whole from a line on. It is on by default, and the cascades'
count leaves it out. `SetShadowFill(false)` saves its drawing in a program whose view ends near the
shadow distance, indoors or in fog. The fill leaves out the casters in the middle of the last
cascade, which no surface reads it at, on a frame where every surface any view draws lies within
the last cascade's depth there, so a view the cascades hold costs the fill little.

A render texture that draws models through a camera of its own, as each half of a split screen,
has the sun's cascades fitted to its camera, and views whose cameras are near enough share one set
fitted to all of them, drawn once, where the shared first cascade's texels are no more than a
quarter wider than each view's own, so each reads its shadows as it would alone. The two views of
`games/Sumo`, facing each other across the ring, share theirs, and its render textures take 0.35 to
0.37 ms of the GPU where they took 0.45, as `./e3d command profile` gives `targets`, a shared view
differing from itself drawn alone at a quarter of a percent of its pixels, along its shadows' edges.

`SetShadowMapSize` sets how many texels wide each tile of the shadow map is, 2048 unless set, which
is the shadow quality a game's settings offer. A size of 4096 sharpens every shadow at four times
the memory, and 1024 softens them for a slower machine.

`SetShadowSoftness` gives the sun a width across, in degrees, 0 unless set, so its shadow's edge
softens with the distance from what casts it, sharp where a pole meets the ground and soft where the
shadow of its tip falls, as a low sun's long shadows look:

```csharp
SetShadowSoftness(2);
```

The sun seen from the earth is 0.53 degrees across, and a hazy evening sun looks wider. Each point
the sun's shadow map holds looks for what shades it and takes the light over the width the sun
spreads to at that height, held to 24 of a cascade's texels either side, so past that a cascade's
shadow is as soft as it gets. The spot and point lights' shadows and the contact shadows keep their
edges. On the development machine's GPU the voxel game's cherry grove at 1920 by 1080 takes 0.7 to
1.2 ms more of the scene pass with the sun given a width, the same at 0.53 degrees and at 3, and
with none it costs nothing.

A masked material casts the shadow of what it keeps, the light passing through its holes, and a
blended one a shadow as dark as it is opaque. A surface drawn with a shader of the program's own is
cut the same way, at the texture coordinate its vertex stage gives, or by its own `shadowMain`, as
[Moving vertices](shaders-and-compute.md#moving-vertices) shows.

Shapes drawn with `DrawCube` and the others cast no shadow, and models do. The shadow map example
draws its lamp as a shape for that reason, since a model around the lamp would shadow everything
from it:

<!-- compiled with:
Vector3 lampAt = default;
-->
```csharp
// Drawn as a shape rather than a model, since a model around the lamp would shadow
// everything from it.
DrawSphere(lampAt, 0.12f, new Color(255, 230, 190));
```

With global illumination on, the light such a lamp sends round a room passes a closed model around
it that is up to about 0.4 of a unit wide, and one 0.6 wide or wider hides most of it or all, as
[Where it falls short](global-illumination.md#where-it-falls-short) says.

## Light from a sky

`SetEnvironmentMap` lights models from every side by a sky image, so a smooth surface reflects the
sky and a rough one takes its colors. The
[Models and animation](models-and-animation.md#a-sky-around-the-world) page loads one. With a map
set models are lit by it, whether or not there are lights.

The map's intensity scales its light and the sky `DrawSkybox` draws alike. `SetEnvironmentLight`
sets the light on the scene apart from the sky, a share of it and a tint, 1 and white unless set,
so a scene takes a third of its sky's light under a sky drawn as bright as ever, or a whiter light
than the sky, and keeps them through a change of map:

```csharp
SetEnvironmentLight(0.35f, new Color(255, 248, 235));
```

The share and tint scale the map's whole light on a surface, what a rough one scatters and a smooth
one reflects, the global illumination's sky and what a reflection probe captures. A mirror reflects
the map at the share, where global illumination is on as where it is off. `GetEnvironmentLight`
reads them back.

## Darker corners

Light from all around, the ambient light, a sky's, a probe's and the light global illumination
gathers, reaches a room's corner as well as its open wall, and the floor under a crate as well as
the floor around it, so nothing seems to sit on anything. `SetAmbientOcclusion` darkens that light
where the surfaces near a point close it off, and leaves the light of lights alone:

```csharp
SetAmbientOcclusion(1);           // or SetAmbientOcclusion(1, radius: 1.5f) for a street of houses
```

The radius is how far, in world units, the surfaces that close a point off are looked for, half a
unit by default. About half the size of what stands close together suits it, and with global
illumination on one or two of the field's cells, since the cascades darken what lies farther, 0.25
in a room of cells 0.15 across. An intensity of 1 darkens by the share of the light from all around
those surfaces close off, and more darkens further. It is worked out for the window from a depth of
its models drawn at half size each frame, by the horizons along two slices a pixel turned each
frame, each pixel keeping most of what it held the frame before, 0.07 ms of a desktop GPU at 1920 by
1080 in Sponza past the sun's contact shadows the same pass traces, so a model that casts no shadow
darkens nothing around it. A point is closed off about the normal the model pass shades it with, its
vertices' normal bent by its material's normal map, drawn beside the depth. A point of a see-through
mesh takes the normal of the solid surface it lies on, or that of its own face's plane where none
lies close enough behind it, and a point of a mesh drawn through a program's shader, of points or of
positions alone takes the normal worked out from the depth around it. A material cut by its alpha
(`MaterialAlphaMode.Mask`), as leaves painted on cards are, takes the light global illumination
gathers without this darkening, since the gather's rays have met the cards around it already, and
darkens what stands beside it as any surface does. A render texture that draws models through a
camera, as each half of a split screen, works out its own the same way before it is drawn, and the
two halves of `games/Sumo` at 640 by 720 take about 0.1 ms more of the GPU with it on, as `./e3d
command profile` gives `targets`. `games/Manor` turns it on for its rooms.

`SetAmbientOcclusionMethod` works the window's occlusion out another way, a trial beside the
horizons, which stay the default: rays over each pixel's hemisphere traced against the points of the
depth around it taken as circles, Isheden's circular occluders (CORTAO), at 8 or 16 points a pixel.
The history and the blurs take its result as they take the horizons', and a render texture's own
occlusion is still worked out by the horizons. `scenes_sponza` and `scenes_bistro` work theirs out
so, over global illumination's cascades.

```csharp
SetAmbientOcclusionMethod(AmbientOcclusionMethod.CircularOccluders, samples: 16);
```

`SetCircularOccluders` sets how it takes its circles, how far one seen at a slant is grown, when one
is the back of a thin surface and how much that back is grown, and the share of the picture's height
a circle may span, each at CORTAO's own default but the share, which is the horizons' 0.3, and the
radius is the one `SetAmbientOcclusion` takes.

## Fog

`SetVolumetricFog` fills the air in front of the camera with fog lit by the sun through its shadows
and by the light from all around, so the far reaches of a scene fade into the fog's light and the
sun shows in shafts where shadows cross it:

```csharp
SetVolumetricFog(0.0025f, height: 0, falloff: 0.14f);   // thinning by e every 7 units up
```

The density is the share of the light the fog takes out per unit of distance at and under the
height, one over the distance at which it hides 63% of what lies behind it, and the fog thins above
the height by e every one over the falloff units, or stays as thick at any height with a falloff of
0. A fourth number, 0.5 unless given, is how much of the sun's light it scatters on along its way,
toward an eye that looks toward the sun. The fog is worked out in a volume of cells, one for each
tile of sixteen pixels of the window by 64 slices of the distance to the camera's far plane or 128
units, 0.43 ms of a desktop GPU at 1920 by 1080 in a lit room ten units wide, and lit by global
illumination's probes where it is on and by the ambient lights where it is off. A cell takes the
light from all around from the finest of the split cascades' probes about it, which stand only near the surfaces the views see, so air away from any surface scatters the
sun's light alone, and a cell past the 63.5 units about the eye the probes' store holds takes the
ambient lights' ([Global illumination](global-illumination.md)). Particles and what is drawn after
`EndMode3D` are drawn over it, and render textures are drawn without it. `GetVolumetricFog` reads it
back.

## The scene as a distance field

What the window's depth does not hold, a pass that reads it knows nothing of. A wall behind the
camera closes off no light, and a particle that flies past the edge of the picture meets nothing.
`SetSceneField` builds a distance field of the scene around the camera, how far each point is from
the nearest surface of the meshes that cast shadows, which the GPU keeps from frame to frame:

```csharp
SetSceneField(4);                 // four cascades, the finest's cells 0.25 units wide
```

Three things read it while it is on. Ambient occlusion, where `SetAmbientOcclusion` turns it on and
global illumination is off, also reads the field along each surface's normal and four ways leaning
from it, so a wall out of the picture still darkens the floor beside it. The sun, the first
directional light that casts shadows, casts soft contact shadows traced toward it through the field
across 32 cells of the finest cascade, sharp where a caster meets what it falls on and softer
farther off, past the shadow map's reach, where the map holds nothing and they still shadow the
ground. `SetContactShadows(ContactShadows.On)` traces them within the map's reach too. Traced at half
the window's size through the field's cells and blurred, they then darken the ground past the hard
edge of a shadow the map draws, by about a cell, a pillar a unit across under a low sun darkening
the floor a fifth of a unit past its shadow's side to 0.71 of its light, and a sunlit surface that a
ray toward the sun passes near another, so Sponza's gallery at noon reads its sunlit column base at
0.4 of a path-traced reference's light where the map alone reads 0.9 (`gi.compare`).
`ContactShadows.Off` leaves them out, the field on for the rest. And a particle emitter that
collides meets the field wherever it holds the particle, behind things and off the screen, and the
window's depth elsewhere.

The field is cascades of 64 cells a side, each twice as coarse and as wide as the one before, so
four cascades of 0.25 reach 16 units across in the first and 128 in the last. A double-sided mesh,
as a model from an OBJ file is, has no inside and is held half a cell thick on either side, and a
closed wall thinner than a cell, which may have no cell's middle inside it, is held the same about
its middle, so a wall or a floor thinner than a cell still stops what is traced through the field,
but for some of a small lamp's light where a wall stands turned from the grid or the light crosses
it at a slant, as [Where global illumination falls
short](global-illumination.md#where-it-falls-short) says.
An emissive mesh thinner than a cell, as a strip on a wall, lends its light to the cells near it, a
share as large as the part of a cell it covers, so it lights its room through global illumination.
An open mesh, as a ground plane, is inside only below its faces and not past its rim. A mesh drawn
in the same place for eight frames is built into the cascades around it from its triangles, and one
that moves is stamped each frame as boxes rather than its triangles, painted its color, so a red
figure reflects red light, though its emission reaches no other surface. A skinned model is a box
for each joint around the vertices it holds, as its pose puts them, so the shadows a character casts
in global illumination are its limbs' as boxes, and a model that does not bend a box for each of up
to eight parts its triangles are cut into, so a table or a car is not one block. Three of raylib's
dancing robots in `shaders_cornell_box` are 147 boxes in 540 bricks of four cells, which the GPU
stamps and paints in 0.06 ms and the CPU places in 0.45, in the Release build, where it stamped them
unpainted in 0.05 ms. A mesh that moves in most frames and matters little to the light around it, as
a game's animal, is left out with its material's `BouncesLight` set false, so it casts its shadows
and is lit as before while the field, the glow lights and global illumination hold nothing of it,
since a walking animal of four to six pieces in
[Voxel-Sandbox](https://github.com/EggyStudio/Voxel-Sandbox), a voxel game built on the engine, cost
the field 16 to 28 microseconds of the CPU and 13 to 15 of the GPU a piece a frame.

<!-- compiled with:
Model pig = default;
-->
```csharp
pig.Materials[0].BouncesLight = false;
```

A cascade is built again where the camera has gone past
it or a mesh came or went, as many a frame as the third argument says, one by default, the finest
first. In `shaders_scene_field` on the development machine's laptop GPU, a frame that stamps its
moving crate takes 0.014 ms on the GPU and building the finest cascade 0.25 ms, and the occlusion
pass takes 0.073 ms with the field where it took 0.036 without, as `./e3d command profile` shows
them, `field.rebuild 400` building a cascade every frame for the second. Holding the thin walls and
the open rims took a cascade's build there from 0.44 ms to 0.46 in the Release build, with
`field.rebuild 4000`. `Config.SceneField` sets the same for an app made from a `Config`, and
`./e3d command field.show 0` draws the first cascade over the window as the field holds the scene.

## Global illumination

Global illumination adds the light each surface reflects onto the others, tinted by its color, so a
red wall tints the floor beside it and a room the sun shines into through a window is lit inside,
away from the patch on its floor. `SetGlobalIllumination` works it out each frame by radiance
cascades traced through the scene's distance field, with nothing baked, so every light and mesh may
move and an emissive surface lights its room:

```csharp
SetGlobalIllumination(GlobalIllumination.Medium);
```

[Global illumination](global-illumination.md) says how it works, what each quality costs, how a
small emissive surface lights what is around it as a lamp would, how a glossy surface traces its
reflection, where it falls short, and how a scene's light is read against a path-traced
reference, with `DrawBounceWindow` and the `gi` commands.

## Rooms that reflect themselves

Indoors, metal would reflect the sky through the walls. A reflection probe is a box whose surfaces
reflect what is around its middle instead, captured from the meshes and particles the window
draws, or a render texture's when the window draws none, over the frames after it is made, a face a frame. The `models_reflection_probe` example puts one in a room of three colored walls:

```csharp
var probe = CreateReflectionProbe(new Vector3(0, 3, 0), new Vector3(10, 6, 10));
```

A reflection is looked up where it leaves the box, so the room's walls hold still as the camera
moves. Put the box's middle in the open, away from the room's objects, since what stands there fills
the capture. A probe captures again by itself when a light reaching its box is switched on or off,
moved, or brightened or dimmed by a quarter or more, so a lamp put out leaves no light in the room's
reflections and one flickering about its light costs nothing. `UpdateReflectionProbe` captures it
again after the room's meshes change, and `SetReflectionProbeRefresh(probe, 0.5f)` has it captured
again half a second after each capture, so a door opening in the room or a thing moving through it
is seen, each capture drawing the room a face a frame, `IsReflectionProbeReady` says whether its
capture is made, `UnloadReflectionProbe` removes it, and four probes, the nearest the camera,
reflect at once. In the ECS a probe is a `ReflectionProbe` component placed by its entity's
`Transform`, and one in a prefab beside its room's models, as `games/Manor` streams its rooms in,
captures again once those models have spawned, so it holds the room and not the sky it saw in the
frame it appeared.

## A mirror plane

Calm water, a polished floor or a mirror on a wall shows what stands before it as a sharp image,
which a probe's box blurs. `SetReflectionPlane` sets a plane, the points lying a height along its
normal, and a glossy surface lying in it reflects the scene drawn from the camera mirrored in the
plane:

```csharp
SetReflectionPlane(0, Vector3.UnitY);
```

The mirrored view is drawn each frame at half the window's size, cut at the plane so nothing under
it shows, and lit by the window's lights and shadows. Where the world kept as voxels gives the
window its bounced light (`gi.voxels`), it gives the mirrored view its own too, over a depth and an
ambient occlusion of that view. Elsewhere its indirect light is the light from beyond the probes
alone, the environment's, since the split's store gathers no view of its own for it
([Global illumination](global-illumination.md)). A surface of the model pass's own
shader within a tenth of a unit of the plane, facing along its normal and with a roughness under a
half takes it at its pixel's place, blurred as it grows rough, over the probe's and the
environment's reflection. A blended surface takes it as an opaque one does, so water drawn
translucent mirrors its shore. A shader of the program's own reads it through
`mirrored(input.position, input.world, n, roughness)` from the `lights` module, the light in its
first three components and how much of it holds there in the fourth, so a water shader lays it over
its own color by its fresnel term. A zero normal takes the plane away, and nothing is drawn while
the camera stands under it.

One plane is mirrored at a time, so it suits the one water level or floor a scene has; a probe suits
a room whose walls and metal reflect what is around them wherever in it they stand; and the traced
reflection suits glossy surfaces at any slant, where global illumination is on.

The mirrored view draws the scene's meshes a second time, so its cost follows how many draws the
scene makes, as `./e3d command profile` shows under `mirror`. In `shaders_reflections` it takes 0.05
to 0.27 ms of the GPU and 0.11 to 0.16 ms of the CPU. In a voxel world of 2,241 draws looking along
a river at 1920 by 1080 it takes 2.2 to 2.8 ms of the GPU and 3.7 to 4.1 ms of the CPU, about what
the window's depth pass takes for the same draws, so a program sets the plane while its water is in
view and takes it away elsewhere. Where the voxels light the view, its depth, its occlusion and its
light add about 0.5 ms of the GPU at 1920 by 1080. The pipelines it draws with are made on worker threads the first
time a plane is set, the water reflecting as it does without one for the frames that takes, so
setting it holds up no frame.

## Lights in the ECS

A light made by these calls is a `Light` entity of the ECS, so lights a program makes as entities
light the same models. The `ecs_animated_models` example makes its sun as one:

<!-- compiled with:
BehaviorContext ctx = null!;
-->
```csharp
var sun = ctx.Ecs.Spawn();
ctx.Ecs.Add(sun, Light.Directional(new Vector3(1, 0.97f, 0.92f), 2.5f) with { CastsShadows = true });
```

A mesh entity's `Material` component holds the same values as a `ModelMaterial`, named for the
factors glTF gives them, as `RoughnessFactor` and `MetallicFactor`. The
[Behaviors and the ECS](behaviors-and-the-ecs.md) page draws a world of entities.

## See also

- Examples: [`models_skybox`](../3DEngine.Examples/Models/ModelsSkybox.cs),
  [`models_reflection_probe`](../3DEngine.Examples/Models/ModelsReflectionProbe.cs),
  [`shaders_shadowmap`](../3DEngine.Examples/Shaders/ShadersShadowmap.cs),
  [`shaders_scene_field`](../3DEngine.Examples/Shaders/ShadersSceneField.cs),
  [`shaders_cornell_box`](../3DEngine.Examples/Shaders/ShadersCornellBox.cs),
  [`shaders_reflections`](../3DEngine.Examples/Shaders/ShadersReflections.cs),
  [`shaders_bounce_rooms`](../3DEngine.Examples/Shaders/ShadersBounceRooms.cs),
  [`shaders_bloom`](../3DEngine.Examples/Shaders/ShadersBloom.cs),
  [`shaders_auto_exposure`](../3DEngine.Examples/Shaders/ShadersAutoExposure.cs),
  [`ecs_animated_models`](../3DEngine.Examples/Ecs/EcsAnimatedModels.cs),
  [`models_stress`](../3DEngine.Examples/Benchmarks/ModelsStress.cs)
- [`games/Wick`](../games/Wick/Program.cs), a game lit by a lamp the player carries through dark
  rooms, its light reaching round corners and through doorways only as indirect light
- [`games/Ore`](../games/Ore/Program.cs), a voxel landscape whose mesh's vertex colors global
  illumination reads, walked in the first person, its emissive ore the only light at night
- The cheatsheet's [Lights](../CHEATSHEET.md#lights) and
  [Models and meshes](../CHEATSHEET.md#models-and-meshes)
- Previous: [Modeling](modeling.md)
- Next: [Global illumination](global-illumination.md)

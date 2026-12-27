# Editing while it runs

A program in development loads again, in place, the files it loaded by name as they are saved, so a
shader, a texture, a model, a level or a behavior is changed in its editor and seen in the running
program at the next frame, with no restart. The engine's own code and shaders are not reloaded, and
a change to them needs the program run again, but for [the kernels of the light](#the-kernels-of-the-light).

## Where it holds

A program is live where it runs from its own project's build folder,
`bin/<configuration>/<framework>` under the project that builds it, as `dotnet run` and an editor's
run start it, and not where it runs from anywhere else, as a shipped game does. Its config and the
command line say otherwise:

```csharp
InitWindow(800, 450, "editing");          // live under dotnet run, not once shipped

var config = Config.Default with { Live = false };   // never, for an app made by hand
```

`--live` and `--no-live`, or `E3D_LIVE` set on or off, say it from the command line over the config.

A program run from its build folder watches the project's copy of each file where the project has
one at the same place, since that is the copy an editor saves and the build copies only at the next
build, and the file it read otherwise.

## What is loaded again

| Loaded by | Saved, it | And |
|---|---|---|
| `LoadShader` | is compiled again by slangc and drawn with from the next frame, under the same handle | a save that does not compile keeps the shader as it was, slangc's reason in the log |
| `LoadTexture` | is read again and drawn from the next frame, under the same handle, at its new size where it has one | the `Texture2D` the program holds keeps the size it was given, so a drawing that takes its size from it draws the old one |
| `LoadModel` | is read again into the `Model` the program holds, its meshes, materials and bones the file's as it is now | a shader the program set on a material stays on it, and a texture the file names is loaded again on its own as one `LoadTexture` read is |
| `LoadScene` | is spawned again, and the entities it spawned before are despawned with their children once it has | a save that cannot be read keeps the level, and the handles the program was given before are refused from then on |
| a behavior in `source/behaviors` | is compiled again into the running world ([Behaviors and the ECS](behaviors-and-the-ecs.md)) | |

A file is read once it has been quiet a moment, since an editor saves in more than one write, and
each reload is said in the log under `Engine.Live`. An asset server's handles are reloaded too,
with the scenes spawned from them.

## The kernels of the light

A live program that runs in a checkout of the engine watches the shaders global illumination is
built from too, `3DEngine/Shaders` and `modules/RadianceCascades/RadianceCascades/Shaders`, or the
one folder `--kernels` names. A file saved there is laid over the kernels the program was started
with, together with those saved before it. Each kernel that holds the file is compiled again while
the frames go on, and one frame takes them all at once, the log saying which files, how many
kernels and how long after the save.

A save that does not compile changes none of them, slangc's reason in the log. Neither does one
that changes what C# has a part in, a kernel's bindings, its push constants or a constant C# holds
too such as the size of an entry of the store, and the log names what it was. How a buffer's fields
lie is not checked, so a change to that needs the program built and run again.

```bash
./e3d open scenes_sponza --live                      # the checkout's shaders
./e3d open scenes_sponza --live --kernels ~/forms    # the files of one folder, laid over
```

## Trying forms of the light

To try forms of the light against one another, write them into a text file, one a line, and run
`gi.forms` on it while the program draws the view they are to be judged in. The table lands in the
folder the command names, as `forms.tsv`, with a picture of each form beside it, `00.png` the light
as the program was started. No file of the engine is changed for it, and nothing is built.

```bash
cat > ~/forms.txt <<'LIST'
# A line begun with # is passed over.
gi.split_rest=on
rc_split.slang:SplitProbeRays=16u
softer-merge
gi.rays=off softer-merge rc_split.slang:SplitProbeRays=16u
LIST

./e3d open scenes_sponza
./e3d command gi.reference ~/tried/reference.png 1024 --timeout 900
./e3d command gi.forms ~/forms.txt 300 ~/tried --timeout 1800
```

A line is one form, made of words in any order:

| Word | It gives |
|---|---|
| `gi.split_rest=on` | a setting its value, by the name the command line knows it by |
| `rc_split.slang:SplitProbeRays=16u` | a constant of a kernel's file its value, written as the shader writes it |
| `softer-merge` | the `.slang` files of a folder beside the list, laid over the kernels of the same names |

Each form starts from an empty store and draws the frames the command names, 300 above, before it
is read, so none carries light over from the form before. The table is written anew after each
form, and the list is read to its end where `--timeout` runs out before it. The settings and the
kernels are then as they were, and a file saved meanwhile is laid over.

A line of the table holds, from the left:

- **The light's passes together**, in milliseconds, over the last 120 of the form's frames. The
  heading names the window's size. This is the cost of the light and not of the frame.
- **All the GPU's passes together**, the engine's own with the light's, which is what the frame
  costs the GPU. A frame's time by the clock is left out, since it turns on the CPU's pace too.
- **Each pass of the light** by its name.
- **How far two frames in a row lie apart**, as a share of their light, with the eye still.
- **How far the light lies from the reference**, over the whole view and then by region, where the
  folder holds a `reference.png` that `gi.reference` traced of the same view.
- **Why it was refused**, for a line that was. The lines after it are read all the same.

Compare the lines of one table alone, read in one start of the program. The same pass of the same
form can take a quarter longer in one start than in another.

A form is refused where a setting is not known, where a constant is not declared once in its file,
where a kernel does not compile, and where it changes what C# has a part in, as a save does.

`gi.split_empty` empties the store by itself, so the light fills anew in the running window, and
`gi.split_empty on` has each save of a kernel do so too, which shows the light of the saved kernels
alone.

## Seeing it from the command line

`e3d`'s `live` command says whether the program is live and lists each file it watches, a line each
with its kind, its id, the file and its last reload, the folders of the kernels before them, and the
setting `live.reload on` or `live.reload off` turns it for the run, where `E3D_LIVE` does not hold
it:

```bash
./e3d command live
./e3d command live.reload off
```

using System.Numerics;
using FluentAssertions;
using RadianceCascades;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// The probes of global illumination split as the RadianceCascades module lays them out.
public sealed partial class GlobalIlluminationTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void Split_The_Store_s_Origin_Follows_The_Eye_By_Whole_Repeats_Of_Every_Key_And_Its_Probes_Move_With_It()
    {
        // The store's origin starts at the repeat of the keys the eye stands past three quarters
        // of along each axis, stays while the eye lies within three quarters of a repeat of it and
        // steps a whole repeat past that, so an eye moving back over the middle moves no probe. A
        // probe's cell moved by the steps, as moveSplitOrigin moves it, is the cell its place
        // reads against the new origin, and keeps its key's nine low bits at every cascade. An eye
        // midway between two repeats starts the store at the higher of them along every axis, so a
        // room drawn there stands on the same side of the store's origin at every repeat.
        var shape = GlobalIlluminationRenderer.SplitShape;
        var step = shape.OriginStep;
        step.Should().Be(512 * 0.25 * 32, "the coarsest spacing is the finest's twice over for each cascade above");
        var (start, none) = GpuSplitStore.OriginFollowing(shape, null, 2 * step + 10, -3.5, -step);
        start.Should().Be(new FrameOrigin(2 * step, 0, -step));
        none.Should().Be((0, 0, 0), "a store not yet made holds no probe to move");
        GpuSplitStore.OriginFollowing(shape, null, 2.5 * step, 3.5 * step, -2.5 * step).Origin
            .Should().Be(new FrameOrigin(3 * step, 4 * step, -2 * step), "a store made midway between two repeats takes the higher");
        GpuSplitStore.OriginFollowing(shape, start, 2.7 * step, -0.7 * step, -1.7 * step).Should().Be((start, (0, 0, 0)),
            "an eye within three quarters of a repeat keeps the origin");
        var (stepped, steps) = GpuSplitStore.OriginFollowing(shape, start, 2.8 * step, 0, -step);
        stepped.Should().Be(new FrameOrigin(3 * step, 0, -step));
        steps.Should().Be((1, 0, 0), "the origin stepped a whole repeat along x alone");
        GpuSplitStore.OriginFollowing(shape, stepped, 2.4 * step, 0, -step).Should().Be((stepped, (0, 0, 0)), "back over the middle moves no probe");
        var world = 2.8 * step + 3.3;
        for (int cascade = 0; cascade < shape.Cascades; cascade++)
        {
            var spacing = shape.Spacing * Math.Pow(2, cascade);
            long Cell(FrameOrigin origin) => (long)Math.Floor((world - origin.X) / spacing);
            var moved = Cell(start) - steps.X * (512L << (shape.Cascades - 1 - cascade));
            moved.Should().Be(Cell(stepped), $"the probe moved is the one its place reads at cascade {cascade}");
            (moved & 511).Should().Be(Cell(start) & 511, $"a probe keeps its key at cascade {cascade}");
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Split_The_Store_s_Every_Buffer_Binds_Whole_Within_The_Least_Storage_Range_A_Device_Holds()
    {
        // Lavapipe holds the least range Vulkan lets a device bind a storage buffer over, which the
        // store's light taken whole at the engine's shape is larger than, so the probes' own light
        // and the coarser cascades' merged light each stand in two parts cut at one cascade beside
        // the finest probes' merged light, as the module lays out its light for the least device,
        // and the rays' sums stand apart from the uints in the two halves the module lays them out
        // in, each cut where the own light is.
        var shape = GlobalIlluminationRenderer.SplitShape;
        var bytes = GpuSplitStore.Bytes(shape);
        bytes.Should().AllSatisfy(b => b.Should().BeLessThanOrEqualTo(GpuSplitStore.LeastStorageRange));
        bytes.Aggregate(0UL, (a, b) => a + b).Should().Be((ulong)shape.Bytes, "the buffers hold the store the module lays out");
    }

    [NeedsSplitTraceFact]
    [Trait("Category", "Render")]
    public void Split_A_Floor_Under_An_Even_Sky_Gathers_The_Sky_Through_The_Field_And_The_Device_s_Rays_And_The_Sky_Gathers_None()
    {
        // A floor under a sky of 1 and nothing else takes the whole sky over its upward half, so
        // each pixel of it gathers 1 once the split probes about it have settled, at Low through
        // the field's march and at High through the device's rays where it traces them. A pixel of
        // the sky holds no surface and gathers none, the model pass reading its faces there. The
        // whole form draws both qualities and the short form Low alone (WholeForm), in 41 seconds
        // where the whole takes 71.
        foreach (var quality in WholeForm.Cases(new[] { GlobalIllumination.Low, GlobalIllumination.High }, [GlobalIllumination.Low]))
        {
            Open();
            SetAmbientLight(Color.White, 1);
            SetGlobalIllumination(quality);
            var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            void Floor() => DrawModelEx(slab, new Vector3(0, -0.5f, 0), Vector3.UnitY, 0, new Vector3(40, 1, 40), Color.Gray);
            Capture(Floor);
            var renderer = GetApp().World.Resource<Engine.Renderer>();
            var device = (GraphicsDevice)renderer.Context.Graphics!;
            var lit = renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!;
            lit.Split.Should().NotBeNull($"the split cascades keep their store at {quality}");
            var surface = lit.Surface!;
            var light = GlobalIlluminationStages.Of(device).ReadSurfaceGather(surface);
            float At(uint x, uint y) => light[(y * surface.Width + x) * 4];
            var (width, height) = (surface.Width, surface.Height);
            var floor = Enumerable.Range(0, (int)width).Select(x => At((uint)x, height - 4)).ToArray();
            var sky = Enumerable.Range(0, (int)width).Select(x => At((uint)x, 2)).ToArray();
            output.WriteLine($"{quality} rays {lit.Rays is not null} floor {floor.Min():F4} to {floor.Max():F4} sky {sky.Min():F4} to {sky.Max():F4}");
            sky.Should().AllSatisfy(v => v.Should().Be(-1, "a pixel of the sky holds no surface"));
            // Within the gathered light's half floats' steps about 1, a two-thousandth below it,
            // and where the field's march carries the light, at Low or where the device traces no
            // rays, as on its CPU, losing a share of the sky the device's rays keep in the row
            // nearest the eye, within 0.015 over the 0.0127 this test measured.
            var bound = quality == GlobalIllumination.Low || lit.Rays is null ? 0.015f : 0.001f;
            floor.Should().AllSatisfy(v => v.Should().BeApproximately(1, bound, $"a pixel of the floor gathers the sky at {quality}"));
            SetGlobalIllumination(GlobalIllumination.Off);
            Capture(Floor);
            lit.Split.Should().BeNull("global illumination off lets the store go");
            UnloadModel(slab);
            CloseWindow();
            UseApp(null);
        }
    }

    [NeedsVulkanFact]
    [Trait("Category", "Render")]
    public void Split_Stands_Wherever_The_Device_s_Driver_Runs_Its_Kernel()
    {
        // The probes stand as the split cascades at Low and at High. Where the device's driver ends
        // the process in their kernel, as lavapipe's before Mesa 26.3 does, the engine makes no
        // split stage and keeps no store, and the window takes the light from beyond the probes
        // alone there. A floor under an even sky is drawn at each quality and both are read. The
        // whole form draws both qualities and the short form Low alone (WholeForm), in 38 seconds
        // where the whole takes 74.
        foreach (var quality in WholeForm.Cases(new[] { GlobalIllumination.Low, GlobalIllumination.High }, [GlobalIllumination.Low]))
        {
            Open();
            SetAmbientLight(Color.White, 1);
            SetGlobalIllumination(quality);
            var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            Capture(() => DrawModelEx(slab, new Vector3(0, -0.5f, 0), Vector3.UnitY, 0, new Vector3(40, 1, 40), Color.Gray));
            var renderer = GetApp().World.Resource<Engine.Renderer>();
            var device = (GraphicsDevice)renderer.Context.Graphics!;
            var runs = !device.AdapterInfo.FaultsSplitTrace;
            var said = $"{device.AdapterInfo.Name} of driver {device.AdapterInfo.Driver} at {quality}";
            GlobalIlluminationStages.Of(device).SplitsCascades.Should().Be(runs, $"the split's stage is made where the driver runs its kernel, {said}");
            (renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!.Split is not null).Should().Be(runs, $"the store stands where the stage is made, {said}");
            UnloadModel(slab);
            CloseWindow();
            UseApp(null);
        }
    }

    [NeedsSplitTraceTheory]
    [Trait("Category", "Render")]
    [InlineData(GlobalIllumination.Low, "level", 1f, Skip = SplitHolds.HorizonWays)]
    [InlineData(GlobalIllumination.Low, "leaning", 0.75f)]
    [InlineData(GlobalIllumination.Low, "of positions", 1f, Skip = SplitHolds.HorizonWays)]
    [InlineData(GlobalIllumination.Low, "under a film", 1f, Skip = SplitHolds.HorizonWays)]
    [InlineData(GlobalIllumination.Low, "leaning under a level film", 0.75f)]
    [InlineData(GlobalIllumination.Low, "over a slab", 1f, Skip = SplitHolds.HorizonWays)]
    [WholeData(GlobalIllumination.High, "level", 1f, HeldWithoutRays = SplitHolds.HorizonWays)]
    [WholeData(GlobalIllumination.High, "leaning", 0.75f)]
    [WholeData(GlobalIllumination.High, "of positions", 1f, HeldWithoutRays = SplitHolds.HorizonWays)]
    [WholeData(GlobalIllumination.High, "under a film", 1f, HeldWithoutRays = SplitHolds.HorizonWays)]
    [WholeData(GlobalIllumination.High, "leaning under a level film", 0.75f)]
    [WholeData(GlobalIllumination.High, "over a slab", 1f, HeldWithoutRays = SplitHolds.HorizonWays)]
    public void Split_A_Floor_s_Points_Take_The_Normal_Its_Surface_Is_Shaded_With_And_Else_The_Depth_s_From_Inside_Its_Edge(
        GlobalIllumination quality, string name, float expected)
    {
        // A black floor under a sky of 1 takes at a point the sky over the share of its normal's
        // half the floor's plane leaves open, (1 + cos a) / 2 where the normal leans a from up. The
        // floor drawn with its vertices' normals leaning 60 degrees gathers so, where the depth
        // alone gives it the level floor's normal and the whole sky. A floor of positions alone,
        // which the pass beside the depth does not draw, takes the depth's normal, along each axis
        // from the texel inside it at the depth's edge, so its bottom row and its first and last
        // columns gather the whole sky as those of the level floor drawn with its normals do. A
        // see-through film of normals leaning as much, laid over the level floor, leaves the floor
        // its own normal, which the model pass shades it by under the film, and the whole sky, as
        // does a slab of such normals close under the floor and drawn after it, its depth near
        // enough the floor's to pass the pass's bound but further than the floor's own. The leaning
        // floor under a level film gathers the share at each texel, its own normal coming before
        // the film's at those where the depth holds the film. The whole form draws each floor at
        // both qualities and the short form at Low alone (WholeData), in 210 seconds where the
        // whole takes 387.
        var leaning = Vector3.Normalize(new Vector3(MathF.Sqrt(3), 1, 0));
        Vector3[] corners = [new(-20, 0, -20), new(20, 0, -20), new(20, 0, 20), new(-20, 0, 20)];
        uint[] faces = [0, 2, 1, 0, 3, 2];
        Open();
        SetAmbientLight(Color.White, 1);
        SetGlobalIllumination(quality);
        var slanted = name.StartsWith("leaning", StringComparison.Ordinal);
        var mesh = name == "of positions" ? UploadMesh(corners, faces, null, null)
            : UploadMesh([.. corners.Select(c => new ModelVertex(c, slanted ? leaning : Vector3.UnitY, Vector2.Zero))], faces);
        var floor = LoadModelFromMesh(mesh);
        // The film 2 mm over the floor, half clear and out of the light's bounces, which
        // the depth draws through its masked stage.
        var film = name.EndsWith("film", StringComparison.Ordinal)
            ? LoadModelFromMesh(UploadMesh([.. corners.Select(c => new ModelVertex(c + new Vector3(0, 0.002f, 0), slanted ? Vector3.UnitY : leaning, Vector2.Zero))], faces))
            : null;
        if (film is not null)
            film.Materials[0] = new ModelMaterial(new Color(0, 0, 0, 128)) { AlphaMode = MaterialAlphaMode.Blend, BouncesLight = false };
        // The slab 2 mm under the floor, which the floor hides from the depth.
        var slab = name == "over a slab"
            ? LoadModelFromMesh(UploadMesh([.. corners.Select(c => new ModelVertex(c - new Vector3(0, 0.002f, 0), leaning, Vector2.Zero))], faces))
            : null;
        Capture(() =>
        {
            DrawModel(floor, Vector3.Zero, 1, Color.Black);
            if (film is not null) DrawModel(film, Vector3.Zero, 1, Color.White);
            if (slab is not null) DrawModel(slab, Vector3.Zero, 1, Color.Black);
        });
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var lit = renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!;
        var surface = lit.Surface!;
        var light = GlobalIlluminationStages.Of((GraphicsDevice)renderer.Context.Graphics!).ReadSurfaceGather(surface);
        var (width, height) = ((int)surface.Width, (int)surface.Height);
        float At(int x, int y) => light[(y * width + x) * 4];
        var middle = Enumerable.Range(0, width).Select(x => At(x, height - 8)).ToArray();
        var bottom = Enumerable.Range(0, width).Select(x => At(x, height - 1)).ToArray();
        var sides = Enumerable.Range(height - 24, 24).SelectMany(y => new[] { At(0, y), At(width - 1, y) }).ToArray();
        output.WriteLine($"{quality} {name} rays {lit.Rays is not null} middle {middle.Min():F4} to {middle.Max():F4} "
            + $"bottom {bottom.Min():F4} to {bottom.Max():F4} sides {sides.Min():F4} to {sides.Max():F4}");
        // The bounds measured, the leaning floor's gather above the share by up to 0.05.
        var bound = slanted ? 0.06f : 0.002f;
        middle.Should().AllSatisfy(v => v.Should().BeApproximately(expected, bound, $"a point of the floor {name} gathers by its normal at {quality}"));
        if (!slanted)
        {
            bottom.Should().AllSatisfy(v => v.Should().BeApproximately(1, bound, $"the floor {name} gathers the whole sky at the depth's bottom row at {quality}"));
            sides.Should().AllSatisfy(v => v.Should().BeApproximately(1, bound, $"and at its first and last columns at {quality}"));
        }
        UnloadModel(floor);
        if (film is not null) UnloadModel(film);
        if (slab is not null) UnloadModel(slab);
        CloseWindow();
        UseApp(null);
    }

    [NeedsSplitTraceTheory]
    [Trait("Category", "Render")]
    [InlineData(GlobalIllumination.Low)]
    [WholeData(GlobalIllumination.High)]
    public void Split_A_Wall_Seen_Squarely_Gathers_Alike_With_A_See_Through_Film_Before_It(GlobalIllumination quality)
    {
        // A black wall under a white sky, looked at squarely, with nothing before it and with a
        // film half clear 4 cm before it, of which the depth holds scattered texels. A step from
        // one of those to the wall is as long as the step between two texels of the depth, so a
        // normal worked out from the depth there leans well off the wall's and the point gathers
        // less of the sky. The film's face lies along the wall, so each point gathers what it
        // gathers with nothing before the wall. The film's vertices lean 60 degrees, which no
        // point takes.
        var leaning = Vector3.Normalize(new Vector3(MathF.Sqrt(3), 0, 1));
        uint[] faces = [0, 1, 2, 0, 2, 3];
        Model Sheet(float z, Vector3 normal) => LoadModelFromMesh(UploadMesh(
            [.. new Vector3[] { new(-6, -6, z), new(6, -6, z), new(6, 6, z), new(-6, 6, z) }.Select(c => new ModelVertex(c, normal, Vector2.Zero))], faces));
        var camera = new Camera3D(new Vector3(0, 0, 1.5f), Vector3.Zero, Vector3.UnitY, 45);
        float[] Gathered(bool filmed)
        {
            Open();
            SetAmbientLight(Color.White, 1);
            SetGlobalIllumination(quality);
            var wall = Sheet(0, Vector3.UnitZ);
            var film = Sheet(0.04f, leaning);
            film.Materials[0] = new ModelMaterial(new Color(0, 0, 0, 128)) { AlphaMode = MaterialAlphaMode.Blend, BouncesLight = false };
            Capture(() =>
            {
                DrawModel(wall, Vector3.Zero, 1, Color.Black);
                if (filmed) DrawModel(film, Vector3.Zero, 1, Color.White);
            }, camera);
            var renderer = GetApp().World.Resource<Engine.Renderer>();
            var surface = renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!.Surface!;
            var light = GlobalIlluminationStages.Of((GraphicsDevice)renderer.Context.Graphics!).ReadSurfaceGather(surface);
            UnloadModel(wall);
            UnloadModel(film);
            CloseWindow();
            UseApp(null);
            return [.. Enumerable.Range(0, light.Length / 4).Select(i => light[i * 4])];
        }

        var bare = Gathered(false);
        var shares = Gathered(true).Zip(bare, (under, open) => under / open).ToArray();
        output.WriteLine($"{quality} the wall alone {bare.Min():F4} to {bare.Max():F4}, under the film {shares.Min():F4} to {shares.Max():F4} of it");
        bare.Min().Should().BeGreaterThan(0.5f, "the wall gathers the sky before it");
        shares.Should().AllSatisfy(share => share.Should().BeApproximately(1, 0.02f, "a point of the film faces as the wall behind it does"));
    }

    [NeedsSplitTraceFact]
    [Trait("Category", "Render")]
    public void Split_A_Closed_Room_Of_Glowing_Black_Walls_Gathers_The_Walls_Glow_Through_The_Field_And_The_Device_s_Rays()
    {
        // Every way from a point of the room's walls meets a wall that glows and reflects nothing,
        // so the window's pixels gather the walls' glow alone, at Low through the field's march and
        // at High through the device's rays where it traces them, each pixel a surface. The walls
        // glow 1 along every way, which a point's light over pi takes as 1, and the window's pixels
        // gather from about a half of it to near the whole, their mean held within a tenth of
        // 0.7326 at both qualities, so a pass that brings the glow along fewer of the ways fails.
        // The whole form draws both qualities and the short form Low alone (WholeForm), in 57
        // seconds where the whole takes 91.
        foreach (var quality in WholeForm.Cases(new[] { GlobalIllumination.Low, GlobalIllumination.High }, [GlobalIllumination.Low]))
        {
            Open();
            SetSceneField(3, 0.25f, 2);
            SetSceneFieldCenter(new Vector3(0, 1.5f, 0));
            SetAmbientLight(Color.Black, 0);
            SetGlobalIllumination(quality);
            var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            slab.Materials[0] = new ModelMaterial(Color.Black);
            slab.Materials[0].Emissive = Color.White;
            slab.Materials[0].EmissiveIntensity = 1;
            void Box(float x0, float x1, float y0, float y1, float z0, float z1) =>
                DrawModelEx(slab, new Vector3(x0 + x1, y0 + y1, z0 + z1) / 2, Vector3.UnitY, 0, new Vector3(x1 - x0, y1 - y0, z1 - z0), Color.White);
            void Room()
            {
                Box(-2.3f, 2.3f, -0.3f, 0, -2.3f, 2.3f);
                Box(-2.3f, 2.3f, 3, 3.3f, -2.3f, 2.3f);
                Box(-2.3f, -2, 0, 3, -2.3f, 2.3f);
                Box(2, 2.3f, 0, 3, -2.3f, 2.3f);
                Box(-2, 2, 0, 3, -2.3f, -2);
                Box(-2, 2, 0, 3, 2, 2.3f);
            }
            var camera = new Camera3D(new Vector3(0, 1.5f, 1.6f), new Vector3(0, 1.4f, -2), Vector3.UnitY, 70);
            var renderer = GetApp().World.Resource<Engine.Renderer>();
            var device = (GraphicsDevice)renderer.Context.Graphics!;
            var lit = renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!;
            float[] Gathered()
            {
                Capture(Room, camera);
                var light = GlobalIlluminationStages.Of(device).ReadSurfaceGather(lit.Surface!);
                return Enumerable.Range(0, light.Length / 4).Select(i => light[i * 4]).ToArray();
            }
            var split = Gathered();
            output.WriteLine($"{quality} rays {lit.Rays is not null} split {split.Min():F4} to {split.Max():F4} mean {split.Average():F4}");
            split.Should().AllSatisfy(v => v.Should().BeGreaterThan(0, $"each pixel of the room holds a surface that gathers the glow at {quality}"));
            split.Average().Should().BeApproximately(0.7326f, 0.07326f, $"the split's rays bring the walls' glow along every way at {quality}");
            UnloadModel(slab);
            CloseWindow();
            UseApp(null);
        }
    }

    [NeedsSplitTraceFact]
    [Trait("Category", "Render")]
    public void Split_A_Room_s_Light_And_Its_Probes_Ages_Are_Those_Of_An_Early_Frame_Where_The_Count_Of_Frames_Is_Past_What_A_Float_Holds()
    {
        // A float holds no odd whole number past 16,777,216, so a count of frames that begins there
        // and reached the shader as one would name two frames alike, which send the same rays, and
        // give each probe an age rounded to an even one. A room with a glowing ceiling lit from
        // that count on has each point stand on probes of the ages it has from a count of 0, and
        // gathers the mean light the early counts gather, within twice what those differ among
        // themselves, since one more count may lie outside their own spread. The early counts
        // stand a thousand apart, so that no two share a frame.
        (float Mean, float[] Ages, int None) Lit(long first)
        {
            Open();
            SetAmbientLight(Color.Black, 0);
            SetGlobalIllumination(GlobalIllumination.Low);
            GetApp().World.Resource<GlobalIlluminationSettings>().SplitCauseRead = true;
            var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            var lamp = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            lamp.Materials[0].Emissive = Color.White;
            lamp.Materials[0].EmissiveIntensity = 1;
            void Room()
            {
                void Box(Model model, float x0, float x1, float y0, float y1, float z0, float z1) =>
                    DrawModelEx(model, new Vector3(x0 + x1, y0 + y1, z0 + z1) / 2, Vector3.UnitY, 0, new Vector3(x1 - x0, y1 - y0, z1 - z0), Color.Gray);
                Box(slab, -2.3f, 2.3f, -0.3f, 0, -2.3f, 2.3f);
                Box(lamp, -2.3f, 2.3f, 3, 3.3f, -2.3f, 2.3f);
                Box(slab, -2.3f, -2, 0, 3, -2.3f, 2.3f);
                Box(slab, 2, 2.3f, 0, 3, -2.3f, 2.3f);
                Box(slab, -2, 2, 0, 3, -2.3f, -2);
                Box(slab, -2, 2, 0, 3, 2, 2.3f);
            }
            var renderer = GetApp().World.Resource<Engine.Renderer>();
            var lit = renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!;
            lit.Frame = first;
            Capture(Room, new Camera3D(new Vector3(0, 1.5f, 1.6f), new Vector3(0, 1, -2), Vector3.UnitY, 70));
            var stages = GlobalIlluminationStages.Of((GraphicsDevice)renderer.Context.Graphics!);
            var surface = lit.Surface!;
            var (causes, light) = (stages.ReadSplitCauses(surface), stages.ReadSurfaceGather(surface));
            var points = light.Length / 4;
            var read = (Enumerable.Range(0, points).Average(i => light[i * 4]), Enumerable.Range(0, points).Select(i => causes[i * 4 + 3]).ToArray(),
                SplitCauses.Count(causes, points).None);
            output.WriteLine($"from {first} to {lit.Frame}, mean {read.Item1:F5}, ages {read.Item2.Min()} to {read.Item2.Max()}, "
                + $"{read.Item2.Count(age => age % 2 == 1)} of {points} odd, {read.None} gathering nothing");
            UnloadModel(slab);
            UnloadModel(lamp);
            CloseWindow();
            UseApp(null);
            return read;
        }

        var early = new long[] { 0, 1000, 2000, 3000 }.Select(Lit).ToArray();
        var late = Lit(16_777_217);
        var (least, most) = (early.Min(e => e.Mean), early.Max(e => e.Mean));
        late.None.Should().Be(0, "a probe stands about every point");
        late.Ages.Zip(early[0].Ages, (l, e) => l == e).Count(same => same).Should().BeGreaterThan(late.Ages.Length * 9 / 10, "a probe's age counts each frame");
        late.Mean.Should().BeApproximately((least + most) / 2, 2 * (most - least), "the light is that of any other count of frames");
    }

    [NeedsSplitTraceFact]
    [Trait("Category", "Render")]
    public void Split_A_Floor_s_Gather_Read_By_Its_Causes_Where_Asked_Takes_Its_Standing_Probes_By_The_Share_They_Let_Through()
    {
        // With the causes asked for, each pixel of a floor under an even sky reads the probes about
        // its point standing, its weights by the share they let through toward it no more than by
        // their trilinear weights alone and its youngest probe taken some frames before, while its
        // light is gathered as without them. A pixel of the sky holds no surface and reads -1
        // throughout, and with the flag cleared the gather holds no image of the causes.
        Open();
        SetAmbientLight(Color.White, 1);
        SetGlobalIllumination(GlobalIllumination.Low);
        var settings = GetApp().World.Resource<GlobalIlluminationSettings>();
        settings.SplitCauseRead = true;
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        void Floor() => DrawModelEx(slab, new Vector3(0, -0.5f, 0), Vector3.UnitY, 0, new Vector3(40, 1, 40), Color.Gray);
        Capture(Floor);
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var stages = GlobalIlluminationStages.Of((GraphicsDevice)renderer.Context.Graphics!);
        var surface = renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!.Surface!;
        surface.Causes.Should().NotBeNull("the gather holds its causes where they are asked for");
        var (causes, light) = (stages.ReadSplitCauses(surface), stages.ReadSurfaceGather(surface));
        var (width, height) = ((int)surface.Width, (int)surface.Height);
        Vector4 At(int x, int y) => new(causes[(y * width + x) * 4], causes[(y * width + x) * 4 + 1], causes[(y * width + x) * 4 + 2], causes[(y * width + x) * 4 + 3]);
        var floor = Enumerable.Range(0, width).Select(x => At(x, height - 4)).ToArray();
        var sky = Enumerable.Range(0, width).Select(x => At(x, 2)).ToArray();
        output.WriteLine($"floor x {floor.Min(c => c.X):F4} to {floor.Max(c => c.X):F4}, y {floor.Min(c => c.Y):F4} to {floor.Max(c => c.Y):F4}, "
            + $"z to {floor.Max(c => c.Z):F4}, w {floor.Min(c => c.W)} to {floor.Max(c => c.W)}, counts {SplitCauses.Count(causes, width * height)}");
        sky.Should().AllSatisfy(c => c.Should().Be(new Vector4(-1), "a pixel of the sky holds no surface"));
        floor.Should().AllSatisfy(c =>
        {
            c.Y.Should().BeGreaterThan(0, "the probes about a point of the floor stand and face it");
            c.X.Should().BeInRange(0, c.Y + 1e-3f, "a probe lends by the share it lets through no more than by its trilinear weight");
            c.Z.Should().BeInRange(0, 1, "the share lent from behind the plane is a share");
            c.W.Should().BeGreaterThan(0, "the probes were taken in the frames before");
        });
        // The light within the bound the floor's own test measured at Low.
        Enumerable.Range(0, width).Select(x => light[((height - 4) * width + x) * 4]).Should()
            .AllSatisfy(v => v.Should().BeApproximately(1, 0.015f, "the floor gathers the sky as without its causes read"));
        settings.SplitCauseRead = false;
        Capture(Floor);
        renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!.Surface!.Causes.Should().BeNull("the gather holds no causes once none are asked for");
        UnloadModel(slab);
        CloseWindow();
        UseApp(null);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Split_Causes_Count_Each_Pixel_Seen_By_The_First_Cause_It_Meets_And_Write_Their_Rows_From_The_Bottom()
    {
        // Six pixels, three across and two down, one unseen, one the store does not hold, one
        // taking the trilinear weights alone, one fresh and lent from behind its plane, which
        // counts as fresh, one lent from behind alone and one meeting no cause, written as
        // gi.compare writes a frame, its rows from the bottom.
        float[] causes = [-1, -1, -1, -1, 0, 0, 0, -1, 0, 0.5f, 0, 20, 0.4f, 0.5f, 0.6f, 3, 0.4f, 0.5f, 0.6f, 40, 0.5f, 0.5f, 0, 40];
        SplitCauses.Count(causes, 6).Should().Be((5, 1, 1, 1, 1));
        var path = Path.Combine(_folder.Path, "causes");
        SplitCauses.Write(path, causes, 3, 2).Should().StartWith("5 points seen, 1 gathering nothing, 1 taking their probes by their trilinear weights alone, 1 holding");
        var (width, height, weights) = BounceReference.ReadPfm(path + "-weights.pfm");
        (width, height).Should().Be((3, 2));
        weights.Should().Equal(Enumerable.Range(0, 6).SelectMany(i => causes.Skip(4 * i).Take(3)), "the weights keep the rows from the top once read");
        var ages = File.ReadAllBytes(path + "-age.pfm");
        var header = "Pf\n3 2\n-1.0\n"u8.ToArray();
        ages.Take(header.Length).Should().Equal(header);
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(ages.AsSpan(header.Length)).ToArray().Should()
            .Equal([3f, 40, 40, -1, -1, 20], "the ages' rows run from the bottom");
    }
}

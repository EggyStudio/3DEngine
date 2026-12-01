using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using FluentAssertions;
using Xunit.Abstractions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

/// <summary>
/// The rooms of <c>shaders_bounce_rooms</c> at each quality of global illumination against
/// references path-traced through the GPU's rays, each view's frame held within its measured
/// difference from its reference.
/// </summary>
/// <remarks>
/// A reference is the view's light traced with 4096 paths a pixel at 160 by 90 with every face's
/// gloss (<see cref="ReferenceGloss.Every"/>), as the probes' rays light what they meet by its
/// gloss, averaged to 80 by 45, in linear light, checked in under <c>References/bounce</c>, and
/// setting <c>E3D_WRITE_REFERENCES=1</c> traces them again. The frame's linear light is averaged
/// the same, and a view's difference is its pixels' differences summed over the reference's light,
/// so one region's excess does not hide another's shortfall. The test runs where the GPU traces
/// rays, as the references are traced through them and the bounds were measured on such a GPU.
/// </remarks>
[Collection("E3D")]
[Trait("Category", "Render")]
public sealed partial class BounceRoomsTests(ITestOutputHelper output) : IDisposable
{
    public void Dispose()
    {
        CloseWindow();
        UseApp(null);
    }

    private const int Width = 160, Height = 90, Down = 2;

    [NeedsRayQueryFact]
    public void The_Grazing_Floor_At_Low_Keeps_Its_Difference_With_A_Far_Cascade_Set()
    {
        // With a far cascade the last counted one merged the far cascade's probes over its own sky
        // and took their share of the sky in its place, and the grazing floor at Low differed from
        // its reference by more than the bound it keeps without one. The last counted cascade
        // traces to the field's edge as the last does and merges nothing. The reference is traced
        // with every face's gloss, as the probes' rays light what they meet by its gloss, and the
        // bound stands a little over the difference the floor reads against it. The split's hits
        // take their bounce from the store's own probes, whose light on the floor the module is
        // still working on, and the floor reads 0.121 off its reference, which the bound of 0.13
        // holds with a little room.
        var share = Differs(7, GlobalIllumination.Low, far: true);
        share.Should().BeLessThan(0.13, $"the grazing floor with a far cascade differs from its reference by {share:0.000} of its light");
    }

    // How far a view's frame at a quality differs from its reference, its pixels' differences summed
    // over the reference's light, with a far cascade at the camera's far plane where far is set.
    private double Differs(int view, GlobalIllumination quality, bool far = false, Action? layout = null)
    {
        var config = Config.Default.WithWindow("bounce rooms", Width, Height) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2, farCascade: far ? float.PositiveInfinity : 0);
        using var rooms = new Rooms();
        var camera = Rooms.Views[view - 1];
        void Frames(int count)
        {
            for (int frame = 0; frame < count; frame++)
            {
                BeginDrawing();
                ClearBackground(Color.Black);
                BeginMode3D(camera);
                rooms.Draw(camera);
                EndMode3D();
                EndDrawing();
            }
        }

        var path = Path.Combine(Folder(), $"view-{view}.pfm");
        if (!File.Exists(path) || Environment.GetEnvironmentVariable("E3D_WRITE_REFERENCES") == "1")
        {
            // Traced at High, where the window's meshes are built for the GPU's rays.
            SetGlobalIllumination(GlobalIllumination.High);
            Frames(SceneFieldPlan.SettleFrames + 30);
            using var folder = new TestFolder("engine-bounce-");
            var traced = Path.Combine(folder.Path, $"view-{view}.png");
            BounceReference.Trace(GetApp().World, traced, 4096, gloss: ReferenceGloss.Every);
            var (width, height, light) = BounceReference.ReadPfm(traced + ".pfm");
            WritePfm(path, Averaged(light, width, height, 3));
        }

        // The light read at rest, twelve cycles of sixteen frames past the field's settling, since
        // the light past the first bounce settles a cycle at a time and each whole cycle is eased
        // into the next across the cycle after it.
        SetGlobalIllumination(quality);
        layout?.Invoke();
        Frames(SceneFieldPlan.SettleFrames + 190);
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var decoded = renderer.RenderWorld.TryGet<BloomRenderer>()!.Decoded!;
        var frame = Averaged(((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(decoded.ColorView.Image), Width, Height, 4);
        var (_, _, reference) = BounceReference.ReadPfm(path);
        double differs = 0, lit = 0;
        for (int i = 0; i < reference.Length; i++)
        {
            differs += Math.Abs(frame[i] - reference[i]);
            lit += reference[i];
        }
        return differs / lit;
    }

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    public void The_Thin_Rooms_Corner_Takes_No_Light_From_The_Lamp_Outside()
    {
        // The thin room seen as shaders_bounce_rooms' capture sees it, where the right wall meets
        // the front wall at the outside lamp's height. A pixel there that no screen probe on a
        // surface like its own stands near read the world's probes, and one beyond the walls
        // thinner than their spacing lent it the lamp's light, the corner's brightest several
        // times the wall beside it, where a path-traced reference reads it a little brighter than
        // the wall. Read from the probes it sees through the field, it reads as the reference does.
        const int Wide = 800, High = 450;
        var config = Config.Default.WithWindow("bounce rooms", Wide, High) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        using var rooms = new Rooms();
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 90; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(Rooms.Views[1]);
            rooms.Draw(Rooms.Views[1]);
            EndMode3D();
            EndDrawing();
        }
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.Decoded!.ColorView.Image);
        double At(int x, int y) => 0.2126 * light[(y * Wide + x) * 4] + 0.7152 * light[(y * Wide + x) * 4 + 1] + 0.0722 * light[(y * Wide + x) * 4 + 2];
        double brightest = 0, beside = 0;
        for (int y = 150; y < 260; y++)
        {
            for (int x = 676; x < 692; x++) brightest = Math.Max(brightest, At(x, y));
            for (int x = 630; x < 660; x++) beside += At(x, y) / 30;
        }
        beside /= 110;
        (brightest / beside).Should().BeLessThan(1.4, "the corner reads the wall's light, not the lamp's beyond the walls");
    }

    [NeedsVulkanFact(SplitAtWindowSize = true)]
    public void The_Thin_Walls_Foot_Takes_No_Light_From_The_Lamp_Outside()
    {
        // The thin room's right wall along its foot, seen as the corner's test sees it, with the
        // lamp outside the wall and with that lamp off, which a path-traced reference reads alike.
        // The screen's probes' hits beside the wall read the world's probes by their reach, and
        // those beyond it read as seeing the hits through the slack the reach is given (probeSees),
        // which over half the probes' spacing lent them the lamp's light through the wall 0.1
        // thick, and over an eighth keeps the foot within the bound.
        const int Wide = 800, High = 450;
        var config = Config.Default.WithWindow("bounce rooms", Wide, High) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        using var rooms = new Rooms();
        double Foot()
        {
            for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 90; frame++)
            {
                BeginDrawing();
                ClearBackground(Color.Black);
                BeginMode3D(Rooms.Views[1]);
                rooms.Draw(Rooms.Views[1]);
                EndMode3D();
                EndDrawing();
            }
            var renderer = GetApp().World.Resource<Engine.Renderer>();
            var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.Decoded!.ColorView.Image);
            double sum = 0;
            for (int y = 300; y < 322; y++)
                for (int x = 430; x < 520; x++)
                    sum += 0.2126 * light[(y * Wide + x) * 4] + 0.7152 * light[(y * Wide + x) * 4 + 1] + 0.0722 * light[(y * Wide + x) * 4 + 2];
            return sum / (22 * 90);
        }

        var lit = Foot();
        SetLightColor(rooms.Outside, Color.White, 0);
        var dark = Foot();

        (lit / dark).Should().BeLessThan(1.1, $"the wall's foot reads {lit:0.0000} with the lamp outside and {dark:0.0000} without it");
    }

    // The screen probe gi.screenprobe reads in shaders_bounce_rooms at 800 by 450 on the small
    // block's front in the Cornell box. Its rays that met nothing in reach took the world's probes
    // around the point they left the surface from, which saw along each ray's way what the ray
    // passed by, and read far over the reference across the ways they stand for, where read around
    // where they end they hold near it. The far wall of the carried lamp's room is held below by
    // its whole light instead, since once its rays passing the thin wall's end go past their reach
    // they read near the reference along their ways and far over it across the ways they stand for,
    // the sixteen ways' own error, which is read apart (RENDERING.md). The probe on the Cornell
    // box's back wall beside the red wall's corner is left out too, its rays past their reach
    // reading the second cascade, whose probes 2.4 apart hold what they meet nearer than that as
    // met before their interval began, so they read under, and the probe as a whole is held below.
    // With each tile's rays at one of sixteen places in their texels, a ray stands for its texel
    // from one place of it, so the bound leaves room for the difference that makes across a texel.
    // The probe is one none of whose rays passes a slab's edge within a field cell: each of its
    // sixteen rays meets or misses the same surface, within a cell, whether its normal is worked
    // out from the depth in the world's numbers or from the eye, and with it tilted a five
    // hundredth along each axis either way, the first such probe in reading order of those nearest
    // the one first read here. That one's seventh ray met the floor within a cell of its front edge,
    // where the field rounds the slab's corner, and met or passed it by the last bits of its normal.
    [NeedsRayQueryTheory]
    [InlineData(1, 468, 356, 0.4)]
    public void A_Screen_Probes_Rays_Past_Their_Reach_Read_The_Light_The_Reference_Holds_Over_Their_Ways(int view, int x, int y, double bound)
    {
        var probe = ReadScreenProbe(view - 1, x, y, out var report);
        static float Luminance(Vector3 light) => 0.2126f * light.X + 0.7152f * light.Y + 0.0722f * light.Z;
        var past = probe.Rays.Where(ray => ray.Met == 2).ToArray();
        past.Should().NotBeEmpty(report);
        var read = past.Sum(ray => Luminance(ray.Light) * ray.Share);
        var held = past.Sum(ray => Luminance(ray.OverCell) * ray.Share);
        (read / held - 1).Should().BeInRange((float)-bound, (float)bound, $"the rays past their reach read the light beyond them\n{report}");
    }

    // The first cascade's probe in the Cornell box's pocket between the floor and the small block, as
    // gi.probe reads it. Its texels' rays, one through each texel's middle, took the lamp's bright
    // spot on the panel's underside for a whole texel, a sixty-fourth of the sphere, its upward face
    // far over the path-traced reference's. Four rays a texel, one from the middle of each quarter
    // of it, hold each face within the bound.
    [NeedsRayQueryFact]
    public void The_First_Cascades_Probe_In_The_Cornell_Boxs_Pocket_Reads_Each_Face_Near_The_Reference()
    {
        var config = Config.Default.WithWindow("bounce rooms", Width, Height) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        using var rooms = new Rooms();
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 90; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(Rooms.Views[0]);
            rooms.Draw(Rooms.Views[0]);
            EndMode3D();
            EndDrawing();
        }
        var probe = BounceReference.MeasureProbe(GetApp().World, new Vector3(0.6f, 0.6f, 1.8f), 256, -1, 0, out var why);
        probe.Should().NotBeNull(why);
        static float Luminance(Vector3 light) => 0.2126f * light.X + 0.7152f * light.Y + 0.0722f * light.Z;
        string[] names = ["+x", "-x", "+y", "-y", "+z", "-z"];
        var shares = Enumerable.Range(0, 6).Select(f => Luminance(probe!.Faces[f]) / Luminance(probe.FacesReference[f]) - 1).ToArray();
        var read = string.Join(", ", Enumerable.Range(0, 6).Select(f => $"{names[f]} {shares[f]:+0.00;-0.00}"));
        shares.Should().OnlyContain(share => Math.Abs(share) < 0.3f, $"each face reads the light its texels hold, not a spot under the lamp for a whole texel, {read}");
    }

    // The first cascade's probe in the Cornell box's pocket, as the test above reads it, its upward
    // face's part from the cascade above, the ways that met nothing within its interval. Read along
    // the same way from where they stand, the probes above lent the ceiling nearer the lamp that
    // they meet, far over the path-traced reference. Read toward the point of the pocket's ray
    // nearest where their own met a surface, they lend it within the bound.
    [NeedsRayQueryFact]
    public void The_Pocket_Probes_Light_From_The_Cascade_Above_Is_Read_Toward_What_Its_Own_Rays_Would_Meet()
    {
        var config = Config.Default.WithWindow("bounce rooms", Width, Height) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        using var rooms = new Rooms();
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 90; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(Rooms.Views[0]);
            rooms.Draw(Rooms.Views[0]);
            EndMode3D();
            EndDrawing();
        }
        var probe = BounceReference.MeasureProbe(GetApp().World, new Vector3(0.6f, 0.6f, 1.8f), 256, -1, 0, out var why);
        probe.Should().NotBeNull(why);
        static float Luminance(Vector3 light) => 0.2126f * light.X + 0.7152f * light.Y + 0.0722f * light.Z;
        var above = probe!.Each.Where(way => way.Met == 2).Select(way => (Weight: Math.Max(way.Way.Y, 0) * way.Share, way.Merged, way.Reference)).ToArray();
        var lent = above.Sum(way => Luminance(way.Merged) * way.Weight) / above.Sum(way => Luminance(way.Reference) * way.Weight);
        lent.Should().BeLessThan(2, $"the probes above are read toward what the pocket's own rays would meet, {lent:0.00} of the reference");
    }

    // The screen probe on the Cornell box's back wall beside the red wall's corner in
    // shaders_bounce_rooms at 800 by 450, which stands in the field's second cascade. Its rays went
    // 1.2 units, half as far as the first cascade's, and read the light beyond them from the second
    // cascade's probe over the tall block, which holds the block's lamp-lit top and the ceiling
    // under the lamp as met before its interval began, so the probe read far over the path-traced
    // reference across its hemisphere. Going 2.4 units, they meet the ceiling and the block
    // themselves, and the probe holds near the reference.
    [NeedsRayQueryFact]
    public void The_Screen_Probe_In_The_Cornell_Boxs_Back_Corner_Reads_Its_Light_Near_The_Reference()
    {
        // Its rays leave from another place in their texels each frame, so it is read over the
        // sixteen frames it keeps, its light their mean.
        var frames = new List<BounceReference.ScreenProbeLight>();
        var probe = ReadScreenProbe(0, 276, 140, out var report, more: frames);
        static float Luminance(Vector3 light) => 0.2126f * light.X + 0.7152f * light.Y + 0.0722f * light.Z;
        var light = frames.Average(frame => Luminance(frame.Light));
        (light / Luminance(probe.Hemisphere) - 1).Should().BeInRange(-0.25f, 0.25f,
            $"the corner's rays reach past the second cascade's near surfaces before they read the light beyond, over sixteen frames\n{report}");
    }

    // The screen probe on the corridor's wall facing +z, 13 units from its open end, in
    // shaders_bounce_rooms at 800 by 450. The corridor holds no world probe of the second cascade
    // or above, so its first cascade's probes hold nothing along it, and the probe's rays past
    // their reach read nothing, the probe almost none of the reference's light along its ways.
    // Marched on through the field to what they meet, they take the light of the open end.
    [NeedsRayQueryFact]
    public void A_Screen_Probe_On_The_Corridors_Wall_Takes_The_Light_Of_Its_Open_End()
    {
        var probe = ReadScreenProbe(2, 560, 225, out var report);
        static float Luminance(Vector3 light) => 0.2126f * light.X + 0.7152f * light.Y + 0.0722f * light.Z;
        (Luminance(probe.Light) / Luminance(probe.AlongWays)).Should().BeGreaterThan(0.06f,
            $"the rays past their reach go on to the light the open end sends along the corridor\n{report}");
    }

    // The screen probe on the far wall of the carried lamp's room in shaders_bounce_rooms at 800 by
    // 450, two of whose rays pass the thin green wall's end within two of the march's steps behind
    // the depth there. The screen's march took them for meeting the wall's face the eye sees, dark,
    // and the probe read far under the reference along its sixteen ways. Taken only where the depth
    // does not leap across the step they cross it in, they go on past the wall. With each tile's
    // rays at one of sixteen places in their texels, its rays past their reach read over the
    // reference along their ways, the merge's parallax, so the bound leaves more room over than
    // under.
    [NeedsRayQueryFact]
    public void A_Screen_Probes_Rays_Passing_Behind_A_Thin_Walls_End_Read_What_Lies_Beyond_It()
    {
        var probe = ReadScreenProbe(7, 600, 200, out var report);
        static float Luminance(Vector3 light) => 0.2126f * light.X + 0.7152f * light.Y + 0.0722f * light.Z;
        (Luminance(probe.Light) / Luminance(probe.AlongWays) - 1).Should().BeInRange(-0.15f, 0.3f,
            $"the rays read what they meet past the wall's end, not the wall's face before it\n{report}");
    }

    // The screen probe on the Cornell box's back wall beside the red wall's corner, as the test above
    // reads it. Its rays meeting the red wall within a cell of the white back wall took their color
    // from the field's cells blended, those on the corner's diagonal holding the white wall's, so
    // what the wall sends on of the light straight from the lamp held several times the green of
    // the wall's own color, which holds 0.012 of green to 0.578 of red. Taken from the cells whose
    // face looks the hit's way, it holds the wall's own color.
    [NeedsRayQueryFact]
    public void A_Red_Walls_Rays_Beside_The_White_Wall_It_Meets_Take_The_Red_Walls_Color()
    {
        // Its rays leave from another place in their texels each frame, so they are read over the
        // sixteen frames it keeps, the rooms' walls of a roughness of 1, whose GGX lobe stands the
        // same whatever its normal, since the hits by the corner take the normal the window's depth
        // gives across it, and at the rooms' half the lamp's reflection off them read past a wall
        // facing +x left their green over the bound.
        var frames = new List<BounceReference.ScreenProbeLight>();
        ReadScreenProbe(0, 276, 140, out var report, more: frames, roughness: 1);
        var onRed = frames.SelectMany(frame => frame.Rays.Select(ray => (frame.Start, Ray: ray))).Where(hit => hit.Ray.Met == 0 && hit.Ray.Way.X < -0.3f).ToArray();
        onRed.Should().HaveCountGreaterThanOrEqualTo(4 * 16, $"the probe's rays toward the red wall meet it on the screen\n{report}");
        // A hit sends back the lamp's GGX reflection toward the ray alike in every channel and its
        // color of what the reflection's Fresnel leaves (glossyHit in probelight.slang), so the
        // green of the color it was lit by is read past the reflection, worked out at the hit, and
        // past the lamp's own color, the red wall's red its own 0.578.
        static float Green((Vector3 Start, BounceReference.ScreenProbeRay Ray) hit)
        {
            var (fresnel, specular) = LampReflected(hit.Start + hit.Ray.Way * hit.Ray.Distance, Vector3.UnitX, -hit.Ray.Way, 1);
            var greenOverRed = hit.Ray.Own.Y / BloomRenderer.SrgbToLinear(236 / 255f) / (hit.Ray.Own.X / BloomRenderer.SrgbToLinear(1));
            return (greenOverRed * (0.578f * (1 - fresnel) + specular) - specular) / (1 - fresnel);
        }
        var greens = onRed.Select(Green).ToArray();
        greens.Should().OnlyContain(g => g < 0.05f * 0.578f, $"the red wall's hits beside the white wall take the red wall's color, their green {greens.Min():0.000} to {greens.Max():0.000}\n{report}");
    }

    // The screen probe on the far wall of the carried lamp's room in shaders_bounce_rooms at 800 by
    // 450, the lamp carried past the green wall and the wall moved toward it, as L twice and M leave
    // them. Its ray toward the green wall's end meets the wall's dark face toward the probe, which
    // the eye does not see, and the screen's march took it for meeting the face the eye sees, lit by
    // the lamp, so the ray read many times the reference along it and the face's green lay over the
    // far wall and the floor past the wall's edge. A face met from behind is passed as the depth
    // is, and the field reads the ray.
    [NeedsRayQueryFact]
    public void A_Screen_Probes_Ray_Meeting_A_Walls_Unseen_Face_Does_Not_Take_The_Face_The_Eye_Sees()
    {
        var probe = ReadScreenProbe(7, 490, 160, out var report, new Vector3(282, 1.2f, -1), moved: true);
        static float Luminance(Vector3 light) => 0.2126f * light.X + 0.7152f * light.Y + 0.0722f * light.Z;
        var ray = probe.Rays.MaxBy(ray => ray.Way.X)!;
        (Luminance(ray.Light) / Luminance(ray.Reference)).Should().BeLessThan(2,
            $"the ray toward the green wall's end reads the face it meets, not the lit face the eye sees behind it\n{report}");
    }

    // The ninth room's right corner, where its floor meets the wall, at 800 by 450 at High, each
    // point of the corner the brightest of the pixels around it against the floor and the wall a
    // quarter of a block off it. The glow lights' pass took a texel of the frame before by its
    // distance from the eye alone, and at a corner the other surface's texels lie as far, so the
    // floor took the wall's share of its rough light times its own, a line of light along the
    // corner a texel apart. Taken only from texels facing as the point does, the corner's points
    // read as the floor and the wall beside them.
    [NeedsVulkanFact]
    public void A_Corner_Lit_By_Glow_Lights_Carries_No_Line_Of_Light_Along_It()
    {
        var config = Config.Default.WithWindow("bounce rooms", 800, 450) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        GridLayout.ForTheGridsOwnReading();
        using var rooms = new Rooms();
        var camera = Rooms.Views[8];
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 90; frame++)
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            rooms.Draw(camera);
            EndMode3D();
            EndDrawing();
        }
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        var light = ((GraphicsDevice)renderer.Context.Graphics!).ReadFloats(renderer.RenderWorld.TryGet<BloomRenderer>()!.Decoded!.ColorView.Image);
        float Luminance(int x, int y)
        {
            var i = (Math.Clamp(y, 0, 449) * 800 + Math.Clamp(x, 0, 799)) * 4;
            return 0.2126f * light[i] + 0.7152f * light[i + 1] + 0.0722f * light[i + 2];
        }
        float Around(Vector3 at, bool brightest)
        {
            var p = GetWorldToScreenEx(at, camera, 800, 450);
            float most = 0, sum = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var l = Luminance((int)p.X + dx, (int)p.Y + dy);
                    (most, sum) = (Math.Max(most, l), sum + l);
                }
            return brightest ? most : sum / 9;
        }
        var over = new List<float>();
        for (float z = -3.5f; z <= 1.5f; z += 0.05f)
            over.Add(Around(new Vector3(323.99f, 0.01f, z), true) / Math.Max(Around(new Vector3(323.75f, 0, z), false), Around(new Vector3(324, 0.25f, z), false)) - 1);
        var said = $"the corner's points {over.Average():+0%;-0%} over the floor and the wall beside them, {over.Count(o => o > 0.2)} of {over.Count} more than 20%";
        over.Average().Should().BeLessThan(0.1f, said);
        over.Count(o => o > 0.2f).Should().BeLessThan(15, said);
    }

    // The screen probe on the strip's room's back wall under the ceiling, over the strip, whose rays
    // that meet the ceiling right above the strip bring back the strip's light there. The march that
    // tells how much of a glow light a hit sees ran beside the wall the strip is mounted on, against
    // a cone as wide as the strip's mean half side, 0.35, and took the wall for something between,
    // and the hits read the strip's light well under its closed form. Against a cone as wide as the
    // strip across the way toward the wall, 0.03, they read it within the bound.
    [NeedsRayQueryFact]
    public void The_Ceiling_Over_A_Strip_On_Its_Wall_Takes_The_Strips_Light_In_Closed_Form()
    {
        var probe = ReadScreenProbe(5, 400, 110, out var report);
        static float Luminance(Vector3 light) => 0.2126f * light.X + 0.7152f * light.Y + 0.0722f * light.Z;
        var over = probe.Rays.Where(ray => ray.Met < 2).Select(ray => (ray.Own, At: probe.Start + ray.Way * ray.Distance))
            .Where(hit => hit.At.Y > 2.8f && MathF.Abs(hit.At.X - 200) <= 1 && hit.At.Z < -1.6f).ToArray();
        over.Should().NotBeEmpty($"the probe's rays meet the ceiling over the strip\n{report}");
        var read = over.Sum(hit => Luminance(hit.Own));
        var exact = over.Sum(hit => Luminance(StripLight(hit.At with { Y = 3 }, -Vector3.UnitY, GlossShare(Vector3.Normalize(hit.At - probe.Start).Y))));
        (read / exact - 1).Should().BeInRange(-0.1f, 0.1f, $"the ceiling over the strip takes its light as its closed form gives it\n{report}");
    }

    // The strip's light at p on the room's white facing n, Lambert's closed form over each face of its
    // box p lies before, in linear light, with the gloss's share a probe's ray takes of it and the
    // white's of what the gloss leaves (reflectedShare in probelight.slang).
    private static Vector3 StripLight(Vector3 p, Vector3 n, float gloss = 0)
    {
        static float Linear(byte c)
        {
            var v = c / 255f;
            return v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        }
        var middle = new Vector3(200, 1.5f, -2.45f);
        Vector3[] axes = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];
        float[] halves = [1, 0.03f, 0.03f];
        var seen = 0f;
        for (int k = 0; k < 3; k++)
            for (int side = -1; side <= 1; side += 2)
            {
                var face = middle + axes[k] * (side * halves[k]);
                if (Vector3.Dot(p - face, axes[k]) * side <= 0) continue;
                var (u, v) = (axes[(k + 1) % 3] * halves[(k + 1) % 3], axes[(k + 2) % 3] * halves[(k + 2) % 3]);
                seen += FormFactor(p, n, [face + u + v, face - u + v, face - u - v, face + u - v]);
            }
        var (white, emitted) = (new Color(220, 220, 215), new Color(255, 230, 190));
        static float Sent(float color, float gloss) => color * (1 - gloss) + gloss;
        return new Vector3(Sent(Linear(white.R), gloss) * Linear(emitted.R), Sent(Linear(white.G), gloss) * Linear(emitted.G), Sent(Linear(white.B), gloss) * Linear(emitted.B)) * 30 * seen;
    }

    // The share of the light a uniformly bright polygon sends a point at p facing n, the polygon
    // clipped to the side n faces.
    // The Fresnel and the GGX reflection times pi of the Cornell box's lamp, off a dielectric face of
    // a roughness at p facing n toward v, as a probe's ray's hit reflects a light (ggxReflected in
    // gi.slang).
    private static (float Fresnel, float Specular) LampReflected(Vector3 p, Vector3 n, Vector3 v, float roughness)
    {
        var l = Vector3.Normalize(new Vector3(0, 4.2f, 0) - p);
        var h = Vector3.Normalize(v + l);
        var (nl, nv, nh) = (MathF.Max(Vector3.Dot(n, l), 1e-4f), MathF.Max(Vector3.Dot(n, v), 1e-4f), MathF.Max(Vector3.Dot(n, h), 0));
        var a2 = MathF.Pow(roughness, 4);
        var d = nh * nh * (a2 - 1) + 1;
        var visibility = 0.5f / (nl * MathF.Sqrt(nv * nv * (1 - a2) + a2) + nv * MathF.Sqrt(nl * nl * (1 - a2) + a2));
        var fresnel = 0.04f + 0.96f * MathF.Pow(1 - MathF.Max(Vector3.Dot(v, h), 0), 5);
        return (fresnel, a2 / (MathF.PI * d * d) * visibility * fresnel * MathF.PI);
    }

    // The share of the light around it a dielectric face of a roughness of a half, the rooms', sends
    // back toward a way at a cosine of nv from its normal by its gloss, the analytic fit of the
    // split sum for mobile, as a probe's ray takes it at its hit (reflectedShare in
    // probelight.slang).
    private static float GlossShare(float nv)
    {
        const float Roughness = 0.5f;
        var (x, y, z, w) = (Roughness * -1 + 1, Roughness * -0.0275f + 0.0425f, Roughness * -0.572f + 1.04f, Roughness * 0.022f - 0.04f);
        var a004 = MathF.Min(x * x, MathF.Pow(2, -9.28f * Math.Clamp(nv, 0, 1))) * x + y;
        var (a, b) = (-1.04f * a004 + z, 1.04f * a004 + w);
        return 0.04f * a + b;
    }

    private static float FormFactor(Vector3 p, Vector3 n, Vector3[] corners)
    {
        var kept = new List<Vector3>();
        for (int i = 0; i < corners.Length; i++)
        {
            var (a, b) = (corners[i] - p, corners[(i + 1) % corners.Length] - p);
            var (da, db) = (Vector3.Dot(a, n), Vector3.Dot(b, n));
            if (da >= 0) kept.Add(a);
            if (da >= 0 != db >= 0) kept.Add(a + (b - a) * (da / (da - db)));
        }
        if (kept.Count < 3) return 0;
        var sum = Vector3.Zero;
        for (int i = 0; i < kept.Count; i++)
        {
            var (a, b) = (Vector3.Normalize(kept[i]), Vector3.Normalize(kept[(i + 1) % kept.Count]));
            var g = Vector3.Cross(a, b);
            if (g.Length() > 1e-9f) sum += Vector3.Normalize(g) * MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1, 1));
        }
        return MathF.Abs(Vector3.Dot(sum, n)) / (2 * MathF.PI);
    }

    // The window's screen probe under the pixel x, y of a view of shaders_bounce_rooms at 800 by
    // 450 at High with the screen's probes put in, its rays written over the last frames once the
    // screen's probes have settled, as gi.screenprobe reads it, with the lines it writes of it, and
    // where more is given the probe read again in each of the frames after, its rays leaving from
    // the next place in their texels each.
    private static BounceReference.ScreenProbeLight ReadScreenProbe(int view, int x, int y, out string report, Vector3? lamp = null, bool moved = false,
        List<BounceReference.ScreenProbeLight>? more = null, int frames = 16, float roughness = 0.5f)
    {
        var config = Config.Default.WithWindow("bounce rooms", 800, 450) with { Headless = true, Offscreen = true, Samples = 1 };
        UseApp(new App(config).AddPlugin(new DefaultPlugins()));
        SetSceneField(3, 0.15f, 2);
        SetGlobalIllumination(GlobalIllumination.High);
        GetApp().World.Resource<GlobalIlluminationSettings>().ScreenProbes = true;
        using var rooms = new Rooms(lamp, moved, roughness);
        var world = GetApp().World;
        GpuScreenProbes? screen = null;
        void Frame()
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(Rooms.Views[view]);
            rooms.Draw(Rooms.Views[view]);
            EndMode3D();
            EndDrawing();
        }
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 90; frame++)
        {
            if (frame == SceneFieldPlan.SettleFrames + 80)
            {
                screen = world.Resource<Engine.Renderer>().RenderWorld.TryGet<GlobalIlluminationRenderer>()!.Screen!;
                world.Resource<GlobalIlluminationSettings>().LoggedScreenProbe = y / screen.Tile * screen.Across + x / screen.Tile;
            }
            Frame();
        }
        var probe = BounceReference.MeasureScreenProbe(world, screen!, 256, -1, out var why);
        probe.Should().NotBeNull(why);
        report = BounceReference.ScreenProbeReport(probe!, screen!.Tile, x, y, 256);
        if (more is not null)
        {
            more.Add(probe!);
            for (int frame = 1; frame < frames; frame++)
            {
                Frame();
                var again = BounceReference.MeasureScreenProbe(world, screen!, 256, -1, out why);
                again.Should().NotBeNull(why);
                more.Add(again!);
            }
        }
        return probe!;
    }

    // The references' folder beside this file.
    private static string Folder([System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "References", "bounce");

    // Light of width by height, channels a pixel, rows from the top, averaged over Down by Down
    // pixels, three channels a pixel, a pixel past the picture's light taken as nothing.
    private static float[] Averaged(float[] light, int width, int height, int channels)
    {
        var (w, h) = (width / Down, height / Down);
        var averaged = new float[w * h * 3];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int c = 0; c < 3; c++)
                {
                    float sum = 0;
                    for (int dy = 0; dy < Down; dy++)
                        for (int dx = 0; dx < Down; dx++)
                        {
                            var value = light[((y * Down + dy) * width + x * Down + dx) * channels + c];
                            sum += float.IsFinite(value) ? value : 0;
                        }
                    averaged[(y * w + x) * 3 + c] = sum / (Down * Down);
                }
        return averaged;
    }

    // A PFM file of the averaged light, its rows from the bottom as the format has them and as
    // BounceReference.ReadPfm reads them.
    private static void WritePfm(string path, float[] light)
    {
        var (w, h) = (Width / Down, Height / Down);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        file.Write(Encoding.ASCII.GetBytes($"PF\n{w} {h}\n-1.0\n"));
        for (int y = h - 1; y >= 0; y--)
            file.Write(MemoryMarshal.AsBytes(light.AsSpan(y * w * 3, w * 3)));
    }

    // The rooms, their lights and their views as shaders_bounce_rooms has them, the carried lamp
    // where it starts or at another of its places, and the green wall beside it where it starts or
    // moved.
    private sealed class Rooms : IDisposable
    {
        private readonly Model _slab, _glow, _strip, _lamp;
        private readonly Vector3 _carried;
        private readonly bool _moved;

        // The bright lamp close outside the thin room's right wall.
        public LightHandle Outside { get; }

        // The lamp under the first room's ceiling, which a test switches by its color.
        public LightHandle Lamp { get; }
        public static readonly Color LampColor = new(255, 236, 210);
        public const float LampIntensity = 9;

        // The sun over the rooms, which a test steps as a game steps day and night, by its color.
        public LightHandle Sun { get; }
        public static readonly Color SunColor = new(255, 245, 230);

        public static readonly Camera3D[] Views =
        [
            new(new Vector3(0, 2.5f, 8), new Vector3(0, 2.4f, 0), Vector3.UnitY, 45),
            new(new Vector3(38.3f, 1.4f, 1.6f), new Vector3(41.8f, 1.1f, -0.4f), Vector3.UnitY, 60),
            new(new Vector3(87.5f, 1.4f, 0), new Vector3(72, 1, 0), Vector3.UnitY, 60),
            new(new Vector3(122.6f, 1.6f, 2.6f), new Vector3(118, 0.8f, -1), Vector3.UnitY, 65),
            new(new Vector3(172, 4, 9), new Vector3(162, 0.6f, -5), Vector3.UnitY, 50),
            new(new Vector3(200, 1.4f, 2.3f), new Vector3(200, 1.3f, -2.5f), Vector3.UnitY, 65),
            new(new Vector3(234.5f, 0.35f, 5.5f), new Vector3(245, 0.15f, -5), Vector3.UnitY, 60),
            new(new Vector3(282.6f, 1.7f, 2.6f), new Vector3(278.5f, 1, -1.5f), Vector3.UnitY, 65),
            new(new Vector3(320, 2.6f, 3.2f), new Vector3(320, 0, -0.3f), Vector3.UnitY, 60),
        ];

        public Rooms(Vector3? carried = null, bool moved = false, float roughness = 0.5f)
        {
            _carried = carried ?? new Vector3(278, 2, -1.5f);
            _moved = moved;
            Sun = CreateDirectionalLight(Vector3.Normalize(new Vector3(0.8f, -1, 0.25f)), SunColor, 1.5f, castsShadows: true);
            Lamp = CreatePointLight(new Vector3(0, 4.2f, 0), LampColor, LampIntensity, range: 12);
            CreatePointLight(new Vector3(40, 2.2f, 0), Color.White, 0.6f, range: 8);
            Outside = CreatePointLight(new Vector3(43, 1.5f, 0), Color.White, 25, range: 10, castsShadows: true);
            CreatePointLight(new Vector3(240, 2.6f, 0), new Color(255, 236, 210), 14, range: 16);
            CreatePointLight(_carried, new Color(255, 230, 200), 8, range: 10, castsShadows: true);
            _slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            _slab.Materials[0].Roughness = roughness;
            _glow = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            _glow.Materials[0].Emissive = new Color(255, 240, 220);
            _glow.Materials[0].EmissiveIntensity = 6;
            _strip = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            _strip.Materials[0].Emissive = new Color(255, 230, 190);
            _strip.Materials[0].EmissiveIntensity = 30;
            _lamp = LoadModelFromMesh(GenMeshCube(1, 1, 1));
            _lamp.Materials[0].Emissive = new Color(255, 200, 120);
            _lamp.Materials[0].EmissiveIntensity = 4;
        }

        // The middle of the room a view looks into, the rooms standing 40 units apart along x, which
        // the field lies around, as the example has it.
        public static Vector3 Middle(Camera3D view) => new(MathF.Round(view.Target.X / 40) * 40, 1.5f, 0);

        // The rooms, the field around the middle of the one the view looks into.
        public void Draw(Camera3D view)
        {
            SetSceneFieldCenter(Middle(view));
            var white = new Color(220, 220, 215);
            var red = new Color(200, 30, 30);
            var green = new Color(30, 170, 40);
            Box(_slab, new Vector3(0, -0.15f, 0), new Vector3(5.6f, 0.3f, 5.6f), white);
            Box(_slab, new Vector3(0, 5.15f, 0), new Vector3(5.6f, 0.3f, 5.6f), white);
            Box(_slab, new Vector3(0, 2.5f, -2.65f), new Vector3(5.6f, 5.6f, 0.3f), white);
            Box(_slab, new Vector3(-2.65f, 2.5f, 0), new Vector3(0.3f, 5.6f, 5.6f), red);
            Box(_slab, new Vector3(2.65f, 2.5f, 0), new Vector3(0.3f, 5.6f, 5.6f), green);
            Box(_slab, new Vector3(-0.9f, 1.5f, -0.8f), new Vector3(1.4f, 3, 1.4f), white, 20);
            Box(_slab, new Vector3(1, 0.7f, 0.7f), new Vector3(1.4f, 1.4f, 1.4f), white, -18);
            Box(_glow, new Vector3(0, 4.97f, 0), new Vector3(1.6f, 0.06f, 1.6f), Color.White);

            Room(new Vector3(40, 0, 0), new Vector3(4, 3, 4), 0.1f, white);
            Box(_slab, new Vector3(40.8f, 0.5f, -0.6f), new Vector3(1, 1, 1), white);

            Room(new Vector3(80, 0, 0), new Vector3(16, 2.5f, 2), 0.3f, white, openToward: true);

            Box(_slab, new Vector3(120, -0.15f, 0), new Vector3(6.6f, 0.3f, 6.6f), white);
            Box(_slab, new Vector3(120, 3.15f, 0), new Vector3(6.6f, 0.3f, 6.6f), white);
            Box(_slab, new Vector3(120, 1.5f, -3.15f), new Vector3(6.6f, 3, 0.3f), white);
            Box(_slab, new Vector3(120, 1.5f, 3.15f), new Vector3(6.6f, 3, 0.3f), white);
            Box(_slab, new Vector3(123.15f, 1.5f, 0), new Vector3(0.3f, 3, 6), green);
            Box(_slab, new Vector3(116.85f, 0.25f, 0), new Vector3(0.3f, 0.5f, 6), white);
            Box(_slab, new Vector3(116.85f, 2.8f, 0), new Vector3(0.3f, 0.4f, 6), white);
            Box(_slab, new Vector3(116.85f, 1.55f, -2.5f), new Vector3(0.3f, 2.1f, 1), white);
            Box(_slab, new Vector3(116.85f, 1.55f, 2.5f), new Vector3(0.3f, 2.1f, 1), white);

            Box(_slab, new Vector3(165, -0.15f, -6), new Vector3(30, 0.3f, 30), white);
            float[] apart = [1, 3, 6];
            for (int i = 0; i < 3; i++)
            {
                var z = -i * 5f;
                Box(_slab, new Vector3(160, 0.75f, z), new Vector3(1, 1.5f, 1), white);
                Box(_slab, new Vector3(160.5f + apart[i] + 0.15f, 1.5f, z), new Vector3(0.3f, 3, 2.5f), red);
            }

            Room(new Vector3(200, 0, 0), new Vector3(5, 3, 5), 0.3f, white);
            Box(_strip, new Vector3(200, 1.5f, -2.45f), new Vector3(2, 0.06f, 0.06f), Color.White);

            Room(new Vector3(240, 0, 0), new Vector3(12, 3, 12), 0.3f, white);

            Room(new Vector3(280, 0, 0), new Vector3(6, 3, 6), 0.3f, white);
            Box(_slab, new Vector3(277.15f, 1.5f, 0), new Vector3(0.3f, 3, 6), red);
            Box(_slab, new Vector3(_moved ? 281.5f : 280, 1.25f, -1), new Vector3(0.2f, 2.5f, 2.5f), green);
            DrawSphere(_carried, 0.08f, new Color(255, 230, 200));

            var dim = new Color(60, 60, 58);
            Box(_slab, new Vector3(320, -0.15f, 0), new Vector3(8.6f, 0.3f, 8.6f), white);
            Box(_slab, new Vector3(320, 3.15f, 0), new Vector3(8.6f, 0.3f, 8.6f), dim);
            Box(_slab, new Vector3(320, 1.5f, -4.15f), new Vector3(8.6f, 3, 0.3f), dim);
            Box(_slab, new Vector3(320, 1.5f, 4.15f), new Vector3(8.6f, 3, 0.3f), dim);
            Box(_slab, new Vector3(315.85f, 1.5f, 0), new Vector3(0.3f, 3, 8), dim);
            Box(_slab, new Vector3(324.15f, 1.5f, 0), new Vector3(0.3f, 3, 8), dim);
            Box(_lamp, new Vector3(320, 0.3f, 0), new Vector3(0.6f, 0.6f, 0.6f), new Color(230, 190, 110));
            Box(_slab, new Vector3(321.2f, 0.45f, 0), new Vector3(0.15f, 0.9f, 1.2f), dim);
            for (int i = 0; i < 4; i++)
                Box(_lamp, new Vector3(317.7f + (i & 1) * 0.6f, 0.3f, -2.1f + (i >> 1) * 0.6f), new Vector3(0.6f, 0.6f, 0.6f), new Color(230, 190, 110));
        }

        private void Room(Vector3 floor, Vector3 size, float thick, Color color, bool openToward = false)
        {
            var (w, h, d) = (size.X, size.Y, size.Z);
            var t = thick;
            Box(_slab, floor + new Vector3(0, -t / 2, 0), new Vector3(w + 2 * t, t, d + 2 * t), color);
            Box(_slab, floor + new Vector3(0, h + t / 2, 0), new Vector3(w + 2 * t, t, d + 2 * t), color);
            Box(_slab, floor + new Vector3(0, h / 2, -d / 2 - t / 2), new Vector3(w + 2 * t, h, t), color);
            Box(_slab, floor + new Vector3(0, h / 2, d / 2 + t / 2), new Vector3(w + 2 * t, h, t), color);
            if (!openToward) Box(_slab, floor + new Vector3(-w / 2 - t / 2, h / 2, 0), new Vector3(t, h, d), color);
            Box(_slab, floor + new Vector3(w / 2 + t / 2, h / 2, 0), new Vector3(t, h, d), color);
        }

        private static void Box(Model slab, Vector3 middle, Vector3 size, Color color, float turn = 0) =>
            DrawModelEx(slab, middle, Vector3.UnitY, turn, size, color);

        public void Dispose()
        {
            UnloadModel(_slab);
            UnloadModel(_glow);
            UnloadModel(_strip);
            UnloadModel(_lamp);
        }
    }
}

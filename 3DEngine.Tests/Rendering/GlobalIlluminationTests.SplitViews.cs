using System.Numerics;
using FluentAssertions;
using RadianceCascades;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// The views drawn beside the window through cameras of their own, gathered from the split
// cascades' store over depths of their own.
public sealed partial class GlobalIlluminationTests
{
    [NeedsSplitTraceFact(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    public void Split_A_Floor_Drawn_Into_A_Render_Texture_Alone_Gathers_The_Sky_From_The_Store_Over_Its_Own_Depth()
    {
        // A floor under a sky of 1 drawn into a render texture through a camera of its own, the
        // window showing the texture alone, so the texture's points alone ask for the store's
        // probes, each the frame after it is drawn, about the texture's eye. Its pixels of the
        // floor gather 1 as the window's do under an even sky, and its pixels of the sky none. From
        // the first frame every view fades by the store's reach, made or not, so none reads the
        // grid's probes while the store waits for the field.
        Open();
        SetAmbientLight(Color.White, 1);
        SetGlobalIllumination(GlobalIllumination.Low);
        GetApp().World.Resource<GlobalIlluminationSettings>().Layout = ProbeLayout.Split;
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var texture = LoadRenderTexture(160, 96);
        var camera = new Camera3D(new Vector3(0, 1.5f, 4), new Vector3(0, 0.5f, 0), Vector3.UnitY, 50);
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        void Frame()
        {
            BeginDrawing();
            BeginTextureMode(texture);
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            DrawModelEx(slab, new Vector3(0, -0.5f, 0), Vector3.UnitY, 0, new Vector3(40, 1, 40), Color.Gray);
            EndMode3D();
            EndTextureMode();
            ClearBackground(Color.Black);
            DrawTexture(texture.Texture, 0, 0, Color.White);
            EndDrawing();
        }
        Frame();
        var device = (GraphicsDevice)renderer.Context.Graphics!;
        var lit = renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!;
        lit.SplitReach(renderer.RenderWorld, device).Should().Be((float)GpuSplitStore.Reach(GlobalIlluminationRenderer.SplitShape),
            "every view fades by the store's reach from the first frame");
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 20; frame++) Frame();

        lit.Split.Should().NotBeNull("the split layout keeps its store for the texture's points");
        lit.Surface.Should().BeNull("the window draws no meshes through a camera");
        var surface = renderer.RenderWorld.TryGet<TargetIllumination>()!.ByTarget.Values.Single().Surface;
        surface.Should().NotBeNull("the texture's pixels are gathered from the store");
        var light = GlobalIlluminationStages.Of(device).ReadSurfaceGather(surface!);
        float At(uint x, uint y) => light[(y * surface!.Width + x) * 4];
        var (width, height) = (surface!.Width, surface.Height);
        var floor = Enumerable.Range(0, (int)width).Select(x => At((uint)x, height - 4)).ToArray();
        var sky = Enumerable.Range(0, (int)width).Select(x => At((uint)x, 2)).ToArray();
        output.WriteLine($"rays {lit.Rays is not null} floor {floor.Min():F4} to {floor.Max():F4} sky {sky.Min():F4} to {sky.Max():F4}");
        sky.Should().AllSatisfy(v => v.Should().Be(-1, "a pixel of the sky holds no surface"));
        // Within the bound the window's floor holds to at Low, the field's march losing a share
        // of the sky.
        floor.Should().AllSatisfy(v => v.Should().BeApproximately(1, 0.015f, "a pixel of the texture's floor gathers the sky"));
        UnloadRenderTexture(texture);
        UnloadModel(slab);
    }

    [NeedsSplitTraceFact(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    public void Split_A_Probe_s_Face_Down_Gathers_The_Sky_On_The_Floor_Over_Its_Own_Depth_And_Its_Face_Up_Gathers_None()
    {
        // A probe over a floor under a sky of 1, each of its faces drawn with a depth and normals
        // of its own the frame ahead of it, whose points ask for the store's probes in the frame
        // between, and gathered from the store as it is drawn. The face looking down shows the
        // floor alone and gathers 1 across it, and the face looking up shows the sky and gathers
        // none.
        Open();
        SetAmbientLight(Color.White, 1);
        SetGlobalIllumination(GlobalIllumination.Low);
        GetApp().World.Resource<GlobalIlluminationSettings>().Layout = ProbeLayout.Split;
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var camera = new Camera3D(new Vector3(0, 1.5f, 4), new Vector3(0, 0.5f, 0), Vector3.UnitY, 50);
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        void Frame()
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            DrawModelEx(slab, new Vector3(0, -0.5f, 0), Vector3.UnitY, 0, new Vector3(40, 1, 40), Color.Gray);
            EndMode3D();
            EndDrawing();
        }
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 10; frame++) Frame();
        var device = (GraphicsDevice)renderer.Context.Graphics!;
        renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!.Split.Should().NotBeNull("the store is made once the field is whole");

        // Each face's gather read in the frame it is drawn, the faces drawn in their order.
        var probe = CreateReflectionProbe(new Vector3(0, 1, 0), new Vector3(8, 4, 8));
        var faces = new List<float[]>();
        for (int frame = 0; frame < 60 && faces.Count < 6; frame++)
        {
            Frame();
            if (renderer.RenderWorld.TryGet<TargetIllumination>()?.ByTarget.GetValueOrDefault(ModelRenderer.ProbeCaptureLights)?.Surface is { } surface)
                faces.Add(GlobalIlluminationStages.Of(device).ReadSurfaceGather(surface));
        }
        faces.Should().HaveCount(6, "each face is gathered as it is drawn");
        float[] Lights(float[] face) => [.. Enumerable.Range(0, face.Length / 4).Select(i => face[i * 4])];
        var (up, down) = (Lights(faces[2]), Lights(faces[3]));
        output.WriteLine($"down {down.Min():F4} to {down.Max():F4} up {up.Min():F4} to {up.Max():F4}");
        up.Should().AllSatisfy(v => v.Should().Be(-1, "the face looking up shows the sky alone"));
        down.Should().AllSatisfy(v => v.Should().BeApproximately(1, 0.015f, "the face looking down shows the floor, which gathers the sky"));
        UnloadReflectionProbe(probe);
        UnloadModel(slab);
    }

    [NeedsSplitTraceFact(SplitAtWindowSize = true)]
    [Trait("Category", "Render")]
    public void Split_A_Probe_Captured_Again_Clears_Its_Faces_Gathers_By_The_Frame_s_Own_Commands()
    {
        // A face's gather is let go two frames after the face is drawn and made again in the next
        // capture, its texels cleared to none as it is made. The frame's own commands clear it, so
        // a capture again submits nothing alone to wait for.
        Open();
        SetAmbientLight(Color.White, 1);
        SetGlobalIllumination(GlobalIllumination.Low);
        GetApp().World.Resource<GlobalIlluminationSettings>().Layout = ProbeLayout.Split;
        var slab = LoadModelFromMesh(GenMeshCube(1, 1, 1));
        var camera = new Camera3D(new Vector3(0, 1.5f, 4), new Vector3(0, 0.5f, 0), Vector3.UnitY, 50);
        var renderer = GetApp().World.Resource<Engine.Renderer>();
        void Frame()
        {
            BeginDrawing();
            ClearBackground(Color.Black);
            BeginMode3D(camera);
            DrawModelEx(slab, new Vector3(0, -0.5f, 0), Vector3.UnitY, 0, new Vector3(40, 1, 40), Color.Gray);
            EndMode3D();
            EndDrawing();
        }
        for (int frame = 0; frame < SceneFieldPlan.SettleFrames + 10; frame++) Frame();
        var device = (GraphicsDevice)renderer.Context.Graphics!;
        renderer.RenderWorld.TryGet<GlobalIlluminationRenderer>()!.Split.Should().NotBeNull("the store is made once the field is whole");
        var probe = CreateReflectionProbe(new Vector3(0, 1, 0), new Vector3(8, 4, 8));
        for (int frame = 0; frame < 60 && !IsReflectionProbeReady(probe); frame++) Frame();
        IsReflectionProbeReady(probe).Should().BeTrue("the first capture finishes");

        var before = device.SingleSubmits;
        UpdateReflectionProbe(probe);
        int frames = 0;
        while (frames < 60 && !IsReflectionProbeReady(probe))
        {
            Frame();
            frames++;
        }
        output.WriteLine($"ready again after {frames} frames, {device.SingleSubmits - before} submitted alone");
        IsReflectionProbeReady(probe).Should().BeTrue("the capture again finishes");
        (device.SingleSubmits - before).Should().Be(0, "each face's gather is cleared by the frame's own commands");
        UnloadReflectionProbe(probe);
        UnloadModel(slab);
    }
}

using System.Numerics;
using FluentAssertions;
using static Engine.E3D;

namespace Engine.Tests.Rendering;

// The light about a mesh that a skeleton bends.
public sealed partial class VoxelLightTests
{
    [NeedsVulkanFact]
    public void A_Bent_Arm_Takes_And_Keeps_Off_The_Light_As_A_Still_Mesh_In_Its_Pose()
    {
        var block = Open(voxels: true, sky: 1);
        var file = Path.Combine(AppContext.BaseDirectory, "resources", "arm.gltf");
        var (arm, clip) = (LoadModel(file), LoadModelAnimations(file)[0]);
        Frame(Eye, At, () => Block(block, new(-20, -1, -20), new(20, 0, 20)));
        UpdateModelAnimation(arm, clip, clip.KeyframeCount - 1);
        GetApp().World.Resource<MeshStore>().TryGetData(arm.Meshes[0].Id, out var rest, out var indices).Should().BeTrue();
        var bent = Skinning.Posed(arm, 0, rest);
        var (shape, shows) = (LoadModelFromMesh(UploadMesh(bent, indices)), Shows(bent, indices));
        shape.Materials[0] = arm.Materials[arm.MeshMaterial[0]];
        var (none, still, posed) = (Light(block, null), Light(block, shape), Light(block, arm));
        var (floor, own) = (new List<(float None, float Still, float Posed)>(), new List<(float None, float Still, float Posed)>());
        for (int y = 0; y < none.Length; y++)
            for (int x = 0; x < none[y].Length; x++)
                if (none[y][x] >= 0 && still[y][x] >= 0 && posed[y][x] >= 0) (shows(x, y) ? own : floor).Add((none[y][x], still[y][x], posed[y][x]));
        var shaded = floor.Where(point => point.Still < 0.97f * point.None).ToArray();
        string Say(string name, IReadOnlyCollection<(float None, float Still, float Posed)> points) =>
            $"{name}, {points.Count} points, {points.Average(p => p.None):F3} without it, {points.Average(p => p.Still):F3} as a still mesh, {points.Average(p => p.Posed):F3} posed, "
            + $"{points.Average(p => MathF.Abs(p.Posed - p.Still)):F4} apart, {points.Min(p => p.Posed / p.Still):F3} to {points.Max(p => p.Posed / p.Still):F3}";
        output.WriteLine(Say("the shaded floor", shaded));
        output.WriteLine(Say("the arm", own));
        shaded.Should().HaveCountGreaterThan(40, "the arm keeps the sky off the floor under it");
        shaded.Average(p => p.Posed / p.Still).Should().BeApproximately(1, 0.03f, "posed it shades as much");
        shaded.Average(p => p.None / p.Still).Should().BeGreaterThan(1.05f, "which is more than nothing");
        own.Average(p => p.Posed / p.Still).Should().BeApproximately(1, 0.05f, "its own faces take the same light");
    }

    private static readonly Vector3 Eye = new(0, 3, 6), At = new(-0.5f, 1, 0);

    // The light over a floor with a model on it or none, from a store that held nothing before.
    private static float[][] Light(Model block, Model? shown)
    {
        void Draw() => Frame(Eye, At, () =>
        {
            Block(block, new(-20, -1, -20), new(20, 0, 20));
            if (shown is not null) DrawModel(shown, Vector3.Zero, 2, new Color(200, 200, 200));
        });
        SetGlobalIllumination(GlobalIllumination.Off);
        for (int frame = 0; frame < 40; frame++) Draw();
        SetGlobalIllumination(GlobalIllumination.High);
        UntilShown(Draw);
        var posed = shown is { Skins.Length: > 0 };
        for (int frame = 0; posed && Renderer.VoxelMovers is null && frame < 20_000; frame++) Draw();
        for (int frame = 0; frame < 200; frame++) Draw();
        if (posed) Renderer.VoxelMovers!.Copies.Standing.Should().Be(2, "the arm has two bones");
        return Rows();
    }

    // Whether a ray from the eye through a point of the light, a row of them from the foot up,
    // meets a mesh drawn at twice its size.
    private static Func<int, int, bool> Shows(ModelVertex[] vertices, uint[] indices) => (x, y) =>
    {
        var surface = Renderer.Surface!;
        var at = new Vector2((x + 0.5f) * 96 / surface.Width, (surface.Height - y - 0.5f) * 64 / surface.Height);
        var ray = GetScreenToWorldRay(at, new Camera3D(Eye, At, Vector3.UnitY, 60));
        Vector3 Corner(int i) => 2 * vertices[indices[i]].Position;
        for (int i = 0; i + 2 < indices.Length; i += 3)
            if (GetRayCollisionTriangle(ray, Corner(i), Corner(i + 1), Corner(i + 2)).Hit) return true;
        return false;
    };
}

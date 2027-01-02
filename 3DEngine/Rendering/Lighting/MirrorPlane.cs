using System.Numerics;

namespace Engine;

/// <summary>
/// The plane the window's glossy surfaces lying in it mirror the scene in, a world resource
/// <c>E3D.SetReflectionPlane</c> sets and the renderer reads each frame.
/// </summary>
internal sealed class ReflectionPlane
{
    /// <summary>The plane's normal, of unit length.</summary>
    public Vector3 Normal { get; set; }

    /// <summary>How far along <see cref="Normal"/> from the origin the plane lies.</summary>
    public float Height { get; set; }
}

/// <summary>
/// Draws the window's view mirrored in the program's plane (<see cref="ReflectionPlane"/>) into a
/// picture at half the window's size, which a glossy surface lying in the plane reads at its pixel's
/// place (<c>mirrored</c> in lights.slang).
/// </summary>
/// <remarks>
/// The window's batches are drawn again through its view-projection mirrored in the plane, turned
/// upside down so the mirror keeps each face's order of corners and the faces turned from the eye
/// are still left out, with its near plane laid along the plane, so what lies under a water's
/// surface is cut away rather than mirrored up through it (Lengyel's oblique depth projection,
/// read straight off the view-projection, whose depth row it replaces). They are lit by the
/// window's lights and its shadow maps, the light kept linear, and the particles drawn over them.
/// Where the voxel store lights the window, the mirrored view's points take their light from the
/// same cells over a depth of its own, darkened by an occlusion of its own, as a render target's
/// do. Anywhere else it takes the light from beyond the probes with no occlusion. The shapes
/// drawn by calls in the frame are left out. A batch wholly under the plane is passed over before
/// it is drawn, the near plane culling as it clips. The picture is copied into an image with its
/// mips, which a rough surface reads a blurred level of.
/// </remarks>
internal sealed class MirrorRenderer : IDisposable
{
    /// <summary>How far off the plane, in world units, a surface still takes its image, all of it on the plane and none that far off.</summary>
    internal const float Reach = 0.1f;

    private GpuPlanarReflection? _planar;
    private readonly List<(long Frame, IDisposable Held)> _retired = [];
    private long _frame;

    /// <summary>
    /// The mirrored view's pixels for a window of <paramref name="window"/>, half of its own each
    /// way.
    /// </summary>
    internal static Extent2D SizeFor(Extent2D window) => new(Math.Max(1, window.Width / 2), Math.Max(1, window.Height / 2));

    /// <summary>The picture drawn this frame, or none before the first.</summary>
    internal GpuPlanarReflection? Picture => _planar;

    /// <summary>
    /// Whether the mirrored view was drawn whole since the plane was set, every pipeline it draws
    /// with made, which the window reads it from on.
    /// </summary>
    /// <remarks>
    /// Its pipelines are made on worker threads the first time they are asked for, the view drawn
    /// without the batches still waiting for theirs and the window reading none of it until a frame
    /// draws it whole, so the frame a plane is first set in waits for no compile.
    /// </remarks>
    internal bool Whole { get; private set; }

    /// <summary>Whether the window reads the mirrored view this frame, drawn and drawn whole once.</summary>
    internal static bool Shows(RenderWorld renderWorld) => Draws(renderWorld) && renderWorld.TryGet<MirrorRenderer>() is { Whole: true };

    /// <summary>
    /// Whether this frame draws the mirrored view, a plane set and the window drawing its scene
    /// through a camera on the side of the plane its normal points to.
    /// </summary>
    internal static bool Draws(RenderWorld renderWorld) =>
        renderWorld.TryGet<ReflectionPlane>() is { } plane && renderWorld.TryGet<WindowView>() is { } view
        && Vector3.Dot(plane.Normal, view.Eye) > plane.Height && renderWorld.TryGet<SwapchainTarget>() is not null
        && BloomRenderer.ShowsScene(renderWorld) && renderWorld.TryGet<ModelDrawList>() is { WindowViewProjection: not null };

    /// <summary>
    /// The window's view-projection mirrored in the plane of <paramref name="normal"/> lying
    /// <paramref name="height"/> along it, turned upside down, its near plane the plane itself.
    /// </summary>
    internal static Matrix4x4 Mirrored(Matrix4x4 viewProjection, Vector3 normal, float height) =>
        Oblique(Matrix4x4.CreateReflection(new Plane(normal, -height)) * viewProjection * Matrix4x4.CreateScale(1, -1, 1), new Vector4(normal, -height));

    /// <summary>
    /// The mirrored view of a camera given by its eye and its view-projection with the eye at
    /// nothing (<paramref name="eye"/>), as an eye and a view-projection with that eye at nothing:
    /// the eye mirrored in the plane, worked in doubles, and the turn mirrored in the plane through
    /// the world's origin, its near plane the plane laid against the mirrored eye, so the mirrored
    /// view holds no float of the world's size and is pushed from its eye as the window's is.
    /// </summary>
    internal static ViewEye Mirrored(ViewEye eye, Vector3 normal, float height)
    {
        // How far the eye stands along the normal past the plane, which the mirrored eye stands as
        // far before it, and the plane stands along the normal from the mirrored eye.
        var along = (double)normal.X * eye.Eye.X + (double)normal.Y * eye.Eye.Y + (double)normal.Z * eye.Eye.Z - height;
        var mirroredEye = new Vector3((float)(eye.Eye.X - 2 * along * normal.X), (float)(eye.Eye.Y - 2 * along * normal.Y),
            (float)(eye.Eye.Z - 2 * along * normal.Z));
        var turned = Matrix4x4.CreateReflection(new Plane(normal, 0)) * eye.Turned * Matrix4x4.CreateScale(1, -1, 1);
        return new ViewEye(mirroredEye, Oblique(turned, new Vector4(normal, -(float)along)));
    }

    // The mirrored view with its depth row made the plane given in the space it takes points from:
    // the plane in clip space gives the corner of the frustum furthest from it, and the depth row
    // becomes the plane scaled to put that corner on the far plane, so depth runs from 0 on the
    // plane to 1 there and a point under the plane falls before the near plane.
    private static Matrix4x4 Oblique(Matrix4x4 mirrored, Vector4 plane)
    {
        if (!Matrix4x4.Invert(mirrored, out var inverse)) return mirrored;
        var inClip = Vector4.Transform(plane, Matrix4x4.Transpose(inverse));
        var corner = Vector4.Transform(new Vector4(MathF.Sign(inClip.X), MathF.Sign(inClip.Y), 1, 1), inverse);
        var depth = plane / Vector4.Dot(plane, corner);
        (mirrored.M13, mirrored.M23, mirrored.M33, mirrored.M43) = (depth.X, depth.Y, depth.Z, depth.W);
        return mirrored;
    }

    /// <summary>Draws the mirrored view this frame, where <see cref="Draws"/> says so, ahead of the window's scene that reads it.</summary>
    public void Draw(RenderContext renderContext, RenderWorld renderWorld)
    {
        Retire();
        if (!Draws(renderWorld) || renderContext.Device is not GraphicsDevice device || renderWorld.TryGet<ModelRenderer>() is not { } models)
        {
            Whole = false;
            return;
        }
        var plane = renderWorld.TryGet<ReflectionPlane>()!;
        var view = renderWorld.TryGet<WindowView>()!;
        var window = renderWorld.TryGet<SwapchainTarget>()!.Extent;
        if (_planar is null || _planar.Window != window)
        {
            if (_planar is not null) _retired.Add((_frame, _planar));
            _planar = device.CreatePlanarReflection(window.Width, window.Height);
        }

        var viewProjection = Mirrored(view.ViewProjection, plane.Normal, plane.Height);
        // The mirrored view's eye and turn from the window's, where the frame noted them, so the
        // passes push it from its eye against the frame's origin.
        if (view.Turned is { } turned)
            renderWorld.TryGet<ModelDrawList>()?.NoteEye(viewProjection, Mirrored(new ViewEye(view.Eye, turned), plane.Normal, plane.Height));
        var eye = Vector3.Transform(view.Eye, Matrix4x4.CreateReflection(new Plane(plane.Normal, -plane.Height)));
        // Cleared to the window's clear color, in linear light, so what no mesh covers shows what
        // the window shows.
        var clear = renderWorld.TryGet<ClearColor>() is { } windowClear
            ? new ClearColor(BloomRenderer.SrgbToLinear(windowClear.R), BloomRenderer.SrgbToLinear(windowClear.G), BloomRenderer.SrgbToLinear(windowClear.B), 1)
            : ClearColor.Black;
        var target = _planar.Target;
        // Its points ask for the cells of the voxel store and take their light, over its own
        // depth. It is gathered by the eye the frame noted alone, since the middle of its near
        // plane lies on the program's plane.
        if (view.Turned is { } fromEye && renderWorld.TryGet<IIlluminationPasses>() is { MakesAsked: true } light)
        {
            renderWorld.TryGet<AmbientOcclusionRenderer>()?.DrawMirrored(renderContext, renderWorld, ModelRenderer.MirrorLights, target.Extent, viewProjection,
                fromEye);
            light.DrawTarget(renderContext, renderWorld, ModelRenderer.MirrorLights, target.Extent, viewProjection);
        }
        var pass = renderContext.BeginTrackedRenderPass(new RenderPassDescriptor(
            target.RenderPass, target.Framebuffer, target.Extent, LoadOp.Clear, StoreOp.Store, clear));
        pass.SetViewport(0, 0, target.Extent.Width, target.Extent.Height, 0, 1);
        pass.SetScissor(0, 0, target.Extent.Width, target.Extent.Height);
        // By the window's lights at a probe's faces' exposure (BoundProbes.MirrorBinding), its
        // indirect light the cells' where they gave it, and else the light from beyond the
        // probes.
        models.Draw(pass, target.RenderPass, renderContext, renderWorld, 0, viewProjection, ModelRenderer.MirrorLights, depth: true, waitless: true);
        Whole |= !models.PipelinesPending;
        renderWorld.TryGet<ParticleRenderer>()?.Draw(pass, target.RenderPass, renderContext, renderWorld, ModelRenderer.MirrorLights, viewProjection, eye);
        pass.EndRenderPass();
        device.RecordPlanarReflection(renderContext.CommandBuffer, _planar);
    }

    // Destroys a picture let go for a window of another size once no frame in flight reads it.
    private void Retire()
    {
        _frame++;
        for (int i = _retired.Count - 1; i >= 0; i--)
        {
            if (_frame - _retired[i].Frame < GpuTextures.RetireFrames) continue;
            _retired[i].Held.Dispose();
            _retired.RemoveAt(i);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var (_, held) in _retired) held.Dispose();
        _retired.Clear();
        _planar?.Dispose();
        _planar = null;
    }
}

/// <summary>
/// Render graph node that draws the window's view mirrored in the program's plane, after the
/// shadow maps the window's pass reads and before that pass, which reads the mirrored picture.
/// </summary>
internal sealed class MirrorNode : INode
{
    /// <inheritdoc />
    public void Run(RenderGraphContext graphContext, RenderContext renderContext, RenderWorld renderWorld) =>
        renderWorld.TryGet<MirrorRenderer>()?.Draw(renderContext, renderWorld);
}

namespace Engine;

internal sealed partial class GlobalIlluminationRenderer
{
    // The frame's copies handed to the ray scene, kept from frame to frame.
    private readonly List<RayInstance> _rayCopies = [];

    // Whether the split cascades' rays meet the window's meshes through the device's ray tracing,
    // at the top quality where the device traces rays, the split's build that traces them was made
    // and gi.rays leaves them on, where elsewhere they march the scene field. The light swept
    // through the field meets no mesh.
    private static bool TracesMeshes(RenderWorld renderWorld, GraphicsDevice device) =>
        renderWorld.TryGet<GlobalIlluminationSettings>() is { Quality: GlobalIllumination.High, RaysOff: false } && device.CanQueryRays
        && GlobalIlluminationStages.Of(device).SplitTracesRays && !Sweeps(renderWorld, device);

    // The window's meshes for the device's ray tracing, which the split cascades' rays meet the
    // meshes through, at the top quality where the device traces rays and the split's build that
    // traces them was made, a skinned mesh, whose posed shape no vertices on the CPU hold, left
    // out, and each marked where global illumination carries it as a glow light, for the
    // reference. The meshes the field leaves out as blended go in apart, for the path traced
    // reference alone.
    private void RecordRays(RenderContext renderContext, RenderWorld renderWorld, GraphicsDevice device, SceneFieldPlan? plan)
    {
        // Where the light is taken from the voxels, only the pixels' rays to the glow lights meet
        // them.
        if (TracesMeshes(renderWorld, device) && (_glowMarched > 0 || !LightsVoxels(renderWorld, device))
            && renderWorld.TryGet<SceneFieldRenderer>() is { } fields)
        {
            // Made with its top level left for the record below to build in the frame's commands.
            _rays ??= device.CreateRayScene(built: false);
            _rays.Reserved = renderWorld.TryGet<GlobalIlluminationSettings>()!.ReservedRayCorners;
            var copies = _rayCopies;
            copies.Clear();
            var textures = renderWorld.TryGet<TextureStore>();
            // A mesh over shader buffers, whose triangles the CPU does not hold, is passed over.
            foreach (var (instance, skinned) in fields.Drawn)
                if (!skinned && fields.HoldsTriangles(instance.Vertices)) copies.Add(new RayInstance(instance.Vertices, instance.World, instance.Color, instance.Emission, instance.Roughness, instance.Metallic,
                    plan is not null && fields.Carried(instance, plan.CellSize), instance.LightThrough, instance.Texture, instance.NormalMap, instance.NormalScale, instance.Tint,
                    Cutoff: instance.Cutoff, Cover: fields.CoverOf(instance, textures)));
            // The blended copies after every solid one, so a solid copy's place among them is the
            // same with them as without.
            foreach (var (instance, blend, eyeAlone) in fields.Blended)
                copies.Add(new RayInstance(instance.Vertices, instance.World, instance.Color, instance.Emission, instance.Roughness, instance.Metallic, false, 0,
                    instance.Texture, instance.NormalMap, instance.NormalScale, instance.Tint, blend, instance.DoubleSided, eyeAlone));
            try
            {
                _retired.Add((_frame, device.RecordRayScene(renderContext.CommandBuffer, _rays, copies, mesh => fields.CornersOf((ModelVertex[])mesh),
                    mesh => fields.CornerColorsOf((ModelVertex[])mesh), fields.Recolored, mesh => fields.UvsOf((ModelVertex[])mesh),
                    renderWorld.TryGet<RenderOrigin>())));
                GlobalIlluminationStages.Of(device).MarkGlobalIllumination(renderContext.CommandBuffer, "gi_rays");
            }
            catch (DeviceMemoryException e)
            {
                // The GPU's own rays are a part of the top quality the field stands in for, so where
                // their structures do not fit they are left off rather than the program stopping.
                Logger.Warn($"The GPU's own rays are left off, the scene's distance field tracing what they would. {e.Message}");
                var settings = renderWorld.TryGet<GlobalIlluminationSettings>()!;
                (settings.RaysOff, settings.RaysLeftOff) = (true, e.Message);
                _retired.Add((_frame, _rays));
                _rays = null;
            }
        }
        else if (_rays is not null)
        {
            _retired.Add((_frame, _rays));
            _rays = null;
        }
    }
}

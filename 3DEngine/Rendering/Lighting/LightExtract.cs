using System.Numerics;

namespace Engine;

/// <summary>
/// Extracts entities with a <see cref="Light"/> component (placed by their <see cref="Transform"/>
/// when they have one) into render entities carrying
/// <see cref="RenderLight"/>, plus a flat <see cref="RenderLights"/> singleton on the
/// <see cref="RenderWorld"/>.
/// </summary>
/// <remarks>
/// The render-side per-frame buckets are cleared by <see cref="RenderWorld.ClearEntities"/>
/// before the extract runs; the singleton list is cleared here at the top of <see cref="Run"/>.
/// </remarks>
internal sealed class LightExtract : IExtractSystem
{
    /// <inheritdoc />
    public void Run(World world, RenderWorld renderWorld)
    {
        // The environment is a world resource, there with or without an ECS.
        if (world.TryGetResource<EnvironmentMap>(out var environment)) renderWorld.Set(environment);
        else renderWorld.Remove<EnvironmentMap>();
        if (world.TryGetResource<EnvironmentLight>(out var environmentLight)) renderWorld.Set(environmentLight);
        else renderWorld.Remove<EnvironmentLight>();
        if (world.TryGetResource<ShadowSettings>(out var shadows)) renderWorld.Set(shadows);
        else renderWorld.Remove<ShadowSettings>();
        if (world.TryGetResource<ReflectionPlane>(out var plane)) renderWorld.Set(plane);
        else renderWorld.Remove<ReflectionPlane>();
        if (world.TryGetResource<BloomSettings>(out var bloom)) renderWorld.Set(bloom);
        else renderWorld.Remove<BloomSettings>();
        if (world.TryGetResource<AmbientOcclusionSettings>(out var occlusion)) renderWorld.Set(occlusion);
        else renderWorld.Remove<AmbientOcclusionSettings>();
        if (world.TryGetResource<VolumetricFogSettings>(out var fog)) renderWorld.Set(fog);
        else renderWorld.Remove<VolumetricFogSettings>();
        if (world.TryGetResource<FrameEffects>(out var effects)) renderWorld.Set(effects);
        else renderWorld.Remove<FrameEffects>();
        if (renderWorld.TryGet<BloomRenderer>() is { } exposed) exposed.FrameSeconds = world.TryGetResource<Time>(out var frame) ? (float)frame.DeltaSeconds : 0;
        if (world.TryGetResource<SceneFieldSettings>(out var field))
        {
            // The room the frame has and what the field costs of it, which raise its triangle budget.
            if (world.TryGetResource<FrameProfile>(out var profile))
                (field.RoomMs, field.FieldMs) = (profile.Average("wait"), profile.Average("cpu.scene_field") + profile.Average("gpu.scene_field"));
            renderWorld.Set(field);
        }
        else renderWorld.Remove<SceneFieldSettings>();
        if (world.TryGetResource<SubsurfaceSettings>(out var subsurface)) renderWorld.Set(subsurface);
        else renderWorld.Remove<SubsurfaceSettings>();

        if (!world.TryGetResource<EcsWorld>(out var ecs)) return;

        // The probes and their captures are one object for both worlds, since extraction and the
        // passes run on the same thread.
        var probes = world.GetOrInsertResource(static () => new ReflectionProbes());
        // A world the program moved by a whole step moves the probes with it before they are
        // taken, so a probe moved with it is not captured again.
        if (world.TryGetResource<WorldMove>(out var move) && move.Pending is { } step) probes.Move(step);
        probes.Sync(ecs, world.TryGetResource<Time>(out var time) ? time.ElapsedSeconds : 0);
        renderWorld.Set(probes);

        var lights = renderWorld.TryGet<RenderLights>() ?? new RenderLights();
        lights.All.Clear();
        renderWorld.Set(lights);

        foreach (var (entity, light) in ecs.Query<Light>())
        {
            // Identity when the entity has no transform, as an ambient light often has not.
            // Position and orientation in world space, composed through parents when it has one.
            Matrix4x4.Decompose(TransformPropagation.WorldMatrix(ecs, entity), out _, out var rotation, out var position);
            var t = new Transform(position, rotation, Vector3.One);

            // A directional or spot light points along its entity's -Z. Apply only the
            // rotation (translation goes into Position; scale is irrelevant for direction).
            var direction = Vector3.Normalize(Vector3.Transform(-Vector3.UnitZ, t.Rotation));
            if (!float.IsFinite(direction.X)) direction = -Vector3.UnitZ;

            // An angle past 90 degrees has no cone to speak of, and an inner angle past the outer
            // one is taken as the outer, so the fade is never inverted.
            var outer = Math.Clamp(light.OuterAngle, 0f, 90f);
            var inner = Math.Clamp(light.InnerAngle, 0f, outer);
            var render = new RenderLight
            {
                MainEntityId = entity,
                Kind = light.Kind,
                Position = t.Position,
                Direction = direction,
                EmittedColor = light.Color * light.Intensity,
                Range = Math.Max(0f, light.Range),
                CosInner = MathF.Cos(float.DegreesToRadians(inner)),
                CosOuter = MathF.Cos(float.DegreesToRadians(outer)),
                CastsShadows = light.CastsShadows,
            };

            int renderEntity = renderWorld.Spawn();
            renderWorld.Entities.Add(renderEntity, render);
            lights.All.Add(render);
        }
    }
}
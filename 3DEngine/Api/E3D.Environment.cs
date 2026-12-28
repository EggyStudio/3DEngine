using System.Numerics;

namespace Engine;

public static partial class E3D
{
    /// <summary>
    /// Lights models from all around by an equirectangular image of sRGB color, a sky photo or a
    /// painted gradient, which smooth and metal surfaces reflect and rough ones scatter.
    /// </summary>
    /// <remarks>
    /// The image is decoded here, and the next frame uploads it and filters it by roughness on the
    /// GPU into a cube map with faces 64 texels wide, so a map can change while a level runs. With a
    /// map set, models are lit by it and the ECS's light entities, where with neither they are
    /// drawn unlit. <see cref="DrawSkybox()"/> draws it as a background. A map set here takes the
    /// place of the day sky <see cref="SetSkyTime"/> starts, ending it.
    /// </remarks>
    /// <exception cref="ArgumentException">The image is empty.</exception>
    public static void SetEnvironmentMap(Image equirectangular, float intensity = 1)
    {
        World.InsertResource(EnvironmentMap.FromEquirectangular(equirectangular, intensity));
        EndDaySky();
    }

    /// <summary>
    /// Lights models from all around by an equirectangular image file. A Radiance <c>.hdr</c> keeps
    /// light past white, so a sun outshines its sky, and any other image is read as sRGB color.
    /// </summary>
    /// <returns>Whether the file was read, with the reason in the log when not.</returns>
    public static bool SetEnvironmentMap(string fileName, float intensity = 1)
    {
        var path = ResolveFile(fileName);
        if (path is null)
        {
            ApiLogger.Warn($"SetEnvironmentMap: '{fileName}' was not found beside the program or in the working directory.");
            return false;
        }

        try
        {
            if (Path.GetExtension(path).Equals(".hdr", StringComparison.OrdinalIgnoreCase))
                World.InsertResource(EnvironmentMap.FromHdrFile(File.ReadAllBytes(path), intensity));
            else
                World.InsertResource(EnvironmentMap.FromEquirectangular(LoadImage(path), intensity));
            EndDaySky();
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            ApiLogger.Warn($"SetEnvironmentMap: '{fileName}' could not be read. {ex.Message}");
            return false;
        }
    }

    /// <summary>Stops lighting models by an environment map, and ends the day sky where it runs.</summary>
    public static void UnloadEnvironmentMap()
    {
        World.RemoveResource<EnvironmentMap>();
        EndDaySky();
    }

    /// <summary>
    /// Sets how much of the environment map's light reaches the scene, <paramref name="intensity"/>
    /// of it times <paramref name="tint"/>, apart from the sky the map draws, 1 and white unless set.
    /// </summary>
    /// <remarks>
    /// <see cref="SetEnvironmentMap(Image, float)"/>'s intensity scales the map's light and the sky
    /// <see cref="DrawSkybox()"/> draws alike, and this the light alone, so a scene takes a third of
    /// its sky's light under a sky drawn as bright as ever, or a whiter light than the sky. The
    /// share and tint stay through a change of map. They scale the map's whole light on a surface,
    /// what a rough one scatters and a smooth one reflects, the global illumination's sky and what
    /// a reflection probe captures, so a mirror reflects the map at the share where its reflection
    /// is not traced through the window, and the drawn sky where it is.
    /// </remarks>
    public static void SetEnvironmentLight(float intensity, Color tint)
    {
        var light = World.GetOrInsertResource(static () => new EnvironmentLight());
        light.Intensity = Math.Max(0, intensity);
        light.Tint = tint;
    }

    /// <summary>The share and tint of the environment map's light on the scene as <see cref="SetEnvironmentLight"/> left them, 1 and white unless set.</summary>
    public static (float Intensity, Color Tint) GetEnvironmentLight() =>
        TryRes<EnvironmentLight>(out var light) ? (light.Intensity, light.Tint) : (1, Color.White);

    private static ModelMesh _skyMesh;
    private static Texture2D _skySun, _skyMoon;
    private static Texture2D? _skyMoonMap;
    private static ShaderBuffer _skyStars;
    private static Shader _skyShader;
    private static bool _skyShaderFailed;

    /// <summary>
    /// Draws the environment map as the sky behind everything, through the camera of the
    /// <see cref="BeginMode3D"/> it is called inside. With no map set it draws nothing.
    /// </summary>
    /// <remarks>
    /// The sky is read from a copy of the map's image at about its own resolution, not the blurred
    /// cube that lights models, and goes through the same tonemap, so a metal's reflection matches
    /// the sky around it. <paramref name="tint"/> multiplies it, to dim it at dusk. It casts no
    /// shadow and hides <see cref="ClearBackground"/>'s color.
    /// </remarks>
    public static void DrawSkybox(Color tint)
    {
        if (_camera3D is not { } camera || !World.TryGetResource<EnvironmentMap>(out _) || SkyShader() is not { IsValid: true } shader) return;
        if (!_skyMesh.IsValid) _skyMesh = GenMeshCube(2, 2, 2);
        // Far enough out that no side is cut by the near plane, and well inside the far one.
        var world = Matrix4x4.CreateScale(100) * Matrix4x4.CreateTranslation(camera.Position);
        // The horizon as SetSkyHorizon left it, 1 in the color's w where there is one, written each
        // draw, so a program that changes it between two cameras draws each sky with its own.
        var horizon = TryRes<SkyHorizon>(out var set) ? set : null;
        SetShaderValue(shader, GetShaderLocation(shader, "horizonColor"),
            horizon is null ? Vector4.Zero : new Vector4(horizon.Color.R / 255f, horizon.Color.G / 255f, horizon.Color.B / 255f, 1));
        SetShaderValue(shader, GetShaderLocation(shader, "horizonBlend"), horizon?.BlendDegrees ?? 0);
        // The sun's disc of a day sky with air, by its luminance through the air.
        var disc = TryRes<DaySky>(out var daySky) ? daySky.SunDisc : null;
        SetShaderValue(shader, GetShaderLocation(shader, "sunDisc"),
            disc is { } sun ? new Vector4(sun.Toward, MathF.Cos(float.DegreesToRadians(DaySky.DiscRadiusDegrees))) : Vector4.Zero);
        SetShaderValue(shader, GetShaderLocation(shader, "sunLight"), disc is { } lit ? new Vector4(lit.Light, 0) : Vector4.Zero);
        // The night of a day sky with air, the moon's disc by its luminance in its phase and the
        // stars and the Milky Way by theirs, which the air's daylight outshines by day as it does
        // in the sky (DaySky.Night).
        var moon = daySky?.MoonDisc;
        // Both are loaded with the first draw of a sky with air, so no later frame waits for them
        // as the moon rises.
        if (daySky is { Day.Atmosphere: not null })
        {
            if (!_skyStars.IsValid) _skyStars = LoadShaderBuffer<uint>(DaySky.StarGrid());
            _skyMoonMap ??= MoonMap();
        }
        var map = _skyMoonMap ?? default;
        SetShaderValueTexture(shader, GetShaderLocation(shader, "moonMap"), map);
        SetShaderValue(shader, GetShaderLocation(shader, "moonDisc"),
            moon is { } m ? new Vector4(m.Toward, MathF.Sin(float.DegreesToRadians(Atmosphere.Moon.AngularDiameter / 2))) : Vector4.Zero);
        SetShaderValue(shader, GetShaderLocation(shader, "moonLight"), moon is { } ml ? new Vector4(ml.Lit, ml.Earthshine) : Vector4.Zero);
        SetShaderValue(shader, GetShaderLocation(shader, "moonSun"), moon is { } ms ? new Vector4(ms.TowardSun, map.IsValid ? 1 / DaySky.MoonMapMean : 0) : Vector4.Zero);
        var night = daySky is { Day.Atmosphere: { } air } ? (Air: air, Turn: DaySky.SiderealTurn(daySky.Hour, daySky.Days)) : default((Atmosphere.Air Air, Vector2 Turn)?);
        if (night is { } n)
        {
            SetShaderValueBuffer(shader, GetShaderLocation(shader, "stars"), _skyStars);
            var zenith = n.Air.Transmittance(0, 1);
            SetShaderValue(shader, GetShaderLocation(shader, "nightSky"),
                new Vector4(n.Turn.X, n.Turn.Y, World.GetOrInsertResource(static () => new PhysicalUnits()).PreExposure, DaySky.StarCells));
            SetShaderValue(shader, GetShaderLocation(shader, "nightAir"), new Vector4(-MathF.Log(zenith.X), -MathF.Log(zenith.Y), -MathF.Log(zenith.Z), Atmosphere.Stars.Catalog.Count));
        }
        else SetShaderValue(shader, GetShaderLocation(shader, "nightSky"), Vector4.Zero);
        Res<ModelDrawList>().Add(new ModelDraw(_skyMesh.Id, world, DrawList.Transform, tint, 0, DrawList.Target, shader.Id,
            UniformSnapshot(shader), AlphaMode: MaterialAlphaMode.Opaque, ShaderTextures: TextureSnapshot(shader), CastsShadow: false));
        // A sky with air draws its night by luminance above, and one without draws its sun, moon
        // and stars as pictures.
        if (TryRes<DaySky>(out var day) && day.Day.Atmosphere is null) DrawSkyBodies(day, camera.Position, horizon?.BlendDegrees ?? 0);
    }

    // The day sky's stars, added to the sky the model pass drew, so a faint one brightens the sky
    // behind it and never darkens it, and its sun and moon laid over it by their alpha, so their
    // pixels keep their colors where adding a pale core to a bright sky would pass white and take the
    // sky's hue through the tonemap. None writes depth, so what the world draws hides them. The draw
    // list's blend, depth mask and transform are put back as the program left them.
    private static void DrawSkyBodies(DaySky day, Vector3 eye, float blendDegrees)
    {
        if (!_skySun.IsValid)
        {
            _skySun = SkyTexture(SkyArt.SunPixels(), SkyArt.Texels, SkyArt.Texels);
            _skyMoon = SkyTexture(SkyArt.MoonPixels(), SkyArt.Cell * 4, SkyArt.Cell * 2);
        }
        var list = DrawList;
        var (blend, factors, depthMask, transform, depthTest) = (list.Blend, list.Factors, list.DepthMask, list.Transform, list.DepthTest);
        list.SetBlend(BlendMode.Additive, RlBlendFactorsFor(BlendMode.Additive));
        list.SetDepthMask(false);
        list.SetTransform(DaySky.Turn(day.Hour) * Matrix4x4.CreateTranslation(eye) * transform, depthTest: true);
        try
        {
            day.DrawStars(list.Primitive, blendDegrees);
            list.SetBlend(BlendMode.Alpha, RlBlendFactorsFor(BlendMode.Alpha));
            day.DrawSunAndMoon(list.Primitive, blendDegrees, _skySun.Id, _skyMoon.Id);
        }
        finally
        {
            list.SetTransform(transform, depthTest);
            list.SetDepthMask(depthMask);
            list.SetBlend(blend, factors);
        }
    }

    // A picture of the day sky's, sampled without filtering so its pixels stay square however large
    // they are drawn.
    private static Texture2D SkyTexture(byte[] pixels, int width, int height)
    {
        var texture = LoadTextureFromImage(new Image(pixels, width, height));
        SetTextureFilter(texture, TextureFilter.Point);
        SetTextureWrap(texture, TextureWrap.Clamp);
        return texture;
    }

    // The picture of the moon's near side, filtered between its levels so a small disc keeps its
    // mean, or none where the file is not beside the program, which leaves the disc plain.
    private static Texture2D MoonMap()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "source", "shaders", "moon", "near_side.png");
        if (!File.Exists(path))
        {
            ApiLogger.Warn("DrawSkybox: the picture of the moon is not available, so its disc is drawn plain.");
            return default;
        }
        var picture = LoadImageFromMemory(".png", File.ReadAllBytes(path));
        // A device may round the bytes of each smaller level down, which the same rounding of the
        // picture's complement in green takes out again.
        for (int i = 0; i < picture.Data.Length; i += 4) picture.Data[i + 1] = (byte)(255 - picture.Data[i]);
        var map = LoadTextureFromImage(picture);
        GenTextureMipmaps(ref map);
        SetTextureFilter(map, TextureFilter.Trilinear);
        SetTextureWrap(map, TextureWrap.Clamp);
        return map;
    }

    /// <summary>Draws the environment map as the sky behind everything, untinted.</summary>
    public static void DrawSkybox() => DrawSkybox(Color.White);

    /// <summary>
    /// Draws the sky below the horizon in <paramref name="color"/>, blended into the environment
    /// map's image over <paramref name="blendDegrees"/> above it, so land a program fades into fog
    /// of that color meets the same color past the last thing drawn. A clear color draws the image
    /// as it is again.
    /// </summary>
    /// <remarks>
    /// It changes the sky <see cref="DrawSkybox()"/> draws and nothing else, so the image's lower half
    /// still lights the scene from below through the map. The color is drawn as given, apart from
    /// <see cref="DrawSkybox(Color)"/>'s tint and the map's intensity, which scale the image alone,
    /// so it matches the color the program's own fog fades into. A blend of 0 meets the image at a
    /// sharp edge, and a few degrees leave no edge where they meet. It stays through a change of map.
    /// </remarks>
    public static void SetSkyHorizon(Color color, float blendDegrees)
    {
        if (color.A == 0)
        {
            World.RemoveResource<SkyHorizon>();
            return;
        }
        var horizon = World.GetOrInsertResource(static () => new SkyHorizon());
        horizon.Color = color;
        horizon.BlendDegrees = float.IsFinite(blendDegrees) ? Math.Clamp(blendDegrees, 0, 90) : 0;
    }

    /// <summary>
    /// The color the sky is drawn in below the horizon and the degrees it blends over, as
    /// <see cref="SetSkyHorizon"/> or the day sky left them, or a clear color and 0 where none is set.
    /// </summary>
    /// <remarks>A program's own fog reads it to fade its land into the color the day sky draws at the hour.</remarks>
    public static (Color Color, float BlendDegrees) GetSkyHorizon() =>
        TryRes<SkyHorizon>(out var horizon) ? (horizon.Color, horizon.BlendDegrees) : (Color.Blank, 0);

    /// <summary>
    /// Sets a plane a glossy surface lying in it mirrors the scene in, the points whose distance
    /// along <paramref name="normal"/> from the origin is <paramref name="height"/>, as a calm
    /// water's or a polished floor's, or none where the normal is zero.
    /// </summary>
    /// <remarks>
    /// The window's scene is drawn a second time each frame, from its camera mirrored in the plane
    /// and at half the window's size, cut off at the plane so nothing under it shows, and a surface
    /// of the model pass's own shader within a tenth of a unit of the plane and facing along the
    /// normal, its roughness under a half, reflects that picture at its pixel's place, blurred as
    /// it grows rough, in place of the reflection probe's and the environment's reflection. A
    /// shader of the program's own reads it through <c>mirrored</c> in lights.slang. Nothing is
    /// drawn while the camera stands on the plane's other side. The mirrored view is lit by the
    /// window's lights and shadows, with no global illumination of the screen's or ambient
    /// occlusion, and the shapes drawn by calls such as
    /// <see cref="DrawCube(System.Numerics.Vector3, float, float, float, Color)"/> are not in it.
    /// The pipelines the mirrored view draws with are made on worker threads the first time it asks
    /// for them, the surfaces keeping the reflection probe's and the environment's reflection until
    /// a frame draws the view whole, so the frame a plane is first set in waits for no compile.
    /// </remarks>
    public static void SetReflectionPlane(float height, System.Numerics.Vector3 normal)
    {
        if (normal.LengthSquared() < 1e-12f || !float.IsFinite(height) || !float.IsFinite(normal.X + normal.Y + normal.Z))
        {
            World.RemoveResource<ReflectionPlane>();
            return;
        }
        var plane = World.GetOrInsertResource(static () => new ReflectionPlane());
        plane.Normal = System.Numerics.Vector3.Normalize(normal);
        plane.Height = height;
    }

    // The sky's model shader, compiled once per window from the staged sky.slang.
    private static Shader SkyShader()
    {
        if (_skyShader.IsValid || _skyShaderFailed) return _skyShader;
        var path = Path.Combine(AppContext.BaseDirectory, "source", "shaders", "sky.slang");
        _skyShader = File.Exists(path) ? LoadShaderFromMemory(File.ReadAllText(path), "sky.slang") : default;
        // The sky reads none of the sun's shadowed light, so its cube around the eye is no receiver
        // of the shadow's fill.
        if (_skyShader.IsValid) Res<ShaderStore>().SetLightReach(_skyShader.Id, ShaderStore.ReadsNoLight);
        if (!_skyShader.IsValid)
        {
            _skyShaderFailed = true;
            ApiLogger.Warn("DrawSkybox: the sky shader is not available, so no sky is drawn.");
        }
        return _skyShader;
    }

    // The sky's mesh and shader went with the window's stores. The day sky's pictures are the
    // engine's, unloaded before the window counts what the program left loaded.
    private static void ForgetSky()
    {
        _skyMesh = default;
        foreach (var picture in (ReadOnlySpan<Texture2D>)[_skySun, _skyMoon, _skyMoonMap ?? default])
            if (_app is not null && picture.IsValid && IsTextureValid(picture)) UnloadTexture(picture);
        (_skySun, _skyMoon, _skyMoonMap) = (default, default, null);
        if (_app is not null && _skyStars.IsValid && IsShaderBufferValid(_skyStars)) UnloadShaderBuffer(_skyStars);
        _skyStars = default;
        _skyShader = default;
        _skyShaderFailed = false;
        _camera3D = null;
    }
}

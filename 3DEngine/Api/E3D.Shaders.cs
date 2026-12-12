using System.Numerics;

namespace Engine;

public static partial class E3D
{
    // What a program set on its shaders, by id, which belongs to the app whose shader store gave
    // the ids, so an app made after another, whose store gives ids from 1 again, finds none of the
    // other's values under them, such as a uniform block of another shader's size.
    private sealed class ShaderState
    {
        public readonly Dictionary<int, ShaderParams> Values = [];
        public readonly Dictionary<int, byte[]> Uniforms = [];
        public readonly Dictionary<int, int[]> Textures = [];
        public readonly Dictionary<int, int[]> Images = [];
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ShaderStore, ShaderState> ShaderStates = new();

    // The store's values, made with the first, which hands the store the read its mesh entities take them by.
    private static ShaderState ShadersSet => ShaderStates.GetValue(Res<ShaderStore>(), static store =>
    {
        store.ValuesOf = shader => ShaderValuesOf(store, shader);
        return new ShaderState();
    });

    private static Dictionary<int, ShaderParams> ShaderValues => ShadersSet.Values;

    // The values of each shader's named uniforms, as the bytes of its constant buffer.
    private static Dictionary<int, byte[]> UniformValues => ShadersSet.Uniforms;

    // Locations of named uniforms start here, past the immediate pass's four slots, so one
    // SetShaderValue serves both, and those of textures further on.
    private const int NamedLocationBase = 16;
    private const int TextureLocationBase = 1 << 20;
    private const int ImageLocationBase = 1 << 22;

    // The texture each of a shader's textures is set to, by its index in ShaderProgram.Textures, 0 for none.
    private static Dictionary<int, int[]> TextureValues => ShadersSet.Textures;
    // The texture each of a compute shader's images is set to, by its index in ShaderProgram.Images.
    private static Dictionary<int, int[]> ImageValues => ShadersSet.Images;
    private static Shader _shader;

    // -- Custom shaders. A shader is a Slang file that imports the engine's module and defines
    // fragmentMain, and vertexMain when it moves vertices itself:
    //
    //     import engine;
    //     [shader("fragment")]
    //     float4 fragmentMain(VertexOutput input) : SV_Target { ... param(0) ... }
    //
    // It applies to shapes, textures and text drawn between BeginShaderMode and EndShaderMode.

    /// <summary>Loads and compiles a Slang shader file.</summary>
    /// <returns>The shader, or an invalid one when the file cannot be read or compiled, with the reason in the log.</returns>
    /// <remarks>
    /// Where the program is live (<see cref="Config.Live"/>), the file is compiled again as it is
    /// saved and drawn with from the next frame under the same handle, and a save that does not
    /// compile keeps the shader as it was, with slangc's reason in the log.
    /// </remarks>
    public static Shader LoadShader(string fileName)
    {
        var path = ResolveFile(fileName);
        if (path is null)
        {
            ApiLogger.Warn($"LoadShader: '{fileName}' was not found beside the program or in the working directory.");
            return default;
        }
        var shader = LoadShaderFromMemory(File.ReadAllText(path), Path.GetFileName(path));
        if (shader.IsValid && TryRes<LiveFiles>(out var live))
            live.Watch("shader", shader.Id, path, file => ReloadShader(shader.Id, file));
        return shader;
    }

    // Compiles a shader's file again into its id, answering why where it does not compile.
    private static string? ReloadShader(int id, string path)
    {
        try
        {
            var program = new SlangLoader().Compile(File.ReadAllText(path), Path.GetFileName(path));
            return Res<ShaderStore>().Replace(id, program) ? null : "The shader was unloaded.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return ex.Message;
        }
    }

    /// <summary>Compiles Slang source held in memory as a shader.</summary>
    /// <returns>The shader, or an invalid one when the source does not compile, with the reason in the log.</returns>
    public static Shader LoadShaderFromMemory(string code, string name = "shader.slang")
    {
        try
        {
            var program = new SlangLoader().Compile(code, name);
            return new Shader(Res<ShaderStore>().Add(program));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            ApiLogger.Warn($"LoadShader: '{name}' did not compile. {ex.Message}");
            return default;
        }
    }

    /// <summary>Whether <paramref name="shader"/> is loaded.</summary>
    public static bool IsShaderValid(Shader shader) => shader.IsValid && Res<ShaderStore>().Get(shader.Id) is not null;

    /// <summary>
    /// Says whether a model shader's vertex stage keeps its mesh's positions where the instance
    /// places them, so a mesh drawn with it is left out of each pass that cannot see the mesh's box.
    /// </summary>
    /// <remarks>
    /// A mesh drawn with a shader of the program's own is drawn whole in every pass by default, the
    /// camera's, the depth's, each shadow cascade's and the lights', since its vertex stage may move
    /// the vertices past the mesh's box, as grass in the wind does. A stage that reads the positions
    /// as they are, and unpacks only what else a vertex carries from a stream of the program's own,
    /// keeps them, and its meshes out of a cascade's box are then not drawn into it. Said of a
    /// stage that moves vertices, a mesh whose box a pass cannot see is left out of it while its
    /// moved vertices would show there.
    /// </remarks>
    public static void SetShaderKeepsPositions(Shader shader, bool keepsPositions)
    {
        if (!shader.IsValid) return;
        Res<ShaderStore>().SetKeepsPositions(shader.Id, keepsPositions);
    }

    /// <summary>
    /// Says how far from its own surface, in world units, a model shader reads the light of the sun
    /// that casts shadows, so the shadow's fill past its cascades can leave out the casters no
    /// surface drawn with the shader reads.
    /// </summary>
    /// <remarks>
    /// The fill, the coarse shadow past the cascades out to the camera's far plane, leaves out each
    /// caster that lies in the part of the last cascade no surface reads the fill from, on a frame
    /// whose every surface any view may draw lies where that holds. A mesh drawn with a shader of
    /// the program's own may read the light anywhere, so a frame drawing one draws the fill whole,
    /// unless the program says how far from the mesh's surface the shader reads the light and that
    /// its vertex stage keeps the mesh's positions (<see cref="SetShaderKeepsPositions"/>). A
    /// shader that reads the light at its own surface through the engine's <c>lit</c>, or reads
    /// none of it, says 0. A negative reach, or one that is not finite, takes the word back. Said
    /// too short, a caster left out of the fill casts no shadow where the shader reads the light
    /// past it.
    /// </remarks>
    public static void SetShaderLightReach(Shader shader, float reach)
    {
        if (!shader.IsValid) return;
        Res<ShaderStore>().SetLightReach(shader.Id, float.IsFinite(reach) && reach >= 0 ? reach : null);
    }

    /// <summary>Frees a shader. Drawing with it afterward uses the engine's own.</summary>
    public static void UnloadShader(Shader shader)
    {
        if (!shader.IsValid) return;
        Res<ShaderStore>().Remove(shader.Id);
        if (TryRes<LiveFiles>(out var live)) live.Forget("shader", shader.Id);
        ShaderValues.Remove(shader.Id);
        UniformValues.Remove(shader.Id);
        TextureValues.Remove(shader.Id);
        ImageValues.Remove(shader.Id);
        ForgetComputeShader(shader.Id);
        // The curve comes back where it was the frame's tonemap shader.
        if (TryRes<FrameEffects>(out var effects) && effects.TonemapShader == shader.Id)
            (effects.TonemapShader, effects.TonemapUniforms, effects.TonemapTextures) = (0, null, null);
    }

    /// <summary>Draws the following shapes, textures and text with <paramref name="shader"/> until <see cref="EndShaderMode"/>.</summary>
    public static void BeginShaderMode(Shader shader)
    {
        if (!Draws(shader))
        {
            ApiLogger.Warn("BeginShaderMode: a compute shader draws nothing, so the engine's own shader is used.");
            shader = default;
        }
        _shader = shader;
        DrawList.SetShader(shader.Id, ShaderValues.GetValueOrDefault(shader.Id), UniformSnapshot(shader), TextureSnapshot(shader));
    }

    // Whether a shader has a fragment stage to draw with, which a compute shader has not.
    private static bool Draws(Shader shader) =>
        !shader.IsValid || Res<ShaderStore>().Get(shader.Id)?.Stages.ContainsKey(ShaderStage.Fragment) != false;

    /// <summary>Returns to the engine's own shader.</summary>
    public static void EndShaderMode()
    {
        _shader = default;
        DrawList.SetShader(0, default);
    }

    /// <summary>
    /// The location of a uniform the shader declares at the top level, by name, for
    /// <see cref="SetShaderValue(Shader, int, Vector4)"/>, or -1 when it declares none of that name.
    /// A texture's is for <see cref="SetShaderValueTexture"/> and a compute shader's storage
    /// buffer's for <see cref="SetShaderValueBuffer"/>.
    /// </summary>
    /// <remarks>
    /// Both a model shader's and an immediate shader's uniforms are found this way. An immediate
    /// shader can read the four slots 0 to 3 through <c>param(slot)</c> as well.
    /// </remarks>
    public static int GetShaderLocation(Shader shader, string uniformName)
    {
        if (!shader.IsValid || Res<ShaderStore>().Get(shader.Id) is not { } program) return -1;
        for (int i = 0; i < program.Uniforms.Count; i++)
            if (program.Uniforms[i].Name == uniformName) return NamedLocationBase + i;
        for (int i = 0; i < program.Textures.Count; i++)
            if (program.Textures[i].Name == uniformName) return TextureLocationBase + i;
        for (int i = 0; i < program.Buffers.Count; i++)
            if (program.Buffers[i].Name == uniformName) return BufferLocationBase + i;
        for (int i = 0; i < program.Images.Count; i++)
            if (program.Images[i].Name == uniformName) return ImageLocationBase + i;
        return -1;
    }

    /// <summary>
    /// Sets a texture the shader samples, found by name with <see cref="GetShaderLocation"/>, as
    /// raylib's <c>SetShaderValueTexture</c>, for what is drawn after it.
    /// </summary>
    /// <remarks>
    /// A texture the shader declares at the top level, as <c>Sampler2D detail;</c>, is one of its
    /// own. The pass's own texture (<c>boundTexture</c> and a model's maps) is set by what is drawn.
    /// A compute shader writes a texture it declares as <c>RWTexture2D&lt;float4&gt; image;</c>,
    /// set the same way.
    /// </remarks>
    public static void SetShaderValueTexture(Shader shader, int location, Texture2D texture)
    {
        if (!shader.IsValid || Res<ShaderStore>().Get(shader.Id) is not { } program) return;
        if (location >= ImageLocationBase)
        {
            var image = location - ImageLocationBase;
            if (image >= program.Images.Count) return;
            if (!ImageValues.TryGetValue(shader.Id, out var images)) ImageValues[shader.Id] = images = new int[program.Images.Count];
            images[image] = texture.IsValid ? texture.Id : 0;
            return;
        }
        var index = location - TextureLocationBase;
        if (index < 0 || index >= program.Textures.Count) return;
        if (!TextureValues.TryGetValue(shader.Id, out var values)) TextureValues[shader.Id] = values = new int[program.Textures.Count];
        values[index] = texture.IsValid ? texture.Id : 0;
        Refresh(shader);
    }

    // A copy of a shader's textures for one draw, followed by its storage buffers, so textures and
    // buffers set after it reach only later draws. The passes read a buffer at its index in the
    // program's buffers past the count of its textures.
    private static int[]? TextureSnapshot(Shader shader) => TextureSnapshot(Res<ShaderStore>(), TextureValues.GetValueOrDefault(shader.Id), shader.Id);

    private static int[]? TextureSnapshot(ShaderStore store, int[]? textures, int shader)
    {
        var buffers = BufferValues.GetValueOrDefault(shader);
        if (buffers is null) return (int[]?)textures?.Clone();
        var count = store.Get(shader)?.Textures.Count ?? 0;
        var both = new int[count + buffers.Length];
        textures?.AsSpan(0, Math.Min(textures.Length, count)).CopyTo(both);
        buffers.CopyTo(both, count);
        return both;
    }

    /// <summary>Sets a named uniform to a 4x4 matrix, as raylib's <c>SetShaderValueMatrix</c>.</summary>
    public static void SetShaderValueMatrix(Shader shader, int location, Matrix4x4 value) =>
        WriteUniform(shader, location, System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<Matrix4x4>(in value)));

    /// <summary>Sets a named uniform to a whole number, or slot (0 to 3) to (<paramref name="value"/>, 0, 0, 0).</summary>
    public static void SetShaderValue(Shader shader, int location, int value)
    {
        if (location >= NamedLocationBase) WriteUniform(shader, location, System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<int>(in value)));
        else SetShaderValue(shader, location, new Vector4(value, 0, 0, 0));
    }

    /// <summary>
    /// Sets a named array uniform from values, as many as it holds, each a float, a vector, an int
    /// or a matrix, as raylib's <c>SetShaderValueV</c> sets several at once.
    /// </summary>
    /// <remarks>
    /// A uniform buffer lays an array out with each element at a multiple of sixteen bytes (std140),
    /// so a <c>float weights[8]</c> takes 128 bytes, and the values are spaced to match.
    /// </remarks>
    public static unsafe void SetShaderValueV<T>(Shader shader, int location, ReadOnlySpan<T> values) where T : unmanaged
    {
        if (location < NamedLocationBase || values.IsEmpty) return;
        var stride = (sizeof(T) + 15) / 16 * 16;
        var spaced = new byte[stride * values.Length];
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(values);
        for (int i = 0; i < values.Length; i++)
            bytes.Slice(i * sizeof(T), sizeof(T)).CopyTo(spaced.AsSpan(i * stride));
        WriteUniform(shader, location, spaced);
    }

    // Writes a value's bytes into a named uniform, as many as the uniform holds, so a float written
    // into a float stays out of the field after it.
    private static void WriteUniform(Shader shader, int location, ReadOnlySpan<byte> value)
    {
        if (!shader.IsValid || Res<ShaderStore>().Get(shader.Id) is not { } program) return;
        var index = location - NamedLocationBase;
        if (index < 0 || index >= program.Uniforms.Count) return;
        var uniform = program.Uniforms[index];
        if (!UniformValues.TryGetValue(shader.Id, out var block)) UniformValues[shader.Id] = block = new byte[program.UniformSize];
        var written = Math.Min(value.Length, uniform.Size);
        if (uniform.Offset + written > block.Length)
            throw new InvalidOperationException($"'{uniform.Name}' of '{program.Name}' is {uniform.Size} bytes at offset {uniform.Offset}, "
                                                + $"past the end of its uniform block of {block.Length} bytes.");
        value[..written].CopyTo(block.AsSpan(uniform.Offset));
        Refresh(shader);
    }

    // Inside the shader's mode, what is drawn after takes its new values, and as the frame's tonemap
    // shader, the frames drawn after.
    private static void Refresh(Shader shader)
    {
        if (_shader == shader) DrawList.SetShader(shader.Id, ShaderValues.GetValueOrDefault(shader.Id), UniformSnapshot(shader), TextureSnapshot(shader));
        if (TryRes<FrameEffects>(out var effects) && effects.TonemapShader == shader.Id)
            (effects.TonemapUniforms, effects.TonemapTextures) = (UniformSnapshot(shader), TextureSnapshot(shader));
    }

    // A copy of a shader's uniform values for one draw, so values set after it reach only later draws.
    private static byte[]? UniformSnapshot(Shader shader) =>
        UniformValues.TryGetValue(shader.Id, out var block) ? (byte[])block.Clone() : null;

    // A copy of a shader's uniforms and textures as the program last set them, for the mesh
    // entities drawn with it, read from the values of the app whose store gave the id, since the
    // render stage runs with the world and not the flat API's app.
    internal static (byte[]? Uniforms, int[]? Textures) ShaderValuesOf(ShaderStore store, int shader)
    {
        ShaderStates.TryGetValue(store, out var state);
        return ((byte[]?)state?.Uniforms.GetValueOrDefault(shader)?.Clone(), TextureSnapshot(store, state?.Textures.GetValueOrDefault(shader), shader));
    }

    /// <summary>
    /// Sets a named uniform found with <see cref="GetShaderLocation"/>, or slot <paramref name="slot"/>
    /// (0 to 3), which an immediate shader reads as <c>param(slot)</c>.
    /// </summary>
    /// <remarks>
    /// A value applies to what is drawn after it, so a frame can draw with several values. A named
    /// uniform takes as many of the value's bytes as it holds, so a <c>float</c> takes the first.
    /// </remarks>
    public static void SetShaderValue(Shader shader, int slot, Vector4 value)
    {
        if (slot >= NamedLocationBase)
        {
            WriteUniform(shader, slot, System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in value)));
            return;
        }
        if (!shader.IsValid || slot is < 0 or > 3) return;
        var values = ShaderValues.GetValueOrDefault(shader.Id).With(slot, value);
        ShaderValues[shader.Id] = values;
        Refresh(shader);
    }

    /// <summary>Sets slot <paramref name="slot"/> to (<paramref name="value"/>, 0, 0, 0).</summary>
    public static void SetShaderValue(Shader shader, int slot, float value) => SetShaderValue(shader, slot, new Vector4(value, 0, 0, 0));

    /// <summary>Sets slot <paramref name="slot"/> to (x, y, 0, 0).</summary>
    public static void SetShaderValue(Shader shader, int slot, Vector2 value) => SetShaderValue(shader, slot, new Vector4(value, 0, 0));

    /// <summary>Sets slot <paramref name="slot"/> to (x, y, z, 0).</summary>
    public static void SetShaderValue(Shader shader, int slot, Vector3 value) => SetShaderValue(shader, slot, new Vector4(value, 0));
}

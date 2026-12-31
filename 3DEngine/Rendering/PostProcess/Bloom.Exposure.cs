using System.Runtime.InteropServices;

namespace Engine;

internal sealed partial class BloomRenderer
{
    /// <summary>
    /// The texel of the exposure that follows the scene as it adapted the frame before, which
    /// temporal antialiasing weighs light by as it will be shown, or null where it does not follow
    /// the scene or did not adapt then.
    /// </summary>
    internal IImageView? AdaptedBefore(FrameEffects? effects) =>
        effects is { AutoExposure: true } && _adapted is { } adapted && _adaptedFrame == _frame - 1 ? adapted[_adaptedLast].ColorView : null;

    // Each frame in flight's copy of the adapted texel, and the frame it was made in, 0 for none.
    private IBuffer? _adaptedRead;
    private readonly long[] _adaptedReadAt = new long[GraphicsDevice.MaxFramesInFlight];

    // The luminance the exposure had adapted to a few frames ago, or null before one was read.
    private float? _adaptedLuminance;

    /// <summary>
    /// What the scene's light is multiplied by on its way to the screen at most, over the few
    /// frames that pass until the exposure that follows the scene is read. That is twice what was
    /// read last and no more than <paramref name="effects"/> allows, and as much as they allow
    /// where nothing was read.
    /// </summary>
    internal float MostExposure(FrameEffects? effects)
    {
        if (effects is null) return 1;
        if (!effects.AutoExposure) return effects.Exposure;
        var most = Math.Max(effects.AutoExposureMax, 1e-3f);
        if (_adaptedFrame >= _frame - 1 && _adaptedLuminance is { } adapted) most = Math.Min(most, 2 * effects.AutoExposureKey / adapted);
        return effects.Exposure * most;
    }

    // Takes the luminance read from the copy that the last frame of this one's slot made, which
    // has finished, and copies the frame's own over it.
    private void ReadAdapted(RenderContext renderContext)
    {
        if (renderContext.Device is not GraphicsDevice device) return;
        _adaptedRead ??= device.CreateBuffer(new BufferDesc((ulong)(16 * _adaptedReadAt.Length), BufferUsage.TransferDst, CpuAccessMode.Read));
        ref var at = ref _adaptedReadAt[device.FrameInFlight];
        _adaptedLuminance = at > 0 && _frame - at <= _adaptedReadAt.Length
            ? MathF.Pow(2, MemoryMarshal.Read<float>(device.Read(_adaptedRead)[(16 * device.FrameInFlight)..])) : null;
        device.CopyTexels(renderContext.CommandBuffer, _adapted![_adaptedLast].ColorView, _adaptedRead, 16 * device.FrameInFlight);
        at = _frame;
    }

    /// <summary>
    /// Measures the HDR frame and moves the exposure that follows it toward what it measured, at
    /// the pace and within the bounds <paramref name="effects"/> sets.
    /// </summary>
    public void Adapt(RenderContext renderContext, FrameEffects effects)
    {
        if (_sized is not { Measure: { } measured } sized || !_copied || _measure is null || _measured is null || _adapted is null
            || _adaptSets is null) return;
        // All the way on the first frame and after frames without it, so a scene does not fade in
        // from the last one seen, and otherwise by the share the time since the last frame gives.
        var seconds = (float)_sinceAdapted.Elapsed.TotalSeconds;
        _sinceAdapted.Restart();
        var following = _adaptedFrame == _frame - 1;
        var share = following ? 1 - MathF.Exp(-Math.Min(seconds, 0.25f) * effects.AutoExposureSpeed) : 1;
        var darkening = following ? 1 - MathF.Exp(-Math.Min(seconds, 0.25f) * effects.AutoExposureDarkeningSpeed) : 1;
        // The luminance each bound of the exposure brings to the key, as log2.
        var low = MathF.Log2(effects.AutoExposureKey / Math.Max(effects.AutoExposureMax, 1e-3f));
        var high = MathF.Log2(effects.AutoExposureKey / Math.Max(effects.AutoExposureMin, 1e-3f));
        var push = new ExposurePush
        {
            Mode = 0, Share = share, Low = Math.Min(low, high), High = high,
            FromShare = effects.AutoExposureLow, ToShare = effects.AutoExposureHigh, DarkeningShare = darkening,
        };
        // The adapting pass weighs the picture as the metering says, 1 the whole of it and 2 its middle.
        var adapting = effects.AutoExposureMetering == ExposureMetering.CenterWeighted ? 2 : 1;
        Pass(renderContext, _measured, LoadOp.Clear, _measure, measured, push);
        var next = 1 - _adaptedLast;
        Pass(renderContext, _adapted[next], LoadOp.Clear, _adapt!, _adaptSets[next], push with { Mode = adapting });
        _adaptedLast = next;
        _adaptedFrame = _frame;
        ReadAdapted(renderContext);
    }

    // The measured frame and the two adapted texels, made once whatever the window's size, and
    // cleared, so the composite can bind them in the layout a texture is sampled in before the
    // exposure first follows the scene. The adapted texels hold floats of four bytes, since the
    // adapted log2 luminance moves by a share of its way a frame, and in a half float, whose steps
    // are a 128th near the night's -9, a frame's step under half of one rounds back where it
    // stands, so the exposure comes to rest further short of the scene the faster the frames come.
    private RenderTarget[] Adapted(GraphicsDevice device, RenderContext renderContext)
    {
        if (_adapted is not null) return _adapted;
        _exposureVertex ??= device.CreateShader(new ShaderDesc(ShaderStage.Vertex, _exposureVertexSpv));
        _exposureFragment ??= device.CreateShader(new ShaderDesc(ShaderStage.Fragment, _exposureFragmentSpv));
        _measured = device.CreateRenderTarget(MeasuredSize, MeasuredSize, ImageFormat.R16G16B16A16_Float, depth: false, multisampled: false);
        _adapted = [.. Enumerable.Range(0, 2).Select(_ => device.CreateRenderTarget(1, 1, ImageFormat.R32G32B32A32_Float, depth: false, multisampled: false))];
        foreach (var target in (RenderTarget[])[_measured, .. _adapted])
        {
            using var pass = renderContext.BeginTrackedRenderPass(new RenderPassDescriptor(
                target.RenderPass, target.Framebuffer, target.Extent, LoadOp.Clear, StoreOp.Store, ClearColor.Black));
        }
        _adaptSets = [.. Enumerable.Range(0, 2).Select(i =>
        {
            var set = device.CreateDescriptorSet(_exposureLayout!);
            device.UpdateDescriptorSet(set, null, new CombinedImageSamplerBinding(_measured.ColorView, _sampler!, 0));
            device.UpdateDescriptorSet(set, null, new CombinedImageSamplerBinding(_adapted[1 - i].ColorView, _sampler!, 1));
            return set;
        })];
        _measure = Pipeline(device, _measured.RenderPass, _exposureVertex, _exposureFragment, _exposureLayout!, blend: null, Marshal.SizeOf<ExposurePush>());
        _adapt = Pipeline(device, _adapted[0].RenderPass, _exposureVertex, _exposureFragment, _exposureLayout!, blend: null, Marshal.SizeOf<ExposurePush>());
        return _adapted;
    }
}

using System.Runtime.InteropServices;

namespace Engine;

/// <summary>
/// Draws the window's light against a path-traced reference over the window after its shapes and
/// before ImGui (<c>gi_view.slang</c>, <see cref="Draw"/>), where
/// <see cref="GlobalIlluminationSettings.Shown"/> names the difference, as the <c>gi.show</c>
/// setting and <c>E3D.DrawBounceWindow</c> set it.
/// </summary>
/// <remarks>
/// The copy of the window's scene is made again when the window's size changes, so each frame
/// writes one of a ring of sets that no frame in flight still reads.
/// </remarks>
internal sealed class BounceViewRenderer : IDisposable
{
    private readonly ShaderProgram _view;
    private IShader? _viewVertex, _viewFragment;
    private IDescriptorSetLayout? _viewLayout;
    private ISampler? _sampler;
    private IPipeline? _viewPipeline;
    private IRenderPass? _viewPass;
    private readonly IDescriptorSet?[] _sets = new IDescriptorSet?[GpuTextures.RetireFrames];
    private (int Version, IImage Image, IImageView View)? _reference;
    private readonly List<(long Frame, IDisposable Disposable)> _retired = [];
    private long _frame;

    /// <summary>Creates the renderer from <c>gi_view.slang</c>, compiled.</summary>
    public BounceViewRenderer(ShaderProgram view) => _view = view;

    /// <summary>
    /// Draws the difference into the window's open pass, where it is shown, global illumination is
    /// on this frame and a reference of the window's size was given.
    /// </summary>
    public void Draw(RenderContext renderContext, RenderWorld renderWorld)
    {
        Retire();
        if (renderWorld.TryGet<GlobalIlluminationSettings>() is not { Shown: BounceView.Difference } settings
            || renderWorld.TryGet<IlluminationBinding>() is null || renderWorld.TryGet<BloomFrame>() is null
            || renderWorld.TryGet<BloomRenderer>()?.SceneLight is not { } decoded
            || renderWorld.TryGet<ActiveSwapchainPass>() is not { } active || renderWorld.TryGet<SwapchainTarget>() is not { } swapchain
            || renderContext.Device is not GraphicsDevice device
            || Reference(device, settings, decoded.Extent) is not { } reference)
            return;

        _viewVertex ??= device.CreateShader(new ShaderDesc(ShaderStage.Vertex, _view.Vertex));
        _viewFragment ??= device.CreateShader(new ShaderDesc(ShaderStage.Fragment, _view.Fragment));
        _viewLayout ??= device.CreateDescriptorSetLayout(_view.LayoutOf(0));
        _sampler ??= device.CreateSampler(new SamplerDesc(SamplerFilter.Nearest, SamplerFilter.Nearest,
            SamplerAddressMode.ClampToEdge, SamplerAddressMode.ClampToEdge, SamplerAddressMode.ClampToEdge));
        if (_viewPipeline is null || !Equals(_viewPass, swapchain.RenderPass))
        {
            if (_viewPipeline is not null) _retired.Add((_frame, _viewPipeline));
            _viewPass = swapchain.RenderPass;
            _viewPipeline = device.CreateGraphicsPipeline(new GraphicsPipelineDesc(_viewPass, _viewVertex, _viewFragment, Cull: CullMode.None,
                DescriptorSetLayouts: [_viewLayout]));
        }

        var slot = (int)(_frame % _sets.Length);
        var set = _sets[slot] ??= device.CreateDescriptorSet(_viewLayout);
        device.UpdateDescriptorSet(set, null, new CombinedImageSamplerBinding(decoded.ColorView, _sampler, 0));
        device.UpdateDescriptorSet(set, null, new CombinedImageSamplerBinding(reference, _sampler, 1));

        var pass = active.Pass;
        pass.SetViewport(0, 0, active.Extent.Width, active.Extent.Height, 0, 1);
        pass.SetScissor(0, 0, active.Extent.Width, active.Extent.Height);
        pass.SetPipeline(_viewPipeline);
        pass.SetBindGroup(_viewPipeline, set);
        pass.Draw(3);
    }

    // The reference's light as an image, uploaded again when another is given, or null where none
    // is given or its size is not the window's.
    private IImageView? Reference(GraphicsDevice device, GlobalIlluminationSettings settings, Extent2D extent)
    {
        if (settings.Reference is not { } given || given.Width != extent.Width || given.Height != extent.Height) return null;
        if (_reference is { } held && held.Version == given.Version) return held.View;
        if (_reference is { } old)
        {
            _retired.Add((_frame, old.View));
            _retired.Add((_frame, old.Image));
        }
        var texels = new Half[given.Width * given.Height * 4];
        for (int i = 0; i < given.Width * given.Height; i++)
        {
            texels[i * 4] = (Half)given.Light[i * 3];
            texels[i * 4 + 1] = (Half)given.Light[i * 3 + 1];
            texels[i * 4 + 2] = (Half)given.Light[i * 3 + 2];
            texels[i * 4 + 3] = (Half)1;
        }
        var size = new Extent2D((uint)given.Width, (uint)given.Height);
        var image = device.CreateImage(new ImageDesc(size, ImageFormat.R16G16B16A16_Float, ImageUsage.Sampled | ImageUsage.TransferDst));
        device.Name(image, "Global illumination, the reference shown");
        device.UploadTexture2D(image, MemoryMarshal.AsBytes(texels.AsSpan()), size.Width, size.Height, 8);
        var view = device.CreateImageView(image);
        _reference = (given.Version, image, view);
        return view;
    }

    // Destroys what was let go once the frames in flight that might read it have finished.
    private void Retire()
    {
        _frame++;
        for (int i = _retired.Count - 1; i >= 0; i--)
        {
            if (_frame - _retired[i].Frame < GpuTextures.RetireFrames) continue;
            _retired[i].Disposable.Dispose();
            _retired.RemoveAt(i);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var (_, disposable) in _retired) disposable.Dispose();
        _retired.Clear();
        foreach (var set in _sets) set?.Dispose();
        _reference?.View.Dispose();
        _reference?.Image.Dispose();
        _viewPipeline?.Dispose();
        _viewLayout?.Dispose();
        _sampler?.Dispose();
        _viewVertex?.Dispose();
        _viewFragment?.Dispose();
    }
}

/// <summary>Render graph node that draws the view of global illumination asked for over the window.</summary>
internal sealed class BounceViewNode : INode
{
    /// <inheritdoc />
    public void Run(RenderGraphContext graphContext, RenderContext renderContext, RenderWorld renderWorld) =>
        renderWorld.TryGet<BounceViewRenderer>()?.Draw(renderContext, renderWorld);
}

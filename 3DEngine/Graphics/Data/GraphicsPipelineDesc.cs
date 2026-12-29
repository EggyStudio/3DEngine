namespace Engine;

/// <summary>Depth comparison function used when depth testing is enabled.</summary>
internal enum CompareOp
{
    /// <summary>Never passes.</summary>
    Never,
    /// <summary>Passes if the incoming depth is less than the stored depth.</summary>
    Less,
    /// <summary>Passes if the incoming depth is equal to the stored depth.</summary>
    Equal,
    /// <summary>Passes if the incoming depth is less than or equal to the stored depth.</summary>
    LessOrEqual,
    /// <summary>Passes if the incoming depth is greater than the stored depth.</summary>
    Greater,
    /// <summary>Passes if the incoming depth is not equal to the stored depth.</summary>
    NotEqual,
    /// <summary>Passes if the incoming depth is greater than or equal to the stored depth.</summary>
    GreaterOrEqual,
    /// <summary>Always passes.</summary>
    Always
}

/// <summary>Descriptor for creating a graphics pipeline.</summary>
/// <param name="RenderPass">The render pass this pipeline will be used with.</param>
/// <param name="VertexShader">The compiled vertex shader.</param>
/// <param name="FragmentShader">The compiled fragment shader, or <c>null</c> for a pipeline that writes depth only, into a depth-only pass such as a <see cref="ShadowMap"/>'s.</param>
/// <param name="BlendEnabled">Whether alpha blending is enabled.</param>
/// <param name="Cull">Which faces are left out by their winding, none, the back ones or the front ones.</param>
/// <param name="VertexBindings">Optional vertex buffer binding descriptions.</param>
/// <param name="VertexAttributes">Optional vertex attribute descriptions.</param>
/// <param name="PushConstantRanges">Optional push constant range descriptions.</param>
/// <param name="DescriptorSetLayouts">Optional custom descriptor set layouts. When provided, these replace the global camera layout in the pipeline layout.</param>
/// <param name="PremultipliedAlpha">When <c>true</c> and <paramref name="BlendEnabled"/> is <c>true</c>,
/// uses <c>srcColor=One</c> instead of <c>srcColor=SrcAlpha</c> for pre-multiplied alpha compositing.</param>
/// <param name="DepthTestEnabled">Whether depth testing is enabled. Defaults to <c>false</c>, so an overlay pipeline that sets none draws over what is there.</param>
/// <param name="DepthWriteEnabled">Whether depth writes are enabled. Only meaningful when <paramref name="DepthTestEnabled"/> is <c>true</c>.</param>
/// <param name="DepthCompareOp">The comparison function for depth testing. Defaults to <see cref="CompareOp.Less"/>.</param>
/// <param name="Topology">How vertices are assembled into primitives. Defaults to <see cref="PrimitiveTopology.TriangleList"/>.</param>
/// <param name="Blend">How the colors combine when <paramref name="BlendEnabled"/> is <c>true</c>, raylib's blend modes.</param>
/// <param name="Points">Whether triangles are drawn as a point at each corner, where the device can, as rlgl's point mode draws them.</param>
/// <param name="Factors">The factors and equations the custom blend modes combine by.</param>
/// <param name="Solid">Whether the fragment stage's specialization constant 0 is set, which the
/// model pass's shaders read as a material that cuts nothing out, so their alpha test folds away
/// and the device's early depth test rejects a hidden fragment before it is shaded.</param>
/// <param name="DrawsBacks">Whether the pipeline draws faces' backs, culling none or the front
/// ones, or the fronts of a surface whose backs another pipeline draws, which the fragment stage's
/// specialization constant 1 says, so the model pass turns a normal that faces away from the eye
/// toward it only on a surface with both sides.</param>
/// <param name="DepthClamp">Whether a depth before the near plane or past the far one is clamped onto
/// it rather than clipped, where the device can, so a shadow map holds a caster nearer the light than
/// its near plane.</param>
/// <param name="AlphaToCoverage">
/// Whether, in a pass of several samples a pixel, the fragment's alpha is taken as the share of the
/// pixel's samples it covers, with blending off, which the fragment stage's specialization constant
/// 2 says, so the model pass gives a masked material's sharpened alpha where it would otherwise cut
/// the fragment out. In a pass of one sample it does nothing.
/// </param>
/// <param name="WritesColor">Whether the pipeline writes the pass's colors, which a pipeline that
/// draws depth alone into a pass with colors does not, its fragment stage, where it has one, giving
/// only the alpha the samples it covers are taken by.</param>
/// <param name="OffDepth">Whether what is drawn is left out of the view's depth or held there in
/// part, so its pixels take none of what was gathered at the depth's points.</param>
/// <param name="SideByInstance">Whether each instance draws the one side of its faces its own data
/// names, which the fragment stage's specialization constant 4 says, so the model pass drops the
/// fragments of the other.</param>
internal readonly record struct GraphicsPipelineDesc(
    IRenderPass RenderPass,
    IShader VertexShader,
    IShader? FragmentShader,
    bool BlendEnabled = false,
    CullMode Cull = CullMode.Back,
    VertexInputBindingDesc[]? VertexBindings = null,
    VertexInputAttributeDesc[]? VertexAttributes = null,
    PushConstantRange[]? PushConstantRanges = null,
    IDescriptorSetLayout[]? DescriptorSetLayouts = null,
    bool PremultipliedAlpha = false,
    bool DepthTestEnabled = false,
    bool DepthWriteEnabled = false,
    CompareOp DepthCompareOp = CompareOp.Less,
    PrimitiveTopology Topology = PrimitiveTopology.TriangleList,
    BlendMode Blend = BlendMode.Alpha,
    bool Points = false,
    BlendFactors Factors = default,
    bool Solid = false,
    bool DepthClamp = false,
    bool DrawsBacks = false,
    bool AlphaToCoverage = false,
    bool WritesColor = true,
    bool OffDepth = false,
    bool SideByInstance = false);

/// <summary>Which faces a pipeline leaves out, by their winding, counterclockwise on the screen being the front.</summary>
internal enum CullMode
{
    /// <summary>Both faces are drawn.</summary>
    None,
    /// <summary>The back faces are left out.</summary>
    Back,
    /// <summary>The front faces are left out, as an outline drawn from a model's inside is.</summary>
    Front,
}

/// <summary>How a pipeline assembles vertices into primitives.</summary>
internal enum PrimitiveTopology
{
    /// <summary>Every three vertices form a triangle.</summary>
    TriangleList,

    /// <summary>Every two vertices form a line one pixel wide.</summary>
    LineList,
}

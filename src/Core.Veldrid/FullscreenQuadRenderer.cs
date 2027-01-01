using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Veldrid.Sprites;
using UAlbion.Core.Veldrid.Textures;
using UAlbion.Core.Visual;
using Veldrid;
using VeldridGen.Interfaces;

namespace UAlbion.Core.Veldrid;

public sealed class FullscreenQuad : Component, IRenderable, IDisposable
{
    readonly SingleBuffer<FullscreenQuadUniformInfo> _uniform;

    public string Name { get; }
    public DrawLayer RenderOrder { get; }
    public ITextureHolder Source { get; }
    public OutputDescription OutputFormat { get; }
    public Vector4 NormalisedDestRectangle
    {
        get => _uniform.Data.uRect;
        set => _uniform.Data = new FullscreenQuadUniformInfo { uRect = value };
    }
    internal FullscreenQuadResourceSet ResourceSet;
    ITexture _light;

    // #71: when true this quad reads Core.Visual.Gamma each frame and applies gamma correction.
    // Only the final composite quad sets this; all other blits keep gamma 1.0 (no change).
    public bool ApplyGamma { get; init; }

    /// <summary>Draws the optional effects over the picture of the world, see IPostEffectSource</summary>
    public bool ApplyEffects { get; init; }

    /// <summary>One of the steps that calculate the glow of bright things, FX_ flags in FullscreenQuadSF.frag. 0 = the picture itself</summary>
    public int GlowStep { get; init; }
    public const int GlowBright = 8192;
    public const int GlowBlurX = 16384;
    public const int GlowBlurY = 32768;

    /// <summary>The finished glow and the depth of the world, only for the quad with the effects</summary>
    public ITextureHolder Glow { get; init; }
    public ITextureHolder Depth { get; init; }

    const int LightFlags = 2048 | 4096;

    void UpdateEffects()
    {
        var source = TryResolve<IPostEffectSource>();
        var texture = Source.DeviceTexture;
        if (source == null || texture == null)
            return;

        var d = _uniform.Data;
        d.uEffects = !ApplyEffects ? source.FinalEffects
            : GlowStep == GlowBright ? source.Effects & LightFlags | GlowBright
            : GlowStep != 0 ? GlowStep
            : source.Effects;
        d.uSeconds = source.Time;
        d.uNight = source.Night;
        d.uSize = new Vector4(texture.Width, texture.Height, 1.0f / texture.Width, 1.0f / texture.Height);
        d.uWorld = source.World;
        d.uLens = source.Lens;
        d.uAmounts = source.Amounts;
        d.uFire0 = source.GetFire(0);
        d.uFire1 = source.GetFire(1);
        d.uFire2 = source.GetFire(2);
        d.uFire3 = source.GetFire(3);
        d.uFire4 = source.GetFire(4);
        d.uFire5 = source.GetFire(5);
        d.uLightArea = source.LightArea;
        d.uLightInfo = source.LightInfo;
        d.uDepthInfo = source.DepthInfo with { Z = 0 };
        if (ApplyEffects && GlowStep == 0 && ResourceSet != null)
        {
            // Flat maps don't need the depth, so the waves of the water use its place
            var depth = Depth ?? Source;
            if (source.Water is { Width: > 0 } water && TryResolve<IWaterFieldTexture>()?.Result is { DeviceTexture: not null } waves)
            {
                depth = waves;
                d.uDepthInfo = new Vector4(1.0f / (water.Width * water.CellSize), 1.0f / (water.Height * water.CellSize), 1, 0);
            }

            if (ResourceSet.Depth != depth)
                ResourceSet.Depth = depth;
        }

        if (ApplyEffects && ResourceSet != null && source.LightScene != null)
        {
            var field = TryResolve<ILightFieldSource>()?.Result;
            if (field?.DeviceTexture != null && ResourceSet.Light != field)
                ResourceSet.Light = field;
            _light = null;
        }
        else if (ApplyEffects && ResourceSet != null && source.LightPicture != _light)
        {
            _light = source.LightPicture;
            ResourceSet.Light = Resolve<ITextureSource>().GetSimpleTexture(_light);
        }

        _uniform.Data = d;
    }

    public FullscreenQuad(string name,
        DrawLayer renderOrder,
        ITextureHolder source,
        Vector4 normalisedDestWindowXywh,
        OutputDescription outputFormat)
    {
        Name = name;
        RenderOrder = renderOrder;
        Source = source ?? throw new ArgumentNullException(nameof(source));
        OutputFormat = outputFormat;
        _uniform = new SingleBuffer<FullscreenQuadUniformInfo>(new FullscreenQuadUniformInfo
        {
            uRect = normalisedDestWindowXywh,
            uGamma = 1.0f
        }, BufferUsage.UniformBuffer);

        AttachChild(_uniform);
        On<UAlbion.Core.Events.PrepareFrameEvent>(_ =>
        {
            if (ApplyGamma || ApplyEffects) UpdateEffects();
            if (!ApplyGamma) return;
            float gamma = ReadVar(V.Core.Gfx.Gamma);
            if (gamma <= 0) gamma = 1.0f;
            if (Math.Abs(_uniform.Data.uGamma - gamma) > 1e-4f)
            {
                var d = _uniform.Data;
                d.uGamma = gamma;
                _uniform.Data = d;
            }
        });
    }

    protected override void Subscribed()
    {
        base.Subscribed();
        ResourceSet = new FullscreenQuadResourceSet
        {
            Name = "RS_" + Name,
            Texture = Source,
            Uniform = _uniform,
            Light = Source, // Until there is light, see UpdateEffects
            Bloom = Glow ?? Source,
            Depth = Depth ?? Source,
            Sampler = Resolve<ISpriteSamplerSource>().GetSampler(SpriteSampler.TriLinear)
        };
        AttachChild(ResourceSet);
    }

    protected override void Unsubscribed()
    {
        _light = null;
        CleanupSet();
        base.Unsubscribed();
    }

    void CleanupSet()
    {
        if (ResourceSet == null) return;
        ResourceSet.Dispose();
        RemoveChild(ResourceSet);
        ResourceSet = null;
    }

    public void Dispose()
    {
        CleanupSet();
        _uniform?.Dispose();
    }
}

#pragma warning disable 649
[VertexShader(typeof(FullscreenQuadVertexShader))]
[FragmentShader(typeof(FullscreenQuadFragmentShader))]
sealed partial class FullscreenQuadPipeline : PipelineHolder { }

[SuppressMessage("Microsoft.Naming", "CA1812:AvoidUninstantiatedInternalClasses", Justification = "Used for code generation")]
partial struct FullscreenQuadIntermediate : IVertexFormat
{
    [Vertex("NormCoords")] public Vector2 NormalisedTextureCoordinates;
}

[Name("FullscreenQuadSV.vert")]
[Input(0, typeof(Vertex2DTextured))]
[ResourceSet(0, typeof(FullscreenQuadResourceSet))]
[Output(0, typeof(FullscreenQuadIntermediate))]
[SuppressMessage("Microsoft.Naming", "CA1812:AvoidUninstantiatedInternalClasses", Justification = "Used for code generation")]
internal sealed partial class FullscreenQuadVertexShader : IVertexShader { }

[Name("FullscreenQuadSF.frag")]
[Input(0, typeof(FullscreenQuadIntermediate))]
[ResourceSet(0, typeof(FullscreenQuadResourceSet))]
[Output(0, typeof(SimpleFramebuffer))]
[SuppressMessage("Microsoft.Naming", "CA1812:AvoidUninstantiatedInternalClasses", Justification = "Used for code generation")]
internal sealed partial class FullscreenQuadFragmentShader : IFragmentShader { }

sealed partial class FullscreenQuadResourceSet : ResourceSetHolder
{
    [Sampler("uSampler", ShaderStages.Fragment)] ISamplerHolder _sampler;
    [Texture("uTexture", ShaderStages.Fragment)] ITextureHolder _texture;
    [UniformBuffer("_Uniform", ShaderStages.Vertex | ShaderStages.Fragment)] IBufferHolder<FullscreenQuadUniformInfo> _uniform; // #71: gamma read in fragment
    [Texture("uLight", ShaderStages.Fragment)] ITextureHolder _light;
    [Texture("uBloom", ShaderStages.Fragment)] ITextureHolder _bloom;
    [Texture("uDepth", ShaderStages.Fragment)] ITextureHolder _depth;
}

[StructLayout(LayoutKind.Sequential)]
struct FullscreenQuadUniformInfo // Length must be multiple of 16
{
    [Uniform("uRect")] public Vector4 uRect;
    [Uniform("uGamma")] public float uGamma; // #71: 1.0 = no correction
    [Uniform("uEffects")] public float uEffects;
    [Uniform("uSeconds")] public float uSeconds;
    [Uniform("uNight")] public float uNight;
    [Uniform("uSize")] public Vector4 uSize;
    [Uniform("uWorld")] public Vector4 uWorld;
    [Uniform("uLens")] public Vector4 uLens;
    [Uniform("uAmounts")] public Vector4 uAmounts;
    [Uniform("uFire0")] public Vector4 uFire0;
    [Uniform("uFire1")] public Vector4 uFire1;
    [Uniform("uFire2")] public Vector4 uFire2;
    [Uniform("uFire3")] public Vector4 uFire3;
    [Uniform("uFire4")] public Vector4 uFire4;
    [Uniform("uFire5")] public Vector4 uFire5;
    [Uniform("uLightArea")] public Vector4 uLightArea;
    [Uniform("uLightInfo")] public Vector4 uLightInfo;
    [Uniform("uDepthInfo")] public Vector4 uDepthInfo;
}
#pragma warning restore 649
public sealed class FullscreenQuadRenderer : Component, IRenderer, IDisposable
{
    static readonly ushort[] Indices = [0, 1, 2, 2, 1, 3];
    static readonly Vertex2DTextured[] Vertices =
    [
        new (-1.0f, -1.0f, 0.0f, 0.0f), new (1.0f, -1.0f, 1.0f, 0.0f),
        new (-1.0f, 1.0f, 0.0f, 1.0f), new (1.0f, 1.0f, 1.0f, 1.0f)
    ];

    readonly Dictionary<OutputDescription, FullscreenQuadPipeline> _pipelines = [];
    readonly MultiBuffer<Vertex2DTextured> _vertexBuffer;
    readonly MultiBuffer<ushort> _indexBuffer;

    public Type[] HandledTypes { get; } = [typeof(FullscreenQuad)];

    static FullscreenQuadPipeline BuildPipeline(OutputDescription outputDescription) 
        => new()
        {
            Name = "P_FullscreenQuad",
            AlphaBlend = BlendStateDescription.SingleDisabled,
            CullMode = FaceCullMode.None,
            DepthStencilMode = DepthStencilStateDescription.Disabled,
            FillMode = PolygonFillMode.Solid,
            OutputDescription = outputDescription,
            Topology = PrimitiveTopology.TriangleList,
            UseDepthTest = false,
            UseScissorTest = false,
            Winding = FrontFace.Clockwise,
        };

    public FullscreenQuadRenderer()
    {
        _vertexBuffer = new MultiBuffer<Vertex2DTextured>(Vertices, BufferUsage.VertexBuffer, "QuadVertexBuffer");
        _indexBuffer = new MultiBuffer<ushort>(Indices, BufferUsage.IndexBuffer, "QuadIndexBuffer");
        AttachChild(_vertexBuffer);
        AttachChild(_indexBuffer);
    }

    public void Render(IRenderable renderable, CommandList cl, GraphicsDevice device, IResourceSetHolder set1, IResourceSetHolder set2)
    {
        ArgumentNullException.ThrowIfNull(cl);
        if (renderable is not FullscreenQuad fullscreenQuad)
            throw new ArgumentException($"{GetType().Name} was passed renderable of unexpected type {renderable?.GetType().Name ?? "null"}", nameof(renderable));

        if (!_pipelines.TryGetValue(fullscreenQuad.OutputFormat, out var pipeline))
        {
            pipeline = BuildPipeline(fullscreenQuad.OutputFormat);
            AttachChild(pipeline);
            _pipelines[fullscreenQuad.OutputFormat] = pipeline;
        }

        if (pipeline.Pipeline == null)
            return; // Can't render it this frame as it needs to be initialised in the pre-draw steps

        cl.PushDebugGroup(fullscreenQuad.Name);

        cl.SetPipeline(pipeline.Pipeline);
        cl.SetGraphicsResourceSet(0, fullscreenQuad.ResourceSet.ResourceSet);
        cl.SetVertexBuffer(0, _vertexBuffer.DeviceBuffer);
        cl.SetIndexBuffer(_indexBuffer.DeviceBuffer, IndexFormat.UInt16);

        cl.DrawIndexed((uint)Indices.Length);
        cl.PopDebugGroup();
    }

    public void Dispose()
    {
        _vertexBuffer?.Dispose();
        _indexBuffer?.Dispose();
        foreach (var pipeline in _pipelines.Values)
            pipeline.Dispose();

        _pipelines.Clear();
        RemoveAllChildren();
    }
}
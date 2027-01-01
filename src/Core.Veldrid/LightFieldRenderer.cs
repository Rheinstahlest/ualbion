using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Core.Veldrid.Textures;
using UAlbion.Core.Visual;
using Veldrid;
using VeldridGen.Interfaces;

namespace UAlbion.Core.Veldrid;

/// <summary>
/// The new light of the flat maps, calculated by the graphics card for every frame:
/// 1. Scene: what gives off light and what holds it back, with the people and with the light that the walls throw back.
/// 2. Shrink: the same with half the size, several times.
/// 3. Cascades: the soft light, from the far rays to the near ones (radiance cascades by Alexander Sannikov).
/// 4. Field: fires and lamps directly with clear shadows, plus the soft light. Also the light that is thrown back in the next frame.
/// 5. Show: what the picture of the map gets.
/// All pictures that are calculated have 16 bits per colour, so that there are no steps in dark places.
/// </summary>
public sealed class LightFieldRenderer : ServiceComponent<ILightFieldSource, ILightTimes>, ILightFieldSource, IDisposable
{
    const int Levels = 5; // They reach 1, 5, 21, 85 and 341 cells (43 tiles)
    const int MaxLights = 64;
    const int MaxPeople = 32;
    const float Bounce = 0.95f; // Times the colour of the thing, see LightScene2D.MaxAlbedo. Below 1, otherwise the light would grow forever
    const PixelFormat LightFormat = PixelFormat.R16_G16_B16_A16_Float;
    static readonly string[] PartNames = ["scene", "soft light", "lamps", "show"];

    // Size, origin, information, then the lights and the people. See LightCommon.glsl
    const int UniformVectors = 3 + 2 * MaxLights + MaxPeople;

    sealed class Pass : IDisposable
    {
        public Shader[] Shaders;
        public ResourceLayout Layout;
        public Pipeline Pipeline;
        public void Dispose()
        {
            Pipeline?.Dispose();
            Layout?.Dispose();
            foreach (var shader in Shaders ?? [])
                shader.Dispose();
        }
    }

    readonly Texture2DHolder _result = new("T_Light");
    readonly List<IDisposable> _sized = []; // Everything that depends on the size of the window
    readonly List<IDisposable> _maps = [];
    readonly Vector4[] _uniformData = new Vector4[UniformVectors];
    readonly double[] _times = new double[PartNames.Length];
    GraphicsDevice _device;
    CommandList _commands;
    DeviceBuffer[] _uniforms;
    Pass _scenePass, _shrinkPass, _cascadePass, _fieldPass, _showPass;
    Texture _material, _emission, _receiver, _albedo;
    Texture[] _emit, _sigma, _cascades, _fields;
    Texture _flow, _show;
    Framebuffer[] _sceneTargets, _cascadeTargets, _fieldTargets;
    Framebuffer _showTarget;
    ResourceSet[] _sceneSets, _shrinkSets, _cascadeSets, _fieldSets, _showSets;
    ILightScene _scene;
    int _version;
    (int X, int Y, int Width, int Height) _window;
    int _current; // Which of the two fields was calculated last
    bool _hasLast;
    bool _hasFailed;

    public LightFieldRenderer()
    {
        On<PrepareFrameEvent>(_ => Update());
        On<DestroyDeviceObjectsEvent>(_ => DisposeAll());
    }

    public ITextureHolder Result => _result;
    public bool IsWorking => !_hasFailed;
    public bool IsMeasuring { get; set; }

    /// <summary>The time that the graphics card needs for every part. It waits for every single part, so it is only measured when somebody wants to see it.</summary>
    public string Times => _scene == null
        ? null
        : string.Create(CultureInfo.InvariantCulture, $"{_times.Sum():0.00} ms ({string.Join(", ", PartNames.Zip(_times).Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.First} {x.Second:0.00}")))})");

    protected override void Unsubscribed() => DisposeAll();

    void Update()
    {
        var scene = TryResolve<IPostEffectSource>()?.LightScene;
        if (scene == null || _hasFailed || TryResolve<IVeldridEngine>()?.Device is not { } device)
        {
            _hasLast = false;
            return;
        }

        try
        {
            if (device != _device)
                Create(device);

            if (scene != _scene || scene.Version != _version)
                Upload(scene);

            if (scene.Window.Width != _window.Width || scene.Window.Height != _window.Height || _show == null)
                CreateSized(scene.Window.Width, scene.Window.Height);

            Calculate(scene);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _hasFailed = true; // Without this light the game goes on
            Error($"The new light can't be calculated: {e}");
        }
    }

    Pass CreatePass(string shader, int textures, int targets)
    {
        var factory = _device.ResourceFactory;
        var disk = Resolve<IFileSystem>();
        var loader = Resolve<IShaderLoader>();
        var elements = new ResourceLayoutElementDescription[textures + 2];
        elements[0] = new ResourceLayoutElementDescription("uS", ResourceKind.Sampler, ShaderStages.Fragment);
        elements[1] = new ResourceLayoutElementDescription("_Uniform", ResourceKind.UniformBuffer, ShaderStages.Fragment);
        for (int i = 0; i < textures; i++)
            elements[i + 2] = new ResourceLayoutElementDescription("uTexture" + i, ResourceKind.TextureReadOnly, ShaderStages.Fragment);

        var pass = new Pass
        {
            Layout = factory.CreateResourceLayout(new ResourceLayoutDescription(elements)),
            Shaders = Resolve<IShaderCache>().GetShaderPair(factory, loader.Load("LightSV.vert", disk), loader.Load(shader, disk))
        };

        var blend = new BlendStateDescription(RgbaFloat.Black, Enumerable.Repeat(BlendAttachmentDescription.Disabled, targets).ToArray());
        var output = new OutputDescription(null, Enumerable.Repeat(new OutputAttachmentDescription(LightFormat), targets).ToArray());
        pass.Pipeline = factory.CreateGraphicsPipeline(new GraphicsPipelineDescription(
            blend,
            DepthStencilStateDescription.Disabled,
            new RasterizerStateDescription(FaceCullMode.None, PolygonFillMode.Solid, FrontFace.Clockwise, false, false),
            PrimitiveTopology.TriangleList,
            new ShaderSetDescription([], pass.Shaders),
            [pass.Layout],
            output));
        return pass;
    }

    void Create(GraphicsDevice device)
    {
        DisposeAll();
        _device = device;
        _commands = device.ResourceFactory.CreateCommandList();
        _uniforms = new DeviceBuffer[Levels]; // One for every level
        for (int i = 0; i < Levels; i++)
            _uniforms[i] = device.ResourceFactory.CreateBuffer(new BufferDescription(UniformVectors * 16, BufferUsage.UniformBuffer));

        _scenePass = CreatePass("LightSceneSF.frag", 4, 2);
        _shrinkPass = CreatePass("LightShrinkSF.frag", 2, 2);
        _cascadePass = CreatePass("LightCascadeSF.frag", 3, 1);
        _fieldPass = CreatePass("LightFieldSF.frag", 2, 2);
        _showPass = CreatePass("LightShowSF.frag", 4, 1);
    }

    // The pictures of the whole map
    void Upload(ILightScene scene)
    {
        if (_material == null || _material.Width != scene.Width || _material.Height != scene.Height)
        {
            _device.WaitForIdle();
            DisposeSized();
            Clear(_maps);
            _material = Map();
            _emission = Map();
            _receiver = Map();
            _albedo = Map();
            _scene = null;
        }

        // The broken lamps of the Toronto flicker several times per second. Then only one tile has changed, not the whole map.
        (int X, int Y, int Width, int Height) all = (0, 0, scene.Width, scene.Height);
        int first = _scene == scene ? _version + 1 : scene.Version;
        for (int version = first; version <= scene.Version; version++)
        {
            var part = _scene == scene ? scene.GetChange(version) ?? all : all;
            Write(_material, scene.Material, part);
            Write(_emission, scene.Emission, part);
            Write(_receiver, scene.Receiver, part);
            Write(_albedo, scene.Albedo, part);
            if (part == all)
                break; // Contains the later changes already
        }

        _hasLast &= _scene == scene;
        _scene = scene;
        _version = scene.Version;
        return;

        Texture Map()
        {
            var texture = _device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(
                (uint)scene.Width, (uint)scene.Height, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled));
            _maps.Add(texture);
            return texture;
        }

        void Write(Texture texture, uint[] pixels, (int X, int Y, int Width, int Height) part)
        {
            if (part != all)
            {
                var copy = new uint[part.Width * part.Height];
                for (int y = 0; y < part.Height; y++)
                    pixels.AsSpan((part.Y + y) * scene.Width + part.X, part.Width).CopyTo(copy.AsSpan(y * part.Width));
                pixels = copy;
            }

            _device.UpdateTexture(texture, pixels, (uint)part.X, (uint)part.Y, 0, (uint)part.Width, (uint)part.Height, 1, 0, 0);
        }
    }

    Texture CreateTarget(int width, int height)
    {
        var texture = _device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(
            (uint)width, (uint)height, 1, 1, LightFormat, TextureUsage.Sampled | TextureUsage.RenderTarget));
        _sized.Add(texture);
        return texture;
    }

    void CreateSized(int width, int height)
    {
        _device.WaitForIdle();
        DisposeSized();
        var factory = _device.ResourceFactory;
        _emit = Enumerable.Range(0, Levels).Select(i => CreateTarget(width >> i, height >> i)).ToArray();
        _sigma = Enumerable.Range(0, Levels).Select(i => CreateTarget(width >> i, height >> i)).ToArray();
        _cascades = Enumerable.Range(0, Levels).Select(_ => CreateTarget(width * 2, height * 2)).ToArray();
        _fields = [CreateTarget(width, height), CreateTarget(width, height)];
        _flow = CreateTarget(width, height);
        _show = CreateTarget(width, height * 2);
        _sceneTargets = _emit.Zip(_sigma, (a, b) => Target(a, b)).ToArray();
        _cascadeTargets = _cascades.Select(x => Target(x)).ToArray();
        _fieldTargets = _fields.Select(x => Target(x, _flow)).ToArray();
        _showTarget = Target(_show);

        _sceneSets = _fields.Select(x => Set(_scenePass, 0, _material, _emission, x, _albedo)).ToArray(); // x = the last one
        _shrinkSets = Enumerable.Range(1, Levels - 1).Select(i => Set(_shrinkPass, i, _emit[i - 1], _sigma[i - 1])).ToArray();
        _cascadeSets = Enumerable.Range(0, Levels) // The highest level has nothing above it, but something has to be there
            .Select(i => Set(_cascadePass, i, _emit[i], _sigma[i], i == Levels - 1 ? _material : _cascades[i + 1])).ToArray();
        _fieldSets = [Set(_fieldPass, 0, _sigma[0], _cascades[0])];
        _showSets = _fields.Select(x => Set(_showPass, 0, x, _flow, _receiver, _emission)).ToArray();
        _hasLast = false;
        _result.DeviceTexture = _show;
        return;

        Framebuffer Target(params Texture[] textures)
        {
            var target = factory.CreateFramebuffer(new FramebufferDescription(null, textures));
            _sized.Add(target);
            return target;
        }

        ResourceSet Set(Pass pass, int level, params Texture[] textures)
        {
            var set = factory.CreateResourceSet(new ResourceSetDescription(
                pass.Layout,
                [_device.LinearSampler, _uniforms[level], .. textures]));
            _sized.Add(set);
            return set;
        }
    }

    void Calculate(ILightScene scene)
    {
        var window = scene.Window;
        int next = 1 - _current;
        int lights = Math.Min(MaxLights, scene.Lights.Count), people = Math.Min(MaxPeople, scene.People.Count);
        var origin = new Vector2(window.X, window.Y);
        _uniformData[1] = new Vector4(window.X, window.Y, _window.X, _window.Y);
        _uniformData[2] = new Vector4(_hasLast ? 1 : 0, Bounce, lights, people);
        for (int i = 0; i < lights; i++)
        {
            var (position, colour) = scene.Lights[i];
            _uniformData[3 + i] = position - new Vector4(origin, 0, 0);
            _uniformData[3 + MaxLights + i] = colour;
        }

        for (int i = 0; i < people; i++)
            _uniformData[3 + 2 * MaxLights + i] = scene.People[i] - new Vector4(origin, 0, 0);

        if (IsMeasuring)
            _device.WaitForIdle();

        _commands.Begin();
        for (int i = 0; i < Levels; i++)
        {
            _uniformData[0] = new Vector4(window.Width, window.Height, i, i == Levels - 1 ? 1 : 0);
            _commands.UpdateBuffer(_uniforms[i], 0, _uniformData);
        }

        if (IsMeasuring) // The small amount of data for the graphics card doesn't count
        {
            _commands.End();
            _device.SubmitCommands(_commands);
            _device.WaitForIdle();
            _commands.Begin();
        }

        long start = Stopwatch.GetTimestamp();
        Draw(_scenePass, _sceneTargets[0], _sceneSets[_current]);
        for (int i = 1; i < Levels; i++)
            Draw(_shrinkPass, _sceneTargets[i], _shrinkSets[i - 1]);
        start = Measure(0, start);

        for (int i = Levels - 1; i >= 0; i--)
            Draw(_cascadePass, _cascadeTargets[i], _cascadeSets[i]);
        start = Measure(1, start);

        Draw(_fieldPass, _fieldTargets[next], _fieldSets[0]);
        start = Measure(2, start);

        Draw(_showPass, _showTarget, _showSets[next]);
        if (IsMeasuring)
            Measure(3, start);

        _commands.End();
        _device.SubmitCommands(_commands);
        _current = next;
        _window = window;
        _hasLast = true;
    }

    void Draw(Pass pass, Framebuffer target, ResourceSet resources)
    {
        _commands.SetFramebuffer(target);
        _commands.SetFullViewports();
        _commands.SetFullScissorRects();
        _commands.SetPipeline(pass.Pipeline);
        _commands.SetGraphicsResourceSet(0, resources);
        _commands.Draw(3);
    }

    long Measure(int part, long start)
    {
        if (!IsMeasuring)
            return start;

        _commands.End();
        _device.SubmitCommands(_commands);
        _device.WaitForIdle();
        double time = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        _times[part] = _times[part] == 0 ? time : _times[part] * 0.95 + time * 0.05;
        _commands.Begin();
        return Stopwatch.GetTimestamp();
    }

    static void Clear(List<IDisposable> things)
    {
        for (int i = things.Count - 1; i >= 0; i--)
            things[i].Dispose();
        things.Clear();
    }

    void DisposeSized()
    {
        _result.DeviceTexture = null;
        Clear(_sized);
        _show = null;
        _hasLast = false;
        _window = default;
    }

    void DisposeAll()
    {
        if (_device == null)
            return;

        DisposeSized();
        Clear(_maps);
        _material = _emission = _receiver = _albedo = null;
        foreach (var pass in new[] { _scenePass, _shrinkPass, _cascadePass, _fieldPass, _showPass })
            pass?.Dispose();
        _scenePass = _shrinkPass = _cascadePass = _fieldPass = _showPass = null;
        foreach (var buffer in _uniforms ?? [])
            buffer?.Dispose();
        _uniforms = null;
        _commands?.Dispose();
        _commands = null;
        _scene = null;
        _device = null;
        _hasFailed = false;
    }

    public void Dispose() => DisposeAll();
}

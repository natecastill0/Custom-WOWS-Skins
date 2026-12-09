using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.Rendering;

/// <summary>Camera for one frame. Positions are in metres; the ship is centred on the origin at the waterline.</summary>
public readonly record struct SceneCamera(Vector3 Position, Vector3 Target, float HorizontalFov);

/// <summary>
/// Direct3D 11 renderer for the ship preview: physically based ship shading, sun shadows, ambient occlusion,
/// bloom, and filmic tone mapping. The ship is shown in open space over a floor with its shadow, or at sea with
/// an animated ocean that reflects it under a procedural sky.
/// Frames are rendered off screen and copied to a caller's buffer.
/// </summary>
public sealed unsafe class SceneRenderer : IDisposable
{
    private const uint ShadowSize = 2048;
    private const Format HdrFormat = Format.R16G16B16A16_Float;
    private const float ReferenceLength = 180f;

    private static readonly Vector3 DefaultSun = Vector3.Normalize(new Vector3(-0.30f, 0.62f, 0.72f));

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameConstants
    {
        public Matrix4x4 ViewProj, InvViewProj, LightViewProj;
        public Vector4 CameraPos, SunDir, SunColor, Hull, Scene;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectConstants
    {
        public Matrix4x4 World;
        public Vector4 BaseColor, Finish, Flags;
    }

    internal sealed record ShipPart(ID3D11Buffer Vertices, uint VertexCount, SurfaceKind Kind, PartMaterial? Material, MeshPart Source, int Index);

    internal sealed class GpuMaterial : IDisposable
    {
        public ID3D11Texture2D? BaseTexture, NormalTexture, MetalRoughTexture;
        public ID3D11ShaderResourceView? Base, Normal, MetalRough;

        public void Dispose()
        {
            Base?.Dispose(); Normal?.Dispose(); MetalRough?.Dispose();
            BaseTexture?.Dispose(); NormalTexture?.Dispose(); MetalRoughTexture?.Dispose();
        }
    }

    /// <summary>Off-screen colour target that later passes read as a texture.</summary>
    private sealed class Target : IDisposable
    {
        public Target(ID3D11Device device, Format format, int width, int height)
        {
            Width = Math.Max(1, width);
            Height = Math.Max(1, height);
            var desc = new Texture2DDescription(format, (uint)Width, (uint)Height, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource);
            Texture = device.CreateTexture2D(in desc);
            View = device.CreateRenderTargetView(Texture);
            Resource = device.CreateShaderResourceView(Texture);
        }

        public int Width { get; }
        public int Height { get; }
        public ID3D11Texture2D Texture { get; }
        public ID3D11RenderTargetView View { get; }
        public ID3D11ShaderResourceView Resource { get; }

        public void Dispose()
        {
            Resource.Dispose();
            View.Dispose();
            Texture.Dispose();
        }
    }

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly ID3D11VertexShader _screenVs, _shipVs, _shadowVs, _waterVs, _reflectVs, _floorVs;
    private readonly ID3D11PixelShader _skyPs, _tonePs, _shipPs, _shadowPs, _waterPs, _reflectPs, _brightPs, _blurPs, _occlusionPs, _occlusionBlurPs, _floorPs;
    private readonly ID3D11InputLayout _shipLayout, _waterLayout;
    private readonly ID3D11Buffer _frameBuffer, _objectBuffer, _waterVertices, _waterIndices;
    private readonly uint _waterIndexCount;
    private readonly ID3D11SamplerState _wrapSampler, _shadowSampler, _clampSampler;
    private readonly ID3D11RasterizerState _raster, _shadowRaster, _wireRaster;
    private readonly ID3D11DepthStencilState _depthOn, _depthOff, _depthRead;
    private readonly ID3D11BlendState _alphaBlend;
    private readonly ID3D11Texture2D _shadowTexture, _waveTexture, _neutralTexture;
    private readonly ID3D11DepthStencilView _shadowDsv;
    private readonly ID3D11ShaderResourceView _shadowSrv, _waveSrv, _neutralSrv;
    private readonly uint _samples;

    /// <summary>
    /// A model with its textures on the graphics device, and its place and size in the scene. Each view of the app
    /// has one, so the views share the device and the shaders and keep their own model. The renderer draws the
    /// scene set as <see cref="Current"/>.
    /// </summary>
    public sealed class Scene
    {
        internal Scene() { }

        internal List<ShipPart> Parts { get; } = [];
        internal Dictionary<PartMaterial, GpuMaterial> Materials { get; } = [];
        internal ShipModel? Model;
        internal Vector2 HullHalf = new(90, 12);
        internal ID3D11Texture2D? AlbedoTexture;
        internal ID3D11ShaderResourceView? AlbedoSrv;
        internal int AlbedoWidth, AlbedoHeight;
        internal Dictionary<string, SkinTexture> ExtraSkins { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, (SkinTexture? Normal, SkinTexture? MetalRough)> Maps { get; } = new(StringComparer.Ordinal);

        /// <summary>Transform from model coordinates to the scene.</summary>
        public Matrix4x4 World { get; internal set; } = Matrix4x4.Identity;

        /// <summary>Length of the ship in the scene, in metres.</summary>
        public float ShipLength { get; internal set; } = ReferenceLength;

        /// <summary>Height of the ship above the waterline, in metres.</summary>
        public float ShipHeight { get; internal set; } = 30;

        /// <summary>Depth of the keel below the waterline, in metres.</summary>
        public float ShipDraft { get; internal set; } = 8;

        /// <summary>
        /// True when the length of the model runs along Z, as in ship exports from the game: bow toward negative Z,
        /// starboard toward positive X. False when it runs along X: bow toward positive X, starboard toward positive Z.
        /// </summary>
        public bool LengthAlongZ { get; internal set; }

        internal void Release()
        {
            foreach (var part in Parts) part.Vertices.Dispose();
            Parts.Clear();
            AlbedoSrv?.Dispose(); AlbedoSrv = null;
            AlbedoTexture?.Dispose(); AlbedoTexture = null;
            foreach (var skin in ExtraSkins.Values) skin.Dispose();
            ExtraSkins.Clear();
            foreach (var (normal, metalRough) in Maps.Values) { normal?.Dispose(); metalRough?.Dispose(); }
            Maps.Clear();
            foreach (var material in Materials.Values) material.Dispose();
            Materials.Clear();
            Model = null;
        }
    }

    private readonly List<Scene> _scenes = [];
    private Scene _scene = null!;
    private bool _paintDecks;

    // The model of the scene being drawn.
    private List<ShipPart> _parts => _scene.Parts;
    private Dictionary<PartMaterial, GpuMaterial> _materials => _scene.Materials;
    private ShipModel? _model { get => _scene.Model; set => _scene.Model = value; }
    private Matrix4x4 _world { get => _scene.World; set => _scene.World = value; }
    private Vector2 _hullHalf { get => _scene.HullHalf; set => _scene.HullHalf = value; }
    private ID3D11Texture2D? _albedoTexture { get => _scene.AlbedoTexture; set => _scene.AlbedoTexture = value; }
    private ID3D11ShaderResourceView? _albedoSrv { get => _scene.AlbedoSrv; set => _scene.AlbedoSrv = value; }
    private int _albedoWidth { get => _scene.AlbedoWidth; set => _scene.AlbedoWidth = value; }
    private int _albedoHeight { get => _scene.AlbedoHeight; set => _scene.AlbedoHeight = value; }
    private Dictionary<string, SkinTexture> _extraSkins => _scene.ExtraSkins;

    /// <summary>A live skin texture for the materials with one texture key.</summary>
    internal sealed class SkinTexture(ID3D11Texture2D texture, ID3D11ShaderResourceView view, int width, int height) : IDisposable
    {
        public ID3D11Texture2D Texture { get; } = texture;
        public ID3D11ShaderResourceView View { get; } = view;
        public int Width { get; } = width;
        public int Height { get; } = height;

        public void Dispose()
        {
            View.Dispose();
            Texture.Dispose();
        }
    }

    private ID3D11Texture2D? _hdr, _hdrResolved, _depth, _ldr, _staging;
    private ID3D11RenderTargetView? _hdrRtv, _ldrRtv;
    private ID3D11DepthStencilView? _depthDsv;
    private ID3D11ShaderResourceView? _hdrResolvedSrv, _depthSrv;
    private ID3D11Texture2D? _reflectDepth;
    private ID3D11DepthStencilView? _reflectDsv;
    private Target? _reflect, _bloomA, _bloomB, _occlusionA, _occlusionB;
    private int _width, _height;

    public SceneRenderer()
    {
        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0];
        var result = D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, DeviceCreationFlags.BgraSupport, levels,
            out ID3D11Device? device, out ID3D11DeviceContext? context);
        if (result.Failure || device is null || context is null)
        {
            // No usable graphics adapter: fall back to the software rasterizer that ships with Windows.
            D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Warp, DeviceCreationFlags.BgraSupport, levels, out device, out context).CheckError();
            IsSoftware = true;
        }
        _device = device!;
        _context = context!;
        _samples = _device.CheckMultisampleQualityLevels(HdrFormat, 4) > 0 ? 4u : 1u;

        string source = ReadShaderSource();
        byte[] screenVs = Compile(source, "ScreenVertex", "vs_5_0");
        byte[] shipVs = Compile(source, "ShipVertex", "vs_5_0");
        byte[] waterVs = Compile(source, "WaterVertex", "vs_5_0");
        _screenVs = _device.CreateVertexShader(screenVs);
        _shipVs = _device.CreateVertexShader(shipVs);
        _shadowVs = _device.CreateVertexShader(Compile(source, "ShadowVertex", "vs_5_0"));
        _waterVs = _device.CreateVertexShader(waterVs);
        _skyPs = _device.CreatePixelShader(Compile(source, "SkyPixel", "ps_5_0"));
        _tonePs = _device.CreatePixelShader(Compile(source, "TonePixel", "ps_5_0"));
        _shipPs = _device.CreatePixelShader(Compile(source, "ShipPixel", "ps_5_0"));
        _shadowPs = _device.CreatePixelShader(Compile(source, "ShadowPixel", "ps_5_0"));
        _waterPs = _device.CreatePixelShader(Compile(source, "WaterPixel", "ps_5_0"));
        _reflectVs = _device.CreateVertexShader(Compile(source, "ReflectVertex", "vs_5_0"));
        _reflectPs = _device.CreatePixelShader(Compile(source, "ReflectPixel", "ps_5_0"));
        _floorVs = _device.CreateVertexShader(Compile(source, "FloorVertex", "vs_5_0"));
        _floorPs = _device.CreatePixelShader(Compile(source, "FloorPixel", "ps_5_0"));
        _brightPs = _device.CreatePixelShader(Compile(source, "BrightPixel", "ps_5_0"));
        _blurPs = _device.CreatePixelShader(Compile(source, "BlurPixel", "ps_5_0"));
        _occlusionPs = _device.CreatePixelShader(Compile(source, "OcclusionPixel", "ps_5_0"));
        _occlusionBlurPs = _device.CreatePixelShader(Compile(source, "OcclusionBlurPixel", "ps_5_0"));

        _shipLayout = _device.CreateInputLayout(
        [
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 24, 0),
        ], shipVs);
        _waterLayout = _device.CreateInputLayout([new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0)], waterVs);

        _frameBuffer = _device.CreateBuffer((uint)Unsafe.SizeOf<FrameConstants>(), BindFlags.ConstantBuffer);
        _objectBuffer = _device.CreateBuffer((uint)Unsafe.SizeOf<ObjectConstants>(), BindFlags.ConstantBuffer);

        _wrapSampler = _device.CreateSamplerState(new SamplerDescription(Filter.Anisotropic, TextureAddressMode.Wrap, 0f, 8));
        _shadowSampler = _device.CreateSamplerState(new SamplerDescription(Filter.ComparisonMinMagLinearMipPoint,
            TextureAddressMode.Clamp, 0f, 1, ComparisonFunction.LessEqual));
        _clampSampler = _device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, 0f, 1));

        var raster = RasterizerDescription.CullNone;
        raster.MultisampleEnable = true;
        _raster = _device.CreateRasterizerState(raster);
        var shadowRaster = RasterizerDescription.CullNone;
        shadowRaster.SlopeScaledDepthBias = 2.5f;
        _shadowRaster = _device.CreateRasterizerState(shadowRaster);
        var wireRaster = RasterizerDescription.Wireframe;
        wireRaster.CullMode = CullMode.None;
        wireRaster.MultisampleEnable = true;
        _wireRaster = _device.CreateRasterizerState(wireRaster);
        _depthOn = _device.CreateDepthStencilState(DepthStencilDescription.Default);
        _depthOff = _device.CreateDepthStencilState(DepthStencilDescription.None);
        _depthRead = _device.CreateDepthStencilState(DepthStencilDescription.DepthRead);
        _alphaBlend = _device.CreateBlendState(BlendDescription.NonPremultiplied);

        var shadowDesc = new Texture2DDescription(Format.R32_Typeless, ShadowSize, ShadowSize, 1, 1,
            BindFlags.DepthStencil | BindFlags.ShaderResource);
        _shadowTexture = _device.CreateTexture2D(in shadowDesc);
        _shadowDsv = _device.CreateDepthStencilView(_shadowTexture,
            new DepthStencilViewDescription(DepthStencilViewDimension.Texture2D, Format.D32_Float));
        _shadowSrv = _device.CreateShaderResourceView(_shadowTexture,
            new ShaderResourceViewDescription(ShaderResourceViewDimension.Texture2D, Format.R32_Float, 0, 1));

        (_waveTexture, _waveSrv) = CreateMippedTexture(Format.R8G8B8A8_UNorm, WaveField.Size, WaveField.Size, WaveField.Build());
        // Stand-in for missing maps: a flat normal, full roughness and metallic factors.
        (_neutralTexture, _neutralSrv) = CreateMippedTexture(Format.B8G8R8A8_UNorm, 1, 1, [0xFF, 0x80, 0x80, 0xFF]);
        (_waterVertices, _waterIndices, _waterIndexCount) = BuildOcean();
        _scene = CreateScene();
    }

    /// <summary>The scene the renderer draws and the model and texture calls change.</summary>
    public Scene Current
    {
        get => _scene;
        set => _scene = _scenes.Contains(value) ? value : throw new ArgumentException("The scene belongs to another renderer.", nameof(value));
    }

    /// <summary>Makes a scene without a model. It lives as long as the renderer.</summary>
    public Scene CreateScene()
    {
        var scene = new Scene();
        _scenes.Add(scene);
        var current = _scene;
        _scene = scene;
        SetTexture([0x80, 0x80, 0x80, 0xFF], 1, 1);
        _scene = current ?? scene;
        return scene;
    }

    /// <summary>True when no graphics adapter was available and frames are rasterized on the CPU.</summary>
    public bool IsSoftware { get; }

    private float ShipLength { get => _scene.ShipLength; set => _scene.ShipLength = value; }
    private float ShipHeight { get => _scene.ShipHeight; set => _scene.ShipHeight = value; }
    private float ShipDraft { get => _scene.ShipDraft; set => _scene.ShipDraft = value; }
    private bool LengthAlongZ { get => _scene.LengthAlongZ; set => _scene.LengthAlongZ = value; }

    /// <summary>
    /// True to show the ship in open space: no sea and no sky, a plain backdrop, even light, and the whole hull
    /// down to the keel. False to show it at sea.
    /// </summary>
    public bool Studio { get; set; } = true;

    /// <summary>True to draw the shadow of the ship on a floor below the keel in the studio view.</summary>
    public bool ShowFloor { get; set; } = true;

    /// <summary>True to draw a grid of 10 and 50 metre cells on the floor of the studio view.</summary>
    public bool ShowGrid { get; set; } = true;

    /// <summary>Turns the light around the ship, in degrees. Zero is the default direction.</summary>
    public float LightAngle { get; set; }

    /// <summary>Part of the model that is drawn with a blue tint, or null. Hidden parts are not drawn.</summary>
    public MeshPart? Highlight { get; set; }

    /// <summary>Parts of the model that are drawn with an amber tint, or null. <see cref="Highlight"/> comes first.</summary>
    public IReadOnlySet<MeshPart>? Marked { get; set; }

    /// <summary>
    /// True to draw each part in the colour <see cref="MeshColors"/> gives its index in the model, in place of its
    /// textures. See-through parts are drawn solid and cut-out parts whole.
    /// </summary>
    public bool ColorPerMesh { get; set; }

    /// <summary>
    /// True to draw the triangles of the model as lines: in the colour of the part with
    /// <see cref="ColorPerMesh"/>, in one light colour without it. The model casts no shadow then.
    /// </summary>
    public bool Wireframe { get; set; }

    /// <summary>Colour of the lines of the wireframe view without a colour per mesh, linear.</summary>
    private static readonly Vector3 WireColor = new(0.78f, 0.84f, 0.90f);

    public Rgb DeckColor { get; set; } = new(0x7A, 0x62, 0x48);

    /// <summary>Texture key of the imported materials that show the live skin instead of their own base colour.</summary>
    public string? SkinTarget { get; set; }

    private static string ReadShaderSource()
    {
        var assembly = typeof(SceneRenderer).Assembly;
        string name = assembly.GetManifestResourceNames().Single(n => n.EndsWith("Scene.hlsl", StringComparison.Ordinal));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    private static byte[] Compile(string source, string entry, string profile)
    {
        var result = Compiler.Compile(source, entry, "Scene.hlsl", profile, out Blob? code, out Blob? errors);
        try
        {
            if (result.Failure || code is null)
                throw new InvalidOperationException($"Shader {entry} failed to compile: {errors?.AsString() ?? result.Description}");
            return code.AsBytes();
        }
        finally
        {
            code?.Dispose();
            errors?.Dispose();
        }
    }

    private (ID3D11Texture2D, ID3D11ShaderResourceView) CreateMippedTexture(Format format, int width, int height, byte[] pixels)
    {
        var desc = new Texture2DDescription(format, (uint)width, (uint)height, 1, 0,
            BindFlags.ShaderResource | BindFlags.RenderTarget, miscFlags: ResourceOptionFlags.GenerateMips);
        var texture = _device.CreateTexture2D(in desc);
        var view = _device.CreateShaderResourceView(texture);
        _context.UpdateSubresource(pixels, texture, 0, (uint)(width * 4));
        _context.GenerateMips(view);
        return (texture, view);
    }

    /// <summary>Replaces the ship's colour texture. Pixels are BGRA, 8 bits per channel, sRGB.</summary>
    public void SetTexture(byte[] bgra, int width, int height)
    {
        if (_albedoTexture is null || width != _albedoWidth || height != _albedoHeight)
        {
            _albedoSrv?.Dispose();
            _albedoTexture?.Dispose();
            (_albedoTexture, _albedoSrv) = CreateMippedTexture(Format.B8G8R8A8_UNorm_SRgb, width, height, bgra);
            _albedoWidth = width;
            _albedoHeight = height;
            return;
        }
        _context.UpdateSubresource(bgra, _albedoTexture, 0, (uint)(width * 4));
        _context.GenerateMips(_albedoSrv!);
    }

    /// <summary>Texture keys that have a live skin besides <see cref="SkinTarget"/>.</summary>
    public IReadOnlyCollection<string> ExtraSkinKeys => _extraSkins.Keys;

    /// <summary>
    /// Sets the live skin of the materials with the given texture key, for the textures of a skin that are not
    /// being edited. Pixels are BGRA, 8 bits per channel, sRGB.
    /// </summary>
    public void SetExtraSkin(string key, byte[] bgra, int width, int height)
    {
        if (_extraSkins.TryGetValue(key, out var skin) && skin.Width == width && skin.Height == height)
        {
            _context.UpdateSubresource(bgra, skin.Texture, 0, (uint)(width * 4));
            _context.GenerateMips(skin.View);
            return;
        }
        skin?.Dispose();
        var (texture, view) = CreateMippedTexture(Format.B8G8R8A8_UNorm_SRgb, width, height, bgra);
        _extraSkins[key] = new SkinTexture(texture, view, width, height);
    }

    public void RemoveExtraSkin(string key)
    {
        if (_extraSkins.Remove(key, out var skin)) skin.Dispose();
    }

    /// <summary>Texture keys whose normal map or metal and roughness map is replaced.</summary>
    public IReadOnlyCollection<string> MapKeys => _scene.Maps.Keys;

    /// <summary>
    /// Replaces the normal map and the metal and roughness map of the materials with the given texture key. Pixels are
    /// BGRA, 8 bits per channel, linear, laid out as in glTF. A null map keeps the map of the model.
    /// </summary>
    public void SetMaps(string key, PixelBuffer? normal, PixelBuffer? metalRough)
    {
        RemoveMaps(key);
        SkinTexture? Make(PixelBuffer? map)
        {
            if (map is null) return null;
            var (texture, view) = CreateMippedTexture(Format.B8G8R8A8_UNorm, map.Width, map.Height, map.Data);
            return new SkinTexture(texture, view, map.Width, map.Height);
        }
        _scene.Maps[key] = (Make(normal), Make(metalRough));
    }

    public void RemoveMaps(string key)
    {
        if (!_scene.Maps.Remove(key, out var maps)) return;
        maps.Normal?.Dispose();
        maps.MetalRough?.Dispose();
    }

    /// <summary>Uploads the ship geometry and places it in the scene, scaled to metres and floating at its waterline.</summary>
    public void SetModel(ShipModel? model, bool paintDecks)
    {
        _paintDecks = paintDecks;
        if (ReferenceEquals(model, _model)) return;
        _model = model;
        foreach (var part in _parts) part.Vertices.Dispose();
        _parts.Clear();
        // A material the new model shares with the last one stays on the device: its images left main memory
        // when they were sent.
        var kept = model?.Parts.Select(part => part.Material).OfType<PartMaterial>().ToHashSet() ?? [];
        foreach (var (source, gpu) in _materials.ToList())
        {
            if (kept.Contains(source)) continue;
            gpu.Dispose();
            _materials.Remove(source);
        }
        if (model is null) return;

        for (int index = 0; index < model.Parts.Count; index++)
        {
            var part = model.Parts[index];
            if (part.Indices.Count == 0) continue;
            float[] vertices = MeshBaker.Bake(part);
            _parts.Add(new ShipPart(_device.CreateBuffer(vertices, BindFlags.VertexBuffer), (uint)(vertices.Length / MeshBaker.Stride),
                part.Kind, part.Material, part, index));
            if (part.Material is { } source && !_materials.ContainsKey(source)) _materials[source] = Upload(source);
        }

        float sizeX = model.Max.X - model.Min.X, sizeY = model.Max.Y - model.Min.Y, sizeZ = model.Max.Z - model.Min.Z;
        float longest = Math.Max(1e-4f, Math.Max(sizeX, sizeZ));
        // Models already in metres keep their size. Ship exports from the game use a larger unit, estimated here
        // from one battleship at 13.5 metres. Anything else is scaled to a typical cruiser length.
        float scale = !model.HasAuthoredUvs ? ReferenceLength / longest
            : longest is >= 50 and <= 400 ? 1f
            : longest is >= 4 and <= 30 ? 13.5f
            : ReferenceLength / longest;
        // The built-in hulls and game models float at y = 0. Other models sit with a fifth of their height submerged.
        float waterline = model.Min.Y < 0 && model.Max.Y > 0 ? 0f : model.Min.Y + sizeY * 0.2f;
        _world = Matrix4x4.CreateTranslation(-(model.Min.X + model.Max.X) / 2, -waterline, -(model.Min.Z + model.Max.Z) / 2)
                 * Matrix4x4.CreateScale(scale);
        ShipLength = longest * scale;
        ShipHeight = Math.Max(1f, (model.Max.Y - waterline) * scale);
        ShipDraft = Math.Max(0f, (waterline - model.Min.Y) * scale);
        LengthAlongZ = sizeZ > sizeX;
        _hullHalf = sizeX >= sizeZ
            ? new Vector2(sizeX * scale / 2, Math.Max(0.5f, sizeZ * scale / 2))
            : new Vector2(Math.Max(0.5f, sizeX * scale / 2), sizeZ * scale / 2);
    }

    public bool PaintDecks { get => _paintDecks; set => _paintDecks = value; }

    private GpuMaterial Upload(PartMaterial source)
    {
        var gpu = new GpuMaterial();
        if (source.BaseColor is { } color)
            (gpu.BaseTexture, gpu.Base) = CreateMippedTexture(Format.B8G8R8A8_UNorm_SRgb, color.Width, color.Height, color.Data);
        if (source.Normal is { } normal)
            (gpu.NormalTexture, gpu.Normal) = CreateMippedTexture(Format.B8G8R8A8_UNorm, normal.Width, normal.Height, normal.Data);
        if (source.MetallicRoughness is { } metalRough)
            (gpu.MetalRoughTexture, gpu.MetalRough) = CreateMippedTexture(Format.B8G8R8A8_UNorm, metalRough.Width, metalRough.Height, metalRough.Data);
        // The textures now live on the graphics device; release the copies in main memory.
        source.BaseColor = null;
        source.Normal = null;
        source.MetallicRoughness = null;
        return gpu;
    }

    private void Resize(int width, int height)
    {
        if (width == _width && height == _height && _hdr is not null) return;
        DisposeTargets();
        _width = width;
        _height = height;
        uint w = (uint)width, h = (uint)height;

        var hdrDesc = new Texture2DDescription(HdrFormat, w, h, 1, 1, BindFlags.RenderTarget, sampleCount: _samples);
        _hdr = _device.CreateTexture2D(in hdrDesc);
        _hdrRtv = _device.CreateRenderTargetView(_hdr);
        // The occlusion pass reads the multisampled depth buffer. Without multisampling it is skipped.
        bool multisampled = _samples > 1;
        var depthDesc = new Texture2DDescription(Format.R32_Typeless, w, h, 1, 1,
            multisampled ? BindFlags.DepthStencil | BindFlags.ShaderResource : BindFlags.DepthStencil, sampleCount: _samples);
        _depth = _device.CreateTexture2D(in depthDesc);
        _depthDsv = _device.CreateDepthStencilView(_depth, new DepthStencilViewDescription(
            multisampled ? DepthStencilViewDimension.Texture2DMultisampled : DepthStencilViewDimension.Texture2D, Format.D32_Float));
        _depthSrv = multisampled
            ? _device.CreateShaderResourceView(_depth,
                new ShaderResourceViewDescription(ShaderResourceViewDimension.Texture2DMultisampled, Format.R32_Float))
            : null;

        _reflect = new Target(_device, HdrFormat, width / 2, height / 2);
        var reflectDepthDesc = new Texture2DDescription(Format.D32_Float, (uint)_reflect.Width, (uint)_reflect.Height, 1, 1, BindFlags.DepthStencil);
        _reflectDepth = _device.CreateTexture2D(in reflectDepthDesc);
        _reflectDsv = _device.CreateDepthStencilView(_reflectDepth);
        _bloomA = new Target(_device, HdrFormat, width / 4, height / 4);
        _bloomB = new Target(_device, HdrFormat, width / 4, height / 4);
        _occlusionA = new Target(_device, Format.R16G16_Float, width, height);
        _occlusionB = new Target(_device, Format.R16G16_Float, width, height);
        var resolvedDesc = new Texture2DDescription(HdrFormat, w, h, 1, 1, BindFlags.ShaderResource);
        _hdrResolved = _device.CreateTexture2D(in resolvedDesc);
        _hdrResolvedSrv = _device.CreateShaderResourceView(_hdrResolved);
        var ldrDesc = new Texture2DDescription(Format.B8G8R8A8_UNorm, w, h, 1, 1, BindFlags.RenderTarget);
        _ldr = _device.CreateTexture2D(in ldrDesc);
        _ldrRtv = _device.CreateRenderTargetView(_ldr);
        var stagingDesc = new Texture2DDescription(Format.B8G8R8A8_UNorm, w, h, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read);
        _staging = _device.CreateTexture2D(in stagingDesc);
    }

    /// <summary>
    /// Renders one frame and copies it, as BGRA rows, to <paramref name="destination"/>.
    /// </summary>
    public void Render(SceneCamera camera, float time, int width, int height, IntPtr destination, int destinationStride)
    {
        Resize(width, height);
        float aspect = width / (float)height;
        float fovY = Math.Clamp(2f * MathF.Atan(MathF.Tan(camera.HorizontalFov / 2) / aspect), 0.05f, 1.6f);
        float distance = Vector3.Distance(camera.Position, camera.Target);
        var view = Matrix4x4.CreateLookAt(camera.Position, camera.Target, Vector3.UnitY);
        bool studio = Studio;
        bool wireframe = Wireframe;
        var shipRaster = wireframe ? _wireRaster : _raster;
        // The sea runs to the horizon. In the studio view the far plane follows the size of the ship.
        float far = studio ? distance + camera.Target.Length() + ShipLength * 4f + 200f : 40000f;
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(fovY, aspect, Math.Max(0.5f, distance * 0.02f), far);
        var viewProj = view * projection;
        Matrix4x4.Invert(viewProj, out var invViewProj);

        var sun = Vector3.Transform(DefaultSun, Matrix4x4.CreateRotationY(LightAngle * MathF.PI / 180f));
        // The floor lies a little below the keel.
        float floorHeight = -ShipDraft - Math.Max(0.3f, ShipLength * 0.004f);
        float radius = Math.Max(ShipLength * 0.62f, (ShipHeight + ShipDraft) * 1.2f);
        var lightTarget = new Vector3(0, ShipHeight * 0.3f, 0);
        var lightView = Matrix4x4.CreateLookAt(lightTarget + sun * (radius + 10), lightTarget, Vector3.UnitY);
        var lightViewProj = lightView * Matrix4x4.CreateOrthographic(radius * 2, radius * 2, 1f, radius * 2 + 20);

        var frame = new FrameConstants
        {
            ViewProj = viewProj,
            InvViewProj = invViewProj,
            LightViewProj = lightViewProj,
            CameraPos = new Vector4(camera.Position, time),
            SunDir = new Vector4(sun, 0.72f),
            // Less sun and more fill light in the studio view, so no side of the ship goes dark.
            SunColor = studio ? new Vector4(2.3f, 2.25f, 2.15f, 0) : new Vector4(3.4f, 3.2f, 2.9f, 0),
            Hull = new Vector4(_hullHalf.X, _hullHalf.Y, 1f / ShadowSize, 0),
            Scene = new Vector4(studio ? 1 : 0, floorHeight, ShowGrid ? 1 : 0, ShipLength),
        };
        _context.UpdateSubresource(in frame, _frameBuffer);

        _context.VSSetConstantBuffer(0, _frameBuffer);
        _context.PSSetConstantBuffer(0, _frameBuffer);
        _context.VSSetConstantBuffer(1, _objectBuffer);
        _context.PSSetConstantBuffer(1, _objectBuffer);
        _context.PSSetSampler(0, _wrapSampler);
        _context.PSSetSampler(1, _shadowSampler);
        _context.PSSetSampler(2, _clampSampler);
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);

        // Shadow depth from the sun.
        _context.PSUnsetShaderResource(1);
        _context.PSUnsetShaderResource(6);
        _context.OMSetRenderTargets(0, [], _shadowDsv);
        _context.ClearDepthStencilView(_shadowDsv, DepthStencilClearFlags.Depth, 1f, 0);
        _context.RSSetViewport(new Viewport(ShadowSize, ShadowSize));
        _context.RSSetState(_shadowRaster);
        _context.OMSetDepthStencilState(_depthOn);
        _context.IASetInputLayout(_shipLayout);
        _context.VSSetShader(_shadowVs);
        _context.PSSetShader(_shadowPs);
        var shadowObject = new ObjectConstants { World = _world };
        _context.UpdateSubresource(in shadowObject, _objectBuffer);
        foreach (var part in _parts)
        {
            // Lines cast no shadow. In the view with a colour per mesh the see-through parts are solid.
            if (wireframe || part.Source.Hidden || (!ColorPerMesh && part.Material is { Blend: true })) continue;
            _context.IASetVertexBuffer(0, part.Vertices, MeshBaker.Stride * sizeof(float));
            _context.Draw(part.VertexCount, 0);
        }

        // The shadow map can be read only once it is no longer the depth output.
        _context.OMSetRenderTargets(_reflect!.View, _reflectDsv);
        _context.RSSetState(_raster);
        _context.PSSetShaderResource(1, _shadowSrv);
        _context.PSSetShaderResource(2, _waveSrv);
        if (!studio)
        {
            // The ship mirrored in the sea plane, at half size, for the water to reflect.
            _context.ClearRenderTargetView(_reflect.View, new Color4(0f, 0f, 0f, 0f));
            _context.ClearDepthStencilView(_reflectDsv!, DepthStencilClearFlags.Depth, 1f, 0);
            _context.RSSetViewport(new Viewport(_reflect.Width, _reflect.Height));
            _context.VSSetShader(_reflectVs);
            _context.PSSetShader(_reflectPs);
            _context.RSSetState(shipRaster);
            DrawParts(false);
            _context.RSSetState(_raster);
        }

        // Scene in linear high dynamic range.
        _context.OMSetRenderTargets(_hdrRtv!, _depthDsv);
        _context.ClearDepthStencilView(_depthDsv!, DepthStencilClearFlags.Depth, 1f, 0);
        _context.RSSetViewport(new Viewport(width, height));

        _context.OMSetDepthStencilState(_depthOff);
        _context.IASetInputLayout(null!);
        _context.VSSetShader(_screenVs);
        _context.PSSetShader(_skyPs);
        _context.Draw(3, 0);

        _context.OMSetDepthStencilState(_depthOn);
        _context.IASetInputLayout(_shipLayout);
        _context.VSSetShader(_shipVs);
        _context.PSSetShader(_shipPs);
        _context.RSSetState(shipRaster);
        DrawParts(false);
        if (studio && ShowFloor && camera.Position.Y > floorHeight + 0.5f)
        {
            // The floor holds only the shadow and the grid, blended over the backdrop. It is left out from below.
            _context.RSSetState(_raster);
            _context.OMSetBlendState(_alphaBlend);
            _context.OMSetDepthStencilState(_depthRead);
            _context.IASetInputLayout(_waterLayout);
            _context.IASetVertexBuffer(0, _waterVertices, 3 * sizeof(float));
            _context.IASetIndexBuffer(_waterIndices, Format.R32_UInt, 0);
            _context.VSSetShader(_floorVs);
            _context.PSSetShader(_floorPs);
            _context.DrawIndexed(_waterIndexCount, 0, 0);
            _context.IASetInputLayout(_shipLayout);
            _context.VSSetShader(_shipVs);
            _context.PSSetShader(_shipPs);
            _context.RSSetState(shipRaster);
        }
        // Glass and other see-through parts go last, blended over what is behind them.
        _context.OMSetBlendState(_alphaBlend);
        _context.OMSetDepthStencilState(_depthRead);
        DrawParts(true);
        _context.RSSetState(_raster);
        _context.OMSetBlendState(null!);
        _context.OMSetDepthStencilState(_depthOn);

        if (!studio)
        {
            _context.PSSetShaderResource(6, _reflect.Resource);
            _context.IASetInputLayout(_waterLayout);
            _context.IASetVertexBuffer(0, _waterVertices, 3 * sizeof(float));
            _context.IASetIndexBuffer(_waterIndices, Format.R32_UInt, 0);
            _context.VSSetShader(_waterVs);
            _context.PSSetShader(_waterPs);
            _context.DrawIndexed(_waterIndexCount, 0, 0);
        }

        if (_samples > 1) _context.ResolveSubresource(_hdrResolved!, 0, _hdr!, 0, HdrFormat);
        else _context.CopyResource(_hdrResolved!, _hdr!);
        _context.OMSetDepthStencilState(_depthOff);
        _context.IASetInputLayout(null!);
        _context.VSSetShader(_screenVs);
        _context.PSSetShaderResource(3, _hdrResolvedSrv!);

        // Ambient occlusion from the depth buffer, then a blur that removes the sampling pattern.
        float occlusionStrength = 0f;
        // Lines are too thin to shade each other: the occlusion would only darken them.
        if (_depthSrv is not null && !wireframe)
        {
            occlusionStrength = 0.85f;
            float pixelsPerMetre = height / (2f * MathF.Tan(fovY / 2));
            ScreenPass(_occlusionA!, _occlusionPs, new Vector4(pixelsPerMetre, ShipLength / 100f, 0, 0), 8, _depthSrv);
            ScreenPass(_occlusionB!, _occlusionBlurPs, default, 9, _occlusionA!.Resource);
        }

        // Bloom: bright parts at quarter size, blurred along each axis.
        ScreenPass(_bloomA!, _brightPs, default, 7, null);
        ScreenPass(_bloomB!, _blurPs, new Vector4(1, 0, 0, 0), 7, _bloomA!.Resource);
        ScreenPass(_bloomA, _blurPs, new Vector4(0, 1, 0, 0), 7, _bloomB!.Resource);

        // Tone map, read back.
        _context.OMSetRenderTargets(_ldrRtv!);
        _context.RSSetViewport(new Viewport(width, height));
        var tone = new ObjectConstants { Flags = new Vector4(occlusionStrength, 0.14f, 0, 0) };
        _context.UpdateSubresource(in tone, _objectBuffer);
        _context.PSSetShader(_tonePs);
        _context.PSSetShaderResource(7, _bloomA.Resource);
        if (occlusionStrength > 0) _context.PSSetShaderResource(9, _occlusionB!.Resource);
        _context.Draw(3, 0);
        _context.PSUnsetShaderResource(3);
        _context.PSUnsetShaderResource(7);
        _context.PSUnsetShaderResource(9);

        _context.CopyResource(_staging!, _ldr!);
        var mapped = _context.Map(_staging!, 0, MapMode.Read);
        try
        {
            int rowBytes = Math.Min(width * 4, destinationStride);
            for (int y = 0; y < height; y++)
            {
                Buffer.MemoryCopy((byte*)mapped.DataPointer + (long)y * mapped.RowPitch,
                    (byte*)destination + (long)y * destinationStride, rowBytes, rowBytes);
            }
        }
        finally
        {
            _context.Unmap(_staging!, 0);
        }
    }

    /// <summary>Draws a full-screen pass into a target, reading one texture, and unbinds that texture afterwards.</summary>
    private void ScreenPass(Target target, ID3D11PixelShader shader, Vector4 flags, uint slot, ID3D11ShaderResourceView? input)
    {
        _context.OMSetRenderTargets(target.View);
        _context.RSSetViewport(new Viewport(target.Width, target.Height));
        var constants = new ObjectConstants { Flags = flags };
        _context.UpdateSubresource(in constants, _objectBuffer);
        _context.PSSetShader(shader);
        if (input is not null) _context.PSSetShaderResource(slot, input);
        _context.Draw(3, 0);
        if (input is not null) _context.PSUnsetShaderResource(slot);
    }

    /// <summary>Draws the opaque or the blended ship parts with the shaders that are bound.</summary>
    private void DrawParts(bool blended)
    {
        // The views with a colour per mesh and with lines draw every part in the pass of the opaque parts.
        bool plain = ColorPerMesh || Wireframe;
        foreach (var part in _parts)
        {
            if (part.Source.Hidden || (!plain && (part.Material?.Blend ?? false)) != blended) continue;
            var constants = Material(part.Kind);
            var albedo = _albedoSrv!;
            ID3D11ShaderResourceView normalMap = _neutralSrv, metalRoughMap = _neutralSrv;
            if (plain)
            {
                constants = new ObjectConstants
                {
                    BaseColor = ColorPerMesh ? Linear(MeshColors.ForIndex(part.Index)) : new Vector4(WireColor, 0),
                    Finish = new Vector4(0.8f, 0, 0, Wireframe ? 1 : 0),
                };
            }
            else if (part.Material is { } material && _materials.TryGetValue(material, out var gpu))
            {
                SkinTexture? extra = null;
                bool skinned = string.Equals(material.TextureKey, SkinTarget, StringComparison.Ordinal)
                    || _extraSkins.TryGetValue(material.TextureKey, out extra);
                bool textured = skinned || gpu.Base is not null;
                if (extra is not null) albedo = extra.View;
                else if (!skinned && gpu.Base is not null) albedo = gpu.Base;
                // The maps of the game changed by the skin take the place of the maps of the model.
                _scene.Maps.TryGetValue(material.TextureKey, out var maps);
                var normalView = maps.Normal?.View ?? gpu.Normal;
                var metalRoughView = maps.MetalRough?.View ?? gpu.MetalRough;
                normalMap = normalView ?? _neutralSrv;
                metalRoughMap = metalRoughView ?? _neutralSrv;
                var factor = material.BaseColorFactor;
                constants = new ObjectConstants
                {
                    BaseColor = new Vector4(factor.R, factor.G, factor.B, textured ? 1 : 0),
                    // Painted steel when the model carries no metallic-roughness map. A map of the game is read as it is.
                    Finish = maps.MetalRough is not null ? new Vector4(1, 1, 0, 0)
                        : metalRoughView is null && material.Metallic >= 1 && material.Roughness >= 1
                        ? new Vector4(0.52f, 0, 0, 0)
                        : new Vector4(material.Roughness, material.Metallic, 0, 0),
                    Flags = new Vector4(normalView is null ? 0 : 1, metalRoughView is null ? 0 : 1, skinned ? 0 : material.AlphaCutoff, blended ? 1 : 0),
                };
            }
            _context.PSSetShaderResource(0, albedo);
            _context.PSSetShaderResource(4, normalMap);
            _context.PSSetShaderResource(5, metalRoughMap);
            constants.World = _world;
            if (ReferenceEquals(part.Source, Highlight)) constants.Finish.Z = 1;
            else if (Marked is { } marked && marked.Contains(part.Source)) constants.Finish.Z = 2;
            _context.UpdateSubresource(in constants, _objectBuffer);
            _context.IASetVertexBuffer(0, part.Vertices, MeshBaker.Stride * sizeof(float));
            _context.Draw(part.VertexCount, 0);
        }
    }

    /// <summary>An sRGB colour as linear values, with zero in the fourth place.</summary>
    private static Vector4 Linear(Rgb color)
    {
        static float Channel(byte c) { float v = c / 255f; return v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f); }
        return new Vector4(Channel(color.R), Channel(color.G), Channel(color.B), 0);
    }

    private ObjectConstants Material(SurfaceKind kind)
    {
        static Vector4 Color(byte r, byte g, byte b) => Linear(new Rgb(r, g, b));

        var paint = new ObjectConstants { BaseColor = new Vector4(1, 1, 1, 1), Finish = new Vector4(0.52f, 0, 0, 0) };
        return kind switch
        {
            SurfaceKind.Deck when !_paintDecks => new ObjectConstants
            {
                BaseColor = Color(DeckColor.R, DeckColor.G, DeckColor.B), Finish = new Vector4(0.82f, 0, 0, 0),
            },
            SurfaceKind.Antifoul => new ObjectConstants { BaseColor = Color(0x7C, 0x2B, 0x27), Finish = new Vector4(0.7f, 0, 0, 0) },
            SurfaceKind.Dark => new ObjectConstants { BaseColor = Color(0x33, 0x38, 0x3D), Finish = new Vector4(0.42f, 0.6f, 0, 0) },
            _ => paint,
        };
    }

    /// <summary>Disc of rings that grow geometrically, so triangles stay near square from the hull to the horizon.</summary>
    private (ID3D11Buffer, ID3D11Buffer, uint) BuildOcean()
    {
        const int rings = 384, segments = 256;
        const double inner = 4, outer = 30000;
        var vertices = new Vector3[1 + (rings + 1) * segments];
        vertices[0] = Vector3.Zero;
        for (int ring = 0; ring <= rings; ring++)
        {
            double radius = inner * Math.Pow(outer / inner, ring / (double)rings);
            for (int s = 0; s < segments; s++)
            {
                double angle = s * 2 * Math.PI / segments;
                vertices[1 + ring * segments + s] = new Vector3((float)(Math.Cos(angle) * radius), 0, (float)(Math.Sin(angle) * radius));
            }
        }

        var indices = new uint[segments * 3 + rings * segments * 6];
        int o = 0;
        for (int s = 0; s < segments; s++)
        {
            indices[o++] = 0;
            indices[o++] = (uint)(1 + s);
            indices[o++] = (uint)(1 + (s + 1) % segments);
        }
        for (int ring = 0; ring < rings; ring++)
        {
            for (int s = 0; s < segments; s++)
            {
                uint a = (uint)(1 + ring * segments + s), b = (uint)(1 + ring * segments + (s + 1) % segments);
                uint c = a + segments, d = b + segments;
                indices[o++] = a; indices[o++] = c; indices[o++] = b;
                indices[o++] = b; indices[o++] = c; indices[o++] = d;
            }
        }
        return (_device.CreateBuffer(vertices, BindFlags.VertexBuffer), _device.CreateBuffer(indices, BindFlags.IndexBuffer), (uint)indices.Length);
    }

    private void DisposeTargets()
    {
        _hdrRtv?.Dispose(); _hdrRtv = null;
        _ldrRtv?.Dispose(); _ldrRtv = null;
        _depthDsv?.Dispose(); _depthDsv = null;
        _hdrResolvedSrv?.Dispose(); _hdrResolvedSrv = null;
        _depthSrv?.Dispose(); _depthSrv = null;
        _reflectDsv?.Dispose(); _reflectDsv = null;
        _reflectDepth?.Dispose(); _reflectDepth = null;
        _reflect?.Dispose(); _reflect = null;
        _bloomA?.Dispose(); _bloomA = null;
        _bloomB?.Dispose(); _bloomB = null;
        _occlusionA?.Dispose(); _occlusionA = null;
        _occlusionB?.Dispose(); _occlusionB = null;
        _hdr?.Dispose(); _hdr = null;
        _hdrResolved?.Dispose(); _hdrResolved = null;
        _depth?.Dispose(); _depth = null;
        _ldr?.Dispose(); _ldr = null;
        _staging?.Dispose(); _staging = null;
    }

    public void Dispose()
    {
        _context.ClearState();
        DisposeTargets();
        foreach (var scene in _scenes) scene.Release();
        _scenes.Clear();
        foreach (IDisposable resource in new IDisposable[]
                 {
                     _waveSrv, _waveTexture, _neutralSrv, _neutralTexture, _shadowSrv, _shadowDsv, _shadowTexture, _depthOn, _depthOff, _depthRead, _alphaBlend, _raster, _shadowRaster, _wireRaster,
                     _wrapSampler, _shadowSampler, _clampSampler, _waterVertices, _waterIndices, _frameBuffer, _objectBuffer, _shipLayout,
                     _waterLayout, _screenVs, _shipVs, _shadowVs, _waterVs, _reflectVs, _floorVs, _skyPs, _tonePs, _shipPs, _shadowPs,
                     _waterPs, _reflectPs, _floorPs, _brightPs, _blurPs, _occlusionPs, _occlusionBlurPs,
                 })
        {
            resource.Dispose();
        }
        _context.Dispose();
        _device.Dispose();
    }
}

/// <summary>Tiling field of small wave slopes used for the fine detail of the water surface.</summary>
internal static class WaveField
{
    public const int Size = 256;

    /// <summary>Returns RGBA pixels with the slope along x in red and along z in green.</summary>
    public static byte[] Build()
    {
        const int waves = 44;
        var random = new Random(7);
        var kx = new int[waves];
        var ky = new int[waves];
        var amplitude = new double[waves];
        var phase = new double[waves];
        for (int i = 0; i < waves; i++)
        {
            // Integer wave numbers keep the field seamless when it repeats.
            do { kx[i] = random.Next(-14, 15); ky[i] = random.Next(-14, 15); } while (kx[i] * kx[i] + ky[i] * ky[i] < 4);
            double k = Math.Sqrt(kx[i] * kx[i] + ky[i] * ky[i]);
            amplitude[i] = Math.Pow(k, -1.6) * (0.6 + random.NextDouble() * 0.8);
            phase[i] = random.NextDouble() * Math.PI * 2;
        }

        var sx = new double[Size * Size];
        var sy = new double[Size * Size];
        double peak = 1e-9;
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                double dx = 0, dy = 0;
                for (int i = 0; i < waves; i++)
                {
                    double c = Math.Cos((kx[i] * x + ky[i] * y) * 2 * Math.PI / Size + phase[i]) * amplitude[i];
                    dx += c * kx[i];
                    dy += c * ky[i];
                }
                sx[y * Size + x] = dx;
                sy[y * Size + x] = dy;
                peak = Math.Max(peak, Math.Max(Math.Abs(dx), Math.Abs(dy)));
            }
        }

        var pixels = new byte[Size * Size * 4];
        for (int i = 0; i < Size * Size; i++)
        {
            pixels[i * 4] = (byte)Math.Clamp(Math.Round((sx[i] / peak * 0.5 + 0.5) * 255), 0, 255);
            pixels[i * 4 + 1] = (byte)Math.Clamp(Math.Round((sy[i] / peak * 0.5 + 0.5) * 255), 0, 255);
            pixels[i * 4 + 2] = 128;
            pixels[i * 4 + 3] = 255;
        }
        return pixels;
    }
}

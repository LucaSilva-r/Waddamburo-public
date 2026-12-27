using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using Bgfx;
using Waddamburo.Formats.Don;
using Waddamburo.Formats.Nud;
using Waddamburo.Formats.Nut;

namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>Frame: Nijiiro's, a whole 16:9 stage of Don that its movies scale into their don1p clips (every scene).
/// Room: the menu view zoomed in on Don-chan, turned by <see cref="SdlDonRenderer.SetModelRotation"/> (Green's
/// Don-chan room).</summary>
public enum DonCameraLayout { Standard, Gameplay, Retry, RetrySuccess, Balloon, Frame, Room }

/// <summary>Shared-device Don renderer. All methods must run on the owning SDL thread.</summary>
public sealed unsafe partial class SdlDonRenderer : IDisposable, IGpuRenderPrepass
{
    // Stage units covered by each player's target: menus use 600x600, gameplay the game's 448x256 slot.
    private readonly (float Width, float Height)[] _targetSizes = [(600, 600), (600, 600), (600, 600), (600, 600), (PortraitUnits * 2, PortraitUnits * 2)]; // (a costume picture's outlines twice as thick: small)
    private const int PaletteSize = 40;
    private const string ShaderPrefix = "Waddamburo.Shaders.";
    private const float DonNear = 256;
    private const float DonFar = 4096;
    // Independently reconstructed camera from observed gameplay projection geometry.
    private static readonly Matrix4x4 GameplayCamera =
        Matrix4x4.CreateLookAt(new(-430, 22, 1045), new(6.6f, 15.6f, 0), Vector3.UnitY)
        * Matrix4x4.CreatePerspectiveFieldOfView(2 * MathF.PI / 180, 448f / 256, DonNear, DonFar);
    // The revival drum is viewed from below and nearly head-on in its square surface.
    private static readonly Matrix4x4 RetryCamera =
        Matrix4x4.CreateLookAt(new(178, -643, 2634), new(0, 12, 0), Vector3.UnitY)
        * Matrix4x4.CreatePerspectiveFieldOfView(2 * MathF.PI / 180, 1, DonNear, DonFar);
    private static readonly Matrix4x4 RetrySuccessCamera =
        Matrix4x4.CreateLookAt(new(-839, 43, 1568), new(0, 19, 0), Vector3.UnitY)
        * Matrix4x4.CreatePerspectiveFieldOfView(2 * MathF.PI / 180, 1, DonNear, DonFar);
    private static readonly Matrix4x4 PlayerOneCamera = withDonDepth(new Matrix4x4(
        50.5310f, 0.4728f, 0.5763f, 0.4715f,
        0f, 57.2952f, -0.0214f, -0.0175f,
        27.0253f, -0.8839f, -1.0776f, -0.8817f,
        0.0008f, -866.3033f, 1675.5881f, 2280.0266f));
    // Balloon view (traced, mode 3): the menu camera moved closer and lower, Don ~9% larger.
    private static readonly Matrix4x4 BalloonCamera = withDonDepth(new Matrix4x4(
        50.5310f, 0.4896f, 0.5763f, 0.4715f,
        0f, 57.2945f, -0.0221f, -0.0181f,
        27.0253f, -0.9155f, -1.0776f, -0.8817f,
        0.0010f, -721.9110f, 1452.6600f, 2097.6300f));

    // Nijiiro's Don camera (one for every scene; read from RenderDoc captures of the running game): an orthographic
    // 1280x720 view of the model in its own units (ours are 100x them, see NijiiroScale). Row-vector, as System.Numerics.
    private static readonly Matrix4x4 FrameCamera = Matrix4x4.CreateScale(0.01f)
        * new Matrix4x4(
            0.882402f, 0.010377f, -0.470382f, 0,
            0, 0.999757f, 0.022055f, 0,
            0.470497f, -0.019461f, 0.882187f, 0,
            0, -0.174957f, -1.137406f, 1)
        * new Matrix4x4(
            1.534239f, 0, 0, 0,
            0, 2.727535f, 0, 0,
            0, 0, -0.05f, 0,
            0, 0, 0.5f, 1);

    /// <summary>The same camera standing as far to the model's other side (x negated).</summary>
    public static Matrix4x4 FromOtherSide(Matrix4x4 camera) =>
        Matrix4x4.CreateScale(-1, 1, 1) * camera * Matrix4x4.CreateScale(-1, 1, 1);

    private static Matrix4x4 withDonDepth(Matrix4x4 camera)
    {
        // The menu camera is stored as a combined matrix. Replace only its depth
        // column; keep its horizontal/vertical projection and clip W unchanged.
        var scale = DonFar / (DonFar - DonNear);
        camera.M13 = scale * camera.M14;
        camera.M23 = scale * camera.M24;
        camera.M33 = scale * camera.M34;
        camera.M43 = scale * camera.M44 - DonNear * scale;
        return camera;
    }

    private readonly RenderDevice _compositor;
    private readonly string _assetRoot;
    // Green's rig (data/don3d); null when the root is Nijiiro's Data/x64 (SdlDonRenderer.Nijiiro.cs).
    private readonly DonSkeleton? _skeleton;
    private readonly ImmutableArray<Matrix4x4> _bindWorld;
    private readonly Dictionary<string, Motion> _animations = new(StringComparer.Ordinal);
    // Per player: the costume's meshes and face atlas, shared through the caches below.
    private readonly List<GpuMesh>[] _meshes = [[], [], [], [], []];
    private readonly Dictionary<uint, bgfx.TextureHandle>[] _faceTextures = [[], [], [], [], []];
    private readonly Dictionary<string, List<GpuMesh>> _modelCache = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Path, bool Recolor), Dictionary<uint, bgfx.TextureHandle>> _faceCache = [];
    private readonly List<bgfx.TextureHandle> _ownedTextures = [];
    private readonly List<GpuMesh> _ownedMeshes = [];
    // Slots 0 and 1: the players; 2: the entry's card dialog Don (donExM), drawn only while shown; 3: the
    // preview a TaikOnline page watches (PreviewActive), read back to the CPU, never on screen; 4: the costume pictures' (Portrait).
    private readonly Player[] _players = [new(), new(), new(), new(), new()];
    private readonly float[] _pose = new float[DonSkeleton.CharacterValuesPerFrame];
    // Per player: the puchi chara (parts/acc) and its own loop position in ticks.
    private readonly Accessory?[] _accessories = new Accessory?[5];
    private readonly double[] _accessoryTicks = new double[5];
    private readonly Dictionary<int, Accessory> _accessoryCache = [];
    private readonly float[] _accessoryUniforms = new float[16 * (PaletteSize + 1)];

    /// <summary>Display-rate position between the last two ticks (0 = previous, 1 = latest).</summary>
    public float Interpolation { get; set; } = 1;
    private readonly Target[] _targets = new Target[5];
    private readonly float[] _poseUniforms = new float[16 * (PaletteSize + 1)];
    private Matrix4x4[]? _animatedWorld; // reused each frame (EvaluateWorld into it)
    private readonly bgfx.ProgramHandle _modelProgram;
    private readonly bgfx.ProgramHandle _postProgram;
    private readonly bgfx.VertexBufferHandle _postTriangle;
    private readonly bgfx.UniformHandle _materialSampler;
    private readonly bgfx.UniformHandle _characterSampler;
    private readonly bgfx.UniformHandle _cameraUniform;
    private readonly bgfx.UniformHandle _bonesUniform;
    private readonly bgfx.UniformHandle _outlineUniform;
    private readonly bgfx.UniformHandle _materialUniform;
    private readonly bgfx.UniformHandle _replaceRedUniform;
    private readonly bgfx.UniformHandle _replaceGreenUniform;
    private readonly bgfx.UniformHandle _replaceBlueUniform;
    private readonly bgfx.UniformHandle _postUniform;
    private bgfx.VertexLayout _meshLayout;
    private readonly bgfx.TextureHandle _whiteTexture;
    private bool _mirrorPlayerTwoCamera = true;
    // Nijiiro: each player faces either way (its scripts' CameraReverse) and may be frozen (PauseAnimation).
    private readonly bool[] _reversed = [false, true, false, false, false];
    private readonly bool[] _paused = new bool[5];

    /// <summary>Nijiiro: a player seen from the other side (facing left).</summary>
    public void SetReversed(int playerIndex, bool reversed) => _reversed[playerIndex] = reversed;

    /// <summary>Nijiiro: a player's motion held where it is.</summary>
    public void SetPaused(int playerIndex, bool paused) => _paused[playerIndex] = paused;
    // Per player: in two-player gameplay one Don can be in a balloon while the other plays on.
    private readonly DonCameraLayout[] _layouts = new DonCameraLayout[5];
    // A modchart's turn of each player's model (yaw, pitch, roll in degrees), in the gameplay view only.
    private readonly Vector3[] _modelTurns = new Vector3[5];
    // What the model turns about: the gameplay camera's look-at point, roughly Don-chan's middle.
    private static readonly Vector3 TurnCentre = new(6.6f, 15.6f, 0);
    // The preview turns about the menu Don's own centre (measured: about it his outline stays put at every angle).
    private static readonly Vector3 PreviewPivot = new(0, 15.6f, 0);
    private const int BodyBone = 1; // the barrel: child of the root, parent of the head (bind (0, 15, 0))

    /// <summary>Turns a player's model in the gameplay view (degrees); the other views ignore it.</summary>
    public void SetModelRotation(int playerIndex, float yaw, float pitch, float roll)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(playerIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(playerIndex, _modelTurns.Length);
        _modelTurns[playerIndex] = new(yaw, pitch, roll);
    }

    // A player's own colours (face, body, limb as 0xRRGGBB); null: Don-chan's, or Katsu-chan's in slot 1.
    private readonly (uint Face, uint Body, uint Limb)?[] _colors = new (uint, uint, uint)?[5];

    /// <summary>Colours a Don: the texture's green channel is the face, red the body, blue the limbs.</summary>
    public void SetColors(int playerIndex, (uint Face, uint Body, uint Limb)? colors)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(playerIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(playerIndex, _colors.Length);
        _colors[playerIndex] = colors;
    }

    /// <summary>Draw slot 2 (the entry's card dialog Don).</summary>
    public bool DialogVisible { get; set; }

    /// <summary>The slot drawn for <see cref="PreviewCaptured"/>: a Don nobody sees on screen.</summary>
    public const int PreviewSlot = 3;
    private const uint PreviewPixels = 512; // read back; on screen alone it is drawn for the screen (_previewPixels)
    private const float PreviewUnits = 364;
    private uint _previewPixels = PreviewPixels;
    // After everything on screen (ImGui is 19): the preview's model and post passes, then its copy for the CPU.
    private const ushort PreviewModelView = 20, PreviewBlitView = 22, PortraitModelView = 23;

    /// <summary>Draw <see cref="PreviewSlot"/> and read it back: frames arrive in <see cref="PreviewCaptured"/>.</summary>
    public bool PreviewActive { get; set; }

    /// <summary>Draw <see cref="PreviewSlot"/> every frame for the screen (its texture: <see cref="GetTexture"/>), no read back.</summary>
    public bool PreviewShown { get; set; }

    private Action<byte[], int, int>? _captureOnce;

    /// <summary>Reads the next preview frame back once (RGBA, premultiplied, 512x512, top row first), on the SDL thread.</summary>
    public void CapturePreview(Action<byte[], int, int> captured) => _captureOnce = captured;

    /// <summary>
    /// The preview's puchi: moved by (X, Y) in the model's units (Don-chan is about 30 tall) and scaled, not turned
    /// with Don-chan.
    /// </summary>
    public (float X, float Y, float Scale) PreviewPuchi { get; set; } = (0, 0, 1);

    /// <summary>The preview's puchi picture (of its two, or more); it stays still there, neither floating nor flipping.</summary>
    public int PreviewPuchiFrame { get; set; }

    /// <summary>
    /// Where the preview's puchi shows, as shares of the picture (left, top, width, height; its bones' span, padded), and
    /// how far a share of the picture's width moves it in model units: for a drag. Empty before it was drawn.
    /// </summary>
    public (float X, float Y, float Width, float Height, float UnitsPerShare) PreviewPuchiArea { get; private set; }

    /// <summary>Where the preview's motion is now (0-1 of it): <see cref="HoldPreview"/> it there to freeze it.</summary>
    public double PreviewPosition => _players[PreviewSlot].Position;

    /// <summary>The folder the Don's data comes from (don3d).</summary>
    public string AssetRoot => _assetRoot;

    /// <summary>Holds the preview's motion at a point (0-1 of it), or plays it (null).</summary>
    public void HoldPreview(double? position) => _players[PreviewSlot].Hold = position;

    /// <summary>The preview's face frame (0-11 of the face atlas) instead of the motion's; null: the motion's.</summary>
    public int? PreviewExpression { get; set; }

    /// <summary>A preview frame: RGBA, premultiplied, 512x512, top row first (owning SDL thread).</summary>
    public Action<byte[], int, int>? PreviewCaptured { get; set; }

    private bgfx.TextureHandle _readback = new() { idx = ushort.MaxValue };
    private byte* _readbackPixels;
    private uint? _readbackFrame; // the frame the read in flight lands in
    private long _previewDrawn; // Stopwatch timestamp of the last preview drawn: at most 30 a second
    private bool _disposed;

    internal SdlDonRenderer(RenderDevice compositor, string assetRoot)
    {
        _compositor = compositor;
        _assetRoot = Path.GetFullPath(assetRoot ?? throw new ArgumentNullException(nameof(assetRoot)));
        if (!Directory.Exists(_assetRoot))
            throw new DirectoryNotFoundException($"Don asset root does not exist: {_assetRoot}");

        _nijiiro = File.Exists(Path.Combine(_assetRoot, NijiiroMotions, "don_norm_loop.nuanmb"));
        // Every motion up front (~80 files, ~4 MB): reading one as it first played stalled that frame
        // (Go-Go, fever and combo motions mid-song). Files of another shape are not motions.
        foreach (var file in _nijiiro ? Directory.EnumerateFiles(Path.Combine(_assetRoot, NijiiroMotions), "*.nuanmb")
            : Directory.EnumerateFiles(Path.Combine(_assetRoot, "ani"), "*.bin"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (name == "don_bind")
                continue;
            try
            {
                loadMotion(name);
            }
            catch (InvalidDataException)
            {
            }
        }
        if (_nijiiro)
            loadNijiiroRig();
        else
        {
            var bind = readAnimation("ani/don_bind.bin");
            _skeleton = DonSkeleton.ForAnimation(bind);
            _bindWorld = _skeleton.EvaluateWorld(bind.GetFrame(0));
        }
        _modelProgram = BgfxSupport.LoadProgram("vs_don", "fs_don");
        _postProgram = BgfxSupport.LoadProgram("vs_don_post", "fs_don_post");
        _materialSampler = bgfx.create_uniform("s_material", bgfx.UniformType.Sampler, 1);
        _characterSampler = bgfx.create_uniform("s_character", bgfx.UniformType.Sampler, 1);
        _cameraUniform = bgfx.create_uniform("u_camera", bgfx.UniformType.Mat4, 1);
        _bonesUniform = bgfx.create_uniform("u_bones", bgfx.UniformType.Mat4, PaletteSize);
        _outlineUniform = bgfx.create_uniform("u_outline", bgfx.UniformType.Vec4, 1);
        _materialUniform = bgfx.create_uniform("u_material", bgfx.UniformType.Vec4, 1);
        _replaceRedUniform = bgfx.create_uniform("u_replaceRed", bgfx.UniformType.Vec4, 1);
        _replaceGreenUniform = bgfx.create_uniform("u_replaceGreen", bgfx.UniformType.Vec4, 1);
        _replaceBlueUniform = bgfx.create_uniform("u_replaceBlue", bgfx.UniformType.Vec4, 1);
        _postUniform = bgfx.create_uniform("u_post", bgfx.UniformType.Vec4, 1);
        fixed (bgfx.VertexLayout* layout = &_meshLayout)
        {
            bgfx.vertex_layout_begin(layout, bgfx.RendererType.Noop);
            bgfx.vertex_layout_add(layout, bgfx.Attrib.Position, 3, bgfx.AttribType.Float, false, false);
            bgfx.vertex_layout_add(layout, bgfx.Attrib.Normal, 3, bgfx.AttribType.Float, false, false);
            bgfx.vertex_layout_add(layout, bgfx.Attrib.TexCoord0, 2, bgfx.AttribType.Float, false, false);
            bgfx.vertex_layout_add(layout, bgfx.Attrib.Color0, 4, bgfx.AttribType.Float, false, false);
            bgfx.vertex_layout_add(layout, bgfx.Attrib.Weight, 4, bgfx.AttribType.Float, false, false);
            bgfx.vertex_layout_add(layout, bgfx.Attrib.Indices, 4, bgfx.AttribType.Float, false, false);
            bgfx.vertex_layout_end(layout);
        }
        var postLayout = new bgfx.VertexLayout();
        bgfx.vertex_layout_begin(&postLayout, bgfx.RendererType.Noop);
        bgfx.vertex_layout_add(&postLayout, bgfx.Attrib.Position, 2, bgfx.AttribType.Float, false, false);
        bgfx.vertex_layout_end(&postLayout);
        ReadOnlySpan<float> triangle = [-1, -1, 3, -1, -1, 3];
        _postTriangle = bgfx.create_vertex_buffer(BgfxSupport.Copy(MemoryMarshal.AsBytes(triangle)), &postLayout, 0);
        _whiteTexture = BgfxSupport.CreateRgba8(1, 1, [255, 255, 255, 255]);
        _ownedTextures.Add(_whiteTexture);
        SetCostume(0, null, 0, 0, 0);
        SetCostume(1, null, 0, 0, 0);
        SetCostume(2, null, 0, 0, 0);
        SetCostume(PreviewSlot, null, 0, 0, 0);
        SetCostume(PortraitSlot, null, 0, 0, 0);
        for (var index = 0; index < PortraitSlot; index++) // (a costume picture is a target of its own)
            _targets[index] = createTarget((600, 600));
        var idle = loadMotion("don_select_loop");
        foreach (var player in _players)
            player.Set(idle, idle);
        _compositor.AddPrepass(this);
    }

    public RenderTextureId GetTexture(int playerIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(playerIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(playerIndex, _targets.Length);
        return _targets[playerIndex].TextureId;
    }

    public void Reset(bool mirrorPlayerTwoCamera, DonCameraLayout layout = DonCameraLayout.Standard)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _mirrorPlayerTwoCamera = mirrorPlayerTwoCamera;
        SetCameraLayout(layout);
        var idle = loadMotion("don_select_loop");
        foreach (var player in _players)
            player.Set(idle, idle);
    }

    public void SetCameraLayout(DonCameraLayout layout)
    {
        for (var index = 0; index < _players.Length; index++)
            SetCameraLayout(index, layout);
    }

    /// <summary>Whether the second player's menu-style views use the reflected camera.</summary>
    public bool MirrorPlayerTwoCamera
    {
        get => _mirrorPlayerTwoCamera;
        set => _mirrorPlayerTwoCamera = value;
    }

    public void SetCameraLayout(int playerIndex, DonCameraLayout layout)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(playerIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(playerIndex, _players.Length);
        if (_nijiiro && layout != DonCameraLayout.Room)
            layout = DonCameraLayout.Frame; // Nijiiro has the one camera; the TaikOnline room is ours
        _layouts[playerIndex] = layout;
        _targetSizes[playerIndex] = layout switch
        {
            DonCameraLayout.Gameplay => (448, 256),
            DonCameraLayout.Frame => (1280, 720),
            _ => (600, 600),
        };
    }

    public void SetMotion(int playerIndex, string? oneShot, string? loop)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(playerIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(playerIndex, _players.Length);
        var player = _players[playerIndex];
        var nextLoop = loop is null ? null : loadMotion(normalizeMotion(loop));
        if (oneShot is not null)
        {
            player.Set(loadMotion(normalizeMotion(oneShot)), nextLoop);
            return;
        }
        if (nextLoop is not null)
            player.Set(nextLoop, nextLoop);
    }

    public void SetIdle(int playerIndex, string loop)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(playerIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(playerIndex, _players.Length);
        _players[playerIndex].SetIdle(loadMotion(normalizeMotion(loop)));
    }

    public void Advance(double frames = 1)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!double.IsFinite(frames) || frames < 0)
            throw new ArgumentOutOfRangeException(nameof(frames));
        for (var index = 0; index < _players.Length; index++)
            if (!_paused[index])
                _players[index].Advance(frames);
        for (var index = 0; index < _accessoryTicks.Length; index++)
            _accessoryTicks[index] += frames;
    }

    /// <summary>
    /// Don-chan's render targets as a share of the window's scale (config.cfg don_resolution): his two passes fill a
    /// full target each per player, a weak phone GPU's largest cost in menus; he is small on screen.
    /// </summary>
    public static float ResolutionScale { get; set; } = 1;

    void IGpuRenderPrepass.Record(uint width, uint height)
    {
        // At the window's own scale. Drawing at twice it (anti-aliased by the downscale) looked the same to the
        // user, and the kusudama and balloon camera's big target then took a Celeron's GPU from 16 to 25 ms a frame.
        var scale = Math.Min(width / 1280f, height / 720f) * ResolutionScale;
        uint pixels(float units) => (uint)Math.Clamp(MathF.Round(units * scale / 8) * 8, 64, 4096);
        if (_portraitsWanted.TryDequeue(out var wanted))
            recordPortrait(wanted, (uint)Math.Clamp(MathF.Round(PortraitUnits * 2 * scale / 8) * 8, 128, 768));
        _previewPixels = Math.Max(PreviewPixels, pixels(PreviewUnits * 1.5f));
        for (var index = 0; index < PortraitSlot; index++)
        {
            if (index == 2 && !DialogVisible)
                continue;
            if (index == PreviewSlot)
            {
                if (PreviewActive || PreviewShown || _captureOnce is not null)
                    recordPreview();
                continue;
            }
            // Not on screen this frame (attract, an absent second player): skip its two passes. The
            // first record creates the texture the scene's surface resolves to, so it always runs.
            if (_targets[index].TextureId.Value != 0 && !_compositor.Draws(_targets[index].TextureId))
                continue;
            resizeTarget(index, (pixels(_targetSizes[index].Width), pixels(_targetSizes[index].Height)));
            recordPlayer(index);
        }
    }

    private const int PortraitSlot = PreviewSlot + 1;
    private const float PortraitUnits = 128; // about a card's picture; drawn at twice its pixels, the shrinking smooths it
    private const int PortraitsKept = 48; // three pages of cards (100 MB at 4K): the longest unseen goes first
    private readonly Dictionary<(int Type, int Id), Target> _portraits = [];
    private readonly LinkedList<(int Type, int Id)> _portraitsSeen = [];
    private readonly Queue<(int Type, int Id)> _portraitsWanted = [];
    private readonly HashSet<(int Type, int Id)> _portraitsAsked = [];
    private RenderTextureId? _clear;
    private Vector3 _portraitView;

    /// <summary>
    /// A costume's picture, Don-chan in it standing still: for an installation without pictures of its own (Nijiiro's).
    /// Types as <see cref="HasCostume"/>'s, and 6 a make. Drawn once, a picture a frame; clear until then.
    /// </summary>
    public RenderTextureId Portrait(int type, int id)
    {
        if (_portraits.TryGetValue((type, id), out var drawn))
        {
            if (_portraitsSeen.Last?.Value != (type, id))
            {
                _portraitsSeen.Remove((type, id));
                _portraitsSeen.AddLast((type, id));
            }
            return drawn.TextureId;
        }
        if (_portraitsAsked.Add((type, id)))
            _portraitsWanted.Enqueue((type, id));
        return _clear ??= _compositor.RegisterBorrowedTexture(clearTexture());

        bgfx.TextureHandle clearTexture()
        {
            var texture = BgfxSupport.CreateRgba8(1, 1, [0, 0, 0, 0]);
            _ownedTextures.Add(texture);
            return texture;
        }
    }

    private void recordPortrait((int Type, int Id) costume, uint pixels)
    {
        var (type, id) = costume;
        _portraitView = type switch // (moved by, closer by)
        {
            5 => new(0, -0.15f, 1.35f), // the head, room for hats
            6 => new(0, 0, 1.7f), // the face: plain Don-chan fills it
            _ => new(0.05f, -0.08f, 1.15f), // the widest costumes just fit: what they carry stands behind and over him
        };
        SetCostume(PortraitSlot, type == 3 && id > 0 ? id : null, type == 5 ? id : 0, type == 4 ? id : 0, type == 6 ? id : 0);
        var target = _targets[PortraitSlot] = createTarget((pixels, pixels));
        recordPlayer(PortraitSlot);
        // Drawn this frame and never again: its first pass goes (bgfx keeps it until the frame is out).
        bgfx.destroy_frame_buffer(target.Model);
        _portraits[costume] = target;
        _portraitsSeen.AddLast(costume);
        if (_portraitsSeen.Count <= PortraitsKept || _portraitsSeen.First is not { Value: var oldest })
            return;
        _portraitsSeen.RemoveFirst();
        _portraitsAsked.Remove(oldest);
        _portraits.Remove(oldest, out var gone);
        _compositor.UnregisterBorrowedTexture(gone.TextureId);
        bgfx.destroy_frame_buffer(gone.Post);
    }

    private void recordPreview()
    {
        // A read lands a frame or two after it is asked for; one at a time, so frames come as fast as it allows.
        if (_readbackFrame is { } ready)
        {
            if (BgfxSupport.CurrentFrame < ready)
                return;
            _readbackFrame = null;
            var pixels = new byte[PreviewPixels * PreviewPixels * 4];
            new ReadOnlySpan<byte>(_readbackPixels, pixels.Length).CopyTo(pixels);
            if (bgfx.get_caps()->originBottomLeft != 0) // GL targets start at the bottom
            {
                var row = (int)PreviewPixels * 4;
                var swap = new byte[row];
                for (var top = 0; top < PreviewPixels / 2; top++)
                {
                    var a = pixels.AsSpan(top * row, row);
                    var b = pixels.AsSpan(((int)PreviewPixels - 1 - top) * row, row);
                    a.CopyTo(swap);
                    b.CopyTo(a);
                    swap.CopyTo(b);
                }
            }
            PreviewCaptured?.Invoke(pixels, (int)PreviewPixels, (int)PreviewPixels);
            var once = _captureOnce;
            _captureOnce = null;
            once?.Invoke(pixels, (int)PreviewPixels, (int)PreviewPixels);
        }
        if (!PreviewShown && System.Diagnostics.Stopwatch.GetElapsedTime(_previewDrawn) < TimeSpan.FromSeconds(1 / 30.0))
            return;
        _previewDrawn = System.Diagnostics.Stopwatch.GetTimestamp();
        var side = !PreviewActive && _captureOnce is null ? _previewPixels : PreviewPixels;
        resizeTarget(PreviewSlot, (side, side));
        recordPlayer(PreviewSlot);
        // On screen only: no read back (a read is in flight while one is wanted).
        if (!PreviewActive && _captureOnce is null || _readbackFrame is not null)
            return;
        if (!_readback.Valid)
        {
            _readback = bgfx.create_texture_2d((ushort)PreviewPixels, (ushort)PreviewPixels, false, 1, bgfx.TextureFormat.RGBA8,
                (ulong)(bgfx.TextureFlags.BlitDst | bgfx.TextureFlags.ReadBack), null, 0);
            _readbackPixels = (byte*)NativeMemory.Alloc(PreviewPixels * PreviewPixels * 4);
        }
        var destination = new bgfx.TextureRegion { handle = _readback };
        var source = new bgfx.TextureRegion { handle = bgfx.get_texture(_targets[PreviewSlot].Post, 0) };
        bgfx.blit(PreviewBlitView, &destination, &source);
        _readbackFrame = bgfx.read_texture(&destination, _readbackPixels);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        if (_readback.Valid)
            bgfx.destroy_texture(_readback);
        if (_readbackPixels != null)
            NativeMemory.Free(_readbackPixels); // ponytail: a read still in flight at exit writes freed memory
        _compositor.RemovePrepass(this);
        foreach (var target in _targets[..PortraitSlot].Concat(_portraits.Values))
            if (target.TextureId.Value != 0)
                _compositor.UnregisterBorrowedTexture(target.TextureId);
        if (_clear is { } clear)
            _compositor.UnregisterBorrowedTexture(clear);
        releaseResources();
        _disposed = true;
    }

    private void recordPlayer(int playerIndex)
    {
        var player = _players[playerIndex];
        var target = _targets[playerIndex];
        var matrices = MemoryMarshal.Cast<float, Matrix4x4>(_poseUniforms.AsSpan());
        var targetSize = _targetSizes[playerIndex];
        var camera = playerIndex >= PreviewSlot ? PlayerOneCamera : _layouts[playerIndex] switch
        {
            DonCameraLayout.Gameplay => GameplayCamera,
            DonCameraLayout.Retry => RetryCamera,
            DonCameraLayout.RetrySuccess => RetrySuccessCamera,
            DonCameraLayout.Balloon => BalloonCamera,
            DonCameraLayout.Frame => FrameCamera,
            _ => PlayerOneCamera,
        };
        // Both gameplay lanes face the same way; only menu scenes stand the second player opposite.
        // Nijiiro looks at a reversed Don-chan from the other side, unmirrored (its AI-Don: on the battle's panel but not
        // in its balloon); Green mirrors the picture.
        var otherSide = _nijiiro && _reversed[playerIndex] && _layouts[playerIndex] != DonCameraLayout.Balloon;
        if (otherSide)
            camera = FromOtherSide(camera);
        var reflectedCamera = !_nijiiro && playerIndex == 1 && _mirrorPlayerTwoCamera && _layouts[playerIndex] != DonCameraLayout.Gameplay;
        if (reflectedCamera)
        {
            camera.M11 = -camera.M11;
            camera.M21 = -camera.M21;
            camera.M31 = -camera.M31;
            camera.M41 = -camera.M41;
        }
        // The preview is the menu view filled by the Don: zoomed about the image's centre (its puchi zooms with it).
        if (playerIndex >= PreviewSlot)
            camera *= Matrix4x4.CreateScale(1.6f, 1.6f, 1);
        // A costume picture is small: closer still, on what it is of.
        if (playerIndex == PortraitSlot)
            camera *= Matrix4x4.CreateScale(_portraitView.Z, _portraitView.Z, 1) * Matrix4x4.CreateTranslation(_portraitView.X, _portraitView.Y, 0);
        // The room's: zoomed a little less, room for his jumps (his body is not held still there).
        else if (playerIndex < PreviewSlot && _layouts[playerIndex] == DonCameraLayout.Room)
            camera *= Matrix4x4.CreateScale(1.45f, 1.45f, 1);
        var aboutCentre = playerIndex >= PreviewSlot || _layouts[playerIndex] == DonCameraLayout.Room;
        matrices[0] = camera;
        var turn = _modelTurns[playerIndex];
        var turned = (_layouts[playerIndex] == DonCameraLayout.Gameplay || aboutCentre) && turn != Vector3.Zero
            ? Matrix4x4.CreateTranslation(-(aboutCentre ? PreviewPivot : TurnCentre))
                * Matrix4x4.CreateFromYawPitchRoll(turn.X * MathF.PI / 180, turn.Y * MathF.PI / 180, turn.Z * MathF.PI / 180)
                * Matrix4x4.CreateTranslation(aboutCentre ? PreviewPivot : TurnCentre)
            : Matrix4x4.Identity;
        int expression;
        if (_skeleton is null)
            expression = poseNijiiro(player, matrices[1..], turned, centred: playerIndex >= PreviewSlot);
        else
        {
            player.Sample(Interpolation, _pose, _skeleton.ExpressionOffset);
            ReadOnlySpan<float> frame = _pose;
            var animatedWorld = _animatedWorld ??= new Matrix4x4[_skeleton.Channels.Length];
            _skeleton.EvaluateWorld(frame, animatedWorld);
            // The preview follows the body bone (1): a jump or bop moves the limbs and face but keeps the body
            // centred, so a frozen pose saves as a centred picture.
            if (playerIndex == PreviewSlot && animatedWorld.Length > BodyBone)
                turned = Matrix4x4.CreateTranslation(_bindWorld[BodyBone].Translation - animatedWorld[BodyBone].Translation) * turned;
            for (var index = 0; index < PaletteSize; index++)
            {
                if (index < animatedWorld.Length && Matrix4x4.Invert(_bindWorld[index], out var inverseBind))
                    matrices[index + 1] = inverseBind * animatedWorld[index] * turned;
                else
                    matrices[index + 1] = Matrix4x4.Identity;
            }
            expression = _skeleton.GetExpression(frame);
        }
        if (playerIndex == PreviewSlot && PreviewExpression is { } held)
            expression = held;

        var accessory = _accessories[playerIndex];
        // The puchi is drawn straight into the post target, one render-target pass fewer than Don: where
        // targets start at the bottom left (GL: Android, Switch) that pass's flip does not cancel, so flip it here.
        var flipAccessory = bgfx.get_caps()->originBottomLeft != 0;
        var accessoryCamera = camera;
        if (flipAccessory)
        {
            accessoryCamera.M12 = -accessoryCamera.M12;
            accessoryCamera.M22 = -accessoryCamera.M22;
            accessoryCamera.M32 = -accessoryCamera.M32;
            accessoryCamera.M42 = -accessoryCamera.M42;
        }
        // The preview's puchi stands where the picture puts it, still as Don turns or bops (PreviewPuchi).
        var placement = playerIndex == PreviewSlot
            ? Matrix4x4.CreateScale(_nijiiro ? PreviewPuchi.Scale * NijiiroScale : PreviewPuchi.Scale) * Matrix4x4.CreateTranslation(PreviewPuchi.X, PreviewPuchi.Y, 0)
            : matrices[1];
        // Still in the preview: its motion's first frame, the sprite the picture picked.
        var accessoryMeshes = accessory?.Pose(playerIndex == PreviewSlot ? 0 : _accessoryTicks[playerIndex], placement, accessoryCamera,
            MemoryMarshal.Cast<float, Matrix4x4>(_accessoryUniforms.AsSpan()), playerIndex == PreviewSlot ? PreviewPuchiFrame : null, otherSide);
        if (playerIndex == PreviewSlot)
            PreviewPuchiArea = accessory is null ? default : puchiArea(accessory.Bounds, camera);

        var modelView = playerIndex == PreviewSlot ? PreviewModelView : playerIndex == PortraitSlot ? PortraitModelView : (ushort)(playerIndex * 2);
        var postView = (ushort)(modelView + 1);
        var (pixelWidth, pixelHeight) = ((ushort)target.Pixels.Width, (ushort)target.Pixels.Height);
        bgfx.set_view_frame_buffer(modelView, target.Model);
        bgfx.set_view_rect(modelView, 0, 0, pixelWidth, pixelHeight, 0, 1);
        bgfx.set_view_clear(modelView, (ushort)(bgfx.ClearFlags.Color | bgfx.ClearFlags.Depth), 0, 1, 0);
        // Submission order is draw order: opaque first, then the blended decals.
        bgfx.set_view_mode(modelView, bgfx.ViewMode.Sequential);
        bgfx.touch(modelView);

        var face = _faceTextures[playerIndex].TryGetValue((uint)expression, out var faceTexture) ? faceTexture : _whiteTexture;
        var replaceRed = _colors[playerIndex] is { } own ? rgb(own.Body)
            : playerIndex != 1 ? color(0x6C, 0xC3, 0xC6) : color(0xF9, 0x4C, 0x2C);
        var replaceGreen = _colors[playerIndex] is { } ownFace ? rgb(ownFace.Face)
            : playerIndex != 1 ? color(0xF9, 0x4C, 0x2C) : color(0x6C, 0xC3, 0xC6);
        var replaceBlue = _colors[playerIndex] is { } ownLimb ? rgb(ownLimb.Limb) : color(0xF8, 0xF0, 0xDC);
        submitMeshes(modelView, _meshes[playerIndex], _poseUniforms, overlay: false);

        bgfx.set_view_frame_buffer(postView, target.Post);
        bgfx.set_view_rect(postView, 0, 0, pixelWidth, pixelHeight, 0, 1);
        bgfx.set_view_mode(postView, bgfx.ViewMode.Sequential);
        // Only where he is; cleared around it (an earlier frame's pose may be there).
        var drawn = playerIndex < PreviewSlot && RenderDevice.Trims
            ? drawnRegion(_meshes[playerIndex], accessoryMeshes, targetSize, target) : RenderRectangle.Full;
        bgfx.set_view_clear(postView, (ushort)bgfx.ClearFlags.Color, 0, 1, 0);
        bgfx.set_view_scissor(postView, (ushort)(drawn.X * pixelWidth), (ushort)(drawn.Y * pixelHeight),
            (ushort)MathF.Round(drawn.Width * pixelWidth), (ushort)MathF.Round(drawn.Height * pixelHeight));
        _compositor.SetBorrowedRegion(target.TextureId, drawn);
        bgfx.set_state((ulong)(bgfx.StateFlags.WriteRgb | bgfx.StateFlags.WriteA), 0);
        bgfx.set_texture(0, _characterSampler, bgfx.get_texture(target.Model, 0), uint.MaxValue);
        // Silhouette: 3 stage pixels (Green); Nijiiro's ring is 4 of its 1280x720 target's (outlineParam 1/320, 1/180).
        var postParameters = new Float4((_nijiiro ? 4f : 3f) * target.Pixels.Width / targetSize.Width,
            1f / target.Pixels.Width, 1f / target.Pixels.Height, 0);
        bgfx.set_uniform(_postUniform, &postParameters, 1);
        bgfx.set_vertex_buffer(0, _postTriangle, 0, 3);
        bgfx.submit(postView, _postProgram, 0, (byte)bgfx.DiscardFlags.All);
        // The puchi goes on top after the silhouette pass: no thick outline (its sprite has its own),
        // and no depth, so its flat quad never cuts into Don where they overlap.
        if (accessoryMeshes is not null)
            submitMeshes(postView, accessoryMeshes, _accessoryUniforms, overlay: true);

        void submitMeshes(ushort view, List<GpuMesh> meshes, float[] uniforms, bool overlay)
        {
            foreach (var blended in new[] { false, true })
            {
                foreach (var mesh in meshes)
                {
                    foreach (var material in mesh.Materials)
                    {
                        if ((material.SourceBlend != 0) != blended)
                            continue;
                        var kind = material.ShaderKind;
                        // Kind 8 is a head back-face pass, not the normal-mesh inverted hull.
                        // The silhouette post-pass supplies its visible outer edge.
                        if (kind == 8)
                            continue;
                        // bgfx keeps uniforms per draw, so every draw carries its pose.
                        fixed (float* pose = uniforms)
                        {
                            bgfx.set_uniform(_cameraUniform, pose, 1);
                            bgfx.set_uniform(_bonesUniform, pose + 16, PaletteSize);
                            // Nijiiro's black lines sit a little behind (blackLineParam.y: clip z + 0.0001; w is 1, the
                            // camera is orthographic), so the body wins where they meet it.
                            if (kind == 3 && _nijiiro)
                            {
                                var camera = new ReadOnlySpan<float>(pose, 16).ToArray();
                                for (var row = 0; row < 4; row++)
                                    camera[row * 4 + 2] += 0.0001f * camera[row * 4 + 3];
                                fixed (float* biased = camera)
                                    bgfx.set_uniform(_cameraUniform, biased, 1);
                            }
                        }
                        // Hull line: 3 stage pixels, offset per axis (clip units per stage pixel).
                        // Nijiiro: blackLineParam.z / .x = 4/960 clip units = 8/3 target pixels.
                        var outline = new Float4(kind is 3 or 8 ? _nijiiro ? 8f / 3 : 3f : 0, 2f / targetSize.Width, 2f / targetSize.Height, 0);
                        bgfx.set_uniform(_outlineUniform, &outline, 1);
                        var parameters = new Float4(material.AlphaFunction != 0 || kind == 8
                            ? Math.Max(material.AlphaReference, (byte)6) / 255f
                            : 0, kind, 0, 0);
                        bgfx.set_uniform(_materialUniform, &parameters, 1);
                        var (red, green, blue) = (replaceRed, replaceGreen, replaceBlue);
                        bgfx.set_uniform(_replaceRedUniform, &red, 1);
                        bgfx.set_uniform(_replaceGreenUniform, &green, 1);
                        bgfx.set_uniform(_replaceBlueUniform, &blue, 1);
                        // CCW-front culling; reflecting the 2P camera reverses projected winding, so
                        // swap the culled side to keep the authored visible side.
                        var mirrored = reflectedCamera ^ (overlay && flipAccessory); // the puchi's flip reverses it too
                        var cull = material.CullMode switch
                        {
                            0x405 => mirrored ? bgfx.StateFlags.CullCcw : bgfx.StateFlags.CullCw,
                            0x404 => mirrored ? bgfx.StateFlags.CullCw : bgfx.StateFlags.CullCcw,
                            _ => bgfx.StateFlags.None,
                        };
                        // Blended decals (face disc, costume prints) are tested against the opaque body so the
                        // ones on its far side stay hidden, but do not write depth. Alpha-tested blended parts (a
                        // costume's hair, hat prints) are solid where they pass the test and do: without it the face
                        // disc drawn after Marisa's fringe showed through it (Discord).
                        var state = (ulong)(bgfx.StateFlags.WriteRgb | bgfx.StateFlags.WriteA | cull
                            | (overlay ? bgfx.StateFlags.DepthTestAlways : bgfx.StateFlags.DepthTestLequal));
                        state |= blended
                            ? BgfxSupport.BlendSeparate(bgfx.StateFlags.BlendSrcAlpha, bgfx.StateFlags.BlendInvSrcAlpha,
                                bgfx.StateFlags.BlendOne, bgfx.StateFlags.BlendInvSrcAlpha)
                                | (material.AlphaFunction != 0 ? (ulong)bgfx.StateFlags.WriteZ : 0)
                            : (ulong)bgfx.StateFlags.WriteZ;
                        bgfx.set_state(state, 0);
                        var texture = kind == 2
                            ? face
                            : material.TextureIds.Length > 0 && mesh.Textures.TryGetValue(material.TextureIds[0], out var materialTexture)
                                ? materialTexture
                                : _whiteTexture;
                        bgfx.set_texture(0, _materialSampler, texture, samplerFlags(material,
                            kind == 1 ? bgfx.SamplerFlags.MinPoint | bgfx.SamplerFlags.MagPoint | bgfx.SamplerFlags.MipPoint : 0));
                        bgfx.set_vertex_buffer(0, mesh.VertexBuffer, 0, uint.MaxValue);
                        bgfx.set_index_buffer(mesh.IndexBuffer, 0, uint.MaxValue);
                        bgfx.submit(view, _modelProgram, 0, (byte)bgfx.DiscardFlags.All);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Dresses a player: a whole costume (full/cos/cos_NNN000 with its full/face atlas, or the
    /// default one) or divided parts (parts/head, parts/body, parts/paint). Player 2 uses an "r"
    /// face variant when one exists, otherwise the Katsu recolour (as the game looks them up).
    /// With paintOverWhole a make (paint above 0) replaces a whole costume's own face too: profile pictures.
    /// </summary>
    public void SetCostume(int playerIndex, int? whole, int head, int body, int paint, int variant = 0, bool paintOverWhole = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(playerIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(playerIndex, _players.Length);
        if (_nijiiro)
        {
            setNijiiroCostume(playerIndex, whole, head, body, paint, variant);
            return;
        }
        var meshes = new List<GpuMesh>();
        string face;
        // A costume this install lacks (a later update's, worn on a profile synced from a newer copy): the default.
        if (whole is { } wanted && !assetExists($"full/cos/cos_{wanted:000}{variant:000}.nud"))
            (whole, head, body) = (null, 0, 0);
        if (!HasCostume(4, body))
            body = 0;
        if (!HasCostume(5, head))
            head = 0;
        if (whole is { } costume)
        {
            meshes.AddRange(model($"full/cos/cos_{costume:000}{variant:000}.nud"));
            face = paintOverWhole && paint > 0 && assetExists($"parts/paint/paint_{paint:000}000.nut")
                ? $"parts/paint/paint_{paint:000}000.nut"
                : assetExists($"full/face/face_{costume:000}000.nut") ? $"full/face/face_{costume:000}000.nut" : "full/face/face_000000.nut";
        }
        else
        {
            meshes.AddRange(model($"parts/body/body_{body:000}000.nud"));
            meshes.AddRange(model($"parts/head/head_{head:000}000.nud"));
            face = $"parts/paint/paint_{paint:000}000.nut";
            // A make this install lacks (bad id, later update's): the plain face.
            if (paint < 0 || !assetExists(face))
                face = "parts/paint/paint_000000.nut";
        }
        var mirrored = Path.ChangeExtension(face, null) + "r.nut";
        var playerTwoVariant = playerIndex == 1 && assetExists(mirrored);
        _meshes[playerIndex] = meshes;
        _faceTextures[playerIndex] = faces(playerTwoVariant ? mirrored : face, recolor: playerIndex == 1 && !playerTwoVariant);
    }

    /// <summary>
    /// The puchi chara floating beside a player's Don (parts/acc/acc_NNN000; 0 = none). Kept apart
    /// from the costume: a whole costume replaces head and body but not the puchi.
    /// </summary>
    public void SetAccessory(int playerIndex, int puchi)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(playerIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(playerIndex, _players.Length);
        if (puchi <= 0 || !HasCostume(7, puchi)) // none, or one this install lacks (a later update's)
        {
            _accessories[playerIndex] = null;
            return;
        }
        if (!_accessoryCache.TryGetValue(puchi, out var accessory))
            _accessoryCache[puchi] = accessory = _nijiiro ? loadNijiiroAccessory(puchi) : loadAccessory($"parts/acc/acc_{puchi:000}000");
        if (_accessories[playerIndex] != accessory)
            _accessoryTicks[playerIndex] = 0;
        _accessories[playerIndex] = accessory;
    }

    // _info.bin word 19 is the sprite count: 2 = a 512x256 sheet of two frames side by side, the quad
    // mapping the left one (U 0-0.5); 1 = a single 256x256 sprite (U 0-1), never shifted.
    private Accessory loadAccessory(string basePath)
    {
        var info = File.ReadAllBytes(resolveAsset(basePath + "_info.bin"));
        var sprites = info.Length >= 80 ? System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(info.AsSpan(76)) : 1;
        var bind = readAnimation(basePath + "_bind.bin");
        var loop = readAnimation(basePath + "_loop.bin");
        var skeleton = DonSkeleton.ForAnimation(bind);
        var inverseBind = skeleton.EvaluateWorld(bind.GetFrame(0))
            .Select(static world => Matrix4x4.Invert(world, out var inverse) ? inverse : Matrix4x4.Identity).ToArray();
        var frames = sprites == 2 ? new[] { loadModel(basePath + ".nud"), loadModel(basePath + ".nud", uShift: 0.5f) }
            : [loadModel(basePath + ".nud")];
        // Its vertices on the CPU too: the picture's drag needs where the sprite shows, not its bones (the root sits far below).
        var points = NudFile.Parse(File.ReadAllBytes(resolveAsset(basePath + ".nud"))).Objects
            .SelectMany(static item => item.Polygons).SelectMany(static polygon => polygon.Vertices)
            .Select(static vertex => (vertex.Position, vertex.BoneWeights, vertex.BoneIndices)).ToArray();
        return new Accessory(frames, skeleton, inverseBind, loop, points);
    }

    /// <summary>Whether the data has a shop costume's model: kigurumi 3, body 4, head 5, puchi 7.</summary>
    public bool HasCostume(int type, int id) => _nijiiro ? nijiiroCostumeExists(type, id) : assetExists(type switch
    {
        3 => $"full/cos/cos_{id:000}000.nud",
        4 => $"parts/body/body_{id:000}000.nud",
        7 => $"parts/acc/acc_{id:000}000.nud",
        _ => $"parts/head/head_{id:000}000.nud",
    });

    // The install does not change while the game runs: one look at the disk per file.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _assetExists = new(StringComparer.Ordinal);

    private bool assetExists(string relativePath) =>
        _assetExists.GetOrAdd(relativePath, static (path, root) => File.Exists(Path.Combine(root, path)), _assetRoot);

    private List<GpuMesh> model(string relativePath)
    {
        if (!_modelCache.TryGetValue(relativePath, out var meshes))
            _modelCache[relativePath] = meshes = loadModel(relativePath);
        return meshes;
    }

    private Dictionary<uint, bgfx.TextureHandle> faces(string relativePath, bool recolor)
    {
        if (!_faceCache.TryGetValue((relativePath, recolor), out var textures))
            _faceCache[(relativePath, recolor)] = textures = loadFaces(relativePath, recolor);
        return textures;
    }

    private List<GpuMesh> loadModel(string relativePath, float uShift = 0)
    {
        var meshes = new List<GpuMesh>();
        var path = resolveAsset(relativePath);
        var model = NudFile.Parse(File.ReadAllBytes(path));
        var textures = uploadNut(Path.ChangeExtension(path, ".nut"));
        foreach (var item in model.Objects)
        {
            foreach (var polygon in item.Polygons)
            {
                if (polygon.TriangleIndices.IsEmpty)
                    continue;
                var vertices = polygon.Vertices.Select(vertex => new GpuVertex(
                    vertex.Position,
                    vertex.Normal,
                    vertex.TextureCoordinate + new Vector2(uShift, 0),
                    vertex.Color,
                    vertex.BoneWeights,
                    vertex.BoneIndices)).ToArray();
                fixed (bgfx.VertexLayout* layout = &_meshLayout)
                {
                    var mesh = new GpuMesh(
                        bgfx.create_vertex_buffer(BgfxSupport.Copy(MemoryMarshal.AsBytes(vertices.AsSpan())), layout, 0),
                        bgfx.create_index_buffer(BgfxSupport.Copy(MemoryMarshal.AsBytes(polygon.TriangleIndices.AsSpan())), 0),
                        polygon.Materials,
                        textures,
                        boneBoxes(vertices));
                    _ownedMeshes.Add(mesh);
                    meshes.Add(mesh);
                }
            }
        }
        return meshes;
    }

    private Dictionary<uint, bgfx.TextureHandle> loadFaces(string relativePath, bool replaceFaceColor)
    {
        var faces = new Dictionary<uint, bgfx.TextureHandle>();
        var nut = NutFile.Parse(File.ReadAllBytes(resolveAsset(relativePath)));
        foreach (var texture in nut.Textures)
        {
            var pixels = NutTextureDecoder.DecodeRgba8(texture);
            if (replaceFaceColor)
                replaceRgb(pixels, 0xF9, 0x4C, 0x2C, 0x6C, 0xC3, 0xC6);
            var id = texture.GlobalId ?? checked((uint)texture.Index);
            faces[id] = uploadRgba(texture.Width, texture.Height, pixels);
        }
        return faces;
    }

    private static void replaceRgb(
        Span<byte> pixels,
        byte sourceRed,
        byte sourceGreen,
        byte sourceBlue,
        byte targetRed,
        byte targetGreen,
        byte targetBlue)
    {
        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            if (pixels[offset] != sourceRed
                || pixels[offset + 1] != sourceGreen
                || pixels[offset + 2] != sourceBlue)
            {
                continue;
            }
            pixels[offset] = targetRed;
            pixels[offset + 1] = targetGreen;
            pixels[offset + 2] = targetBlue;
        }
    }

    private Dictionary<uint, bgfx.TextureHandle> uploadNut(string path)
    {
        var result = new Dictionary<uint, bgfx.TextureHandle>();
        var nut = NutFile.Parse(File.ReadAllBytes(path));
        foreach (var texture in nut.Textures)
        {
            var pixels = NutTextureDecoder.DecodeRgba8(texture);
            result[texture.GlobalId ?? checked((uint)texture.Index)] = uploadRgba(texture.Width, texture.Height, pixels);
        }
        return result;
    }

    private Motion loadMotion(string name)
    {
        if (_animations.TryGetValue(name, out var motion))
            return motion;
        if (_nijiiro)
            return _animations[name] = loadNijiiroMotion(name);
        var animation = readAnimation($"ani/{name}.bin");
        if (animation.ValuesPerFrame != DonSkeleton.CharacterValuesPerFrame)
            throw new InvalidDataException($"Don motion '{name}' has stride {animation.ValuesPerFrame}, expected {DonSkeleton.CharacterValuesPerFrame}.");
        _animations.Add(name, motion = new Motion(animation, null));
        return motion;
    }

    /// <summary>A motion: Green's baked frames or Nijiiro's curves.</summary>
    private sealed class Motion(DonAnimationFile? baked, Waddamburo.Formats.Ssbh.SsbhAnimation? curves)
    {
        public DonAnimationFile? Baked { get; } = baked;
        public Waddamburo.Formats.Ssbh.SsbhAnimation? Curves { get; } = curves;
        public int FrameCount { get; } = baked?.FrameCount ?? curves!.FrameCount;
    }

    private DonAnimationFile readAnimation(string relativePath) =>
        DonAnimationFile.Parse(File.ReadAllBytes(resolveAsset(relativePath)));

    private string resolveAsset(string relativePath)
    {
        var path = Path.GetFullPath(relativePath, _assetRoot);
        var relative = Path.GetRelativePath(_assetRoot, path);
        if (relative == ".." || relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            throw new InvalidDataException($"Don asset path escapes its root: {relativePath}");
        if (!File.Exists(path))
            throw new FileNotFoundException($"Don asset was not found: {relativePath}", path);
        return path;
    }

    private Target createTarget((uint Width, uint Height) pixels, RenderTextureId? reuse = null)
    {
        var (width, height) = ((ushort)pixels.Width, (ushort)pixels.Height);
        var attachments = stackalloc bgfx.TextureHandle[2];
        // Clamped: the outline pass reads round each pixel, and a wrap brought a part at one edge to the other.
        const ulong clamped = (ulong)bgfx.TextureFlags.Rt | (ulong)(bgfx.SamplerFlags.UClamp | bgfx.SamplerFlags.VClamp);
        attachments[0] = bgfx.create_texture_2d(width, height, false, 1, bgfx.TextureFormat.RGBA8, clamped, null, 0);
        attachments[1] = bgfx.create_texture_2d(width, height, false, 1, BgfxSupport.DepthFormat(), (ulong)bgfx.TextureFlags.RtWriteOnly, null, 0);
        var model = bgfx.create_frame_buffer_from_handles(2, attachments, true);
        var final = bgfx.create_texture_2d(width, height, false, 1, bgfx.TextureFormat.RGBA8, clamped, null, 0);
        var post = bgfx.create_frame_buffer_from_handles(1, &final, true);
        if (!model.Valid || !post.Valid)
            throw new InvalidOperationException($"bgfx could not create a {width}x{height} Don target.");
        if (reuse is { } id)
            _compositor.ReplaceBorrowedTexture(id, final);
        return new Target(model, post, reuse ?? _compositor.RegisterBorrowedTexture(final), pixels);
    }

    private void resizeTarget(int index, (uint Width, uint Height) pixels)
    {
        var old = _targets[index];
        if (pixels == old.Pixels) return;
        _targets[index] = createTarget(pixels, old.TextureId);
        // bgfx defers the destruction until frames in flight no longer use them.
        bgfx.destroy_frame_buffer(old.Model);
        bgfx.destroy_frame_buffer(old.Post);
    }

    private bgfx.TextureHandle uploadRgba(uint width, uint height, ReadOnlySpan<byte> pixels)
    {
        var texture = BgfxSupport.CreateRgba8(width, height, pixels);
        _ownedTextures.Add(texture);
        return texture;
    }

    private void releaseResources()
    {
        foreach (var target in _targets[..PortraitSlot])
        {
            if (target.Model.Valid) bgfx.destroy_frame_buffer(target.Model);
            if (target.Post.Valid) bgfx.destroy_frame_buffer(target.Post);
        }
        foreach (var portrait in _portraits.Values)
            bgfx.destroy_frame_buffer(portrait.Post);
        foreach (var mesh in _ownedMeshes)
        {
            bgfx.destroy_vertex_buffer(mesh.VertexBuffer);
            bgfx.destroy_index_buffer(mesh.IndexBuffer);
        }
        foreach (var texture in _ownedTextures)
            bgfx.destroy_texture(texture);
        _ownedMeshes.Clear();
        _ownedTextures.Clear();
        bgfx.destroy_vertex_buffer(_postTriangle);
        bgfx.destroy_program(_modelProgram);
        bgfx.destroy_program(_postProgram);
        foreach (var uniform in new[] { _materialSampler, _characterSampler, _cameraUniform, _bonesUniform, _outlineUniform,
            _materialUniform, _replaceRedUniform, _replaceGreenUniform, _replaceBlueUniform, _postUniform })
            bgfx.destroy_uniform(uniform);
    }

    private static string normalizeMotion(string value)
    {
        var normalized = value.ToLowerInvariant()
            .Replace("1p", "1P", StringComparison.Ordinal)
            .Replace("2p", "2P", StringComparison.Ordinal);
        return normalized == "don_siwng02" ? "don_swing02" : normalized;
    }

    private static Float4 color(byte red, byte green, byte blue) => new(red / 255f, green / 255f, blue / 255f, 1);

    private static Float4 rgb(uint value) => color((byte)(value >> 16), (byte)(value >> 8), (byte)value);

    private sealed class Player
    {
        public Motion Motion { get; private set; } = null!;
        public Motion? Loop { get; private set; }
        private double _frame;
        private double _lastStep; // frames advanced by the latest tick; 0 after a cut

        public void Set(Motion motion, Motion? loop)
        {
            Motion = motion;
            Loop = loop;
            _frame = 0;
            _lastStep = 0;
        }

        public void SetIdle(Motion loop)
        {
            if (Motion != Loop) Loop = loop; // a one-shot is running: it ends into the new idle
            else if (Motion != loop) Set(loop, loop);
        }

        /// <summary>A point of the motion (0-1) it stays at instead of playing.</summary>
        public double? Hold { get; set; }

        /// <summary>Where the motion is (0-1 of it).</summary>
        public double Position => Motion.FrameCount > 1 ? Math.Clamp(_frame / (Motion.FrameCount - 1), 0, 1) : 0;

        public void Advance(double frames)
        {
            if (Hold is { } held)
            {
                (_frame, _lastStep) = (held * (Motion.FrameCount - 1), 0);
                return;
            }
            _lastStep = frames;
            _frame += frames;
            if (_frame < Motion.FrameCount)
                return;
            if (Loop is not null)
            {
                _frame = (_frame - Motion.FrameCount) % Loop.FrameCount;
                Motion = Loop;
                return;
            }
            // Holding the final frame: report only the distance actually moved.
            var last = Motion.FrameCount - 1;
            _lastStep = Math.Max(0, last - (_frame - frames));
            _frame = last;
        }

        /// <summary>
        /// Writes the pose one tick behind the simulation, moved forward by the display
        /// interpolation, blending the two nearest baked frames. The expression is not blended.
        /// </summary>
        // ponytail: right after a one-shot hands over to its loop the lagged position clamps
        // to the loop's first frame for the rest of that tick.
        public void Sample(float interpolation, float[] pose, int? expressionOffset)
        {
            var position = Math.Max(0, _frame - _lastStep * (1 - interpolation));
            var baked = Motion.Baked!;
            var index = Math.Min((int)position, Motion.FrameCount - 1);
            var weight = (float)Math.Min(1, position - index);
            var current = baked.GetFrame(index);
            var next = index + 1 < Motion.FrameCount ? baked.GetFrame(index + 1)
                : Loop == Motion ? baked.GetFrame(0)
                : current;
            for (var i = 0; i < pose.Length; i++)
            {
                var delta = next[i] - current[i];
                // Baked Euler angles can wrap by a full turn between frames.
                if (MathF.Abs(MathF.Abs(delta) - MathF.Tau) < 0.5f)
                    delta -= MathF.CopySign(MathF.Tau, delta);
                pose[i] = current[i] + delta * weight;
            }
            if (expressionOffset is int offset)
                pose[offset] = current[offset];
        }

        /// <summary>The frame to draw (lagged one tick like <see cref="Sample"/>), for curve motions.</summary>
        public float DrawnFrame(float interpolation) =>
            (float)Math.Clamp(_frame - _lastStep * (1 - interpolation), 0, Motion.FrameCount - 1);
    }

    /// <summary>A puchi chara: its sprite frames' meshes and its own two-bone loop.</summary>
    // The puchi's skinned vertices' span on the picture (the sprite's quad: its clear margin counts too).
    private static (float, float, float, float, float) puchiArea((Vector3 Min, Vector3 Max) bounds, Matrix4x4 camera)
    {
        static Vector2 share(Vector3 point, Matrix4x4 camera)
        {
            var clip = Vector4.Transform(new Vector4(point, 1), camera);
            return new Vector2((clip.X / clip.W + 1) / 2, (1 - clip.Y / clip.W) / 2);
        }
        var a = share(bounds.Min, camera);
        var b = share(bounds.Max, camera);
        var unit = share(Vector3.UnitX, camera).X - share(Vector3.Zero, camera).X;
        return (Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y), unit == 0 ? 0 : 1 / Math.Abs(unit));
    }

    // Without a skeleton and loop (Nijiiro has no files for them) the float is computed.
    private sealed record Accessory(List<GpuMesh>[] Frames, DonSkeleton? Skeleton, Matrix4x4[] InverseBind, DonAnimationFile? Loop,
        (Vector3 Position, Vector4 Weights, Vector4 Bones)[] Points)
    {
        /// <summary>The last pose's vertices, skinned and placed: their span in model units.</summary>
        public (Vector3 Min, Vector3 Max) Bounds { get; private set; }

        // ponytail: the game sets the sprite step at runtime (shiftuv); _info.bin's 0.02 read as one
        // step per 50 ticks. Retune if it flips too fast or slow next to the game.
        private const double TicksPerSprite = 50;

        /// <summary>
        /// Writes the camera and the accessory palette (its bones on top of Don's placement bone) and
        /// returns the current sprite's meshes.
        /// </summary>
        public List<GpuMesh> Pose(double ticks, Matrix4x4 donPlacement, Matrix4x4 camera, Span<Matrix4x4> uniforms, int? sprite = null, bool otherSide = false)
        {
            Span<Matrix4x4> world = stackalloc Matrix4x4[Skeleton?.Channels.Length ?? 1];
            if (Loop is null || Skeleton is null)
                world[0] = nijiiroPuchiFloat(ticks, otherSide);
            else
            {
                var position = ticks % Loop.FrameCount;
                var index = (int)position;
                var current = Loop.GetFrame(index);
                var next = Loop.GetFrame((index + 1) % Loop.FrameCount);
                Span<float> frame = stackalloc float[current.Length];
                var weight = (float)(position - index);
                for (var i = 0; i < frame.Length; i++)
                    frame[i] = current[i] + (next[i] - current[i]) * weight;
                Skeleton.EvaluateWorld(frame, world);
            }
            uniforms[0] = camera;
            // The sprite faces the camera, turned about its own centre: the game draws it at full width, where Don's
            // facing left it seen from the side (the menus' camera, ~28 degrees: 10% narrow, Discord). Clip W is the
            // depth along the view, so its column is the camera's forward; Nijiiro's camera has no perspective (W is 1),
            // there clip Z's is.
            var forward = new Vector3(camera.M14, camera.M24, camera.M34);
            if (forward == Vector3.Zero)
                forward = new(camera.M13, camera.M23, camera.M33);
            var centre = (world[^1] * donPlacement).Translation;
            var facing = Matrix4x4.CreateTranslation(-centre) * Matrix4x4.CreateRotationY(MathF.Atan2(-forward.X, -forward.Z))
                * Matrix4x4.CreateTranslation(centre);
            for (var bone = 0; bone < PaletteSize; bone++)
                uniforms[bone + 1] = bone < world.Length ? InverseBind[bone] * world[bone] * donPlacement * facing : Matrix4x4.Identity;
            if (sprite is not null) // the preview's only: its drag
            {
                var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
                foreach (var (point, weights, bones) in Points)
                {
                    var at = Vector3.Zero;
                    for (var i = 0; i < 4; i++)
                        if (weights[i] > 0 && (int)bones[i] is var bone and >= 0 and < PaletteSize)
                            at += Vector3.Transform(point, uniforms[bone + 1]) * weights[i];
                    (min, max) = (Vector3.Min(min, at), Vector3.Max(max, at));
                }
                Bounds = Points.Length > 0 ? (min, max) : default;
            }
            return Frames[(sprite ?? (int)(ticks / TicksPerSprite)) % Frames.Length];
        }
    }

    private sealed record GpuMesh(
        bgfx.VertexBufferHandle VertexBuffer,
        bgfx.IndexBufferHandle IndexBuffer,
        ImmutableArray<NudMaterial> Materials,
        Dictionary<uint, bgfx.TextureHandle> Textures,
        (int Bone, Vector3 Min, Vector3 Max)[]? Boxes);

    // The box of each bone's vertices, unposed: posed, every vertex lies between its bones' boxes. Null: weights that do
    // not add up to one, whose vertices may be elsewhere.
    private static (int, Vector3, Vector3)[]? boneBoxes(ReadOnlySpan<GpuVertex> vertices)
    {
        var boxes = new Dictionary<int, (Vector3 Min, Vector3 Max)>();
        foreach (var vertex in vertices)
        {
            if (Math.Abs(vertex.Weights.X + vertex.Weights.Y + vertex.Weights.Z + vertex.Weights.W - 1) > 0.01f)
                return null;
            for (var index = 0; index < 4; index++)
                if (vertex.Weights[index] != 0)
                {
                    var bone = (int)vertex.BoneIndices[index];
                    boxes[bone] = boxes.TryGetValue(bone, out var box)
                        ? (Vector3.Min(box.Min, vertex.Position), Vector3.Max(box.Max, vertex.Position)) : (vertex.Position, vertex.Position);
                }
        }
        return [.. boxes.Select(static pair => (pair.Key, pair.Value.Min, pair.Value.Max))];
    }

    // Grows a box in clip space by the meshes as posed (uniforms: the camera, then the bones); false when it is not known.
    private static bool growBy(List<GpuMesh> meshes, ReadOnlySpan<float> uniforms, ref Vector2 min, ref Vector2 max)
    {
        var matrices = MemoryMarshal.Cast<float, Matrix4x4>(uniforms);
        foreach (var mesh in meshes)
        {
            if (mesh.Boxes is null)
                return false;
            foreach (var (bone, low, high) in mesh.Boxes)
            {
                if (bone is < 0 or >= PaletteSize)
                    return false;
                var place = matrices[bone + 1] * matrices[0];
                for (var corner = 0; corner < 8; corner++)
                {
                    var at = Vector4.Transform(new Vector4((corner & 1) == 0 ? low.X : high.X, (corner & 2) == 0 ? low.Y : high.Y,
                        (corner & 4) == 0 ? low.Z : high.Z, 1), place);
                    if (at.W <= 0)
                        return false;
                    var point = new Vector2(at.X, at.Y) / at.W;
                    (min, max) = (Vector2.Min(min, point), Vector2.Max(max, point));
                }
            }
        }
        return true;
    }

    // Where on his target the posed Don-chan and his puchi are (0..1 from the top left), outlines included: on Nijiiro's
    // whole-frame target the silhouette pass and the blend onto the stage were mostly clear pixels.
    private RenderRectangle drawnRegion(List<GpuMesh> meshes, List<GpuMesh>? accessory, (float Width, float Height) targetSize, Target target)
    {
        var (min, max) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
        if (!growBy(meshes, _poseUniforms, ref min, ref max) || accessory is not null && !growBy(accessory, _accessoryUniforms, ref min, ref max)
            || min.X > max.X)
            return RenderRectangle.Full;
        // The outlines (at most 3 + 4 of its units) and a pixel for filtering; whole pixels.
        var margin = new Vector2(8 / targetSize.Width + 2f / target.Pixels.Width, 8 / targetSize.Height + 2f / target.Pixels.Height);
        var (left, right) = ((min.X + 1) / 2 - margin.X, (max.X + 1) / 2 + margin.X);
        var (top, bottom) = ((1 - max.Y) / 2 - margin.Y, (1 - min.Y) / 2 + margin.Y);
        if (bgfx.get_caps()->originBottomLeft != 0) // a pass flips the picture there: both ways round
            (top, bottom) = (Math.Min(top, 1 - bottom), Math.Max(bottom, 1 - top));
        var (width, height) = (target.Pixels.Width, target.Pixels.Height);
        (left, right) = (MathF.Floor(Math.Clamp(left, 0, 1) * width) / width, MathF.Ceiling(Math.Clamp(right, 0, 1) * width) / width);
        (top, bottom) = (MathF.Floor(Math.Clamp(top, 0, 1) * height) / height, MathF.Ceiling(Math.Clamp(bottom, 0, 1) * height) / height);
        return new RenderRectangle(left, top, right - left, bottom - top);
    }

    private readonly record struct Target(bgfx.FrameBufferHandle Model, bgfx.FrameBufferHandle Post,
        RenderTextureId TextureId, (uint Width, uint Height) Pixels);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct GpuVertex(
        Vector3 Position,
        Vector3 Normal,
        Vector2 TextureCoordinate,
        Vector4 Color,
        Vector4 Weights,
        Vector4 BoneIndices);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Float4(float X, float Y, float Z, float W);

    // The material's own sampling (its first texture's; public NUD knowledge): wrap 1 repeat, 2 mirror, 3 clamp;
    // min filter 1/3 point (3 with mips), mag filter 1 point. Costume decals ask for point minification: filtered,
    // their atlas neighbours bled in at the quads' edges, specks past the body that the silhouette pass ringed in grey.
    private static uint samplerFlags(NudMaterial material, bgfx.SamplerFlags filter)
    {
        static bgfx.SamplerFlags wrap(byte mode, bgfx.SamplerFlags clamp, bgfx.SamplerFlags mirror) =>
            mode switch { 3 => clamp, 2 => mirror, _ => 0 };
        return (uint)(filter | wrap(material.WrapS, bgfx.SamplerFlags.UClamp, bgfx.SamplerFlags.UMirror)
            | wrap(material.WrapT, bgfx.SamplerFlags.VClamp, bgfx.SamplerFlags.VMirror)
            | (material.MinFilter is 1 or 3 ? bgfx.SamplerFlags.MinPoint : 0)
            | (material.MagFilter == 1 ? bgfx.SamplerFlags.MagPoint : 0));
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Base;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Input;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// The map of a dungeon or town in the full window: a scroll of parchment (or a metal plate on the Toronto) with the
/// discovered tiles, symbols and a needle at the position of the party (MAIN.EXE 0x5acff - 0x5bf5b).
/// The world stands still. Moving the mouse to the edge scrolls, pointing at a symbol shows its name, clicking on a
/// place that has been visited before brings the party there, and a right click closes the map.
/// </summary>
public class AutomapView : ModalDialog
{
    const int Tile = 8;
    const int Icon = 16;
    const int FrameTiles = 576; // The symbols follow after the 8x8 pictures
    const int ScrollBorder = 16;
    const float ScrollSpeed = 12; // Steps per second, a step is the distance between the pointer and the scroll border
    const float SecondsPerFrame = 0.12f;
    const int FirstAutomapColour = 0x98; // Colours 0x98 to 0xbf come from the palette of the automap (0x5dca5)
    const int LastAutomapColour = 0xbf;
    const int GotoPoint = 18;

    // Pictures of the needle
    const int NeedleHead = 46;
    const int NeedleShaft = 47;
    const int NeedleArrows = 48; // Instead of the head if the compass is active

    // Number of pictures of each symbol (0x13e77e)
    static readonly int[] SymbolFrames = [0, 0, 4, 4, 4, 4, 4, 4, 4, 1, 1, 1, 1, 1, 1, 1, 1, 1, 8, 1];

    // How often the variants of the frame are used (0x5ac9e, 0x5aca6, 0x5acae)
    static readonly int[] HorizontalVariants = [0, 0, 0, 1, 1, 2, 2, 3];
    static readonly int[] VerticalVariants = [0, 0, 0, 1, 1, 1, 2, 2];
    static readonly int[] MiddleVariants = [0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 3, 3, 3, 3, 4];

    static readonly SpriteId[] ScrollCursors =
    [
        CoreGfx.Cursor2dUpLeft, CoreGfx.Cursor2dUp, CoreGfx.Cursor2dUpRight,
        CoreGfx.Cursor2dLeft, CoreGfx.Cursor, CoreGfx.Cursor2dRight,
        CoreGfx.Cursor2dDownLeft, CoreGfx.Cursor2dDown, CoreGfx.Cursor2dDownRight
    ];

    readonly LogicalMap3D _map;
    readonly MapData3D _mapData;
    readonly Func<int, int, bool> _isDiscovered;
    readonly Func<int, int, bool> _blocksSight;
    readonly bool _showCreatures;
    readonly Action _close;

    readonly uint[] _palette = new uint[256];
    IReadOnlyTexture<byte> _graphics;
    SimpleTexture<uint> _picture;
    Sprite _sprite;
    int _order;
    uint[] _paper; // The whole map without symbols
    int[] _symbols;
    int _width, _height; // In tiles, with the frame
    int _offsetX, _offsetY; // Where the map begins inside of the frame
    int _viewWidth, _viewHeight; // In pixels
    Vector2 _viewPosition; // Of the top left corner in UI coordinates
    Vector2 _scroll;
    float _seconds;
    int _frame;
    bool _dirty = true;

    /// <param name="showCreatures">Monsters and people are only shown by the spell "Map view"</param>
    public AutomapView(
        LogicalMap3D map,
        MapData3D mapData,
        Func<int, int, bool> isDiscovered,
        Func<int, int, bool> blocksSight,
        bool showCreatures,
        Action close) : base(DialogPositioning.TopLeft, 1)
    {
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _mapData = mapData ?? throw new ArgumentNullException(nameof(mapData));
        _isDiscovered = isDiscovered ?? throw new ArgumentNullException(nameof(isDiscovered));
        _blocksSight = blocksSight ?? throw new ArgumentNullException(nameof(blocksSight));
        _showCreatures = showCreatures;
        _close = close ?? throw new ArgumentNullException(nameof(close));

        On<EngineUpdateEvent>(e => Update(e.DeltaSeconds));
        On<WindowResizedEvent>(_ => _close()); // The picture has the size of the window
        On<UiLeftClickEvent>(e =>
        {
            e.Propagating = false;
            OnClick();
        });
        On<UiRightClickEvent>(e =>
        {
            e.Propagating = false;
            _close();
        });
    }

    protected override void Subscribed()
    {
        Raise(new PushInputModeEvent(Formats.Config.InputMode.Automap));
        Raise(new HoverTextEvent(null));
        if (_paper == null)
            Build();
    }

    protected override void Unsubscribed()
    {
        Raise(new HoverTextEvent(null));
        Raise(new SetCursorEvent(CoreGfx.Cursor));
        Raise(new PopInputModeEvent());
    }

    public override Vector2 GetSize() => new(UiConstants.ActiveAreaExtents.Width, UiConstants.ActiveAreaExtents.Height);

    public override int Render(Rectangle extents, int order, LayoutNode parent)
    {
        if (_order != order && _sprite != null)
        {
            _sprite.Remove();
            _sprite = null;
        }

        _order = order;
        return base.Render(extents, order, parent);
    }

    // --- Preparation ---

    void Build()
    {
        bool isToronto = (_mapData.Flags & Formats.Assets.MapFlags.TorontoAutomap) != 0;
        _graphics = Assets.LoadTexture(new SpriteId(AssetType.AutomapGfx, isToronto ? (int)AutomapTiles.Set2 : (int)AutomapTiles.Set1)) as IReadOnlyTexture<byte>;
        if (_graphics == null)
        {
            Warn("[Automap] Could not load the graphics");
            return;
        }

        BuildPalette(isToronto ? Base.Palette.Unknown46 : Base.Palette.Unknown21);
        UpdateViewSize();

        // The frame is 4 tiles wide, and the paper is always larger than the window
        _width = Math.Max(RoundUp(_viewWidth / Tile), _map.Width > RoundUp(_viewWidth / Tile) - 8 ? RoundUp(_map.Width) + 8 : 0);
        _height = Math.Max(RoundUp(_viewHeight / Tile), _map.Height > RoundUp(_viewHeight / Tile) - 8 ? RoundUp(_map.Height) + 8 : 0);
        if (_width == _height)
            _width += 4;

        _offsetX = (_width - _map.Width) / 2;
        _offsetY = (_height - _map.Height) / 2;

        var tiles = new int[_width * _height];
        DrawFrame(tiles);

        _paper = new uint[_width * Tile * _height * Tile];
        for (int y = 0; y < _height; y++)
            for (int x = 0; x < _width; x++)
                DrawTile(x, y, _graphics.GetRegionBuffer(tiles[y * _width + x]));

        _symbols = new int[_width * _height];
        DrawMap();
        PlaceEventSymbols();
        PlaceNpcSymbols();
        PlaceGotoPoints();

        // Begin with the party in the middle (0x5af4e)
        var (partyX, partyY) = GetPartyTile();
        _scroll = Clamp(new Vector2(
            (partyX + _offsetX - _viewWidth / (2 * Tile)) * Tile,
            (partyY + _offsetY - _viewHeight / (2 * Tile)) * Tile));

        static int RoundUp(int x) => (x + 3) & ~3;
    }

    void BuildPalette(PaletteId automapPaletteId)
    {
        var mapPalette = Assets.LoadPalette(_mapData.PaletteId);
        var automapPalette = Assets.LoadPalette(automapPaletteId);
        if (mapPalette == null || automapPalette == null)
            return;

        mapPalette.GetPaletteAtTime(0).CopyTo(_palette);
        automapPalette.GetPaletteAtTime(0).Slice(FirstAutomapColour, LastAutomapColour + 1 - FirstAutomapColour).CopyTo(_palette.AsSpan(FirstAutomapColour));
        for (int i = 0; i < _palette.Length; i++)
            _palette[i] |= 0xff000000;
    }

    // The window can be wider or higher than the original one
    void UpdateViewSize()
    {
        var window = Resolve<IGameWindow>();
        var topLeft = window.NormToUi(-1, 1);
        var bottomRight = window.NormToUi(1, -1);
        _viewPosition = new Vector2(MathF.Floor(Math.Min(0, topLeft.X)), MathF.Floor(Math.Min(0, topLeft.Y)));
        _viewWidth = Math.Max(UiConstants.ActiveAreaExtents.Width, (int)MathF.Ceiling(bottomRight.X - _viewPosition.X));
        _viewHeight = UiConstants.StatusBarExtents.Y - (int)_viewPosition.Y;
    }

    // MAIN.EXE 0x5d358
    void DrawFrame(int[] tiles)
    {
        int seed = _mapData.Id.Id;
        int Next()
        {
            seed = (seed * 17 + 87) & 0xffff;
            return seed;
        }

        // Pictures are stored column by column
        void Block(int x, int y, int width, int height, int first)
        {
            for (int i = 0; i < width; i++)
                for (int j = 0; j < height; j++)
                    if (x + i >= 0 && x + i < _width && y + j >= 0 && y + j < _height)
                        tiles[(y + j) * _width + x + i] = first + i * height + j;
        }

        int right = _width - 4;
        int bottom = _height - 4;
        Block(0, 0, 4, 10, 0);
        Block(4, 0, 6, 4, 0x28);
        Block(right - 6, 0, 6, 4, 0x40);
        Block(right, 0, 4, 10, 0x58);
        Block(0, bottom - 6, 4, 10, 0x80);
        Block(4, bottom, 6, 4, 0xa8);
        Block(right - 6, bottom, 6, 4, 0xc0);
        Block(right, bottom - 6, 4, 10, 0xd8);

        for (int i = 0; i < (_width - 20) / 4; i++) Block(10 + i * 4, 0, 4, 4, 0x100 + 16 * HorizontalVariants[Next() & 7]);
        for (int i = 0; i < (_width - 20) / 4; i++) Block(10 + i * 4, bottom, 4, 4, 0x140 + 16 * HorizontalVariants[Next() & 7]);
        for (int i = 0; i < (_height - 20) / 4; i++) Block(0, 10 + i * 4, 4, 4, 0x180 + 16 * VerticalVariants[Next() & 7]);
        for (int i = 0; i < (_height - 20) / 4; i++) Block(right, 10 + i * 4, 4, 4, 0x1b0 + 16 * VerticalVariants[Next() & 7]);
        for (int j = 0; j < (_height - 8) / 4; j++)
            for (int i = 0; i < (_width - 8) / 4; i++)
                Block(4 + i * 4, 4 + j * 4, 4, 4, 0x1e0 + 16 * MiddleVariants[(Next() & 0xf0) >> 4]);
    }

    void DrawTile(int x, int y, ReadOnlyImageBuffer<byte> image)
    {
        int stride = _width * Tile;
        for (int j = 0; j < Tile; j++)
            for (int i = 0; i < Tile; i++)
                _paper[(y * Tile + j) * stride + x * Tile + i] = _palette[image.Buffer[j * image.Stride + i]];
    }

    // MAIN.EXE 0x5e12c
    void DrawMap()
    {
        var floors = new Dictionary<byte, uint[]>();
        for (int y = 0; y < _map.Height; y++)
        {
            for (int x = 0; x < _map.Width; x++)
            {
                if (!_isDiscovered(x, y))
                    continue;

                var (floorIndex, floor) = _map.GetFloor(x, y);
                if (floorIndex != 0 && floor != null)
                {
                    if (!floors.TryGetValue(floorIndex, out var small))
                        floors[floorIndex] = small = ShrinkFloor(floor.SpriteId);

                    if (small != null)
                    {
                        for (int j = 0; j < Tile; j++)
                            small.AsSpan(j * Tile, Tile).CopyTo(_paper.AsSpan(((y + _offsetY) * Tile + j) * _width * Tile + (x + _offsetX) * Tile));
                    }
                }

                var (wallIndex, wall) = _map.GetWall(x, y);
                int symbol = wallIndex != 0 && wall != null ? wall.AutoGfxType : _map.GetObject(x, y)?.AutoGraphicsId ?? 0;
                PlaceSymbol(x, y, symbol);
            }
        }
    }

    // MAIN.EXE 0x5dfc8: every pixel is the average of a square
    uint[] ShrinkFloor(SpriteId id)
    {
        if (Assets.LoadTexture(id) is not IReadOnlyTexture<byte> texture || texture.Regions.Count == 0)
            return null;

        var image = texture.GetRegionBuffer(0);
        int stepX = image.Width / Tile;
        int stepY = image.Height / Tile;
        if (stepX < 1 || stepY < 1)
            return null;

        var result = new uint[Tile * Tile];
        for (int y = 0; y < Tile; y++)
        {
            for (int x = 0; x < Tile; x++)
            {
                uint r = 0, g = 0, b = 0;
                for (int j = 0; j < stepY; j++)
                {
                    foreach (byte index in image.Buffer.Slice((y * stepY + j) * image.Stride + x * stepX, stepX))
                    {
                        uint colour = _palette[index];
                        r += colour & 0xff;
                        g += colour >> 8 & 0xff;
                        b += colour >> 16 & 0xff;
                    }
                }

                uint count = (uint)(stepX * stepY);
                result[y * Tile + x] = 0xff000000 | b / count << 16 | g / count << 8 | r / count;
            }
        }

        return result;
    }

    void PlaceSymbol(int x, int y, int symbol)
    {
        if (x < 0 || y < 0 || x >= _map.Width || y >= _map.Height)
            return;

        if (symbol == 1) // A wall that is connected with its neighbours
        {
            int mask = AutomapGlyphs.ConnectionMask(IsWall(x, y - 1), IsWall(x + 1, y), IsWall(x, y + 1), IsWall(x - 1, y));
            DrawTile(x + _offsetX, y + _offsetY, _graphics.GetRegionBuffer(AutomapGlyphs.WallMaskGlyphBase + mask));
        }
        else if (symbol > 1 && symbol < SymbolFrames.Length)
            _symbols[(y + _offsetY) * _width + x + _offsetX] = symbol;

        bool IsWall(int i, int j) => i >= 0 && j >= 0 && i < _map.Width && j < _map.Height && _isDiscovered(i, j) && _blocksSight(i, j);
    }

    // Every event chain of a 3D map can have a symbol
    int GetChainSymbol(ushort chain) =>
        chain < _mapData.AutomapGraphics.Length && TryResolve<IGameState>()?.IsChainDisabled(_mapData.Id, chain) != true
            ? _mapData.AutomapGraphics[chain]
            : 0;

    // MAIN.EXE 0x5e30d
    void PlaceEventSymbols()
    {
        for (int y = 0; y < _map.Height; y++)
        {
            for (int x = 0; x < _map.Width; x++)
            {
                if (_isDiscovered(x, y) && _map.GetZone(x, y) is { Node: not null } zone)
                    PlaceSymbol(x, y, GetChainSymbol(zone.Chain));
            }
        }
    }

    // MAIN.EXE 0x5e551
    void PlaceNpcSymbols()
    {
        const int trap = 5, monster = 8, person = 17;
        var state = TryResolve<IGameState>();
        if (state == null)
            return;

        for (int i = 0; i < _map.Npcs.Count && i < state.Npcs.Count; i++)
        {
            var npc = _map.Npcs[i];
            var npcState = state.Npcs[i];
            if (npc == null || npc.IsUnused || npcState == null || state.IsNpcDisabled(_mapData.Id, (byte)i))
                continue;

            int x = npcState.X, y = npcState.Y;
            if (x < 0 || y < 0 || x >= _map.Width || y >= _map.Height || !_isDiscovered(x, y))
                continue;

            int symbol = 0;
            if (npc.Node != null)
            {
                symbol = GetChainSymbol(npc.Chain);
                if (symbol == trap && !_showCreatures)
                    symbol = 0;
            }
            else if (npc.Type == NpcType.Prop)
                symbol = _map.Labyrinth.ObjectGroups.ElementAtOrDefault(npc.SpriteOrGroup.Id - 1)?.AutoGraphicsId ?? 0;
            else if (_showCreatures)
                symbol = npc.Type == NpcType.Monster ? monster : person;

            PlaceSymbol(x, y, symbol);
        }
    }

    // MAIN.EXE 0x5e7e5
    void PlaceGotoPoints()
    {
        foreach (var marker in _mapData.Automap)
            if (IsVisited(marker))
                PlaceSymbol(marker.X, marker.Y, GotoPoint);
    }

    bool IsVisited(Formats.Assets.AutomapInfo marker) => marker != null && TryResolve<IGameState>()?.IsAutomapMarkerFound(marker.MarkerId) == true;

    // --- Drawing ---

    void Update(float deltaSeconds)
    {
        if (_paper == null)
            return;

        _seconds += deltaSeconds;
        int frame = (int)(_seconds / SecondsPerFrame);
        _dirty |= frame != _frame;
        _frame = frame;

        UpdatePointer(deltaSeconds);
        if (_sprite == null || _dirty)
            Draw();
    }

    void Draw()
    {
        if (_order == 0)
            return; // Not on the screen yet

        _dirty = false;
        _picture ??= new SimpleTexture<uint>(
            new SpriteId(AssetType.AutomapGfx, 997), "AutomapView",
            _viewWidth, _viewHeight,
            [new Region(0, 0, _viewWidth, _viewHeight, _viewWidth, _viewHeight, 0)]);

        var buffer = _picture.GetMutableLayerBuffer(0).Buffer;
        int scrollX = (int)_scroll.X, scrollY = (int)_scroll.Y;
        int stride = _width * Tile;
        for (int y = 0; y < _viewHeight; y++)
            _paper.AsSpan((y + scrollY) * stride + scrollX, _viewWidth).CopyTo(buffer[(y * _viewWidth)..]);

        for (int y = 0; y < _height; y++)
        {
            for (int x = 0; x < _width; x++)
            {
                int symbol = _symbols[y * _width + x];
                if (symbol == 0)
                    continue;

                int picture = 0;
                for (int i = 0; i < symbol; i++)
                    picture += SymbolFrames[i];

                picture += (_frame + 3 * (y * _width + x)) % SymbolFrames[symbol];
                DrawIcon(buffer, picture, x * Tile - scrollX, (y - 1) * Tile - scrollY);
            }
        }

        var (partyX, partyY) = GetPartyTile();
        int needleX = (partyX + _offsetX) * Tile - scrollX;
        int needleY = (partyY + _offsetY) * Tile - scrollY;
        DrawIcon(buffer, NeedleShaft, needleX, needleY - 8);

        bool hasCompass = ((TryResolve<IGameState>()?.ActiveItems ?? 0) & ActiveItems.Compass) != 0;
        DrawIcon(buffer, hasCompass ? NeedleArrows + GetDirection() : NeedleHead, needleX, needleY - 24);

        Raise(new TextureDirtyEvent(_picture));

        if (_sprite != null)
            return;

        var window = Resolve<IGameWindow>();
        var size = window.UiToNormRelative(_viewWidth, _viewHeight);
        var position = window.UiToNorm(_viewPosition.X, _viewPosition.Y + _viewHeight); // Bottom left
        _sprite = AttachChild(new Sprite(
            SpriteId.None,
            (DrawLayer)_order,
            SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest,
            SpriteFlags.LeftAligned | SpriteFlags.FlipVertical,
            _ => _picture)
        {
            Position = new Vector3(position, 0),
            Size = new Vector2(size.X, Math.Abs(size.Y))
        });
    }

    void DrawIcon(Span<uint> buffer, int picture, int x, int y)
    {
        if (FrameTiles + picture >= _graphics.Regions.Count)
            return;

        var image = _graphics.GetRegionBuffer(FrameTiles + picture);
        for (int j = Math.Max(0, -y); j < Icon && y + j < _viewHeight; j++)
        {
            for (int i = Math.Max(0, -x); i < Icon && x + i < _viewWidth; i++)
            {
                byte colour = image.Buffer[j * image.Stride + i];
                if (colour != 0)
                    buffer[(y + j) * _viewWidth + x + i] = _palette[colour];
            }
        }
    }

    (int X, int Y) GetPartyTile()
    {
        var position = TryResolve<IParty>()?.Leader?.GetPosition() ?? Vector3.Zero;
        return ((int)MathF.Floor(position.X), (int)MathF.Floor(position.Z));
    }

    // 0 = north, clockwise
    int GetDirection()
    {
        var look = TryResolve<ICameraProvider>()?.Camera?.LookDirection ?? -Vector3.UnitZ;
        int octant = (int)Math.Round(Math.Atan2(look.X, -look.Z) / (Math.PI / 4), MidpointRounding.AwayFromZero);
        return (octant % 8 + 8) % 8;
    }

    // --- Mouse ---

    Vector2 Clamp(Vector2 scroll) => new(
        Math.Clamp(scroll.X, 0, Math.Max(0, _width * Tile - _viewWidth)),
        Math.Clamp(scroll.Y, 0, Math.Max(0, _height * Tile - _viewHeight)));

    Vector2 GetPointer() => Resolve<IGameWindow>().PixelToUi(Resolve<ICursorManager>().Position) - _viewPosition;

    // MAIN.EXE 0x5b9a8
    void UpdatePointer(float deltaSeconds)
    {
        var pointer = GetPointer();
        var direction = Vector2.Zero;
        bool isInside = pointer.Y < _viewHeight;
        if (isInside)
        {
            direction = new Vector2(
                Distance(pointer.X, _viewWidth),
                Distance(pointer.Y, _viewHeight));
        }

        var cursor = ScrollCursors[(Math.Sign(direction.Y) + 1) * 3 + Math.Sign(direction.X) + 1];
        if (Resolve<ICursorManager>().CursorId != cursor)
            Raise(new SetCursorEvent(cursor));

        if (direction != Vector2.Zero)
        {
            var scroll = Clamp(_scroll + direction * ScrollSpeed * deltaSeconds);
            _dirty |= (int)scroll.X != (int)_scroll.X || (int)scroll.Y != (int)_scroll.Y;
            _scroll = scroll;
        }

        ShowName(isInside && direction == Vector2.Zero ? GetSymbolAt(pointer) : null);

        static float Distance(float x, int size) =>
            x < ScrollBorder ? Math.Max(x, 0) - ScrollBorder
            : x >= size - ScrollBorder ? Math.Min(x, size) - (size - ScrollBorder)
            : 0;
    }

    (int X, int Y, int Symbol)? _shown;

    void ShowName((int X, int Y, int Symbol)? target)
    {
        if (_shown == target)
            return;

        _shown = target;
        if (target is not var (x, y, symbol))
        {
            Raise(new HoverTextEvent(null));
            return;
        }

        var marker = symbol == GotoPoint ? _mapData.Automap.FirstOrDefault(m => IsVisited(m) && m.X == x && m.Y == y) : null;
        Raise(new HoverTextEvent(marker != null ? GetName(marker) : Resolve<ITextFormatter>().Format((TextId)(SystemText)((int)SystemText.Misc_PointHasBeenMarked - 1 + symbol))));
    }

    // The names are in the first text of the map, one block for each place. The ones in the map itself are always German.
    IText GetName(Formats.Assets.AutomapInfo marker)
    {
        var block = (BlockId)_mapData.Automap.IndexOf(marker);
        var text = new TextFilter(x => x.BlockId == block)
        {
            Source = Resolve<ITextFormatter>().Format(new StringId(_mapData.Id.ToMapText(), 0))
        };

        return text.GetBlocks().Any(x => !string.IsNullOrWhiteSpace(x.Text)) ? text : new LiteralText(marker.Name);
    }

    // Symbols are two tiles high
    (int X, int Y, int Symbol)? GetSymbolAt(Vector2 pointer)
    {
        int x = (int)(pointer.X + _scroll.X) / Tile;
        int y = (int)(pointer.Y + _scroll.Y) / Tile;
        for (int i = 0; i < 2; i++)
        {
            if (x < 0 || y + i < 0 || x >= _width || y + i >= _height)
                continue;

            int symbol = _symbols[(y + i) * _width + x];
            if (symbol != 0)
                return (x - _offsetX, y + i - _offsetY, symbol);
        }

        return null;
    }

    // MAIN.EXE 0x5bce7
    void OnClick()
    {
        if (_paper == null || GetSymbolAt(GetPointer()) is not (var x, var y, GotoPoint))
            return;

        var marker = _mapData.Automap.FirstOrDefault(m => IsVisited(m) && m.X == x && m.Y == y);
        if (marker == null)
            return;

        Enqueue(new TeleportEvent(_mapData.Id, marker.X, marker.Y, (Direction)(marker.Unk2 & 3), 255, 0));
        _close();
    }
}

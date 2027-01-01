using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Api.Eventing;

namespace UAlbion.Game.Visual;

/// <summary>
/// Option: the graphics of the world and of the fights get up to 4 times as many pixels in both directions, see PixelScaler.
/// The shaders then bring them smoothly down to the size on the screen. The windows and the letters stay as they are.
/// </summary>
public class TextureRefiner : ServiceComponent<ITextureRefiner>, ITextureRefiner
{
    const int MaxSize = 8192; // Pixels
    const long MaxBytes = 160 * 1024 * 1024;
    readonly ConditionalWeakTable<ITexture, IPalette> _palettes = []; // With which palette the colours were compared
    int _factor;
    IPalette _palette;

    public TextureRefiner() => On<EngineUpdateEvent>(_ =>
    {
        // The fights have their own palettes. The graphics of a map are loaded together with its palette.
        var palette = TryResolve<IPaletteManager>()?.Day;
        if (palette != _palette)
        {
            _palette = palette;
            if (_factor > 1)
                Raise(new RefreshTexturesEvent(x => x.Id is AssetId { Type: not AssetType.TilesetGfx } && _palettes.TryGetValue(x, out var old) && old != palette));
        }

        int factor = Math.Clamp(ReadVar(V.Game.Graphics.TextureScale), 1, 4);
        if (_factor == factor)
            return;

        bool isFirst = _factor == 0;
        _factor = factor;
        if (!isFirst || factor > 1)
            Raise(new RefreshTexturesEvent());
    });

    static bool IsWorld(ITexture texture) => texture.Id is AssetId
    {
        Type: AssetType.TilesetGfx or AssetType.NpcLargeGfx or AssetType.NpcSmallGfx or AssetType.PartyLargeGfx or AssetType.PartySmallGfx
            or AssetType.MonsterGfx or AssetType.CombatBackground or AssetType.CombatGfx or AssetType.BackgroundGfx
            or AssetType.Floor or AssetType.Wall or AssetType.WallOverlay or AssetType.Object3D or AssetType.TacticalGfx or AssetType.Labyrinth
    };

    public ITexture Refine(ITexture texture)
    {
        if (_factor < 2 || texture == null || !IsWorld(texture))
            return texture;

        int factor = _factor;
        while (factor > 1 && (Math.Max(texture.Width, texture.Height) * factor > MaxSize || (long)texture.SizeInBytes * factor * factor > MaxBytes))
            factor--;
        if (factor < 2)
            return texture;

        if (texture is IReadOnlyTexture<byte> && TryResolve<IPaletteManager>()?.Day is { } current)
            _palettes.AddOrUpdate(texture, current);

        var watch = Stopwatch.StartNew();
        bool wrap = texture.Name?.StartsWith("FloorTiles", StringComparison.Ordinal) == true;
        var result = texture switch
        {
            IReadOnlyTexture<byte> withPalette when TryResolve<IPaletteManager>()?.Day?.Texture is { } palette
                => PixelScaler.Scale(withPalette, factor, palette.PixelData[..Math.Min(256, palette.PixelData.Length)], wrap),
            IReadOnlyTexture<uint> trueColour => PixelScaler.Scale(trueColour, factor, wrap),
            _ => texture
        };

        if (watch.ElapsedMilliseconds > 100)
            Info($"[Textures] {texture.Name} {texture.Width}x{texture.Height}x{texture.ArrayLayers}: {factor} times larger in {watch.ElapsedMilliseconds} ms");
        return result;
    }
}

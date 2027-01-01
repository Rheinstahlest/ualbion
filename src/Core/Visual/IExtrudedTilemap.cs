using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core.Textures;

namespace UAlbion.Core.Visual;

public interface IExtrudedTilemap : IDisposable
{
    DungeonTilemapPipeline RendererId { get; set; }
    public Vector3 Scale { get; set; }
    public Vector3 Rotation { get; set; }
    public Vector3 Origin { get; set; }
    public Vector3 HorizontalSpacing { get; set; }
    public Vector3 VerticalSpacing { get; set; }
    public uint Width { get; set; }
    public uint AmbientLightLevel { get; set; }
    public uint FogColor { get; set; }
    public Vector4 Fog { get; set; } // #39: x=start dist, y=end dist, z=enable, w=pad
    public Vector4 Shade { get; set; } // #33: x=bump strength (0=off)
    public float ObjectYScaling { get; set; }
    public Vector3 Strengths { set; } // X = light, Y = shadows, Z = lowest brightness
    public void SetFigures(ReadOnlySpan<Vector4> figures); // Shadows below people and things: x, z, radius, strength
    int TileCount { get; set; }
    CompositedTexture DayWalls { get; }
    CompositedTexture DayFloors { get; }
    CompositedTexture NightWalls { get; }
    CompositedTexture NightFloors { get; }
    ISet<int> AnimatedTiles { get; }
    void DefineFloor(int id, ITexture texture);
    void DefineWall(int id, ITexture texture, int x, int y, byte transparentColour, bool isAlphaTested);
    void SetTile(int index, byte floorSubImage, byte ceilingSubImage, byte wallSubImage, int frame, EtmTileFlags flags);
}
using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;

namespace UAlbion.Game.Entities;

public class SmallPlayer : Component
{
    readonly PartyMemberId _id;
    readonly MapSprite _sprite;

    public SmallPlayer(PartyMemberId charId, Func<(Vector3, int)> positionFunc, Vector3 tileSize, IContainer sceneObjects)
    {
        _id = charId;
        _sprite = new MapSprite(
            charId.ToSmallGfx(),
            tileSize,
            DrawLayer.Character,
            0,
            SpriteFlags.LeftAligned);

        sceneObjects.Add(_sprite);

        On<FastClockEvent>(_ =>
        {
            //(_sprite.TilePosition, _sprite.Frame) = _positionFunc();
            var (pos, frame) = positionFunc();
            _sprite.TilePosition = pos + new Vector3(0.0f, -1.0f, 0.0f); // TODO: Hacky, find a better way of fixing.
            _sprite.Frame = frame;
        });
    }

    /// <summary>Take the player and its sprite (which lives next to it in the scene) off the map</summary>
    public void RemoveFromMap()
    {
        _sprite.Remove();
        Remove();
    }

    public override string ToString() => $"SPlayer {_id}";
}

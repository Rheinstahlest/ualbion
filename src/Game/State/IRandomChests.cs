using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;

namespace UAlbion.Game.State;

public interface IRandomChests
{
    /// <summary>Returns what has to be raised to open the container on this tile, or null if there is nothing to be found</summary>
    OpenRandomChestEvent Find(LogicalMap map, int x, int y);

    void NewGame();
    void Load(string savePath);
    void Save(string savePath);
}

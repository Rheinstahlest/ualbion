using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

[Event("game_over", "The whole party is dead. The current game can't be continued or saved any more")]
public class GameOverEvent : GameEvent { }

using UAlbion.Api.Eventing;

namespace UAlbion.Game.Extensions;

[Event("diary", "Open the diary, if a mod with a diary is switched on")]
public class ShowDiaryEvent : Event { }

[Event("reload_mods", "Read the files extension.json and texts/*.txt of the mods again, for people who write mods")]
public class ReloadExtensionsEvent : Event { }

[Event("test_mod", "Run a rule of a mod now, without its conditions")]
public class TestExtensionEvent : Event
{
    public TestExtensionEvent(string name, int rule)
    {
        Name = name;
        Rule = rule;
    }

    [EventPart("name", "The directory of the mod")] public string Name { get; }
    [EventPart("rule", "The number of the rule, the first one is 0")] public int Rule { get; }
}

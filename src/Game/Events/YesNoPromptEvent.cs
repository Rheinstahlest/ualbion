using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Text;

namespace UAlbion.Game.Events;

[Event("prompt:yes_no")]
public class YesNoPromptEvent : Event, IQueryEvent<bool>, IVerboseEvent
{
    public YesNoPromptEvent(TextId textId) => StringId = new StringId(textId);

    [EventConstructor]
    public YesNoPromptEvent(StringId stringId) => StringId = stringId;
    public YesNoPromptEvent(IText text) => Text = text;
    [EventPart("id")] public StringId StringId { get; }
    public IText Text { get; } // For questions with parameters
}
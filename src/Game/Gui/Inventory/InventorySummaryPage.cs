using System.Collections.Generic;
using UAlbion.Core;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Inventory;

public class InventorySummaryPage : UiElement // Summary
{
    readonly PartyMemberId _activeMember;
    readonly UiSpriteElement _portrait;

    public InventorySummaryPage(PartyMemberId activeMember)
    {
        _activeMember = activeMember;

        var summarySource = new DynamicText(BuildSummary, _ => GetVersion());
        // Positions like in the original
        var stack = new FixedPositionStacker()
            .Add(Frame(new FixedSize(123, 39, new UiText(summarySource))), 4, 4, 127, 43)
            .Add(Frame(new FixedSize(123, 39, new Spacing(0, 0))), 4, 126, 127, 43);

        for (int i = 0; i < 4; i++)
        {
            int row = i;
            stack.Add(new UiText(new DynamicText(() => BuildPointsHeading(row), _ => GetVersion())), 6, 129 + 10 * i, 79, 9);
            stack.Add(new UiText(new DynamicText(() => BuildPoints(row), _ => GetVersion())), 89, 129 + 10 * i, 41, 9);
        }

        _portrait = new UiSpriteElement(SpriteId.None)
        {
            Flags = SpriteFlags.GradientPixels
        };

        AttachChild(new LayerStacker(
            new FixedPosition( new Rectangle(0, 22, 136, 148), _portrait),
            stack));
    }

    protected override void Subscribed()
    {
        var sheet = Assets.LoadSheet(_activeMember.ToSheet());
        _portrait.Id = sheet.PortraitId;
        base.Subscribed();
    }

    // The texts have to be built again whenever one of the values changes, e.g. after drinking something
    int GetVersion()
    {
        var sheet = TryResolve<IParty>()?[_activeMember]?.Apparent;
        if (sheet == null)
            return 1;

        var life = sheet.Combat.LifePoints;
        var magic = sheet.Magic.SpellPoints;
        return System.HashCode.Combine(
            life.Current, life.Max, magic.Current, magic.Max,
            sheet.Combat.ExperiencePoints, sheet.Combat.TrainingPoints, sheet.Level, sheet.Age);
    }

    IEnumerable<TextBlock> BuildSummary()
    {
        var tf = Resolve<ITextFormatter>();
        var member = Resolve<IParty>()?[_activeMember];
        if (member == null)
            yield break;

        // {INVE}{NAME} ({SEXC}), %u years old, {RACE}, {CLAS}, level %d.
        var formatBlocks = tf
            .Format(
                Assets.LoadStringSafe(Base.SystemText.Inv1_NYearsOldRaceClassLevelN),
                member.Apparent.Age.Current, member.Apparent.Level).GetBlocks();

        foreach (var block in formatBlocks)
            yield return block;
    }

    static ButtonFrame Frame(IUiElement content) => new(content) { State = ButtonState.Pressed };

    IEnumerable<TextBlock> BuildPointsHeading(int row)
    {
        var tf = Resolve<ITextFormatter>();
        var member = Resolve<IParty>()?[_activeMember];
        if (member == null || row == 1 && member.Apparent.Magic.SpellPoints.Max == 0)
            yield break;

        TextId id = row switch
        {
            0 => Base.SystemText.Inv1_LifePoints,
            1 => Base.SystemText.Inv1_SpellPoints,
            2 => Base.SystemText.Inv1_ExperiencePoints,
            _ => Base.SystemText.Inv1_TrainingPoints
        };

        foreach (var block in tf.Format(id).GetBlocks())
        {
            block.ArrangementFlags = TextArrangementFlags.NoWrap;
            block.Alignment = TextAlignment.Right;
            yield return block;
        }
    }

    IEnumerable<TextBlock> BuildPoints(int row)
    {
        var member = Resolve<IParty>()?[_activeMember];
        if (member == null)
            yield break;

        var combat = member.Apparent.Combat;
        var sp = member.Apparent.Magic.SpellPoints;
        var text = row switch
        {
            0 => $"{combat.LifePoints.Current}/{combat.LifePoints.Max}",
            1 => sp.Max > 0 ? $"{sp.Current}/{sp.Max}" : "",
            2 => $"{combat.ExperiencePoints}",
            _ => $"{combat.TrainingPoints}"
        };
        yield return new TextBlock(text) { ArrangementFlags = TextArrangementFlags.NoWrap };
    }
}

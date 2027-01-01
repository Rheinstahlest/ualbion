using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Inventory;

public class InventoryStatsPage : UiElement // Stats
{
    readonly PartyMemberId _activeCharacter;

    IEnumerable<TextBlock> BuildHoverText(TextId id, Func<ICharacterSheet, int> getValue, Func<ICharacterSheet, int> getMax)
    {
        var party = Resolve<IParty>();
        var tf = Resolve<ITextFormatter>();
        var member = party[_activeCharacter]?.Apparent;
        if (member == null)
            yield break;

        var block = tf.Format(id).GetBlocks().First();
        block.Text += $" {getValue(member)} / {getMax(member)}";
        yield return block;
    }

    public InventoryStatsPage(PartyMemberId activeCharacter)
    {
        _activeCharacter = activeCharacter;

        ProgressBar Progress(TextId id, Func<ICharacterSheet, int> getValue, Func<ICharacterSheet, int> getMax)
        {
            var source = new DynamicText(() => BuildHoverText(id, getValue, getMax));
            return new ProgressBar(source,
                () =>
                {
                    var member = Resolve<IParty>()[activeCharacter];
                    return member == null ? 0 : getValue(member.Apparent);
                },
                () =>
                {
                    var member = Resolve<IParty>()[activeCharacter];
                    return member == null ? 0 : getMax(member.Apparent);
                },
                100);
        }

        // Positions like in the original
        var stack = new FixedPositionStacker()
            .Add(new Header(Base.SystemText.Inv2_Attributes), 4, 1, 127, 9)
            .Add(new UiTextBuilder(Base.SystemText.Attrib_STR).Right(), 4, 11, 24, 9)
            .Add(Progress(Base.SystemText.Attrib_Strength, x => x.Attributes.Strength.Current, x => x.Attributes.Strength.Max), 30, 11, 102, 8)
            .Add(new UiTextBuilder(Base.SystemText.Attrib_INT).Right(), 4, 21, 24, 9)
            .Add(Progress(Base.SystemText.Attrib_Intelligence, x => x.Attributes.Intelligence.Current, x => x.Attributes.Intelligence.Max), 30, 21, 102, 8)
            .Add(new UiTextBuilder(Base.SystemText.Attrib_DEX).Right(), 4, 31, 24, 9)
            .Add(Progress(Base.SystemText.Attrib_Dexterity, x => x.Attributes.Dexterity.Current, x => x.Attributes.Dexterity.Max), 30, 31, 102, 8)
            .Add(new UiTextBuilder(Base.SystemText.Attrib_SPD).Right(), 4, 41, 24, 9)
            .Add(Progress(Base.SystemText.Attrib_Speed, x => x.Attributes.Speed.Current, x => x.Attributes.Speed.Max), 30, 41, 102, 8)
            .Add(new UiTextBuilder(Base.SystemText.Attrib_STA).Right(), 4, 51, 24, 9)
            .Add(Progress(Base.SystemText.Attrib_Stamina, x => x.Attributes.Stamina.Current, x => x.Attributes.Stamina.Max), 30, 51, 102, 8)
            .Add(new UiTextBuilder(Base.SystemText.Attrib_LUC).Right(), 4, 61, 24, 9)
            .Add(Progress(Base.SystemText.Attrib_Luck, x => x.Attributes.Luck.Current, x => x.Attributes.Luck.Max), 30, 61, 102, 8)
            .Add(new UiTextBuilder(Base.SystemText.Attrib_MR).Right(), 4, 71, 24, 9)
            .Add(Progress(Base.SystemText.Attrib_MagicResistance, x => x.Attributes.MagicResistance.Current, x => x.Attributes.MagicResistance.Max), 30, 71, 102, 8)
            .Add(new UiTextBuilder(Base.SystemText.Attrib_MT).Right(), 4, 81, 24, 9)
            .Add(Progress(Base.SystemText.Attrib_MagicTalent, x => x.Attributes.MagicTalent.Current, x => x.Attributes.MagicTalent.Max), 30, 81, 102, 8)
            .Add(new Header(Base.SystemText.Inv2_Skills), 4, 93, 127, 9)
            .Add(new UiTextBuilder(Base.SystemText.Skill_CLO).Right(), 4, 103, 24, 9)
            .Add(Progress(Base.SystemText.Skill_CloseRangeCombat, x => x.Skills.CloseCombat.Current, x => x.Skills.CloseCombat.Max), 30, 103, 102, 8)
            .Add(new UiTextBuilder(Base.SystemText.Skill_LON).Right(), 4, 113, 24, 9)
            .Add(Progress(Base.SystemText.Skill_LongRangeCombat, x => x.Skills.RangedCombat.Current, x => x.Skills.RangedCombat.Max), 30, 113, 102, 8)
            .Add(new UiTextBuilder(Base.SystemText.Skill_CRI).Right(), 4, 123, 24, 9)
            .Add(Progress(Base.SystemText.Skill_CriticalHit, x => x.Skills.CriticalChance.Current, x => x.Skills.CriticalChance.Max), 30, 123, 102, 8)
            .Add(new UiTextBuilder(Base.SystemText.Skill_LP).Right(), 4, 133, 24, 9)
            .Add(Progress(Base.SystemText.Skill_Lockpicking, x => x.Skills.LockPicking.Current, x => x.Skills.LockPicking.Max), 30, 133, 102, 8);

        AttachChild(stack);
    }
}
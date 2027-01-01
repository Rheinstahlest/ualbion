using System;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Combat.Spells;

/// <summary>
/// The three blinding spells: the victim is blind for max(1, margin * 10 / 100) + 1 rounds and not longer
/// (MAIN.EXE 0x9da8e, 0x9dc9c and 0x9e47b, the end is at 0x4bc31)
/// </summary>
public sealed class BlindingSpellEffect(SpellId spellId) : ISpellEffect
{
    const int BaseDuration = 10;
    public SpellId SpellId { get; } = spellId;

    public SpellCastOutcome Apply(SpellCastContext context)
    {
        var target = context?.Target;
        if (target?.Effective?.Combat == null)
            return SpellCastOutcome.Failed;

        int margin = SpellSuccessGate.Margin(context, target);
        if (margin <= 0)
            return SpellCastOutcome.Resisted;

        var conditions = context.GetConditions?.Invoke(target) ?? target.Effective.Combat.Conditions;
        if ((conditions & PlayerConditions.Blind) != 0)
            return SpellCastOutcome.Failed;

        CombatBuffs.Add(target, CombatBuffs.BuffKind.Blind, 0, Math.Max(1, margin * BaseDuration / 100) + 1);
        return SpellCastOutcome.Hit;
    }
}

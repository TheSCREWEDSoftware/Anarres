using System.Globalization;
using Anarres.Core.Dbc;
using Anarres.Core.Localization;

namespace Anarres.Core.Spells;

// One thing that looks wrong with a spell
public sealed record SpellProblem(uint SpellId, string SpellName, string Text);

// Checks spells for what the client or server trips over: missing indexes, missing triggers, broken auras
public static class SpellValidator
{
    private const int APPLY_AURA = 6;
    private const int PROC_TRIGGER_SPELL = 42;

    // Effects that apply their EffectAura (apply aura, area auras, persistent area aura and the rest)
    private static readonly HashSet<uint> AuraEffects = new HashSet<uint> { 6, 27, 35, 65, 119, 128, 129, 143 };

    // Auras that tick and need a period
    private static readonly HashSet<uint> PeriodicAuras = new HashSet<uint> { 3, 8, 20, 21, 23, 24, 53, 64, 226 };

    // Lookups by file; a table that isn't there isn't checked against
    public static List<SpellProblem> Check(DbcTable spells, IEnumerable<int> rows, Func<string, DbcTable?> tables)
    {
        List<SpellProblem> problems = new List<SpellProblem>();
        (string Column, string File, bool ZeroOk)[] references =
        {
            ("CastingTimeIndex", "SpellCastTimes.dbc", false),
            ("DurationIndex", "SpellDuration.dbc", true),
            ("RangeIndex", "SpellRange.dbc", false),
            ("SpellIconID", "SpellIcon.dbc", true),
            ("ActiveIconID", "SpellIcon.dbc", true),
            ("SpellVisualID_1", "SpellVisual.dbc", true),
            ("SpellVisualID_2", "SpellVisual.dbc", true),
            ("RuneCostID", "SpellRuneCost.dbc", true),
            ("SpellDifficultyID", "SpellDifficulty.dbc", true),
            ("SpellDescriptionVariableID", "SpellDescriptionVariables.dbc", true),
            ("Category", "SpellCategory.dbc", true),
            ("EffectRadiusIndex_1", "SpellRadius.dbc", true),
            ("EffectRadiusIndex_2", "SpellRadius.dbc", true),
            ("EffectRadiusIndex_3", "SpellRadius.dbc", true)
        };
        foreach (int row in rows)
        {
            SpellRecord spell = new SpellRecord(spells, row);
            void Add(string text) => problems.Add(new SpellProblem(spell.Id, spell.Name, text));

            if (spell.Name.Length == 0)
                Add(Tr.T("CHECK.NO_NAME"));
            foreach ((string column, string file, bool zeroOk) in references)
            {
                int index = spells.Definition.IndexOf(column);
                if (index < 0 || tables(file) is not { } table)
                    continue;
                uint value = spells.GetRaw(row, index);
                if ((value == 0 && zeroOk) || table.FindRow(value) >= 0)
                    continue;
                Add(Tr.T("CHECK.NOT_IN_FILE", ("column", column),
                         ("value", value.ToString(CultureInfo.InvariantCulture)),
                         ("file", file)));
            }

            for (int effect = 1; effect <= SpellRecord.EFFECT_COUNT; ++effect)
                CheckEffect(spells, row, effect, Add);
        }

        return problems;
    }

    private static void CheckEffect(DbcTable spells, int row, int effect, Action<string> add)
    {
        uint type = Raw(spells, row, "Effect_" + effect);
        uint aura = Raw(spells, row, "EffectAura_" + effect);
        uint trigger = Raw(spells, row, "EffectTriggerSpell_" + effect);
        uint period = Raw(spells, row, "EffectAuraPeriod_" + effect);
        string name = Tr.T("CHECK.EFFECT", ("effect", effect));
        if (type == APPLY_AURA && aura == 0)
            add(Tr.T("CHECK.NO_AURA", ("effect", name)));
        if (aura != 0 && !AuraEffects.Contains(type))
            add(Tr.T("CHECK.AURA_IGNORED", ("effect", name), ("aura", aura), ("type", type)));
        if (AuraEffects.Contains(type) && PeriodicAuras.Contains(aura) && period == 0)
            add(Tr.T("CHECK.NO_PERIOD", ("effect", name)));
        if (AuraEffects.Contains(type) && aura == PROC_TRIGGER_SPELL && trigger == 0)
            add(Tr.T("CHECK.NO_TRIGGER", ("effect", name)));
        if (trigger != 0 && spells.FindRow(trigger) < 0)
            add(Tr.T("CHECK.TRIGGER_MISSING", ("effect", name), ("spell", trigger)));
        if (type == 0 && (aura != 0 || trigger != 0))
            add(Tr.T("CHECK.NO_EFFECT", ("effect", name)));
    }

    private static uint Raw(DbcTable spells, int row, string column)
    {
        int index = spells.Definition.IndexOf(column);
        return index < 0 ? 0 : spells.GetRaw(row, index);
    }
}

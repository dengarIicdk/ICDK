using Wibe.Core.Sets;
using Xunit;

namespace Wibe.Tests;

/// <summary>
/// Полка «Arcana и личности». Раньше арканы с заменой модели героя (Entity = true)
/// выпадали из полки — из 11 аркан в игре показывались только личности.
/// </summary>
public sealed class CosmeticShelvesTests
{
    private static SetItemDto Item(int id, string rarity, string slot, bool entity = false, bool persona = false) =>
        new(id, "item " + id, rarity, "models/x.vmdl", string.Empty, null, entity, persona, slot);

    [Theory]
    [InlineData(19090, "hero_base")]   // Drow Ranger — Dread Retribution
    [InlineData(5957, "hero_base")]    // Terrorblade — Fractal Horns
    [InlineData(6996, "hero_base")]    // Nevermore — Demon Eater
    [InlineData(5810, "hero_base")]    // Legion Commander — Blades of Voth Domosh
    [InlineData(7756, "hero_base")]    // Pudge — Feast of Abscession
    [InlineData(9050, "hero_base")]    // Monkey King — Great Sage's Reckoning
    [InlineData(9059, "hero_base")]    // Juggernaut — Bladeform Legacy
    [InlineData(12692, "hero_base")]   // Earthshaker — Planetfall
    [InlineData(13670, "hero_base")]   // Ogre Magi — Flockheart's Gamble
    [InlineData(13806, "hero_base")]   // Windranger — Compass of the Rising Gale
    [InlineData(37143, "hero_base")]   // Tidehunter — Maw of the Megalodon
    public void Arcana_with_entity_model_stays_on_the_shelf(int id, string slot) =>
        Assert.True(HeroSetService.IsArcana(Item(id, "arcana", slot, entity: true)));

    [Fact]
    public void Arcana_in_a_non_wearable_slot_stays_out()
    {
        Assert.False(HeroSetService.IsArcana(Item(1, "rarity_arcana", "ability")));
        Assert.False(HeroSetService.IsArcana(Item(2, "arcana", "ward")));
        Assert.False(HeroSetService.IsArcana(Item(3, "immortal", "head", entity: true)));
    }

    [Fact]
    public void Personas_are_recognised_by_slot_and_flag()
    {
        Assert.True(HeroSetService.IsPersona(Item(13042, "legendary", "persona_selector"), "body"));
        Assert.True(HeroSetService.IsPersona(Item(683, string.Empty, "persona_selector"), "persona"));
        Assert.False(HeroSetService.IsPersona(Item(684, "immortal", "head"), "head"));
    }
}

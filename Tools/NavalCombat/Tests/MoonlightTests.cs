using NavalCombatCore;
using YYZ;

namespace NavalCombat.Tests;

public sealed class MoonlightTests
{
    static readonly LatLon BattleLocation = new(35, 130);
    static DateTime At(int hour) => new(1894, 9, 17, hour, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void MoonRisesDuringAnAlreadyDarkBattle()
    {
        var state = new ScenarioState { Moonlight = MoonlightMode.Automatic, dateTime = At(10) };
        Assert.Equal(DayNightLevel.Night, state.GetSunPosition(BattleLocation).GetDayNightLevel());
        var before = state.GetMoonState(BattleLocation);
        Assert.InRange(before.LitFraction, .9, 1);
        Assert.True(before.AltitudeDeg < 0);
        Assert.Equal(0, before.Strength);
        Assert.False(state.HasMoonlightAt(BattleLocation));

        state.dateTime = At(12);
        var after = state.GetMoonState(BattleLocation);
        Assert.True(after.AltitudeDeg > 15);
        Assert.True(state.HasMoonlightAt(BattleLocation));
        state.visibility = VisibilityDescription.DenseFog;
        Assert.True(state.GetMoonState(BattleLocation).Strength < after.Strength);
        Assert.False(state.HasMoonlightAt(BattleLocation));
        state.dateTime = At(10);
        Assert.Equal(before.LitFraction, state.GetMoonState(BattleLocation).LitFraction);
    }

    [Theory]
    [InlineData(true, MoonlightMode.Moonlit)]
    [InlineData(false, MoonlightMode.Moonless)]
    public void LegacyScenarioAndExplicitOverridesSurviveLoading(bool value, MoonlightMode expected)
    {
        var state = XmlUtils.FromXML<ScenarioState>("<ScenarioState><hasMoonlight>" +
            value.ToString().ToLowerInvariant() + "</hasMoonlight></ScenarioState>");
        Assert.Equal(expected, state.Moonlight);
        Assert.Equal(value, state.HasMoonlightAt(BattleLocation));
        foreach (var mode in Enum.GetValues<MoonlightMode>())
        {
            state.Moonlight = mode;
            Assert.Equal(mode, XmlUtils.FromXML<ScenarioState>(XmlUtils.ToXML(state)).Moonlight);
        }
    }

    [Fact]
    public void FireControlUsesLocalMoonlightAtTheTarget()
    {
        var game = ScenarioFixture.LoadSession().GameState;
        var target = game.shipLogs.First();
        target.position = BattleLocation.Clone();
        game.scenarioState.Moonlight = MoonlightMode.Automatic;
        game.scenarioState.visibility = VisibilityDescription.ExceptionallyClear;
        bool Moonlit(int hour)
        {
            game.scenarioState.dateTime = At(hour);
            using var context = GunneryFireContext.Begin();
            return context.GetOrCalculateTargetIlluminationSupplementary(target).targetHasMoonlight;
        }
        Assert.False(Moonlit(10));
        Assert.True(Moonlit(12));
    }
}

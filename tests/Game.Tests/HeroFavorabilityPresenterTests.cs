using Game.Core.Model;
using Game.Presentation.Hero;

namespace Game.Tests;

public sealed class HeroFavorabilityPresenterTests
{
    [Fact]
    public void Build_ShowsOnlyRecordedTargets()
    {
        var adventure = new AdventureState();
        adventure.ChangeFavorability(10);
        adventure.ChangeFavorability("沈南笙", 5);
        var heroineDefinition = TestContentFactory.CreateCharacterDefinition("女主");
        var heroine = TestContentFactory.CreateCharacterInstance("女主", heroineDefinition);
        heroine.Name = "铃兰";
        var party = new Party();
        party.AddFollower(heroine);
        var repository = TestContentFactory.CreateRepository(
            characters:
            [
                heroineDefinition,
                TestContentFactory.CreateCharacterDefinition("沈南笙"),
                TestContentFactory.CreateCharacterDefinition("林晚潮"),
            ]);

        var result = HeroFavorabilityPresenter.Build(adventure, party, repository);

        Assert.Collection(
            result,
            heroine =>
            {
                Assert.Equal("女主", heroine.TargetId);
                Assert.Equal("铃兰", heroine.DisplayName);
                Assert.Equal(60, heroine.Value);
            },
            companion =>
            {
                Assert.Equal("沈南笙", companion.TargetId);
                Assert.Equal("沈南笙", companion.DisplayName);
                Assert.Equal(55, companion.Value);
            });
    }

    [Fact]
    public void Build_DoesNotShowUnrecordedHeroine()
    {
        var result = HeroFavorabilityPresenter.Build(
            new AdventureState(),
            new Party(),
            TestContentFactory.CreateRepository(
                characters: [TestContentFactory.CreateCharacterDefinition("女主")]));

        Assert.Empty(result);
    }

    [Fact]
    public void Build_UsesRosterNameBeforeDefinitionName()
    {
        var adventure = new AdventureState();
        adventure.ChangeFavorability("沈南笙", 5);
        var definition = TestContentFactory.CreateCharacterDefinition("沈南笙");
        var character = TestContentFactory.CreateCharacterInstance("沈南笙", definition);
        character.Name = "阿笙";
        var party = new Party();
        party.AddReserve(character);
        var repository = TestContentFactory.CreateRepository(characters: [definition]);

        var result = HeroFavorabilityPresenter.Build(adventure, party, repository);

        Assert.Equal("阿笙", result[0].DisplayName);
    }

    [Fact]
    public void Build_OrdersAdditionalTargetsByStableIdAndFallsBackToId()
    {
        var adventure = new AdventureState();
        adventure.ChangeFavorability("陶栖月", 3);
        adventure.ChangeFavorability("林晚潮", -5);

        var result = HeroFavorabilityPresenter.Build(
            adventure,
            new Party(),
            TestContentFactory.CreateRepository());

        Assert.Equal(["林晚潮", "陶栖月"], result.Select(static item => item.TargetId));
        Assert.Equal(["林晚潮", "陶栖月"], result.Select(static item => item.DisplayName));
    }
}

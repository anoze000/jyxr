using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;
using Game.Expressions;
using Game.StoryDsl;

namespace Game.Tests;

public sealed class ScopedStateTests
{
    private static GameSession Create(int version = 1, string restore = "reject")
    {
        var repository = TestContentFactory.CreateRepository(
            characters: [TestContentFactory.CreateCharacterDefinition("actor")],
            storyScripts: [StoryCompiler.Compile("""
                # claim
                if state_get('river:round') == 0
                  state_number('river:round', 1)
                  change_silver(3)
                if state_get('river:profile') == 0
                  state_number('river:profile', 1)
                  change_silver(7)
                """)]);
        var manifest = new ModManifest("river", "River", "1", ModType.Game, SaveImpact.Structural, Dependencies: [])
        {
            Capabilities = [new("state.scoped", "1.0")],
            States = new[] { "round", "save", "preference", "profile", "session", "challenge", "battle", "action", "hit" }
                .Select(s => new ModStateDeclaration(s, s, "int", JsonSerializer.SerializeToElement(0),
                    s is "round" or "profile" ? "story" : "rule", version, restore)).ToArray(),
        };
        var mod = new ModContext(new ProjectDataRoot(AppContext.BaseDirectory), manifest.Id, manifest);
        return new GameSession(new GameState(), repository,
            config: new GameConfig { InitialPartyCharacterIds = ["actor"] }, capabilities: new ModLoadout(mod, []).Capabilities);
    }

    private static SaveGame RoundTrip(GameSession session) => JsonSerializer.Deserialize<SaveGame>(
        JsonSerializer.Serialize(session.SaveGameService.CreateSave(), GameJson.Default), GameJson.Default)!;

    [Fact]
    public async Task RewardFollowsRoundWhileUnlockFollowsProfile()
    {
        var s = Create();
        var first = RoundTrip(s);
        await s.StoryService.ExecuteAsync("claim");
        s.ModState.SetRule("river:save", ExpressionValue.FromNumber(4));
        var second = RoundTrip(s);
        s.SaveGameService.LoadSave(first);
        Assert.Equal(0, s.ModState.Read("river:round").Number);
        Assert.Equal(1, s.ModState.Read("river:profile").Number);
        s.SaveGameService.LoadSave(second);
        await s.StoryService.ExecuteAsync("claim");
        Assert.Equal(10, s.State.Currency.Silver);
        s.SessionFlowService.StartNextRound();
        await s.StoryService.ExecuteAsync("claim");
        Assert.Equal(103, s.State.Currency.Silver);
        Assert.Equal(4, s.ModState.Read("river:save").Number);
        var fresh = Create();
        fresh.ProfileService.LoadProfile(s.ProfileService.CreateProfileRecord());
        Assert.Equal(1, fresh.ModState.Read("river:profile").Number);
        Assert.Equal(0, fresh.ModState.Read("river:save").Number);
    }

    [Fact]
    public void WindowDisposalAfterLoadCannotCloseNewBattle()
    {
        var s = Create();
        var state = s.ModState;
        var slot = RoundTrip(s);
        state.SetRule("river:session", ExpressionValue.FromNumber(5));
        using var trial = state.Enter("challenge");
        using var oldBattle = state.Enter("battle");
        state.SetRule("river:battle", ExpressionValue.FromNumber(2));
        var lease = state.BattleWindows!;
        using (lease.EnterAction())
        using (lease.EnterHit())
        {
            state.SetRule("river:hit", ExpressionValue.FromNumber(8));
            using (lease.EnterHit())
            {
                Assert.Equal(0, state.Read("river:hit").Number);
                state.SetRule("river:hit", ExpressionValue.FromNumber(3));
            }
            Assert.Equal(8, state.Read("river:hit").Number);
        }
        using (state.Enter("action"))
        using (state.Enter("hit"))
            state.SetRule("river:hit", ExpressionValue.FromNumber(1));
        Assert.Throws<InvalidOperationException>(() => state.Read("river:hit"));
        Assert.Null(RoundTrip(s).ModValues);
        s.SaveGameService.LoadSave(slot);
        using (state.Enter("battle"))
        {
            oldBattle!.Dispose();
            Assert.Null(lease.EnterAction());
            Assert.Equal(0, state.Read("river:battle").Number);
        }
        Assert.Throws<InvalidOperationException>(() => state.Read("river:battle"));
        Assert.Equal(5, state.Read("river:session").Number);
    }

    [Fact]
    public void IncompatibleOrRepeatedRecordLeavesCurrentSessionIntact()
    {
        var s = Create();
        s.ModState.SetRule("river:save", ExpressionValue.FromNumber(2));
        var save = RoundTrip(s);
        var value = Assert.Single(save.ModValues!);
        var state = s.State;
        foreach (var bad in new[] { save with { ModValues = [value, value] },
                     save with { ModValues = [value with { Version = 3 }] },
                     save with { ModValues = [value with { Value = JsonSerializer.SerializeToElement("2") }] } })
            Assert.Throws<InvalidDataException>(() => s.SaveGameService.LoadSave(bad));
        Assert.Same(state, s.State);
        Assert.Equal(0, s.Generation);
        Assert.Equal(2, s.ModState.Read("river:save").Number);
        var fresh = Create(2, "reset");
        fresh.SaveGameService.LoadSave(save);
        Assert.Equal(0, fresh.ModState.Read("river:save").Number);
    }

    [Fact]
    public void PreferencesPersistOutsideProfileAndRetiredGenerationCannotWrite()
    {
        var old = Create();
        IReadOnlyList<ModValueRecord>? prefs = null;
        old.ModState.BindPreferences(null, p => prefs = p);
        Assert.Equal(0, old.ModState.Read("river:preference").Number);
        Assert.Null(prefs);
        old.ModState.SetRule("river:preference", ExpressionValue.FromNumber(2));
        Assert.Null(old.Profile.ModValues);
        var next = Create();
        next.ModState.BindPreferences(prefs, _ => throw new InvalidOperationException());
        old.Retire();
        Assert.Throws<InvalidOperationException>(() => old.ModState.SetRule("river:preference", ExpressionValue.FromNumber(3)));
        Assert.Equal(2, next.ModState.Read("river:preference").Number);
    }
}

using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Core.Tests;

public class GuideTests
{
    static GuideStepDefinition Step(string id, string goal, int order = 0, GuideStepKind kind = GuideStepKind.Try) => new(
        id, "chip", goal, kind, order, _ => id, _ => "", "circle", _ => true, null, null, null, null);

    static readonly GuideStepDefinition[] Steps =
    [
        Step("tidy.scan", GuideGoals.Tidy),
        Step("files.b", GuideGoals.Files, 1),
        Step("files.a", GuideGoals.Files, 0),
        Step("core.open", GuideGoals.Basics),
        Step("dictation.on", GuideGoals.Dictation, kind: GuideStepKind.Setup)
    ];

    static IReadOnlyList<GuideStepState> Arrange(IReadOnlyList<string>? picked, string[]? kept = null, Func<GuideStepDefinition, bool>? check = null)
        => GuideService.Arrange(Steps, picked, (kept ?? []).ToHashSet(), check ?? (_ => false));

    [Fact]
    public void TheBasicsShowEvenWithNothingPicked()
        => Assert.Equal(["core.open"], Arrange([]).Select(s => s.Step.Id));

    [Fact]
    public void PickedGoalsFollowTheBasicsInThePickersOrderEachInItsOwnOrder()
        => Assert.Equal(["core.open", "files.a", "files.b", "tidy.scan"], Arrange([GuideGoals.Tidy, GuideGoals.Files]).Select(s => s.Step.Id));

    [Fact]
    public void ATryStepIsDoneOnceKeptEvenIfItsCheckSaysNo()
        => Assert.True(Arrange([GuideGoals.Files], kept: ["files.a"]).Single(s => s.Step.Id == "files.a").Done);

    [Fact]
    public void ATryStepIsDoneWhenItsCheckSaysSo()
        => Assert.True(Arrange([GuideGoals.Tidy], check: s => s.Id == "tidy.scan").Single(s => s.Step.Id == "tidy.scan").Done);

    [Fact]
    public void ASetupStepGoesOnlyByItsCheckSoOneUndoneShowsAgain()
    {
        Assert.False(Arrange([GuideGoals.Dictation], kept: ["dictation.on"]).Single(s => s.Step.Id == "dictation.on").Done);
        Assert.True(Arrange([GuideGoals.Dictation], check: _ => true).Single(s => s.Step.Id == "dictation.on").Done);
    }

    [Fact]
    public void AGoalNotOfferedIsNeverShown()
        => Assert.DoesNotContain(Arrange(["something-else"]), s => s.Step.GoalId == "something-else");
}

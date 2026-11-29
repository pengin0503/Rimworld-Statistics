namespace RimworldStatistics.Core.Tests;

/// <summary>Regression coverage for #448: the hidden-trace notice with a day range and a text search.</summary>
public sealed class NeonCoreStats448Tests
{
    private static ChronicleFilterableUndatedTrace<string>[] Traces() =>
    [
        new(new ChronicleUndatedTrace("u1", EndingType.Ship, ChronicleEvidenceSource.SeededTrace), "宇宙船発射", "ship"),
        new(new ChronicleUndatedTrace("u2", EndingType.RoyalAscent, ChronicleEvidenceSource.SaveTrace), "王室昇叙 Royal ascent", "royal"),
    ];

    private static ChronicleFilterResult<string, string> Apply(string search, string start, string end)
        => ColonyChronicleFilter.Apply(
            Array.Empty<ChronicleFilterableEntry<string>>(), Traces(),
            ChronicleFilterQuery.Create(ChronicleKindFilter.All, search, start, end));

    [Theory]
    [InlineData("宇宙船", 1)]
    [InlineData("ROYAL", 1)]
    [InlineData("not-a-trace", 0)]
    [InlineData("  ", 2)]
    public void DayRangeWithSearch_CountsOnlyTheMatchingHiddenTraces(string search, int expected)
    {
        var result = Apply(search, "1", "10");
        Assert.Empty(result.UndatedTraces);
        Assert.Equal(expected, result.HiddenUndatedTraceCountByDayRange);
    }

    [Fact]
    public void DayRangeWithoutSearch_StillCountsAllHiddenTraces()
    {
        Assert.Equal(2, Apply("", "1", "10").HiddenUndatedTraceCountByDayRange);
    }

    [Fact]
    public void ReversedInput_UsesTheDocumentedAutoSwapInsteadOfTheDeadReversedRangeStatus()
    {
        var range = ChronicleDayRange.Parse("5", "1");
        Assert.Equal(ChronicleDayRangeStatus.Valid, range.Status);
        Assert.True(range.WasReversed);
        Assert.NotEqual(ChronicleDayRangeStatus.ReversedRange, range.Status);
    }
}

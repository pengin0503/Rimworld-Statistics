using RimworldStatistics.Core.Tests.Fixtures;

namespace RimworldStatistics.Core.Tests;

/// <summary>Regression tests for #434 (ImportEngine counting and completion bookkeeping).</summary>
public sealed class NeonRecording434Tests
{
    private static readonly DateTime Stamp = new(2025, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    private sealed class SyncProgress(Action<ImportProgress> onReport) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value) => onReport(value);
    }

    private sealed class FixedClock(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc);
    }

    private static byte[] Save(string seed) => new SaveXmlBuilder().Minimal().World(seed: seed, prv: 1).Build();

    private static void Write(TempDir dir, string name, byte[] bytes, DateTime? time = null)
    {
        File.WriteAllBytes(dir.File(name), bytes);
        File.SetLastWriteTimeUtc(dir.File(name), time ?? Stamp);
    }

    [Fact]
    public void Run_ErrorObservationWithFailingCommit_CountsFailedOnlyOnce()
    {
        using var saves = new TempDir();
        using var store = new TempDir();
        Write(saves, "a.rws", Save("a"));
        var session = new ProfileSession(new ProfileStore(store.Path), () => Stamp);
        // An error observation still goes through Commit, which touches the numeric observations.
        // Corrupt that collection so the commit throws after Failed was counted in the loop.
        var reader = new SaveReader
        {
            ReadAttemptForTests = (_, _) => new SaveReadResult(
                new SaveObservation
                {
                    FileName = "a.rws", Status = ObservationStatus.Error, ReaderVersion = SaveReader.Version,
                },
                new MetricObservation { Source = MetricObservationSource.SaveFile, Key = "metrics" }),
        };
        session.Mutate(p => p.MetricObservations = null!, SaveMode.None);

        var result = new ImportEngine(reader, readAhead: 1).Run(saves.Path, session, null, TestContext.Current.CancellationToken);

        Assert.Equal((1, 1), (result.Read, result.Failed));
        Assert.Equal(1, session.Read(p => p.SaveObservations.Count(o => o.Status == ObservationStatus.Error)));
    }

    [Fact]
    public void Run_UsesInjectedTimeProviderForLastScanUtc()
    {
        using var saves = new TempDir();
        using var store = new TempDir();
        Write(saves, "a.rws", Save("a"));
        var session = new ProfileSession(new ProfileStore(store.Path), () => Stamp);
        var expected = new DateTime(2031, 3, 4, 5, 6, 7, DateTimeKind.Utc);

        new ImportEngine(new SaveReader(), readAhead: 1, new FixedClock(expected))
            .Run(saves.Path, session, null, TestContext.Current.CancellationToken);

        Assert.Equal(expected, session.Read(p => p.ImportState.LastScanUtc));
    }

    [Fact]
    public void Run_Cancelled_DoesNotInvalidateCachedView()
    {
        using var saves = new TempDir();
        using var store = new TempDir();
        for (var i = 0; i < 6; i++)
            Write(saves, $"s{i:00}.rws", Save("seed-" + i));
        var session = new ProfileSession(new ProfileStore(store.Path), () => Stamp);
        StatsView? cached = null;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var progress = new SyncProgress(p =>
        {
            if (p.Done == 3 && cached is null)
            {
                cached = session.GetView(new StatsOptions());
                cts.Cancel();
            }
        });

        var result = new ImportEngine(new SaveReader(), readAhead: 1)
            .Run(saves.Path, session, progress, cts.Token);

        Assert.True(result.Cancelled);
        Assert.NotNull(cached);
        Assert.Same(cached, session.GetView(new StatsOptions()));
        Assert.Null(session.Read(p => p.ImportState.LastScanUtc));
    }

    [Fact]
    public void RunSingle_KeepsFullScanTimestampAndCachedView()
    {
        using var saves = new TempDir();
        using var store = new TempDir();
        Write(saves, "a.rws", Save("a"));
        Write(saves, "b.rws", Save("b"));
        var session = new ProfileSession(new ProfileStore(store.Path), () => Stamp);
        var clock = new FixedClock(new DateTime(2031, 3, 4, 5, 6, 7, DateTimeKind.Utc));
        var engine = new ImportEngine(new SaveReader(), readAhead: 1, clock);
        Assert.Equal(2, engine.Run(saves.Path, session, null, TestContext.Current.CancellationToken).Read);
        var cached = session.GetView(new StatsOptions());

        // Re-reading identical bytes is a no-op forced re-check: no profile change, so no view invalidation.
        var result = engine.RunSingle(saves.Path, "a.rws", session, null, TestContext.Current.CancellationToken);

        Assert.Equal((1, 0, 1), (result.Read, result.Failed, result.Unchanged));
        Assert.Equal(clock.GetUtcNow().UtcDateTime, session.Read(p => p.ImportState.LastScanUtc));
        Assert.Same(cached, session.GetView(new StatsOptions()));
    }
}

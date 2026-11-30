using System.Globalization;
using System.Security.Cryptography;

namespace RimworldStatistics.Core.Tests.Common;

/// <summary>Shape of a generated profile. The seed and every tick/id are fixed, so the same shape always yields the same bytes.</summary>
internal sealed record SyntheticProfileShape(int Colonies, int SavesPerColony, int MetricsPerColony, uint Seed)
{
    public int Checkpoints => Colonies * SavesPerColony;

    public int Events => Checkpoints * MetricsPerColony;

    /// <summary>Normal CI: enough colonies and saves to cover the paths, still a few seconds on a runner.</summary>
    public static SyntheticProfileShape Ci => new(16, 24, 4, 0x52575331u);

    /// <summary>Opt-in with RWS_LARGE_SYNTHETIC_BENCH=1: a genuinely large profile, run like the weekly benchmark jobs.</summary>
    public static SyntheticProfileShape Large => new(96, 120, 8, 0x52575332u);
}

/// <summary>One deterministic synthetic profile and the facts a smoke test can assert without re-deriving them.</summary>
internal sealed record SyntheticProfile(
    Profile Profile,
    IReadOnlyList<TestColony> Colonies,
    IReadOnlyList<ModMetricDescriptor> Metrics,
    string Fingerprint,
    int SerializedBytes,
    SyntheticProfileShape Shape);

/// <summary>
/// Builds a large multi-colony profile with only Core APIs and fixed inputs: no game installation, no wall clock, no
/// ambient randomness. Every colony plays its own chain of saved checkpoints; each checkpoint records every metric with
/// breakdown keys from the generator's own sequence. The same shape always produces the same serialized profile.
/// </summary>
internal static class SyntheticProfileGenerator
{
    public static SyntheticProfile Generate(SyntheticProfileShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (shape.Colonies < 1 || shape.SavesPerColony < 1 || shape.MetricsPerColony < 1)
            throw new ArgumentOutOfRangeException(nameof(shape), "colony, save and metric counts must be positive");

        var metrics = Enumerable.Range(0, shape.MetricsPerColony)
            .Select(i => TestShapes.CounterMetric("synth" + i.ToString("D2", CultureInfo.InvariantCulture), breakdown: i % 2 == 0))
            .ToArray();
        var families = metrics.Select(TestShapes.FamilyOf).ToArray();
        var profile = new TestProfile().Remember(metrics);
        var colonies = new List<TestColony>(shape.Colonies);
        var random = new Xorshift(shape.Seed);

        for (var colonyIndex = 0; colonyIndex < shape.Colonies; colonyIndex++)
        {
            var colony = new TestColony("synth-" + colonyIndex.ToString("D3", CultureInfo.InvariantCulture));
            colonies.Add(colony);
            profile.Played(colony, shape.SavesPerColony * (colonyIndex + 1) * 600);

            var session = GameSession.NewGame(colony, families);
            for (var save = 1; save <= shape.SavesPerColony; save++)
            {
                foreach (var metric in metrics)
                {
                    var def = "D" + (random.Next() % 13).ToString(CultureInfo.InvariantCulture);
                    var amount = 1L + random.Next() % 5;
                    session.Record(metric, amount, TestShapes.DefKey(def));
                }
                var tick = (colonyIndex * shape.SavesPerColony + save) * 600;
                var id = "synth-" + colonyIndex.ToString("D3", CultureInfo.InvariantCulture)
                    + "-" + save.ToString("D4", CultureInfo.InvariantCulture);
                profile.Import(session.Save(tick, id));
            }
        }

        var bytes = ProfileJson.SerializeToUtf8Bytes(profile.Profile);
        return new SyntheticProfile(profile.Profile, colonies, metrics, Fingerprint(bytes), bytes.Length, shape);
    }

    public static string Fingerprint(byte[] utf8) => Convert.ToHexString(SHA256.HashData(utf8));

    /// <summary>xorshift32: a tiny generator with a fixed period, independent of the machine and of <see cref="Random"/>.</summary>
    private struct Xorshift
    {
        private uint _state;

        public Xorshift(uint seed) => _state = seed == 0 ? 0x9E3779B9u : seed;

        public uint Next()
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return _state;
        }
    }
}

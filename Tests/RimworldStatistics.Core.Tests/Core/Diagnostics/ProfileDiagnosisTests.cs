using System.Text.Json;
using RimworldStatistics.Core.Tests.Fixtures;

namespace RimworldStatistics.Core.Tests.Diagnostics;

public sealed class ProfileDiagnosisTests
{
    private static readonly IReadOnlySet<string> InstalledMods =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "example.mod" };

    [Fact]
    public void HealthyProfile_ProducesNoFindings()
    {
        var result = ProfileDiagnosis.Diagnose(TestProfileBuilders.DiagnosisProfile(), InstalledMods);

        Assert.True(result.Ok);
        Assert.Empty(result.Findings);
    }

    [Fact]
    public void EmptyAndNullCollections_AreTolerated()
    {
        var profile = new Profile
        {
            MetricObservations = null!,
            ModMetricDescriptors = null!,
            ColonyKeys = null!,
            EndingEvents = null!,
        };

        Assert.True(ProfileDiagnosis.Diagnose(profile, InstalledMods).Ok);
    }

    [Fact]
    public void QuarantinedObservation_YieldsQuarantinedObservationWarning()
    {
        var profile = TestProfileBuilders.DiagnosisProfile();
        profile.MetricObservations[2].Quarantined = JsonDocument.Parse("{\"broken\":true}").RootElement.Clone();

        var finding = AssertSingle(profile, ProfileDiagnosisCode.QuarantinedObservation, ProfileFindingSeverity.Warning);

        Assert.Equal("RWS-D2001", finding.CodeText);
        Assert.Equal("metricObservations", finding.Subject);
    }

    [Fact]
    public void QuarantinedMetricEntry_YieldsQuarantinedMetricEntryWarning()
    {
        var profile = TestProfileBuilders.DiagnosisProfile();
        profile.MetricObservations[2].Metrics["mod.example.mod.production.widgets"].Quarantined =
            JsonDocument.Parse("{\"broken\":true}").RootElement.Clone();

        var finding = AssertSingle(profile, ProfileDiagnosisCode.QuarantinedMetricEntry, ProfileFindingSeverity.Warning);

        Assert.Equal("RWS-D2002", finding.CodeText);
        Assert.Equal("metrics", finding.Subject);
    }

    [Fact]
    public void DuplicateObservationIdentity_YieldsDuplicateObservationKeyError()
    {
        var profile = TestProfileBuilders.DiagnosisProfile();
        profile.MetricObservations.Add(TestProfileBuilders.Checkpoint("cp-2", "cp-1", "campaign-1", 3000));

        var finding = AssertSingle(profile, ProfileDiagnosisCode.DuplicateObservationKey, ProfileFindingSeverity.Error);

        Assert.Equal("RWS-D2003", finding.CodeText);
        Assert.Equal(1, finding.Count);
        Assert.Contains("cp-2", finding.Subject, StringComparison.Ordinal);
    }

    [Fact]
    public void BuiltInModMetricWithoutDescriptor_IsNotReportedAsOrphaned()
    {
        // DBH metrics are in the shipped catalog but their descriptors are not persisted into the profile.
        var profile = new Profile();
        var snapshot = TestProfileBuilders.SaveSnapshotMetrics(DbhStatistics.FixturesByDef, "campaign-1", 100);
        snapshot.Metrics[DbhStatistics.FixturesByDef] = MetricEntry.Of(1, new MetricValue
        {
            Coverage = MetricCoverage.SnapshotOnly,
            IntegerValue = 3,
        });
        profile.MetricObservations.Add(snapshot);

        Assert.True(ProfileDiagnosis.Diagnose(profile, null).Ok);
    }

    [Fact]
    public void ModMetricWithoutDescriptor_YieldsMissingModDescriptorWarning()
    {
        var profile = TestProfileBuilders.DiagnosisProfile();
        profile.ModMetricDescriptors.Clear();

        // The catalog is gone while the numeric data remains: the stored reference can no longer be interpreted.
        var finding = AssertSingle(profile, ProfileDiagnosisCode.MissingModDescriptor, ProfileFindingSeverity.Warning, null);

        Assert.Equal("RWS-D2004", finding.CodeText);
        Assert.Equal("mod.example.mod.production.widgets", finding.Subject);
    }

    [Fact]
    public void DescriptorOfUninstalledMod_YieldsOrphanedModDescriptorInfo()
    {
        var profile = TestProfileBuilders.DiagnosisProfile();
        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "other.mod" };

        var finding = AssertSingle(profile, ProfileDiagnosisCode.OrphanedModDescriptor, ProfileFindingSeverity.Info, installed);

        Assert.Equal("RWS-D2005", finding.CodeText);
        Assert.Equal("owner:example.mod", finding.Subject);
        Assert.True(ProfileDiagnosis.Diagnose(profile, InstalledMods).Ok);
    }

    [Fact]
    public void ExplicitlyEmptyInstalledInventory_OrphansEveryDescriptor()
    {
        var profile = TestProfileBuilders.DiagnosisProfile();

        var finding = AssertSingle(profile, ProfileDiagnosisCode.OrphanedModDescriptor,
            ProfileFindingSeverity.Info, new HashSet<string>(StringComparer.Ordinal));

        Assert.Equal(1, finding.Count);
    }

    [Fact]
    public void DescriptorWithNullKeyFields_DoesNotThrowAndYieldsMissingModDescriptor()
    {
        var profile = TestProfileBuilders.DiagnosisProfile();
        profile.ModMetricDescriptors[0] = profile.ModMetricDescriptors[0] with
        {
            OwnerPackageId = null!,
            FamilyId = null!,
            MetricName = null!,
        };

        // Damaged JSON can produce nulls in non-nullable key fields. Diagnosis tolerates it: the unusable
        // descriptor is not counted as a present key, so the stored mod.* metric is reported as missing.
        var result = ProfileDiagnosis.Diagnose(profile, InstalledMods);

        var finding = Assert.Single(result.Findings);
        Assert.False(result.Ok);
        Assert.Equal(ProfileDiagnosisCode.MissingModDescriptor, finding.Code);
        Assert.Equal(ProfileFindingSeverity.Warning, finding.Severity);
        Assert.Equal("mod.example.mod.production.widgets", finding.Subject);
    }

    [Fact]
    public void DuplicateColonyKey_YieldsDuplicateColonyKeyWarning()
    {
        var profile = TestProfileBuilders.DiagnosisProfile();
        profile.ColonyKeys.Add(new ColonyKeyEntry { Key = "fp:abc", FingerprintHash = "abc" });

        var finding = AssertSingle(profile, ProfileDiagnosisCode.DuplicateColonyKey, ProfileFindingSeverity.Warning);

        Assert.Equal("RWS-D2006", finding.CodeText);
        Assert.Equal("fp:abc", finding.Subject);
        Assert.Equal(1, finding.Count);
    }

    [Fact]
    public void DuplicateEnding_YieldsDuplicateEndingWarning()
    {
        var profile = TestProfileBuilders.DiagnosisProfile();
        profile.EndingEvents.Add(new EndingEvent
        {
            CampaignId = "campaign-1",
            Type = EndingType.Ship,
            Ordinal = 0,
            Source = EndingSource.Live,
        });

        var finding = AssertSingle(profile, ProfileDiagnosisCode.DuplicateEnding, ProfileFindingSeverity.Warning);

        Assert.Equal("RWS-D2007", finding.CodeText);
        Assert.Equal(1, finding.Count);
        Assert.Contains("campaign-1", finding.Subject, StringComparison.Ordinal);
    }

    [Fact]
    public void ZeroCompactedObservationCount_YieldsInvalidCompactionCountWarning()
    {
        var profile = TestProfileBuilders.DiagnosisProfile();
        profile.MetricObservations[2].CompactedObservationCount = 0;

        var finding = AssertSingle(profile, ProfileDiagnosisCode.InvalidCompactionCount, ProfileFindingSeverity.Warning);

        Assert.Equal("RWS-D2008", finding.CodeText);
        Assert.Equal("CompactedObservationCount:ColonistsKilled", finding.Subject);
    }

    [Fact]
    public void ZeroCompactedSampleCount_YieldsInvalidCompactionCountWarning()
    {
        var profile = TestProfileBuilders.DiagnosisProfile();
        profile.MetricObservations[2].CompactedSampleCounts!["ColonistsKilled"] = 0;

        var finding = AssertSingle(profile, ProfileDiagnosisCode.InvalidCompactionCount, ProfileFindingSeverity.Warning);

        Assert.Equal("CompactedSampleCounts:ColonistsKilled", finding.Subject);
    }

    [Fact]
    public void FindingsAreOrderedByCodeRegardlessOfMutationOrder()
    {
        var first = TestProfileBuilders.DiagnosisProfile();
        first.ModMetricDescriptors.Clear();
        first.ColonyKeys.Add(new ColonyKeyEntry { Key = "fp:abc" });

        var second = TestProfileBuilders.DiagnosisProfile();
        second.ColonyKeys.Add(new ColonyKeyEntry { Key = "fp:abc" });
        second.ModMetricDescriptors.Clear();

        var a = ProfileDiagnosis.Diagnose(first, null).Findings;
        var b = ProfileDiagnosis.Diagnose(second, null).Findings;

        Assert.Equal(new[] { ProfileDiagnosisCode.MissingModDescriptor, ProfileDiagnosisCode.DuplicateColonyKey },
            a.Select(f => f.Code));
        Assert.Equal(a.Select(f => (f.Code, f.Severity, f.Subject, f.Count)),
            b.Select(f => (f.Code, f.Severity, f.Subject, f.Count)));
    }

    [Fact]
    public void DiagnosisDoesNotMutateTheProfile()
    {
        var profile = TestProfileBuilders.DiagnosisProfile();
        profile.ModMetricDescriptors.Clear();
        profile.ColonyKeys.Add(new ColonyKeyEntry { Key = "fp:abc" });
        var before = ProfileJson.Serialize(profile);

        ProfileDiagnosis.Diagnose(profile, InstalledMods);

        Assert.Equal(before, ProfileJson.Serialize(profile));
    }

    [Fact]
    public void CodesAreStableUniqueAndFormatted()
    {
        var codes = Enum.GetValues<ProfileDiagnosisCode>().Where(c => c != ProfileDiagnosisCode.None).ToArray();

        Assert.Equal(codes.Length, codes.Select(c => (int)c).Distinct().Count());
        foreach (var code in codes)
        {
            Assert.Matches("^RWS-D[0-9]{4}$", code.Text());
            Assert.Equal("RWS-D" + ((int)code).ToString("D4"), code.Text());
        }
        Assert.Equal("", ProfileDiagnosisCode.None.Text());
    }

    private static ProfileFinding AssertSingle(Profile profile, ProfileDiagnosisCode expectedCode,
        ProfileFindingSeverity expectedSeverity, IReadOnlySet<string>? installed = null)
    {
        var result = ProfileDiagnosis.Diagnose(profile, installed);
        var finding = Assert.Single(result.Findings);
        Assert.False(result.Ok);
        Assert.Equal(expectedCode, finding.Code);
        Assert.Equal(expectedSeverity, finding.Severity);
        return finding;
    }
}

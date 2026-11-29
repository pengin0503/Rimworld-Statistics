using System.Text;
using System.Xml.Linq;
using RimworldStatistics.Core.Tests.Fixtures;

namespace RimworldStatistics.Core.Tests;

/// <summary>
/// Q15: fuzz-style structural XML corruption. The public reader never throws for a bad save; every failure must become
/// an observation that the import pipeline can classify. Field-level corruption (wealth series, quest fields, ticks,
/// historical salvage) already has its own tests elsewhere; these cases exercise the document-level reader.
/// </summary>
public sealed class SaveReaderFuzzTests
{
    private static readonly DateTime T0 = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);

    private static SaveReadResult Read(byte[] bytes)
        => new SaveReader().ReadDetailed(new MemoryStream(bytes, writable: false), "fuzz.rws", bytes.Length, T0);

    public static TheoryData<byte[], ImportProblemKind> MalformedDocuments => new()
    {
        { Array.Empty<byte>(), ImportProblemKind.Damaged },
        { Encoding.UTF8.GetBytes("  \r\n\t "), ImportProblemKind.Damaged },
        { Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>"), ImportProblemKind.Damaged },
        { Encoding.UTF8.GetBytes("<!DOCTYPE savegame [<!ENTITY boom \"x\">]><savegame/>"), ImportProblemKind.Damaged },
        { Encoding.UTF8.GetBytes("<savegame><meta><gameVersion>1.7.4985</gameVersion></meta>"), ImportProblemKind.Damaged },
        { Encoding.UTF8.GetBytes("<savegame><meta><gameVersion>1.7.4985</gameVersion></game></savegame>"), ImportProblemKind.Damaged },
        { Encoding.UTF8.GetBytes("<savegame>text where elements belong</savegame>"), ImportProblemKind.MissingIdentity },
        { Encoding.UTF8.GetBytes("<x:savegame xmlns:x=\"urn:test\"><meta/></x:savegame>"), ImportProblemKind.MissingIdentity },
    };

    [Theory]
    [MemberData(nameof(MalformedDocuments))]
    public void MalformedDocument_BecomesAClassifiableFailure_WithoutThrowing(byte[] bytes, ImportProblemKind expected)
    {
        var result = Read(bytes);

        Assert.NotEqual(ObservationStatus.Ok, result.Observation.Status);
        Assert.Equal(expected, ImportProblems.Classify(result.Observation));
        Assert.False(string.IsNullOrWhiteSpace(result.Observation.ErrorReason));
        Assert.Null(result.Metrics);
        Assert.Null(result.Checkpoint);
        Assert.Equal("fuzz.rws", result.Observation.FileName);
        Assert.Equal(bytes.LongLength, result.Observation.FileSize);
    }

    [Fact]
    public void AChildElementInsideAScalarField_IsDamaged_NotAnUnhandledException()
    {
        // ReadQuests reads <ended> with ReadElementContentAsString; an element where text belongs must fail the read.
        var doc = XDocument.Load(new MemoryStream(new SaveXmlBuilder().Minimal().Stats(raids: 1).Build()));
        doc.Root!.Element("game")!.Add(new XElement("questManager",
            new XElement("quests", new XElement("li",
                new XElement("name", "q"), new XElement("appearanceTick", 1),
                new XElement("ended", new XElement("li", "True"))))));
        var bytes = Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting));

        var obs = Read(bytes).Observation;

        Assert.Equal(ObservationStatus.Error, obs.Status);
        Assert.Equal(ImportProblemKind.Damaged, ImportProblems.Classify(obs));
        Assert.Contains("Xml", obs.ErrorReason, StringComparison.Ordinal);
    }

    [Fact]
    public void AbsurdScalars_AreDiagnosedWithoutThrowing()
    {
        var doc = XDocument.Load(new MemoryStream(new SaveXmlBuilder().Minimal().Stats(raids: 1).Build()));
        var game = doc.Root!.Element("game")!;
        game.Element("tickManager")!.Element("gameStartAbsTick")!.Value = "9999999999";   // fits long, beyond int
        game.Element("storyWatcher")!.Element("statsRecord")!.Element("numRaidsEnemy")!.Value = "99999999999999999999999999";
        game.Element("info")!.Element("realPlayTimeInteracting")!.Value = "1e309";
        var bytes = Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting));

        var obs = Read(bytes).Observation;

        Assert.Equal(ObservationStatus.Error, obs.Status);
        Assert.StartsWith(SaveReader.TickAnomalyPrefix, obs.ErrorReason, StringComparison.Ordinal);
        Assert.Equal(ImportProblemKind.Damaged, ImportProblems.Classify(obs));
    }

    [Fact]
    public void AbsurdNonTickScalars_KeepTheSaveReadableWithoutInventingValues()
    {
        var doc = XDocument.Load(new MemoryStream(new SaveXmlBuilder().Minimal().Stats(raids: 1).Build()));
        var game = doc.Root!.Element("game")!;
        game.Element("storyWatcher")!.Element("statsRecord")!.Element("numRaidsEnemy")!.Value = "99999999999999999999999999";
        game.Element("info")!.Element("realPlayTimeInteracting")!.Value = "1e309";
        var bytes = Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting));

        var result = Read(bytes);

        Assert.NotEqual(ObservationStatus.Error, result.Observation.Status);
        Assert.Equal(0, result.Observation.Values.NumRaidsEnemy);
        Assert.Equal(0, result.Observation.Values.RealPlayTime);
    }

    [Fact]
    public void EmptyFileOnDisk_IsAnErrorObservation_FromThePathOverload()
    {
        using var dir = new TempDir();
        var path = dir.File("empty.rws");
        File.WriteAllBytes(path, Array.Empty<byte>());

        var result = new SaveReader().ReadDetailed(path);

        Assert.Equal(ObservationStatus.Error, result.Observation.Status);
        Assert.Equal("empty.rws", result.Observation.FileName);
        Assert.Null(result.Metrics);
    }
}

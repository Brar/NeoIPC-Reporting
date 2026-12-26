using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using NeoIPC.Reporting;
using NeoIPC.Reporting.Resources;
using NUnit.Framework;

namespace NeoIPC.Reporting.Tests;

/// <summary>
/// What the service records about an uploaded reference dataset, from the
/// output of its extraction script, and the overall dataset it finds by that
/// for the dataset of a birth-weight class or gestational-age range.
/// </summary>
[TestFixture]
[Category("Unit")]
public class ReferenceDataStorageTests
{
    static readonly DateTimeOffset FirstUpload = new(2027, 1, 20, 8, 0, 0, TimeSpan.Zero);

    static readonly ReferenceDataSidecar Overall = new()
    {
        DisplayName = "Overall",
        ContentType = "application/json",
        SizeBytes = 2,
        CreatedAt = FirstUpload,
        SettingsDigest = "0A",
    };

    static readonly ReferenceDataSidecar Class = Overall with
    {
        DisplayName = "500 to 999 g",
        BirthWeightFrom = 500,
        BirthWeightTo = 999,
        LacksTables = true,
    };

    string _dir = null!;
    ReferenceDataStorage _storage = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "neoipc-reference-data-" + Guid.NewGuid().ToString("N"));
        _storage = new ReferenceDataStorage(Options.Create(new ReportingOptions { ReferenceDataDir = _dir }));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    async Task<string> Upload(ReferenceDataSidecar sidecar)
    {
        var id = FileStorage.GenerateId();
        var staged = await _storage.StageAsync(new MemoryStream("{}"u8.ToArray()), CancellationToken.None);
        await _storage.CommitAsync(id, staged, JsonSerializer.Serialize(sidecar), CancellationToken.None);
        return id;
    }

    [Test]
    public async Task TheOverallDataset_IsTheNewestCalculatedWithTheSameSettings()
    {
        await Upload(Overall);
        var newest = await Upload(Overall with { CreatedAt = FirstUpload.AddDays(2) });
        await Upload(Overall with { CreatedAt = FirstUpload.AddDays(1) });
        await Upload(Overall with { CreatedAt = FirstUpload.AddDays(3), SettingsDigest = "0B" });
        var ofClass = await Upload(Class);

        Assert.That(_storage.FindOverall(ofClass), Is.EqualTo(newest));
    }

    // An overall dataset calculated again after a correction leaves that of the
    // class's own import in its place.
    [Test]
    public async Task TheOverallDatasetOfTheSameImport_IsTakenBeforeANewerOne()
    {
        var import = new DateTimeOffset(2027, 1, 19, 11, 30, 0, 250, TimeSpan.Zero);
        var ofTheSameImport = await Upload(Overall with { DataUpTo = import });
        await Upload(Overall with { DataUpTo = import.AddMilliseconds(1), CreatedAt = FirstUpload.AddDays(1) });
        var newest = await Upload(Overall with { CreatedAt = FirstUpload.AddDays(2) });

        var ofClass = await Upload(Class with { DataUpTo = import });
        var ofAnotherImport = await Upload(Class with { DataUpTo = import.AddDays(5) });
        var ofAnUnknownImport = await Upload(Class);

        Assert.Multiple(() =>
        {
            Assert.That(_storage.FindOverall(ofClass), Is.EqualTo(ofTheSameImport));
            Assert.That(_storage.FindOverall(ofAnotherImport), Is.EqualTo(newest));
            Assert.That(_storage.FindOverall(ofAnUnknownImport), Is.EqualTo(newest));
        });
    }

    // Two datasets that do not record when they were imported are not of one
    // import for that.
    [Test]
    public async Task WithoutARecordedImport_TheNewestIsTaken()
    {
        await Upload(Overall);
        var newest = await Upload(Overall with
        {
            DataUpTo = FirstUpload,
            CreatedAt = FirstUpload.AddDays(1),
        });
        var ofClass = await Upload(Class);

        Assert.That(_storage.FindOverall(ofClass), Is.EqualTo(newest));
    }

    // Two datasets that record no comparable settings do not agree in them.
    [Test]
    public async Task ADatasetWithoutComparableSettings_IsMatchedWithNone()
    {
        await Upload(Overall with { SettingsDigest = null });
        var ofClass = await Upload(Class with { SettingsDigest = null });
        var comparable = await Upload(Class);

        Assert.Multiple(() =>
        {
            Assert.That(_storage.FindOverall(ofClass), Is.Null);
            Assert.That(_storage.FindOverall(comparable), Is.Null);
        });
    }

    static IEnumerable<TestCaseData> DatasetsWithOneLimit()
    {
        yield return new TestCaseData(Overall with { BirthWeightFrom = 1500 }).SetArgDisplayNames("birth weight from");
        yield return new TestCaseData(Overall with { BirthWeightTo = 1499 }).SetArgDisplayNames("birth weight to");
        yield return new TestCaseData(Overall with { GestationalAgeFrom = 32 }).SetArgDisplayNames("gestational age from");
        yield return new TestCaseData(Overall with { GestationalAgeTo = 31 }).SetArgDisplayNames("gestational age to");
    }

    [TestCaseSource(nameof(DatasetsWithOneLimit))]
    public async Task ASingleLimit_MakesADatasetOneOfAClassOrRange(ReferenceDataSidecar limited)
    {
        var ofLimited = await Upload(limited);
        Assert.That(_storage.FindOverall(ofLimited), Is.Null, "there is no overall dataset yet");

        var overall = await Upload(Overall);
        await Upload(limited with { CreatedAt = FirstUpload.AddDays(1) });

        Assert.That(_storage.FindOverall(ofLimited), Is.EqualTo(overall), "a newer limited one is not taken");
    }

    [Test]
    public async Task AnOverallDataset_NeedsNoOther()
    {
        await Upload(Overall);
        var chosen = await Upload(Overall with { CreatedAt = FirstUpload.AddDays(1) });

        Assert.That(_storage.FindOverall(chosen), Is.Null);
    }

    [Test]
    public async Task AnUploadThatCannotBeRead_IsPassedOver()
    {
        var readable = await Upload(Overall);
        var damaged = await Upload(Overall with { CreatedAt = FirstUpload.AddDays(1) });
        await File.WriteAllTextAsync(_storage.MetaPath(damaged), "{ not JSON");
        var withoutItsFile = await Upload(Overall with { CreatedAt = FirstUpload.AddDays(2) });
        File.Delete(_storage.DataPath(withoutItsFile));
        var ofClass = await Upload(Class);

        Assert.That(_storage.FindOverall(ofClass), Is.EqualTo(readable));
    }

    static async Task<ReferenceDataSidecar> SidecarOf(string scriptOutput)
    {
        var metadata = await ReferenceDataMetadataExtractor.ReadScriptOutputAsync(
            new MemoryStream(Encoding.UTF8.GetBytes(scriptOutput)), CancellationToken.None);
        return ReferenceDataSidecar.OfUpload("A dataset", 2, "uploader", FirstUpload, metadata!);
    }

    [Test]
    public async Task WhatTheExtractionScriptWrites_ReachesTheSidecar()
    {
        var sidecar = await SidecarOf("""
            {
              "calculated": "2027-01-19T12:00:00Z",
              "data_up_to": "2027-01-19T11:30:00.250Z",
              "sparse_threshold": 16,
              "dataset_options": {
                "surveillance_end_from": "2024-01-01", "surveillance_end_to": "2026-10-31",
                "birth_weight_from": 500, "birth_weight_to": 999,
                "gestational_age_from": null, "gestational_age_to": null,
                "country_filter": ["AT"], "include_test_data": true, "include_ineligible_patients": true
              },
              "lacks_tables": true,
              "comparable_settings": "{}"
            }
            """);

        Assert.That(sidecar, Is.EqualTo(new ReferenceDataSidecar
        {
            DisplayName = "A dataset",
            ContentType = "application/json",
            SizeBytes = 2,
            UploaderUserId = "uploader",
            CreatedAt = FirstUpload,
            ReportingPeriodFrom = new DateOnly(2024, 1, 1),
            ReportingPeriodTo = new DateOnly(2026, 10, 31),
            BirthWeightFrom = 500,
            BirthWeightTo = 999,
            Countries = sidecar.Countries,
            IncludeTestUnits = true,
            IncludeNonCorePatients = true,
            LacksTables = true,
            // The SHA-256 digest of "{}".
            SettingsDigest = "44136FA355B3678A1146AD16F7E8649E94FB4FC21FE77E8310C060F61CAAFF8A",
            DataUpTo = new DateTimeOffset(2027, 1, 19, 11, 30, 0, 250, TimeSpan.Zero),
        }));
        Assert.That(sidecar.Countries, Is.EqualTo(new[] { "AT" }));
    }

    [Test]
    public async Task ADatasetWithoutTheseFacts_IsRecordedWithoutThem()
    {
        var sidecar = await SidecarOf("""{ "dataset_options": {}, "lacks_tables": false }""");

        Assert.Multiple(() =>
        {
            Assert.That(sidecar.LacksTables, Is.False);
            Assert.That(sidecar.SettingsDigest, Is.Null);
            Assert.That(sidecar.DataUpTo, Is.Null);
        });
    }
}

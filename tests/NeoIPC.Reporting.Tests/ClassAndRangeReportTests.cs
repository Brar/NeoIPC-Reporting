using System.Text.Json;
using Microsoft.Extensions.Options;
using NeoIPC.Reporting;
using NeoIPC.Reporting.Resources;
using NUnit.Framework;

namespace NeoIPC.Reporting.Tests;

/// <summary>
/// Reports of a birth-weight class or gestational-age range, followed from the
/// caller's request to the arguments Quarto and the data script receive: the
/// Reference Report's tables, which such a dataset holds only in part, and the
/// overall dataset that a Partner Report takes the design effects from.
/// </summary>
[TestFixture]
[Category("Unit")]
public class ClassAndRangeReportTests
{
    // The presets file of the reports, reduced to what decides here. That the
    // reports in the image ship this preset is ReferenceDataInImageTests' to check.
    const string Presets = """
        {
          "presets": {
            "default": {},
            "class-range-edition": {
              "includeValidationSummaryTable": false,
              "includeAgentPerInfectionRateTable": false,
              "includeInfectiousAgentDetectionRateTable": false,
              "includeSurgicalProcedureRateTable": false,
              "includeSsiRateTable": false
            }
          }
        }
        """;

    // What the report of a class or range prints: the report's own defaults,
    // less what the preset switches off.
    internal static readonly string[] TablesAndFiguresOfAClass =
    [
        "includeBirthWeightFigure", "includeGestationalAgeFigure", "includeIncidenceDensityTable",
        "includeDeviceAssociatedIncidenceDensityTable", "includeRiskDensityRateTable",
    ];

    static readonly ReferenceDataSidecar Overall = new()
    {
        DisplayName = "Overall",
        ContentType = "application/json",
        SizeBytes = 2,
        CreatedAt = new DateTimeOffset(2027, 1, 20, 8, 0, 0, TimeSpan.Zero),
        ReportingPeriodFrom = new DateOnly(2024, 1, 1),
        ReportingPeriodTo = new DateOnly(2026, 10, 31),
        SettingsDigest = "0A",
    };

    static readonly ReferenceDataSidecar Range = Overall with
    {
        DisplayName = "24 to 27 weeks",
        GestationalAgeFrom = 24,
        GestationalAgeTo = 27,
        LacksTables = true,
    };

    string _dir = null!;
    ReportingOptions _options = null!;
    ReferenceDataStorage _references = null!;
    ValidationExceptionStorage _exceptions = null!;
    readonly Dhis2Endpoint _dhis2 = Dhis2Endpoint.Build("http://dhis2-backend:8080", null);

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "neoipc-class-range-" + Guid.NewGuid().ToString("N"));
        _options = new ReportingOptions
        {
            ReportsSourceDir = Path.Combine(_dir, "reports"),
            ReferenceDataDir = Path.Combine(_dir, "references"),
            ValidationExceptionsDir = Path.Combine(_dir, "exceptions"),
        };
        Directory.CreateDirectory(Path.Combine(_options.ReportsSourceDir, "Reference-Report"));
        WritePresets(Presets);
        _references = new ReferenceDataStorage(Options.Create(_options));
        _exceptions = new ValidationExceptionStorage(Options.Create(_options));
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, recursive: true);

    void WritePresets(string json) =>
        File.WriteAllText(Path.Combine(_options.ReportsSourceDir, "Reference-Report", "presets.json"), json);

    async Task<string> Upload(ReferenceDataSidecar sidecar)
    {
        var id = FileStorage.GenerateId();
        var staged = await _references.StageAsync(new MemoryStream("{}"u8.ToArray()), CancellationToken.None);
        await _references.CommitAsync(id, staged, JsonSerializer.Serialize(sidecar), CancellationToken.None);
        return id;
    }

    // Every table and figure asked for, those included that a caller has to
    // ask for: a flag missing from the service's rule then shows as printed.
    internal static ReferenceReportApiParameters EverythingAskedFor(string? referenceDataId = null)
    {
        var parameters = new ReferenceReportApiParameters
        {
            SessionId = "test-session",
            AcceptHeaders = [],
            AcceptLanguageHeaders = [],
            ReferenceDataId = referenceDataId,
        };
        foreach (var property in ElementFlags())
            property.SetValue(parameters, true);
        return parameters;
    }

    static IEnumerable<System.Reflection.PropertyInfo> ElementFlags() =>
        typeof(ReferenceReportApiParameters).GetProperties()
            .Where(property => property.PropertyType == typeof(bool?)
                && property.Name.StartsWith("Include", StringComparison.Ordinal)
                && !property.Name.EndsWith("Texts", StringComparison.Ordinal));

    string[] Printed(ReferenceReportApiParameters parameters) =>
        [.. QuartoArguments(parameters)
            .Where(argument => argument.StartsWith("include", StringComparison.Ordinal)
                && argument.EndsWith(":true", StringComparison.Ordinal))
            .Select(argument => argument[..^":true".Length])];

    string[] QuartoArguments(ReferenceReportApiParameters parameters) =>
        [.. ReferenceReportQuartoArgumentBuilder.Build(ReferenceReport.ResolveRenderParameters(
            parameters, _options, _references, _exceptions, _dhis2))];

    [Test]
    public async Task AStoredRange_PrintsOnlyWhatItsDatasetHolds()
    {
        var id = await Upload(Range);

        Assert.That(Printed(EverythingAskedFor(id)), Is.EquivalentTo(TablesAndFiguresOfAClass));
    }

    static IEnumerable<ReferenceReportApiParameters> LiveReportsWithABound()
    {
        yield return EverythingAskedFor() with { BirthWeightFrom = 500 };
        yield return EverythingAskedFor() with { BirthWeightTo = 999 };
        yield return EverythingAskedFor() with { GestationalAgeFrom = 24 };
        yield return EverythingAskedFor() with { GestationalAgeTo = 27 };
    }

    [TestCaseSource(nameof(LiveReportsWithABound))]
    public void ALiveReportWithABound_PrintsTheSame(ReferenceReportApiParameters parameters)
    {
        Assert.That(Printed(parameters), Is.EquivalentTo(TablesAndFiguresOfAClass));
    }

    // One flag at a time, so that a flag that takes another one's value shows.
    [TestCaseSource(nameof(TablesAndFiguresOfAClass))]
    public async Task WhatTheCallerSwitchedOff_StaysOff_AndWhatWasLeftOpen_IsLeftToTheReport(string flag)
    {
        var id = await Upload(Range);
        var property = ElementFlags().Single(p => string.Equals(p.Name, flag, StringComparison.OrdinalIgnoreCase));
        var switchedOff = EverythingAskedFor(id);
        property.SetValue(switchedOff, false);
        var leftOpen = EverythingAskedFor(id);
        property.SetValue(leftOpen, null);
        var others = TablesAndFiguresOfAClass.Where(other => other != flag);

        Assert.Multiple(() =>
        {
            Assert.That(QuartoArguments(switchedOff), Does.Contain($"{flag}:false"));
            Assert.That(Printed(switchedOff), Is.EquivalentTo(others));
            Assert.That(QuartoArguments(leftOpen), Has.None.StartsWith($"{flag}:"));
            Assert.That(Printed(leftOpen), Is.EquivalentTo(others));
        });
    }

    [Test]
    public async Task ATableTheDatasetLacks_IsSwitchedOff_WhenTheCallerLeftItOpen()
    {
        var id = await Upload(Range);
        var arguments = QuartoArguments(new ReferenceReportApiParameters
        {
            SessionId = "test-session",
            AcceptHeaders = [],
            AcceptLanguageHeaders = [],
            ReferenceDataId = id,
        });

        Assert.That(arguments, Does.Contain("includeSurgicalProcedureRateTable:false"));
    }

    // NEOIPC-PERMANENT(dataset-format): see ReferenceReport.LacksTables.
    [Test]
    public async Task ADatasetThatHoldsEveryTable_PrintsWhatTheCallerAskedFor()
    {
        var everything = ElementFlags().Count();
        var overall = await Upload(Overall);
        var earlierClass = await Upload(Range with { LacksTables = false });

        Assert.Multiple(() =>
        {
            Assert.That(Printed(EverythingAskedFor(overall)), Has.Length.EqualTo(everything), "overall");
            Assert.That(Printed(EverythingAskedFor(earlierClass)), Has.Length.EqualTo(everything), "an earlier class");
            Assert.That(Printed(EverythingAskedFor()), Has.Length.EqualTo(everything), "live without a bound");
        });
    }

    // Reports that ship no such preset know no dataset without its tables.
    [Test]
    public void WithoutThePreset_NothingIsSwitchedOff()
    {
        WritePresets("""{ "presets": { "default": {} } }""");

        Assert.That(Printed(EverythingAskedFor() with { BirthWeightFrom = 500 }),
            Has.Length.EqualTo(ElementFlags().Count()));
    }

    PartnerReportRenderParameters PartnerParameters(string? referenceId, bool uploadedData = false) =>
        PartnerReport.ResolveRenderParameters(new PartnerReportApiParameters
        {
            SessionId = "test-session",
            AcceptHeaders = [],
            AcceptLanguageHeaders = [],
            ReferenceDataFile = referenceId,
        }, uploadedData, _references, _exceptions, _dhis2);

    [Test]
    public async Task APartnerReportAgainstARange_GetsTheOverallDatasetToo()
    {
        var overall = await Upload(Overall);
        var range = await Upload(Range);

        var parameters = PartnerParameters(range);

        Assert.Multiple(() =>
        {
            Assert.That(parameters.ReferenceDataFile, Is.EqualTo(_references.DataPath(range)));
            Assert.That(parameters.OverallReferenceDataFile, Is.EqualTo(_references.DataPath(overall)));
            Assert.That(PartnerReportQuartoArgumentBuilder.Build(parameters),
                Has.One.StartsWith("overallReferenceDataFile:"), "the report");
            Assert.That(PartnerReportRScriptArgumentBuilder.Build(parameters, null),
                Is.SupersetOf(new[] { "--overallReferenceDataFile", _references.DataPath(overall) }), "the data script");
        });
    }

    // The report refuses an overall dataset where it compares with nothing,
    // takes the design effects of an overall dataset from that one itself, and
    // uses none for the figures that an upload brings.
    [Test]
    public async Task NoOverallDataset_IsHandedOn_WhereTheReportTakesNone()
    {
        var overall = await Upload(Overall);
        var range = await Upload(Range);

        Assert.Multiple(() =>
        {
            Assert.That(PartnerParameters(null).OverallReferenceDataFile, Is.Null, "no reference");
            Assert.That(PartnerParameters(overall).OverallReferenceDataFile, Is.Null, "compared with the overall one");
            Assert.That(PartnerParameters(range, uploadedData: true).OverallReferenceDataFile, Is.Null, "uploaded figures");
        });
    }

    [Test]
    public async Task WithoutAnOverallDataset_TheReportIsMadeAllTheSame()
    {
        var parameters = PartnerParameters(await Upload(Range));

        Assert.Multiple(() =>
        {
            Assert.That(parameters.ReferenceDataFile, Is.Not.Null);
            Assert.That(parameters.OverallReferenceDataFile, Is.Null);
        });
    }
}

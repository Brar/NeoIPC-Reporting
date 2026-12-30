using System.Text;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using NeoIPC.Reporting;
using NeoIPC.Reporting.Resources;
using NUnit.Framework;

namespace NeoIPC.Reporting.Tests;

/// <summary>
/// What the image itself decides about the reports of a birth-weight class or
/// gestational-age range: what <c>scripts/extract-reference-data-metadata.R</c>
/// finds in an upload, run inside the image as
/// <see cref="ReferenceDataMetadataExtractor"/> runs it, and the preset in the
/// report sources that <see cref="ClassAndRangeLayout"/> reads.
/// </summary>
/// <remarks>
/// Runs the image <see cref="SmokeTestImage"/> resolves, as
/// <see cref="ImageFontTests"/> does.
/// </remarks>
[TestFixture]
[Category("Container")]
public class ReferenceDataInImageTests
{
    const string Settings =
        "surveillance_end_from = as.Date('2024-01-01'), surveillance_end_to = as.Date('2026-10-31'), "
        + "country_filter = c('DE', 'AT'), department_filter = NULL, trial_filter = NULL, "
        + "include_test_data = FALSE, include_ineligible_patients = FALSE, include_invalid_patients = FALSE";

    const string NoLimits =
        "birth_weight_from = NULL, birth_weight_to = NULL, gestational_age_from = NULL, gestational_age_to = NULL";

    IContainer? _container;

    [OneTimeSetUp]
    public async Task StartContainer()
    {
        var imageTag = await SmokeTestImage.ResolveAsync();

        // Skip rather than fail when there is no Docker to talk to; see
        // NegativePathTests.StartContainer for why the try spans Build().
        try
        {
            _container = new ContainerBuilder(imageTag).Build();
            await _container.StartAsync();
        }
        catch (DockerUnavailableException ex)
        {
            Assert.Ignore($"Category=Container tests need a running Docker daemon. {ex.Message}");
        }
    }

    [OneTimeTearDown]
    public async Task StopContainer()
    {
        if (_container is not null) await _container.DisposeAsync();
    }

    async Task<string> Run(params string[] command)
    {
        var result = await _container!.ExecAsync(command);
        Assert.That(result.ExitCode, Is.Zero, result.Stderr);
        return result.Stdout;
    }

    // A dataset of the given options and tables, serialized as the reports'
    // Generate-ReferenceData.R serializes one, and what the service would
    // record about it.
    async Task<ReferenceDataSidecar> Recorded(
        string options, string tables = "a_table = data.frame(n = 1)", string metadata = "sparse_threshold = 16L")
    {
        await Run("Rscript", "--vanilla", "-e",
            $"options <- structure(list({options}), class = c('neoipcr_dhis2_dsopt', 'list')); "
            + $"dataset <- list(metadata = list(dataset_options = options, {metadata}), {tables}); "
            + "writeLines(jsonlite::serializeJSON(dataset), '/tmp/dataset.json')");
        await Run("Rscript", "--vanilla", "/app/scripts/extract-reference-data-metadata.R",
            "--in", "/tmp/dataset.json", "--out", "/tmp/metadata.json");
        var output = await Run("cat", "/tmp/metadata.json");
        var extracted = await ReferenceDataMetadataExtractor.ReadScriptOutputAsync(
            new MemoryStream(Encoding.UTF8.GetBytes(output)), CancellationToken.None);
        return ReferenceDataSidecar.OfUpload("A dataset", 2, null, DateTimeOffset.UnixEpoch, extracted!);
    }

    [TestCase("birth_weight_from = 500L, birth_weight_to = 999L, gestational_age_from = NULL, gestational_age_to = NULL",
        TestName = "the dataset of a birth-weight class belongs to the overall one")]
    [TestCase("birth_weight_from = NULL, birth_weight_to = NULL, gestational_age_from = 24L, gestational_age_to = 27L",
        TestName = "the dataset of a gestational-age range belongs to the overall one")]
    public async Task TheDatasetsOfOneEdition_AgreeInSettingsAndImport_AndOnlyTheLimitedOneLacksTables(string limits)
    {
        const string Import =
            "sparse_threshold = 16L, data_up_to = as.POSIXct('2027-01-19 11:30:00', tz = 'UTC') + 0.25";
        var overall = await Recorded($"{Settings}, {NoLimits}", metadata: Import);
        var limited = await Recorded(
            $"{limits}, {Settings.Replace("c('DE', 'AT')", "c('AT', 'DE')", StringComparison.Ordinal)}",
            tables: "a_table = data.frame(n = 1), another_table = NULL", metadata: Import);

        Assert.Multiple(() =>
        {
            Assert.That(overall.SettingsDigest, Is.Not.Null);
            Assert.That(limited.SettingsDigest, Is.EqualTo(overall.SettingsDigest));
            Assert.That(overall.DataUpTo, Is.EqualTo(new DateTimeOffset(2027, 1, 19, 11, 30, 0, 250, TimeSpan.Zero)));
            Assert.That(limited.DataUpTo, Is.EqualTo(overall.DataUpTo));
            Assert.That(limited.HasCohortBound, Is.True);
            Assert.That(limited.LacksTables, Is.True);
            Assert.That(overall.LacksTables, Is.False);
        });
    }

    [TestCase("as.Date('2024-01-01')", "as.Date('2025-01-01')")]
    [TestCase("as.Date('2026-10-31')", "as.Date('2026-08-31')")]
    [TestCase("c('DE', 'AT')", "NULL")]
    [TestCase("c('DE', 'AT')", "'DE'")]
    [TestCase("include_test_data = FALSE", "include_test_data = TRUE")]
    [TestCase("include_ineligible_patients = FALSE", "include_ineligible_patients = TRUE")]
    [TestCase("include_invalid_patients = FALSE", "include_invalid_patients = 'exception_list_applied'")]
    public async Task ADatasetOfOtherSettings_DoesNotAgree(string setting, string other)
    {
        var overall = await Recorded($"{Settings}, {NoLimits}");
        var changed = await Recorded($"{Settings.Replace(setting, other, StringComparison.Ordinal)}, {NoLimits}");

        Assert.Multiple(() =>
        {
            Assert.That(changed.SettingsDigest, Is.Not.Null);
            Assert.That(changed.SettingsDigest, Is.Not.EqualTo(overall.SettingsDigest));
        });
    }

    [Test]
    public async Task AnotherSparseDataThreshold_DoesNotAgree()
    {
        var overall = await Recorded($"{Settings}, {NoLimits}");
        var changed = await Recorded($"{Settings}, {NoLimits}", metadata: "sparse_threshold = 10L");

        Assert.That(changed.SettingsDigest, Is.Not.Null.And.Not.EqualTo(overall.SettingsDigest));
    }

    [TestCase("as.Date('2024-01-01')", "NULL", TestName = "an open start")]
    [TestCase("as.Date('2026-10-31')", "NULL", TestName = "an open end")]
    [TestCase("department_filter = NULL", "department_filter = 'applied'", TestName = "a selection of departments")]
    [TestCase("trial_filter = NULL", "trial_filter = 'applied'", TestName = "a selection of trials")]
    public async Task WhereAgreementCannotBeTold_NothingIsRecordedToCompare(string setting, string other)
    {
        var sidecar = await Recorded($"{Settings.Replace(setting, other, StringComparison.Ordinal)}, {NoLimits}");

        Assert.That(sidecar.SettingsDigest, Is.Null);
    }

    [TestCase("neoipcr_version = '0.0.0.9008'", TestName = "no sparse-data threshold")]
    [TestCase("sparse_threshold = 16L, edition_withholding = 'unwithheld'", TestName = "the unwithheld twin")]
    public async Task ADatasetThatCannotServeAsTheOverallOne_IsRecordedAsNotComparable(string metadata)
    {
        var sidecar = await Recorded($"{Settings}, {NoLimits}", metadata: metadata);

        Assert.That(sidecar.SettingsDigest, Is.Null);
    }

    [Test]
    public async Task TheReportsInTheImage_ShipThePresetOfAClassOrRange()
    {
        var sources = Path.Combine(Path.GetTempPath(), "neoipc-image-presets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(sources, "Reference-Report"));
        try
        {
            await File.WriteAllTextAsync(Path.Combine(sources, "Reference-Report", "presets.json"),
                await Run("cat", "/toolkit/reports/Reference-Report/presets.json"));

            var arguments = ReferenceReportQuartoArgumentBuilder.Build(
                ClassAndRangeLayout.Apply(ClassAndRangeReportTests.EverythingAskedFor(), sources).MapTo());

            Assert.That(arguments.Where(argument => argument.EndsWith(":true", StringComparison.Ordinal)),
                Is.EquivalentTo(ClassAndRangeReportTests.TablesAndFiguresOfAClass.Select(name => $"{name}:true")));
        }
        finally
        {
            Directory.Delete(sources, recursive: true);
        }
    }
}

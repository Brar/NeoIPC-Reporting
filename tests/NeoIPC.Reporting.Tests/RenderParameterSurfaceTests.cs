using Microsoft.AspNetCore.Mvc;
using NeoIPC.Reporting;
using NUnit.Framework;

namespace NeoIPC.Reporting.Tests;

/// <summary>
/// The parameters a caller may send with a Partner- or Reference-Report
/// request: the generated <c>Schema</c> list the parameters endpoint serves,
/// and the QMD names the render parameters are mapped to.
/// </summary>
[TestFixture]
[Category("Unit")]
public class RenderParameterSurfaceTests
{
    // GET /partner-report/parameters and GET /reference-report/parameters serve
    // the Schema lists, whose entry names are camel-cased C# property names; the
    // render path names its Quarto key after the RenderParameterAttribute's QMD
    // name instead. A property renamed while keeping the attribute would
    // therefore hand the threshold to the render under a name the Schema no
    // longer shows, so both name sources are asserted.
    [Test]
    public void TheCaller_IsNotOfferedASparseDataThreshold()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PartnerReportApiParameters.Schema.Select(field => field.Name),
                Has.None.EqualTo("sparseDataThreshold"));
            Assert.That(ReferenceReportApiParameters.Schema.Select(field => field.Name),
                Has.None.EqualTo("sparseDataThreshold"));
            Assert.That(RenderQmdNamesOf<PartnerReportApiParameters>(),
                Has.None.EqualTo("sparseDataThreshold"));
            Assert.That(RenderQmdNamesOf<ReferenceReportApiParameters>(),
                Has.None.EqualTo("sparseDataThreshold"));
        });
    }

    [Test]
    public void TheCaller_IsOfferedTheSsiRateFlags()
    {
        Assert.Multiple(() =>
        {
            foreach (var (report, schema) in new[]
                     {
                         ("Partner Report", PartnerReportApiParameters.Schema),
                         ("Reference Report", ReferenceReportApiParameters.Schema),
                     })
            {
                var defaults = schema.ToDictionary(field => field.Name, field => (field.Type, field.Default));
                Assert.That(defaults, Contains.Key("includeSsiRateTable").WithValue(("logical", "true")), report);
                Assert.That(defaults, Contains.Key("includeSsiRateGroupsAndStrata").WithValue(("logical", "false")), report);
            }
        });
    }

    // The two flags get opposite values, so that one handed on in place of the
    // other shows.
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void TheSsiRateFlags_ReachQuarto_EachUnderItsOwnName(bool table, bool groupsAndStrata)
    {
        var partner = PartnerReportQuartoArgumentBuilder.Build(new PartnerReportApiParameters
        {
            SessionId = "test-session",
            AcceptHeaders = [],
            AcceptLanguageHeaders = [],
            IncludeSsiRateTable = table,
            IncludeSsiRateGroupsAndStrata = groupsAndStrata,
        }.MapTo());
        var reference = ReferenceReportQuartoArgumentBuilder.Build(new ReferenceReportApiParameters
        {
            SessionId = "test-session",
            AcceptHeaders = [],
            AcceptLanguageHeaders = [],
            IncludeSsiRateTable = table,
            IncludeSsiRateGroupsAndStrata = groupsAndStrata,
        }.MapTo());

        string[] expected =
        [
            $"includeSsiRateTable:{(table ? "true" : "false")}",
            $"includeSsiRateGroupsAndStrata:{(groupsAndStrata ? "true" : "false")}",
        ];
        Assert.Multiple(() =>
        {
            Assert.That(expected, Is.SubsetOf(partner), "Partner Report");
            Assert.That(expected, Is.SubsetOf(reference), "Reference Report");
        });
    }

    [Test]
    public void TheCaller_IsOfferedTheSpeciesTable_SwitchedOff()
    {
        const string name = "includeInfectiousAgentSpeciesTable";
        Assert.Multiple(() =>
        {
            foreach (var (report, schema) in new[]
                     {
                         ("Partner Report", PartnerReportApiParameters.Schema),
                         ("Reference Report", ReferenceReportApiParameters.Schema),
                     })
            {
                Assert.That(schema.ToDictionary(field => field.Name, field => (field.Type, field.Default)),
                    Contains.Key(name).WithValue(("logical", "false")), report);
            }
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TheSpeciesTablesSwitch_ReachesQuarto(bool shown)
    {
        var partner = PartnerReportQuartoArgumentBuilder.Build(new PartnerReportApiParameters
        {
            SessionId = "test-session",
            AcceptHeaders = [],
            AcceptLanguageHeaders = [],
            IncludeInfectiousAgentSpeciesTable = shown,
        }.MapTo());
        var reference = ReferenceReportQuartoArgumentBuilder.Build(new ReferenceReportApiParameters
        {
            SessionId = "test-session",
            AcceptHeaders = [],
            AcceptLanguageHeaders = [],
            IncludeInfectiousAgentSpeciesTable = shown,
        }.MapTo());

        var expected = $"includeInfectiousAgentSpeciesTable:{(shown ? "true" : "false")}";
        Assert.Multiple(() =>
        {
            Assert.That(partner, Has.Some.EqualTo(expected), "Partner Report");
            Assert.That(reference, Has.Some.EqualTo(expected), "Reference Report");
        });
    }

    // A parameter that the parameters endpoint lists and the report's own
    // endpoint does not bind would be ignored without a word: the caller's
    // choice is lost under a 200.
    [Test]
    public void EveryParameterOffered_IsReadFromTheQuery()
    {
        // The dataset in the body of a POST fixes these.
        string[] fixedByTheUpload =
        [
            "reportingPeriodFrom", "reportingPeriodTo", "birthWeightFrom", "birthWeightTo",
            "gestationalAgeFrom", "gestationalAgeTo", "includeNonCorePatients", "includeTestData",
        ];
        var partner = PartnerReportApiParameters.Schema.Select(field => field.Name).ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(partner, Is.SubsetOf(QueryNamesOf(PartnerReport.Get)), "GET /partner-report");
            Assert.That(partner.Except(fixedByTheUpload),
                Is.SubsetOf(QueryNamesOf(PartnerReport.Post)), "POST /partner-report");
            Assert.That(ReferenceReportApiParameters.Schema.Select(field => field.Name),
                Is.SubsetOf(QueryNamesOf(ReferenceReport.Get)), "GET /reference-report");
        });
    }

    private static IEnumerable<string> QueryNamesOf(Delegate endpoint)
        => endpoint.Method.GetParameters()
            .Where(parameter => parameter.IsDefined(typeof(FromQueryAttribute), inherit: false))
            .Select(parameter => parameter.Name!);

    private static IEnumerable<string> RenderQmdNamesOf<T>()
        => typeof(T).GetProperties()
            .SelectMany(property => property
                .GetCustomAttributes(typeof(RenderParameterAttribute), inherit: false)
                .Cast<RenderParameterAttribute>()
                .Select(attribute => attribute.Name));
}

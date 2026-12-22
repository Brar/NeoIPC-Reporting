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

    private static IEnumerable<string> RenderQmdNamesOf<T>()
        => typeof(T).GetProperties()
            .SelectMany(property => property
                .GetCustomAttributes(typeof(RenderParameterAttribute), inherit: false)
                .Cast<RenderParameterAttribute>()
                .Select(attribute => attribute.Name));
}

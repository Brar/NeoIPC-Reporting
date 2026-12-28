using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using NUnit.Framework;

namespace NeoIPC.Reporting.Tests;

/// <summary>
/// The two files beside the reports from which a report can tell the release
/// it comes from: <c>VERSION</c> names the last one, and <c>CHANGELOG.md</c>
/// says whether anything has changed since.
/// </summary>
/// <remarks>
/// Runs the image <see cref="SmokeTestImage"/> resolves, as
/// <see cref="ImageFontTests"/> does.
/// </remarks>
[TestFixture]
[Category("Container")]
public class ReportSourcesInImageTests
{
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

    async Task<string> Read(string path)
    {
        var result = await _container!.ExecAsync(["cat", path]);
        Assert.That(result.ExitCode, Is.Zero, result.Stderr);
        return result.Stdout;
    }

    [Test]
    public async Task TheReportsInTheImage_NameTheirRelease()
    {
        var version = (await Read("/toolkit/reports/VERSION")).Trim();
        var headings = (await Read("/toolkit/reports/CHANGELOG.md")).Split('\n')
            .Where(line => line.StartsWith("## ", StringComparison.Ordinal));

        Assert.That(headings, Has.Some.StartsWith($"## [{version}] - "),
            "the changelog describes the release that VERSION names");
    }
}

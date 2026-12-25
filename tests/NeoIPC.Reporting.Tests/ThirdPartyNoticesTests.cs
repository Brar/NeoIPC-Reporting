using System.Diagnostics;
using System.Text.Json;
using NUnit.Framework;

namespace NeoIPC.Reporting.Tests;

/// <summary>
/// Keeps <c>THIRD_PARTY_NOTICES.md</c> in step with the packages that the published output's
/// dependency manifest lists, exactly one entry for each, and holds the last Dockerfile stage to
/// copying that file into <c>/app</c>: an MIT licence asks its copyright and permission notice to
/// accompany every copy of the software, and a published image is a copy.
/// </summary>
[TestFixture]
[Category("Unit")]
public class ThirdPartyNoticesTests
{
    const string NoticesFileRelativePath = "THIRD_PARTY_NOTICES.md";
    const string DockerfileRelativePath = "src/NeoIPC.Reporting/Dockerfile";
    const string SolutionFileName = "NeoIPC-Reporting.sln";

    static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, SolutionFileName))) return dir.FullName;
        }

        throw new InvalidOperationException(
            $"{SolutionFileName} was not found above {AppContext.BaseDirectory}; the notices check reads " +
            "the published output and the Dockerfile from a checkout.");
    }

    string? _publishDirectory;

    /// <summary>
    /// The packages that the published output's dependency manifest lists, mapped to their resolved
    /// versions. Taken from the
    /// published output's <c>NeoIPC.Reporting.deps.json</c> — the manifest of what <c>dotnet publish</c>
    /// laid down — rather than from <c>dotnet list package --include-transitive</c>, whose graph also
    /// names build-only packages whose assemblies never reach the image.
    /// </summary>
    IReadOnlyDictionary<string, string> _runtimePackages = new Dictionary<string, string>();

    [OneTimeSetUp]
    public void PublishTheService()
    {
        var root = RepositoryRoot();
        _publishDirectory = Path.Combine(Path.GetTempPath(), $"neoipc-notices-publish-{Guid.NewGuid():N}");

        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[]
                 {
                     "publish", "src/NeoIPC.Reporting/NeoIPC.Reporting.csproj",
                     "-c", "Release", "-o", _publishDirectory, "/p:UseAppHost=false",
                 })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(10)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("`dotnet publish` of the service did not finish within 10 minutes.");
        }

        if (process.ExitCode != 0)
        {
            Assert.Fail(
                $"`dotnet publish` of the service exited {process.ExitCode}. Last standard error:\n" +
                $"{Tail(stderrTask.Result)}\nLast standard output:\n{Tail(stdoutTask.Result)}");
        }

        var depsPath = Path.Combine(_publishDirectory, "NeoIPC.Reporting.deps.json");
        using var deps = JsonDocument.Parse(File.ReadAllText(depsPath));
        var packages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var library in deps.RootElement.GetProperty("libraries").EnumerateObject())
        {
            // Only packages ship a copyable third-party assembly; the service's own projects appear
            // with type "project" and carry this repository's licence, which the image ships beside.
            // The type is "package" for every package the publish laid down, including one whose
            // assemblies are runtime-specific, so this set does not depend on the machine reading it.
            if (library.Value.GetProperty("type").GetString() != "package") continue;
            var separator = library.Name.IndexOf('/');
            packages[library.Name[..separator]] = library.Name[(separator + 1)..];
        }

        _runtimePackages = packages;
    }

    [OneTimeTearDown]
    public void RemovePublishOutput()
    {
        if (_publishDirectory is null) return;
        try
        {
            Directory.Delete(_publishDirectory, recursive: true);
        }
        catch (IOException)
        {
            // An OS-temp directory the runner reclaims; deleting what was written here is best effort.
        }
    }

    [Test]
    public void EveryRuntimePackageHasANoticesEntry()
    {
        Assert.That(_runtimePackages, Is.Not.Empty,
            "the published output's dependency manifest listed no package; a set-free comparison " +
            "would pass vacuously");
        var entries = ReadNoticesEntries();
        var missing = _runtimePackages
            .Where(package => !entries.Any(entry =>
                string.Equals(entry.Id, package.Key, StringComparison.OrdinalIgnoreCase) &&
                entry.Version == package.Value))
            .Select(package => $"{package.Key} {package.Value}")
            .Order()
            .ToList();
        Assert.That(
            missing, Is.Empty,
            $"these published packages ship without a notices entry in {NoticesFileRelativePath}: " +
            $"{string.Join(", ", missing)}");
    }

    [Test]
    public void NoticesFileCarriesNoEntryForAPackageThatDoesNotShip()
    {
        var entries = ReadNoticesEntries();
        var stale = entries
            .Where(entry => !_runtimePackages.TryGetValue(entry.Id, out var version) || version != entry.Version)
            .Select(entry => $"{entry.Id} {entry.Version}")
            .Order()
            .ToList();
        Assert.That(
            stale, Is.Empty,
            $"these {NoticesFileRelativePath} entries match no package of the published output; the file " +
            $"must describe what ships, and nothing else: {string.Join(", ", stale)}");
    }

    [Test]
    public void TheFinalStageCopiesTheNoticesFileIntoTheImage()
    {
        var dockerfile = File.ReadAllText(Path.Combine(RepositoryRoot(), DockerfileRelativePath));
        var finalStageIndex = dockerfile.IndexOf("FROM final-base AS final", StringComparison.Ordinal);
        Assert.That(finalStageIndex, Is.GreaterThanOrEqualTo(0),
            "the Dockerfile no longer has the final stage this check reads");
        var nextStageIndex = dockerfile.IndexOf("\nFROM ", finalStageIndex, StringComparison.Ordinal);
        Assert.That(nextStageIndex, Is.LessThan(0),
            "a stage appended after the final one becomes the image whenever the build names no " +
            "target, and the notices file would stay in the stage that no longer ships; move the " +
            "COPY along with the new stage, or update this check deliberately");
        var finalStage = dockerfile[finalStageIndex..];
        Assert.That(
            finalStage.Split('\n').Any(line =>
                line.StartsWith($"COPY {NoticesFileRelativePath} /app/{NoticesFileRelativePath}")),
            "the final stage must copy the notices file into /app on a line of its own, beside " +
            "the service's own licence");
    }

    record NoticesEntry(string Id, string Version);

    /// <summary>
    /// The entry headings of <c>THIRD_PARTY_NOTICES.md</c>, each written
    /// <c>## &lt;Package&gt; &lt;version&gt; (SPDX)</c>, no package carrying two of them. Licence
    /// texts sit in fenced code blocks there, so lines starting inside a fence are not read as
    /// headings.
    /// </summary>
    static IReadOnlyList<NoticesEntry> ReadNoticesEntries()
    {
        var path = Path.Combine(RepositoryRoot(), NoticesFileRelativePath);
        if (!File.Exists(path))
        {
            Assert.Fail($"{NoticesFileRelativePath} does not exist at the repository root.");
        }

        var entries = new List<NoticesEntry>();
        var entryIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var insideFence = false;
        foreach (var line in File.ReadLines(path))
        {
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                insideFence = !insideFence;
                continue;
            }

            if (insideFence || !line.StartsWith("## ", StringComparison.Ordinal)) continue;
            var heading = line[3..].Trim();
            var parts = heading.Split(' ');
            if (parts.Length != 3 || !parts[2].StartsWith('(') || !parts[2].EndsWith(')'))
            {
                Assert.Fail($"malformed {NoticesFileRelativePath} heading '## {heading}'" +
                            "; entries read `## <Package> <version> (SPDX)`");
            }

            if (!entryIds.Add(parts[0]))
            {
                Assert.Fail($"duplicate {NoticesFileRelativePath} entry '## {heading}'; " +
                            "a package carries exactly one entry");
            }

            entries.Add(new NoticesEntry(parts[0], parts[1]));
        }

        Assert.That(insideFence, Is.False,
            $"{NoticesFileRelativePath} ends inside a fenced code block; an unbalanced fence would " +
            "desynchronise the heading scan from there on");
        return entries;
    }

    static string Tail(string text)
    {
        var lines = text.Split('\n');
        return string.Join('\n', lines.TakeLast(20));
    }
}

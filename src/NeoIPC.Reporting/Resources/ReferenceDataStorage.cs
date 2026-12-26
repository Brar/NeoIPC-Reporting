using System.Text.Json;
using Microsoft.Extensions.Options;

namespace NeoIPC.Reporting.Resources;

/// <summary>
/// <see cref="FileStorage"/> for admin-uploaded reference datasets
/// (the JSON output of <c>Generate-ReferenceData.R</c>). Mounted at
/// <see cref="ReportingOptions.ReferenceDataDir"/>; data files keep
/// the <c>.json</c> extension.
/// </summary>
public sealed class ReferenceDataStorage : FileStorage
{
    public ReferenceDataStorage(IOptions<ReportingOptions> options)
        : base(options.Value.ReferenceDataDir, "json")
    {
    }

    /// <summary>
    /// What was recorded about the dataset <paramref name="id"/> at its upload,
    /// or <c>null</c> where the sidecar is missing or cannot be read.
    /// </summary>
    public ReferenceDataSidecar? ReadSidecar(string id)
    {
        try
        {
            using var fs = File.OpenRead(MetaPath(id));
            return JsonSerializer.Deserialize<ReferenceDataSidecar>(fs);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Finds the overall dataset that belongs to the dataset of a birth-weight
    /// class or gestational-age range: one over all infants that records the
    /// same settings, the reporting period, the countries, and the sparse-data
    /// threshold among them, and of several the one from the same import, or
    /// else the newest upload. Returns <c>null</c> where there is none, and
    /// where <paramref name="id"/> is itself an overall dataset.
    /// </summary>
    /// <remarks>
    /// The Partner Report takes the network's design effects from it, which the
    /// dataset of a class or range does not hold. A dataset of another network
    /// would give a department wrong confidence intervals without a word, and
    /// one of another period or threshold stops the report, so a dataset whose
    /// settings cannot be compared matches none. The same settings do not mean
    /// the same patients, since records are entered and corrected between two
    /// imports; the effects of a later import are still those of the network.
    /// </remarks>
    public string? FindOverall(string id)
    {
        if (ReadSidecar(id) is not { HasCohortBound: true, SettingsDigest: { } settings } part)
            return null;

        return EnumerateIds()
            .Select(candidate => (Id: candidate, Sidecar: ReadSidecar(candidate)))
            .Where(candidate => candidate.Sidecar is { HasCohortBound: false } overall
                && overall.SettingsDigest == settings
                && File.Exists(DataPath(candidate.Id)))
            .OrderByDescending(candidate =>
                part.DataUpTo is not null && candidate.Sidecar!.DataUpTo == part.DataUpTo)
            .ThenByDescending(candidate => candidate.Sidecar!.CreatedAt)
            .Select(candidate => candidate.Id)
            .FirstOrDefault();
    }
}

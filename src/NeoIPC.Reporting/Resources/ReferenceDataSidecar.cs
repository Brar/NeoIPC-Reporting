using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace NeoIPC.Reporting.Resources;

/// <summary>
/// On-disk shape of the <c>{id}.meta.json</c> sidecar for a reference
/// dataset. Property names are pinned by <c>JsonPropertyName</c> so the
/// disk format stays stable across .NET property renames.
/// </summary>
/// <remarks>
/// The filter fields (<c>ReportingPeriod*</c>, <c>BirthWeight*</c>,
/// <c>GestationalAge*</c>, <c>Countries</c>, <c>IncludeTestUnits</c>,
/// <c>IncludeNonCorePatients</c>) are populated at upload time by
/// <see cref="ReferenceDataMetadataExtractor"/> from the dataset's own
/// metadata block. Operators / partner clients pick a dataset by these
/// fields when filling in <c>?referenceDataId=…</c> on the report
/// endpoints.
/// </remarks>
public sealed record ReferenceDataSidecar
{
    [JsonPropertyName("displayName")]
    public required string DisplayName { get; init; }

    [JsonPropertyName("contentType")]
    public required string ContentType { get; init; }

    [JsonPropertyName("sizeBytes")]
    public required long SizeBytes { get; init; }

    [JsonPropertyName("uploaderUserId")]
    public string? UploaderUserId { get; init; }

    [JsonPropertyName("createdAt")]
    public required DateTimeOffset CreatedAt { get; init; }

    [JsonPropertyName("reportingPeriodFrom")]
    public DateOnly? ReportingPeriodFrom { get; init; }

    [JsonPropertyName("reportingPeriodTo")]
    public DateOnly? ReportingPeriodTo { get; init; }

    [JsonPropertyName("birthWeightFrom")]
    public int? BirthWeightFrom { get; init; }

    [JsonPropertyName("birthWeightTo")]
    public int? BirthWeightTo { get; init; }

    [JsonPropertyName("gestationalAgeFrom")]
    public int? GestationalAgeFrom { get; init; }

    [JsonPropertyName("gestationalAgeTo")]
    public int? GestationalAgeTo { get; init; }

    [JsonPropertyName("countries")]
    public string[]? Countries { get; init; }

    [JsonPropertyName("includeTestUnits")]
    public bool IncludeTestUnits { get; init; }

    [JsonPropertyName("includeNonCorePatients")]
    public bool IncludeNonCorePatients { get; init; }

    /// <summary>
    /// Whether the dataset leaves tables out, as that of a birth-weight class
    /// or gestational-age range does.
    /// </summary>
    [JsonPropertyName("lacksTables")]
    public bool LacksTables { get; init; }

    /// <summary>
    /// A digest of every setting that the dataset records but its birth-weight
    /// and gestational-age limits, equal for the datasets of one edition. It is
    /// <c>null</c> where the extraction script finds that no other dataset can
    /// be matched with this one, as for a selection of departments, and in a
    /// sidecar that does not record it.
    /// </summary>
    [JsonPropertyName("settingsDigest")]
    public string? SettingsDigest { get; init; }

    /// <summary>
    /// DHIS2's own time when the dataset's records were imported, which the
    /// datasets calculated from one import share.
    /// </summary>
    [JsonPropertyName("dataUpTo")]
    public DateTimeOffset? DataUpTo { get; init; }

    /// <summary>
    /// Whether the dataset describes a birth-weight class or gestational-age
    /// range rather than all infants.
    /// </summary>
    [JsonIgnore]
    public bool HasCohortBound =>
        BirthWeightFrom is not null || BirthWeightTo is not null
        || GestationalAgeFrom is not null || GestationalAgeTo is not null;

    /// <summary>The sidecar of an upload, from what the extraction script found in it.</summary>
    public static ReferenceDataSidecar OfUpload(
        string displayName, long sizeBytes, string? uploaderUserId, DateTimeOffset createdAt,
        ExtractedReferenceDataMetadata metadata) =>
        new()
        {
            DisplayName = displayName,
            ContentType = "application/json",
            SizeBytes = sizeBytes,
            UploaderUserId = uploaderUserId,
            CreatedAt = createdAt,
            ReportingPeriodFrom = metadata.ReportingPeriodFrom,
            ReportingPeriodTo = metadata.ReportingPeriodTo,
            BirthWeightFrom = metadata.BirthWeightFrom,
            BirthWeightTo = metadata.BirthWeightTo,
            GestationalAgeFrom = metadata.GestationalAgeFrom,
            GestationalAgeTo = metadata.GestationalAgeTo,
            Countries = metadata.Countries,
            IncludeTestUnits = metadata.IncludeTestUnits,
            IncludeNonCorePatients = metadata.IncludeNonCorePatients,
            LacksTables = metadata.LacksTables,
            SettingsDigest = metadata.ComparableSettings is { } settings
                ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(settings)))
                : null,
            DataUpTo = metadata.DataUpTo,
        };
}

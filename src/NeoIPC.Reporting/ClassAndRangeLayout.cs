using System.Text.Json;

namespace NeoIPC.Reporting;

/// <summary>
/// The tables and figures that the Reference Report of a birth-weight class or
/// gestational-age range prints: the report's own defaults, changed by the
/// preset the reports ship for it.
/// </summary>
/// <remarks>
/// neoipcr leaves the tables that this report does not print out of the
/// reference dataset of a class or range, all but the summary of the
/// validation, and the report stops at a table it is asked for and does not
/// find. neoipc-app asks for tables on every request, whatever the dataset, so
/// what the dataset lacks is switched off here rather than left to the caller.
/// The preset is read from the report sources, whose build of these reports
/// applies the same one.
/// </remarks>
static class ClassAndRangeLayout
{
    const string PresetName = "class-range-edition";

    /// <summary>
    /// Switches off the tables and figures that the report of a class or range
    /// does not print, and keeps the caller's choice for the others. Report
    /// sources without the preset leave the parameters as they are.
    /// </summary>
    public static ReferenceReportApiParameters Apply(
        ReferenceReportApiParameters parameters, string reportsSourceDir)
    {
        if (ReadPreset(reportsSourceDir) is not { } preset) return parameters;

        var printedByDefault = ReferenceReportApiParameters.Schema
            .Where(field => field.Default == "true")
            .Select(field => field.Name)
            .ToHashSet(StringComparer.Ordinal);

        return parameters with
        {
            IncludeValidationSummaryTable =
                Keep(nameof(parameters.IncludeValidationSummaryTable), parameters.IncludeValidationSummaryTable),
            IncludeBirthWeightFigure =
                Keep(nameof(parameters.IncludeBirthWeightFigure), parameters.IncludeBirthWeightFigure),
            IncludeGestationalAgeFigure =
                Keep(nameof(parameters.IncludeGestationalAgeFigure), parameters.IncludeGestationalAgeFigure),
            IncludeIncidenceDensityTable =
                Keep(nameof(parameters.IncludeIncidenceDensityTable), parameters.IncludeIncidenceDensityTable),
            IncludeDeviceAssociatedIncidenceDensityTable =
                Keep(nameof(parameters.IncludeDeviceAssociatedIncidenceDensityTable), parameters.IncludeDeviceAssociatedIncidenceDensityTable),
            IncludeAgentPerInfectionRateTable =
                Keep(nameof(parameters.IncludeAgentPerInfectionRateTable), parameters.IncludeAgentPerInfectionRateTable),
            IncludeInfectiousAgentDetectionRateTable =
                Keep(nameof(parameters.IncludeInfectiousAgentDetectionRateTable), parameters.IncludeInfectiousAgentDetectionRateTable),
            IncludeInfectiousAgentSpeciesTable =
                Keep(nameof(parameters.IncludeInfectiousAgentSpeciesTable), parameters.IncludeInfectiousAgentSpeciesTable),
            IncludeRiskDensityRateTable =
                Keep(nameof(parameters.IncludeRiskDensityRateTable), parameters.IncludeRiskDensityRateTable),
            IncludeAntibioticUtilisationTable =
                Keep(nameof(parameters.IncludeAntibioticUtilisationTable), parameters.IncludeAntibioticUtilisationTable),
            IncludeSurgicalProcedureRateTable =
                Keep(nameof(parameters.IncludeSurgicalProcedureRateTable), parameters.IncludeSurgicalProcedureRateTable),
            IncludeSsiRateTable =
                Keep(nameof(parameters.IncludeSsiRateTable), parameters.IncludeSsiRateTable),
            IncludeSsiRateGroupsAndStrata =
                Keep(nameof(parameters.IncludeSsiRateGroupsAndStrata), parameters.IncludeSsiRateGroupsAndStrata),
            IncludeResistantPathogenInfectionRateTable =
                Keep(nameof(parameters.IncludeResistantPathogenInfectionRateTable), parameters.IncludeResistantPathogenInfectionRateTable),
            IncludeOrganismResistanceRateTable =
                Keep(nameof(parameters.IncludeOrganismResistanceRateTable), parameters.IncludeOrganismResistanceRateTable),
            IncludeAntibioticResistanceTestRateTable =
                Keep(nameof(parameters.IncludeAntibioticResistanceTestRateTable), parameters.IncludeAntibioticResistanceTestRateTable),
            IncludeSecondaryBsiRateTable =
                Keep(nameof(parameters.IncludeSecondaryBsiRateTable), parameters.IncludeSecondaryBsiRateTable),
        };

        bool? Keep(string propertyName, bool? requested)
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(propertyName);
            var printed = preset.TryGetValue(name, out var value) ? value : printedByDefault.Contains(name);
            return printed ? requested : false;
        }
    }

    static Dictionary<string, bool>? ReadPreset(string reportsSourceDir)
    {
        var path = ReportConfigEndpoints.PresetsPath(reportsSourceDir, QuartoReferenceReportProducer.ReportName);
        if (!File.Exists(path)) return null;

        using var file = JsonDocument.Parse(File.ReadAllText(path));
        if (!file.RootElement.TryGetProperty("presets", out var presets)
            || !presets.TryGetProperty(PresetName, out var preset))
            return null;

        return preset.EnumerateObject()
            .Where(entry => entry.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            .ToDictionary(entry => entry.Name, entry => entry.Value.GetBoolean(), StringComparer.Ordinal);
    }
}

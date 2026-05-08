using System.Text.Json.Serialization;

namespace MilsimPlanning.Api.Models.Channels;

/// <summary>
/// Represents a single unit's frequency assignment for export
/// </summary>
public record FrequencyAssignmentExportDto(
    [property: JsonPropertyName("unit")]
    string Unit,

    [property: JsonPropertyName("primary_frequency")]
    decimal? PrimaryFrequency,

    [property: JsonPropertyName("alternate_frequency")]
    decimal? AlternateFrequency
);

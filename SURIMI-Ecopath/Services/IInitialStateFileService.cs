namespace Ecopath.Services;

/// <summary>
/// Reads default harvest control rule data from scenario input files.
/// </summary>
/// <remarks>
/// This service uses the application's shared blob store. Call these methods before simulation
/// initialization changes the blob store's active scenario subdirectory.
/// </remarks>
public interface IInitialStateFileService
{
    /// <summary>
    /// Identifies a species using its complete species, length-class, age, and life-stage key.
    /// </summary>
    public readonly record struct SpeciesKey(string SpeciesCode, string LengthClass, string Age, string LifeStage);

    /// <summary>
    /// Gets the name of the initial HCR data file for a scenario.
    /// </summary>
    public static string FileName(string scenarioName) => $"{scenarioName}_initial_hrc_data.csv";

    /// <summary>
    /// Initial harvest control rule data for one species.
    /// </summary>
    public readonly record struct InitialHcrData(double DefaultBiomassLimit, double DefaultBiomassBase, double DefaultFMax);

    /// <summary>
    /// Reads the default harvest control rule reference levels. Legacy biomass and catch columns are ignored.
    /// </summary>
    /// <param name="scenarioName">The scenario subdirectory containing the initial HCR data file.</param>
    /// <param name="cancellationToken">A token that can cancel the read.</param>
    /// <returns>Initial HCR data keyed by the complete species identity. Reference levels that are absent from the file are returned as zero.</returns>
    /// <exception cref="InvalidDataException">The file has invalid species keys or reference levels, or contains no species.</exception>
    Task<Dictionary<SpeciesKey, InitialHcrData>> ReadInitialHCRDataAsync(string scenarioName, CancellationToken cancellationToken);
}

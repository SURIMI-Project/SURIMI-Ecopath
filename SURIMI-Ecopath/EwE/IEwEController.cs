using SURIMI.Datamodel;

namespace Ecopath.EwE
{
    public interface IEwEController
    {
        EwEController.RunStates RunState { get; }
        bool IsWaiting { get; }
        Task<int> StartAsync(SurimiContract surimiContract, string scenarioName, string climateScenarioCode, CancellationToken cancellationToken);
        Task<bool> ContinueAsync(int timeoutMs = 60000);

        /// <summary>Cooperatively stops the simulation and waits for its worker and completion callbacks before teardown.</summary>
        /// <returns>True after teardown; false on timeout, leaving the core and worker intact for a later retry.</returns>
        Task<bool> StopAsync(int timeoutMs = 10000);

        Task<bool> UpdatePricesAsync(List<SpeciesPrice> speciesPrices);
        Task<Biomass> GetBiomassAsync();
        Task<List<SalesSummary>> GetSalesSummariesAsync(DateTime start, DateTime end);
        Task<CatchDispositionSummary> GetCatchDispositionSummaryAsync(DateTime start, DateTime end);
        Task<bool> UpdateCatchDispositionSummaryAsync(CatchDispositionSummary catchDispositionSummary);
        Task<bool> UpdateRegulationsAsync(RegulationsSummary regulations);
        Task<FishingActivitySummary> GetFishingActivityAsync();
    }
}

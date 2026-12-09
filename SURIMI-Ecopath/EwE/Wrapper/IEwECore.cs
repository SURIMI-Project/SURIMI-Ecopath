using EwECore;
using EwECore.Auxiliary;
using EwECore.SpatialData;

namespace Ecopath.EwE.Wrapper
{
    /// <summary>
    /// this interface defines the cCore functionality that is used by the Ecopath application.
    /// </summary>
    public interface IEwECore
    {
        IPluginManager PluginManager { get; }
        cEcopathDataStructures EcopathDataStructures { get; }
        cEcospaceDataStructures EcospaceDataStructures { get; }
        cSpatialDataConnectionManager SpatialDataConnectionManager { get; }
        cEcospaceBasemap EcospaceBasemap { get; }
        int nFleets { get; }
        bool EcospacePaused { get; set; }
        bool LoadModel(string modelName);
        bool RunEcopath(ref bool isBalanced);
        bool LoadEcosimScenario(int scenario);
        bool LoadTimeSeries(int timeSeries);
        cEcoSimModelParameters EcosimModelParameters { get; }
        bool RunEcosim();
        bool LoadEcospaceScenario(int scenario);
        void DiscardChanges();
        void CloseModel();

        /// <summary>Requests a cooperative stop and releases the Ecospace pause. The caller must wait for RunEcospace to return before teardown.</summary>
        void StopEcospace();

        /// <summary>Runs Ecospace synchronously on the calling thread, including completion callbacks. Do not start a second engine-owned worker.</summary>
        void RunEcospace(ref cCore.EcoSpaceInterfaceDelegate? dgt);

        void Dispose();
        cEcospaceModelParameters EcospaceModelParameters { get; }
        public cAuxiliaryData AuxillaryData(string strValueId);
        cEcoPathGroupInput get_EcopathGroupInputs(int iGroup);
        cTaxon get_Taxon(int iTaxa);
        cStanzaGroup get_StanzaGroups(int v);
        cCoreInputOutputBase? get_EcopathFleetInputs(int index);

        /// <summary>Gets the MSE stock-recruitment parameters for a one-based EwE group index.</summary>
        (float RstockRatio, float RHalfB0Ratio, float CvRec) GetMseRecruitment(int groupIndex);

        /// <summary>Gets the MSE target fishing mortality policy (BLim, BBase and Fmax) for a one-based EwE group index.</summary>
        (float BLim, float BBase, float FMax) GetDefaultHarvestControlRules(int groupIndex);

        /// <summary>Gets the configured MSE quota share for one-based EwE fleet and group indices.</summary>
        float GetMseQuotaShare(int fleetIndex, int groupIndex);

        /// <summary>
        /// Get/set the output path for simulation results.     
        /// </summary>
        string OutputPath { get; set; }

        public int nGroups { get; }
        int nTaxon { get; }

        // --- Lifecycle ---

        /// <summary>Creates the underlying cCore and cPluginManager. Must be called before any other member.</summary>
        void Initialize();

        /// <summary>Discards changes, closes and disposes the underlying cCore and cPluginManager, resetting this instance to an uninitialized state. Call only after RunEcospace has returned.</summary>
        void Teardown();

        // --- Utility methods ---

        DateTime EcosimTimestepToAbsoluteTime(int iTimestep);
        int AbsoluteTimeToEcosimTimestep(DateTime dt);

        DateTime EcospaceTimestepToAbsoluteTime(int iTimestep);
        int AbsoluteTimeToEcospaceTimestep(DateTime dt);
    }
}

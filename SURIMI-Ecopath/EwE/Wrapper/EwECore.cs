using System.Runtime.Loader;
using EwECore;
using EwECore.Auxiliary;
using EwECore.SpatialData;

namespace Ecopath.EwE.Wrapper
{
    /// <summary>
    /// This class encapsulates the cCore, and provides an implementation of the <see cref="IEwECore"/> interface.
    /// <para>
    /// Instances start uninitialized. Call <see cref="Initialize"/> before using any other member,
    /// and <see cref="Teardown"/> to release all resources afterwards.
    /// </para>
    /// </summary>
    public class EwECore : IEwECore
    {
        /// <summary>The <see cref="cCore"/> to operate on. Null until <see cref="Initialize"/> is called.</summary>
        private cCore? m_core;
        private IPluginManager? m_pluginManager;

        static EwECore()
        {
            // StartAsync needs the bridge type during JIT compilation, before it can discover plugins.
            AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "Plugins", "BridgePlugin", "Eii.Ecopath.BridgePlugin.dll"));
        }

        // -----------------------------------------------------------------------
        // Lifecycle
        // -----------------------------------------------------------------------

        /// <inheritdoc/>
        public void Initialize()
        {
            m_core = new cCore();
            m_core.PluginManager = new cPluginManager();
            m_pluginManager = new PluginManager(m_core.PluginManager);
        }

        /// <inheritdoc/>
        public void Teardown()
        {
            if (m_core == null) return;
            // Clear all modifications made to core data, if any
            m_core.DiscardChanges();
            m_core.CloseModel();
            m_core.Dispose();
            m_core = null;
            m_pluginManager = null;
        }

        // -----------------------------------------------------------------------
        // Guard
        // -----------------------------------------------------------------------

        private cCore Core
        {
            get
            {
                if (m_core == null)
                    throw new InvalidOperationException("EwECore is not initialized. Call Initialize() first.");
                return m_core;
            }
        }

        // -----------------------------------------------------------------------
        // IEwECore members
        // -----------------------------------------------------------------------

        public cEcopathDataStructures EcopathDataStructures => Core.EcopathDataStructures;

        public cEcospaceDataStructures EcospaceDataStructures => Core.EcospaceDataStructures;

        public cSpatialDataConnectionManager SpatialDataConnectionManager => Core.SpatialDataConnectionManager;

        public cEcospaceBasemap EcospaceBasemap => Core.EcospaceBasemap;

        public int nFleets => Core.nFleets;

        public bool EcospacePaused { get => Core.EcospacePaused; set => Core.EcospacePaused = value; }

        public cEcoSimModelParameters EcosimModelParameters => Core.EcosimModelParameters;

        public cEcospaceModelParameters EcospaceModelParameters => Core.EcospaceModelParameters;

        public void CloseModel() => Core.CloseModel();

        public void DiscardChanges() => Core.DiscardChanges();

        public void Dispose() => Core.Dispose();

        public bool LoadEcosimScenario(int scenario) => Core.LoadEcosimScenario(scenario);

        public bool LoadEcospaceScenario(int scenario) => Core.LoadEcospaceScenario(scenario);

        public bool LoadModel(string modelName) => Core.LoadModel(modelName);

        public bool LoadTimeSeries(int timeSeries) => Core.LoadTimeSeries(timeSeries);

        public bool RunEcopath(ref bool isBalanced) => Core.RunEcopath(ref isBalanced);

        public bool RunEcosim() => Core.RunEcosim();

        /// <inheritdoc />
        public void RunEcospace(ref cCore.EcoSpaceInterfaceDelegate? dgt)
        {
            if (!Core.RunEcospace(ref dgt, RunOnThread: false))
                throw new InvalidOperationException("Ecospace run failed.");
        }

        /// <inheritdoc />
        public void StopEcospace() => Core.StopEcospace();

        public cAuxiliaryData AuxillaryData(string strValueId) => Core.get_AuxillaryData(strValueId);

        public cEcoPathGroupInput get_EcopathGroupInputs(int iGroup) => Core.get_EcopathGroupInputs(iGroup);

        /// <inheritdoc />
        public (float RstockRatio, float RHalfB0Ratio, float CvRec) GetMseRecruitment(int groupIndex)
        {
            var inputs = Core.MSEManager.get_GroupInputs(groupIndex);
            return (inputs.ForcastGain, inputs.RHalfB0Ratio, inputs.RecruitmentCV);
        }

        /// <inheritdoc />
        public (float BLim, float BBase, float FMax) GetDefaultHarvestControlRules(int groupIndex)
        {
            var inputs = Core.MSEManager.get_GroupInputs(groupIndex);
            return (inputs.BLim, inputs.BBase, inputs.FOpt);
        }

        /// <inheritdoc />
        public float GetMseQuotaShare(int fleetIndex, int groupIndex) =>
            Core.MSEManager.get_EcopathFleetInputs(fleetIndex).get_QuotaShare(groupIndex);
        public cTaxon get_Taxon(int iTaxa) => Core.get_Taxon(iTaxa);

        public cStanzaGroup get_StanzaGroups(int v) => Core.get_StanzaGroups(v);

        public cCoreInputOutputBase? get_EcopathFleetInputs(int index) => Core.get_EcopathFleetInputs(index);

        public int nGroups => Core.nGroups;

        public int nTaxon => Core.nTaxon;

        IPluginManager IEwECore.PluginManager
        {
            get
            {
                if (m_pluginManager == null)
                    throw new InvalidOperationException("EwECore is not initialized. Call Initialize() first.");
                return m_pluginManager;
            }
        }

        public string OutputPath { get => Core.OutputPath; set => Core.OutputPath = value; }

        public DateTime EcosimTimestepToAbsoluteTime(int iTime) => Core.EcosimTimestepToAbsoluteTime(iTime);
        public int AbsoluteTimeToEcosimTimestep(DateTime dt) => Core.AbsoluteTimeToEcosimTimestep(dt);

        public DateTime EcospaceTimestepToAbsoluteTime(int iTime) => Core.EcospaceTimestepToAbsoluteTime(iTime);
        public int AbsoluteTimeToEcospaceTimestep(DateTime dt) => Core.AbsoluteTimeToEcospaceTimestep(dt);
    }
}

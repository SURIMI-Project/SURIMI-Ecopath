using Ecopath.EwE;
using Ecopath.EwE.Wrapper;
using Eii.BlobStore;
using Eii.ControlledVocabularies.Common;
using Eii.ControlledVocabularies.Context;
using Eii.ControlledVocabularies.Core;
using Eii.ControlledVocabularies.Descriptors;
using Eii.ControlledVocabularies.Registries;
using Eii.ControlledVocabularies.Resolve;
using Eii.ControlledVocabularies.Utils;
using Eii.ControlledVocabularies.Vocabularies;
using EwECore;
using SURIMI.Datamodel;

namespace Ecopath.Services
{

    /// <inheritdoc />
    public partial class EwEConfigurationService : IEwEConfigurationService
    {
        /// <summary>
        /// MultiLevelKey -> EwE item mapping
        /// </summary>
        /// <remarks>
        /// <list type="bullet">
        /// <item>"Species.SpeciesCode=<value>{;Species.Stage=<value>}" -> iGroup + proportion"</item>
        /// <item>"FleetSegment.GearCode=<value>;FleetSegment.countrycode=<value>" -> iFleet</item>
        /// <item>"GearCode=<value>;MarketCode=<value>" -> iFleet</item>
        /// </list>
        /// </remarks>
        private readonly List<EwEMapping> m_mappings = new();
        private readonly IKeyFieldDescriptorRegistry m_keyFieldDescriptorRegistry;
        private readonly IVocabularyRegistry m_vocabularies;
        private readonly IMultiLevelKeyFactory m_multiLevelKeyFactory;
        private readonly ILogger<EwEConfiguration> m_logger;
        private readonly IBlobStore m_blobStore;
        private readonly ISurimiContractToEwEService m_surimiContractToEwEService;

        private class EwEMappingComparer : IComparer<EwEMapping>
        {
            public int Compare(EwEMapping? x, EwEMapping? y)
            {
                if (x == null && y == null)
                    return 0;
                else if (x == null)
                    return -1;
                else if (y == null)
                    return 1;

                if (x.Index < y.Index) return -1;
                if (x.Index > y.Index) return 1;
                return string.Compare(x.ToString(), y.ToString());
            }
        }

        public EwEConfigurationService(IKeyFieldDescriptorRegistry keyFieldDescriptorRegistry, IMultiLevelKeyFactory multiLevelKeyFactory, ILogger<EwEConfiguration> logger, IVocabularyRegistry vocabularies, IBlobStore blobStore, ISurimiContractToEwEService surimiContractToEwEService)
        {
            m_keyFieldDescriptorRegistry = keyFieldDescriptorRegistry;
            m_multiLevelKeyFactory = multiLevelKeyFactory;
            m_logger = logger;
            m_vocabularies = vocabularies;
            m_blobStore = blobStore;
            m_surimiContractToEwEService = surimiContractToEwEService;
        }

        /// <inheritdoc />
        public async Task<IEwEConfiguration> CreateConfigurationAsync(string scenarioName, DateTime startDateTime, DateTime maximumEndDateTime, CancellationToken cancellationToken)
        {
            // Keep each scenario's inputs and outputs under its own blob-store key prefix.
            if (string.IsNullOrWhiteSpace(scenarioName) || scenarioName is "." or ".." ||
                scenarioName.IndexOfAny(['/', '\\', ':']) >= 0 || Path.IsPathRooted(scenarioName))
                throw new ArgumentException("ScenarioName must be a single non-empty subdirectory name.", nameof(scenarioName));

            var modelName = $"{scenarioName}.eiixml";
            var scenarioModelKey = $"{scenarioName}/{modelName}";
            if (!await m_blobStore.ExistsAsync(scenarioModelKey, PathType.Input, cancellationToken))
                throw new FileNotFoundException($"EwE model file '{scenarioModelKey}' cannot be found.", scenarioModelKey);

            // If connected to a remote blob store, copy the scenario directory locally to the Includes folder
            await m_blobStore.CopyToLocalDirectoryOrIgnoreAsync(scenarioName, PathType.Input, cancellationToken);
            var localModelFile = Path.Combine(m_blobStore.LocalInputRoot, scenarioName, modelName);

            var configuration = new EwEConfiguration()
            {
                ModelName = modelName,
                EcosimScenario = 1,
                EcosimTimeSeries = 0,
                EcospaceScenario = 1,
                MaxRunYears = (maximumEndDateTime.Year - startDateTime.Year) + 1,
//#if DEBUG
//                // Just to speed up the process of testing :P
//                SpinupYears = 1,
//                StartYear = 2001,
//#else
                SpinupYears = 10,   // TODO: RK Doesn't this have to come from the model?
                StartYear = startDateTime.Year, // The year that the simulation starts
//#endif
                LocalModelFile = localModelFile
            };

            var reg = ModelContextDescriptorRegistry.Create();
            var context = new ModelContext(reg, m_multiLevelKeyFactory);

            //// ToDo: make this real once the model has loaded
            //context.SetModelName("EwE Demo");
            //context.SetAreaName("NE Atlantic");
            //context.SetBoundingBox(35.0, -25.0, 70.0, 20.0);
            //context.SetYears(1990, 2020);
            //context.SetTimestamp(DateTime.UtcNow);

            return configuration;
        }


        #region Persistence

        public async Task<bool> LoadAsync(IEwECore core, IEwEConfiguration configuration, SurimiContract surimiContract, string scenarioName)
        {
            m_mappings.Clear();

            // Load fleet segment mappings from the semantics file

            // commented this out because the speciesmappings.csv file is now generated from the model, and the semantics file is not used for species mappings
            // WriteSpeciesMappingsFromModel(core, configuration, surimiContract.Items.Species);

            await m_surimiContractToEwEService.ReadSemanticMappings(m_mappings, core, scenarioName);

            if (surimiContract.Items == null || surimiContract.Items.Species == null || surimiContract.Items.Species.Count == 0)
            {
                throw new Exception("No species mappings found in configuration contract; species will not be resolved to functional groups");
            }

            m_mappings.Sort(new EwEMappingComparer());

            return true;
        }

        public bool Save(cCore core)
        {
            return true;
        }

        #endregion // Persistence

        #region Consulting the registry

        public IEnumerable<EwEMappingMatch> ResolveEwEGroupFromSpecies(string speciescode)
        {
            IMultiLevelKey key = m_multiLevelKeyFactory.FromPairs([(SpeciesFields.SpeciesCode, speciescode)], KeyDomain.Species, m_keyFieldDescriptorRegistry);
            return ResolveEwEGroup(key);
        }

        public IEnumerable<EwEMappingMatch> ResolveEwEGroupFromSpecies(SURIMI.Datamodel.Species species)
        {
            return ResolveEwEGroup(m_multiLevelKeyFactory.FromObject(species, KeyDomain.Species, m_keyFieldDescriptorRegistry));
        }

        /// <summary>
        /// Find all the groups from MLK species records.
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        /// 
        public IEnumerable<EwEMappingMatch> ResolveEwEGroup(IMultiLevelKey key)
        {
            if (key.Domain != KeyDomain.Species)
                yield break;

            var resolver = new StrategyKeyResolver(this.m_mappings, this.m_keyFieldDescriptorRegistry.GetAll(KeyDomain.Species));
            foreach (var match in resolver.FindAllMatches(key))
                yield return new EwEMappingMatch((EwEMapping)match.MatchedKey, match.Score);
        }

        /// <summary>
        /// Find the EwE fleets that match a given SURIMI fleet segment
        /// </summary>
        /// <param name="fleetsegment"></param>
        /// <returns></returns>
        public IEnumerable<EwEMappingMatch> ResolveEwEFleets(SURIMI.Datamodel.FleetSegment fleetsegment)
        {
            var resolver = new StrategyKeyResolver(this.m_mappings, this.m_keyFieldDescriptorRegistry.GetAll(KeyDomain.FleetSegment));
            foreach (var match in resolver.FindAllMatches(m_multiLevelKeyFactory.FromObject(fleetsegment, KeyDomain.FleetSegment, m_keyFieldDescriptorRegistry)))
                yield return new EwEMappingMatch((EwEMapping)match.MatchedKey, match.Score);
        }

        public IEnumerable<EwEMappingMatch> ResolveEwEFleet(string marketcode)
        {
            IMultiLevelKey key = m_multiLevelKeyFactory.FromPairs([(MarketFields.MarketCode, marketcode)], KeyDomain.Market, m_keyFieldDescriptorRegistry);
            var resolver = new StrategyKeyResolver(this.m_mappings, this.m_keyFieldDescriptorRegistry.GetAll(KeyDomain.Market));
            foreach (var match in resolver.FindAllMatches(key))
                yield return new EwEMappingMatch((EwEMapping)match.MatchedKey, match.Score);
        }

        /// <inheritdoc />
        public EwEMapping? FindMapping(int iIndex, KeyDomain domain)
        {
            return m_mappings.FirstOrDefault(m => m.Index == iIndex && m.Domain == domain);
        }

        #endregion // Consulting the registry

        #region Mappings

        /// <inheritdoc />
        public IEnumerable<EwEMapping> Mappings(KeyDomain domain)
        {
            foreach (var kvp in m_mappings.Where(n => n.Domain == domain))
                yield return kvp;
        }

        #endregion // Mappings

        #region Smarts 

        /// <summary>
        /// Load the species key -> FN group mappings from the model. 
        /// </summary>
        /// <param name="core"></param>
        /// <remarks>
        /// The species mappings are intended for all fisheries-related accounting in SURIMI, and
        /// only applies to fished groups. Species that are not fished, or fished functional groups 
        /// without taxonomic records / species attached, are not registered here.
        /// </remarks>
        private void WriteSpeciesMappingsFromModel(IEwECore core, IEwEConfiguration configuration, List<Species> speciesList)
        {
            // The name of the vocabulary is implied here, but should be read from the species code
            IControlledVocabulary? vocSpecies = m_vocabularies.Get("asfis");
            IControlledVocabulary? vocLifeStage = m_vocabularies.Get("surimi.lifestage");

            if (vocSpecies == null || vocLifeStage == null) return;

            string csvFilePath = Path.GetFullPath(@".\speciesmappings.csv");
            StreamWriter writerContract = new StreamWriter(csvFilePath);

            foreach (int iGroup in configuration.FishedGroups)
            {
                cEcoPathGroupInput grp = core.get_EcopathGroupInputs(iGroup);
                for (int iTaxa = 1; iTaxa <= grp.NTaxon; iTaxa++)
                {
                    cTaxon taxon = core.get_Taxon(grp.get_iTaxon(iTaxa));
                    string code = taxon.CodeFAO;
                    string ls = "";

                    if (String.IsNullOrEmpty(code))
                    {
                        // Make robust to encoding imperfections
                        string common = FieldPolicy.ForValue(taxon.Common, FieldKind.Label);
                        if (string.IsNullOrEmpty(common))
                            common = taxon.Genus + ' ' + taxon.Species;
                        code = vocSpecies.FindCode(common);

                        // Last resort: try spp.    
                        if (string.IsNullOrEmpty(code))
                        {
                            common = common.Substring(0, Math.Max(0, common.LastIndexOf(' '))) + " spp.";
                            code = vocSpecies.FindCode(common);
                        }
                    }

                    if (!speciesList.Any(s => s.SpeciesCode == code))
                    {
                        m_logger.LogInformation("Skipping taxon '{taxon}'; code '{code}' not found in SURIMI contract", taxon.Common, code);
                        continue;
                    }

                    writerContract.WriteLine(",");
                    writerContract.WriteLine("{");
                    writerContract.Write("    \"Source\": \"speciescode=" + code);
                    if (taxon.iStanza > 0)
                    {
                        ls = vocLifeStage.FindCode(grp.Name);
                        writerContract.Write(";lifestage=" + ls);
                    }
                    writerContract.WriteLine("\"");
                    writerContract.WriteLine("    \"Target\": \"model=group;DBID=" + grp.DBID + "\"");
                    writerContract.Write("}");

                } // for iTaxa
            } // for iGroup

            writerContract.Flush();
            writerContract.Close();
        }

        #endregion // Smarts
    }
}

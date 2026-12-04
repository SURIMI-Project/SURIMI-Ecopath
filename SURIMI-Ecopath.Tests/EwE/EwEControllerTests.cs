using System.Reflection;
using System.Runtime.CompilerServices;
using Ecopath.EwE;
using Ecopath.EwE.Wrapper;
using Ecopath.Services;
using Eii.BlobStore;
using Eii.ControlledVocabularies.Common;
using Eii.ControlledVocabularies.Core;
using Eii.ControlledVocabularies.Descriptors;
using EwEBridge.Ecospace;
using EwECore;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using SURIMI.Datamodel;
using Xunit;

namespace Ecopath.Tests.EwE
{
    public class EwEControllerTests
    {
        private readonly Mock<ILogger<EwEController>> _loggerMock = new();
        private readonly Mock<IEwEConfigurationService> _configServiceMock = new();
        private readonly Mock<IEwECore> _coreMock = new();
        private readonly Mock<IPluginManager> _pluginManagerMock = new();
        private readonly Mock<IKeyFieldDescriptorRegistry> _keyFieldDescriptorRegistryMock = new Mock<IKeyFieldDescriptorRegistry>();
        private readonly Mock<IMultiLevelKeyFactory> _multiLevelKeyFactoryMock = new Mock<IMultiLevelKeyFactory>();
        private readonly Mock<IBlobStore> _blobStoreMock = new();
        private readonly Mock<IHcrInitialisationFileService> _hcrInitialisationFileServiceMock = new();

        public EwEControllerTests()
        {
            // The bridge assembly lives in Plugins\BridgePlugin and is only preloaded by the EwECore static constructor.
            // IEwECore is mocked here, so trigger that loader explicitly before any test method referencing bridge types is JIT-compiled.
            RuntimeHelpers.RunClassConstructor(typeof(Ecopath.EwE.Wrapper.EwECore).TypeHandle);

            // No plugin/bridge setup here — Initialize() is now called in StartAsync, not in the constructor.
            // Tests that exercise StartAsync should set up _coreMock.Initialize(), PluginManager, LoadPlugins(), and GetPlugins().
        }

        [Fact]
        public void Constructor_SetsRunStateToIdle()
        {
            // Arrange


            // Act
            var controller = new EwEController(_loggerMock.Object, _configServiceMock.Object, _coreMock.Object, _keyFieldDescriptorRegistryMock.Object, _multiLevelKeyFactoryMock.Object, _blobStoreMock.Object, _hcrInitialisationFileServiceMock.Object);

            // Assert
            controller.RunState.Should().Be(EwEController.RunStates.idle);
            // Initialize() must NOT be called at construction — cCore is created lazily in StartAsync
            _coreMock.Verify(c => c.Initialize(), Times.Never);
        }

        [Theory]
        [InlineData(true, true, false)]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        [InlineData(true, false, true)]
        [InlineData(false, true, false)]
        [InlineData(false, true, true)]
        [InlineData(false, false, false)]
        [InlineData(false, false, true)]
        public void EndTimeStep_CapturesHcrCatchOnlyDuringEnabledSpinUp(bool enabled, bool inSpinUp, bool shouldPause)
        {
            var controller = new EwEController(_loggerMock.Object, _configServiceMock.Object, _coreMock.Object, _keyFieldDescriptorRegistryMock.Object, _multiLevelKeyFactoryMock.Object, _blobStoreMock.Object, _hcrInitialisationFileServiceMock.Object);
            var spaceData = new cEcospaceDataStructures(null!) { bInSpinUp = inSpinUp };
            _coreMock.SetupGet(core => core.EcospaceDataStructures).Returns(spaceData);
            _coreMock.Setup(core => core.EcospaceTimestepToAbsoluteTime(It.IsAny<int>()))
                .Returns(new DateTime(shouldPause ? 2013 : 2012, 1, 1));
            _configServiceMock.Setup(service => service.Mappings(KeyDomain.Species)).Returns(new List<EwEMapping>());
            _hcrInitialisationFileServiceMock.SetupGet(service => service.Enabled).Returns(enabled);
            typeof(EwEController).GetField("_configuration", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(controller, new EwEConfiguration { StartYear = 2013 });

            typeof(EwEController).GetMethod("BridgeCallback", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(controller, new object[] { cEcospaceBridgePlugin.EventType.EndTimeStep, 1 });

            _hcrInitialisationFileServiceMock.Verify(service => service.CaptureCatchTimestep(It.IsAny<CatchDispositionSummary>()),
                enabled && inSpinUp ? Times.Once() : Times.Never());
            _coreMock.VerifySet(core => core.EcospacePaused = true, shouldPause ? Times.Once() : Times.Never());
            _coreMock.VerifyGet(core => core.EcopathDataStructures,
                shouldPause || (enabled && inSpinUp) ? Times.Once() : Times.Never());
        }

        [Fact]
        public void GetMseRecruitment_ExportsMappedStocksInFishedGroups()
        {
            // Arrange
            var descriptors = new KeyFieldDescriptorRegistry();
            descriptors.Register(new KeyFieldDescriptor(SpeciesFields.SpeciesCode, KeyDomain.Species, KeyPurpose.Species, FieldKind.Code, true, 10));
            descriptors.Register(new KeyFieldDescriptor(SpeciesFields.Lifestage, KeyDomain.Species, KeyPurpose.Lifestage, FieldKind.Label, false, 3));

            EwEMapping Map(int groupIndex, string code, string? stage = null)
            {
                var key = new MultiLevelKey(KeyDomain.Species);
                key.SetField(SpeciesFields.SpeciesCode, code, descriptors);
                if (stage != null)
                    key.SetField(SpeciesFields.Lifestage, stage, descriptors);
                return new EwEMapping(key, KeyDomain.Species, groupIndex, descriptors);
            }

            _configServiceMock.Setup(service => service.Mappings(KeyDomain.Species)).Returns(
                [Map(26, "HKE"), Map(26, "HKE", "juvenile"), Map(27, "HKE", "adult"), Map(35, "BOG"), Map(36, "PIL"), Map(37, "ANE")]);
            _coreMock.Setup(core => core.GetMseRecruitment(26)).Returns((0.7677637f, 0.2f, 0.8f));
            _coreMock.Setup(core => core.GetMseRecruitment(27)).Returns((0.7134952f, 0.2f, 0.8f));
            _coreMock.Setup(core => core.GetMseRecruitment(35)).Returns((0.893f, 0.2f, 0.8f));
            _coreMock.Setup(core => core.GetMseRecruitment(36)).Returns((0.5f, 0.2f, 0.8f));
            IEwEConfiguration configuration = new EwEConfiguration();
            configuration.FishedGroups.AddRange([26, 27, 35, 36]);
            var controller = new EwEController(_loggerMock.Object, _configServiceMock.Object, _coreMock.Object, descriptors, _multiLevelKeyFactoryMock.Object, _blobStoreMock.Object, _hcrInitialisationFileServiceMock.Object);

            // Act
            var rows = (List<MseRecruitment>)typeof(EwEController).GetMethod("GetMseRecruitment", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(controller, [configuration])!;

            // Assert
            rows.Should().BeEquivalentTo(new MseRecruitment[]
            {
                new("HKE", "", 0.7677637f, 0.2f, 0.8f),
                new("HKE", "JUVENILE", 0.7677637f, 0.2f, 0.8f),
                new("HKE", "ADULT", 0.7134952f, 0.2f, 0.8f),
                new("BOG", "", 0.893f, 0.2f, 0.8f),
                new("PIL", "", 0.5f, 0.2f, 0.8f)
            });
            _coreMock.Verify(core => core.GetMseRecruitment(37), Times.Never());
        }

        [Fact]
        public void GetMseQuotaShares_ExportsMappedFishedStockAbsentFromContract()
        {
            // Arrange
            var descriptors = new KeyFieldDescriptorRegistry();
            descriptors.Register(new KeyFieldDescriptor(SpeciesFields.SpeciesCode, KeyDomain.Species, KeyPurpose.Species, FieldKind.Code, true, 10));
            descriptors.Register(new KeyFieldDescriptor(SpeciesFields.Lifestage, KeyDomain.Species, KeyPurpose.Lifestage, FieldKind.Label, false, 3));
            descriptors.Register(new KeyFieldDescriptor(FishingFields.GearCode, KeyDomain.FleetSegment, KeyPurpose.Gear, FieldKind.Code, true, 10));
            descriptors.Register(new KeyFieldDescriptor(FishingFields.CountryCode, KeyDomain.FleetSegment, KeyPurpose.Country, FieldKind.Code, false, 3));
            var speciesKey = new MultiLevelKey(KeyDomain.Species);
            speciesKey.SetField(SpeciesFields.SpeciesCode, "HKE", descriptors);
            speciesKey.SetField(SpeciesFields.Lifestage, "adult", descriptors);
            var fleetKey = new MultiLevelKey(KeyDomain.FleetSegment);
            fleetKey.SetField(FishingFields.GearCode, "OTB", descriptors);
            fleetKey.SetField(FishingFields.CountryCode, "FRA", descriptors);
            _configServiceMock.Setup(service => service.Mappings(KeyDomain.Species)).Returns([new EwEMapping(speciesKey, KeyDomain.Species, 26, descriptors)]);
            _configServiceMock.Setup(service => service.Mappings(KeyDomain.FleetSegment)).Returns([new EwEMapping(fleetKey, KeyDomain.FleetSegment, 1, descriptors)]);
            _coreMock.SetupGet(core => core.nFleets).Returns(1);
            _coreMock.Setup(core => core.GetMseQuotaShare(1, 26)).Returns(1f);
            IEwEConfiguration configuration = new EwEConfiguration();
            configuration.FishedGroups.Add(26);
            var contract = new SurimiContract
            {
                Simulation = new Simulation(),
                Standards = new Standards(),
                Items = new Items { FleetSegments = [new FleetSegment { GearCode = "OTB", CountryCode = "FRA" }] }
            };
            var controller = new EwEController(_loggerMock.Object, _configServiceMock.Object, _coreMock.Object, descriptors, _multiLevelKeyFactoryMock.Object, _blobStoreMock.Object, _hcrInitialisationFileServiceMock.Object);

            // Act
            var rows = (List<MseQuotaShare>)typeof(EwEController).GetMethod("GetMseQuotaShares", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(controller, [configuration, contract])!;

            // Assert
            rows.Should().ContainSingle();
            rows[0].SpeciesCode.Should().Be("HKE");
            rows[0].LifeStage.Should().Be("ADULT");
            rows[0].Shares.Should().ContainSingle().Which.Should().Be(new KeyValuePair<(string GearCode, string CountryCode), double>(("OTB", "FRA"), 1));
        }

        [Fact]
        public void GetMseQuotaShares_MatchesUnnamedCountriesAndDistinguishesNamedCountries()
        {
            // Arrange
            var descriptors = new KeyFieldDescriptorRegistry();
            descriptors.Register(new KeyFieldDescriptor(SpeciesFields.SpeciesCode, KeyDomain.Species, KeyPurpose.Species, FieldKind.Code, true, 10));
            descriptors.Register(new KeyFieldDescriptor(FishingFields.GearCode, KeyDomain.FleetSegment, KeyPurpose.Gear, FieldKind.Code, true, 10));
            descriptors.Register(new KeyFieldDescriptor(FishingFields.CountryCode, KeyDomain.FleetSegment, KeyPurpose.Country, FieldKind.Code, false, 3));
            var speciesKey = new MultiLevelKey(KeyDomain.Species);
            speciesKey.SetField(SpeciesFields.SpeciesCode, "HKE", descriptors);

            EwEMapping MapFleet(int index, string gear, string? country = null)
            {
                var key = new MultiLevelKey(KeyDomain.FleetSegment);
                key.SetField(FishingFields.GearCode, gear, descriptors);
                if (country != null)
                    key.SetField(FishingFields.CountryCode, country, descriptors);
                return new EwEMapping(key, KeyDomain.FleetSegment, index, descriptors);
            }

            _configServiceMock.Setup(service => service.Mappings(KeyDomain.Species)).Returns([new EwEMapping(speciesKey, KeyDomain.Species, 26, descriptors)]);
            _configServiceMock.Setup(service => service.Mappings(KeyDomain.FleetSegment)).Returns(
                [MapFleet(1, "PS"), MapFleet(2, "OTB"), MapFleet(3, "GNS"), MapFleet(4, "LL"), MapFleet(5, "DRB"),
                 MapFleet(6, "PS", "FRA"), MapFleet(7, "PS", "ESP"), MapFleet(8, "PS", "PRT")]);
            _coreMock.SetupGet(core => core.nFleets).Returns(8);
            for (int i = 1; i <= 7; i++)
                _coreMock.Setup(core => core.GetMseQuotaShare(i, 26)).Returns(0.125f);
            IEwEConfiguration configuration = new EwEConfiguration();
            configuration.FishedGroups.Add(26);
            var contract = new SurimiContract
            {
                Simulation = new Simulation(),
                Standards = new Standards(),
                Items = new Items
                {
                    FleetSegments =
                    [
                        new FleetSegment { GearCode = "PS", CountryCode = "" },
                        new FleetSegment { GearCode = "OTB", CountryCode = "" },
                        new FleetSegment { GearCode = "GNS", CountryCode = "" },
                        new FleetSegment { GearCode = "LL", CountryCode = "" },
                        new FleetSegment { GearCode = "DRB", CountryCode = "" },
                        new FleetSegment { GearCode = "PS", CountryCode = "FRA" },
                        new FleetSegment { GearCode = "PS", CountryCode = "ESP" }
                    ]
                }
            };
            var controller = new EwEController(_loggerMock.Object, _configServiceMock.Object, _coreMock.Object, descriptors, _multiLevelKeyFactoryMock.Object, _blobStoreMock.Object, _hcrInitialisationFileServiceMock.Object);

            // Act
            var rows = (List<MseQuotaShare>)typeof(EwEController).GetMethod("GetMseQuotaShares", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(controller, [configuration, contract])!;

            // Assert
            rows.Should().ContainSingle();
            rows[0].SpeciesCode.Should().Be("HKE");
            rows[0].Shares.Should().BeEquivalentTo(new Dictionary<(string GearCode, string CountryCode), double>
            {
                [("PS", "")] = 0.125,
                [("OTB", "")] = 0.125,
                [("GNS", "")] = 0.125,
                [("LL", "")] = 0.125,
                [("DRB", "")] = 0.125,
                [("PS", "FRA")] = 0.125,
                [("PS", "ESP")] = 0.125
            });
        }

        [Fact]
        public async Task StopAsync_TeardownsCore_AndReturnsTrue()
        {
            // Arrange
            var controller = new EwEController(_loggerMock.Object, _configServiceMock.Object, _coreMock.Object, _keyFieldDescriptorRegistryMock.Object, _multiLevelKeyFactoryMock.Object, _blobStoreMock.Object, _hcrInitialisationFileServiceMock.Object);

            // Act
            var result = await controller.StopAsync();

            // Assert
            result.Should().BeTrue();
            _coreMock.Verify(c => c.Teardown(), Times.Once);
        }

        [Fact]
        public void IsWaiting_ReturnsTrue_WhenRunStateIsWaiting()
        {
            // Arrange
            var controller = new EwEController(_loggerMock.Object, _configServiceMock.Object, _coreMock.Object, _keyFieldDescriptorRegistryMock.Object, _multiLevelKeyFactoryMock.Object, _blobStoreMock.Object, _hcrInitialisationFileServiceMock.Object);
            typeof(EwEController)
                .GetProperty("RunState")!
                .SetValue(controller, EwEController.RunStates.waiting);

            // Act & Assert
            controller.IsWaiting.Should().BeTrue();
        }

        [Fact]
        public async Task UpdatePricesAsync_SetsPricesIn_ReturnsTrue()
        {
            // Arrange
            var controller = new EwEController(_loggerMock.Object, _configServiceMock.Object, _coreMock.Object, _keyFieldDescriptorRegistryMock.Object, _multiLevelKeyFactoryMock.Object, _blobStoreMock.Object, _hcrInitialisationFileServiceMock.Object);
            var prices = new List<SpeciesPrice>
        {
            new SpeciesPrice
            {
                SpeciesCode = "SPC",
                MarketCode = "MKT",
                CategoryCode = "",
                Price = 10,
                CurrencyCode = "EUR",
                Timestamp = DateTime.UtcNow
            }
        };

            // Act
            var result = await controller.UpdatePricesAsync(prices);

            // Assert
            result.Should().BeTrue();
        }

        [Fact]
        public async Task UpdateCatchDispositionSummaryAsync_SetsCatchIn_ReturnsTrue()
        {
            // Arrange
            var controller = new EwEController(_loggerMock.Object, _configServiceMock.Object, _coreMock.Object, _keyFieldDescriptorRegistryMock.Object, _multiLevelKeyFactoryMock.Object, _blobStoreMock.Object, _hcrInitialisationFileServiceMock.Object);
            var summary = new CatchDispositionSummary();

            // Act
            var result = await controller.UpdateCatchDispositionSummaryAsync(summary);

            // Assert
            result.Should().BeTrue();
        }

        [Fact]
        public async Task GetBiomassAsync_ReturnsBiomass()
        {
            // Arrange
            var controller = new EwEController(_loggerMock.Object, _configServiceMock.Object, _coreMock.Object, _keyFieldDescriptorRegistryMock.Object, _multiLevelKeyFactoryMock.Object, _blobStoreMock.Object, _hcrInitialisationFileServiceMock.Object);

            // Act
            var biomass = await controller.GetBiomassAsync();

            // Assert
            biomass.Should().NotBeNull();
            biomass.MeasurementUnit.Should().Be("kg"); // Assuming the default unit is kg
        }

        [Fact]
        public async Task GetSalesSummariesAsync_ReturnsSalesSummaries()
        {
            // Arrange
            var controller = new EwEController(_loggerMock.Object, _configServiceMock.Object, _coreMock.Object, _keyFieldDescriptorRegistryMock.Object, _multiLevelKeyFactoryMock.Object, _blobStoreMock.Object, _hcrInitialisationFileServiceMock.Object);

            // Act
            var sales = await controller.GetSalesSummariesAsync(DateTime.UtcNow, DateTime.UtcNow);

            // Assert
            sales.Should().NotBeNull();
        }

        [Fact]
        public async Task GetCatchDispositionSummaryAsync_ReturnsCatchDispositionSummary()
        {
            // Arrange
            var controller = new EwEController(_loggerMock.Object, _configServiceMock.Object, _coreMock.Object, _keyFieldDescriptorRegistryMock.Object, _multiLevelKeyFactoryMock.Object, _blobStoreMock.Object, _hcrInitialisationFileServiceMock.Object);

            // Act
            var summary = await controller.GetCatchDispositionSummaryAsync(DateTime.UtcNow, DateTime.UtcNow);

            // Assert
            summary.Should().NotBeNull();
        }
    }
}

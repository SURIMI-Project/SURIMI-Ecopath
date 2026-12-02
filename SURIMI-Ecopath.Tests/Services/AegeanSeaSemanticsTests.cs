using System.Text.Json;
using Eii.ControlledVocabularies.Common;
using SURIMIdto;
using Xunit;

namespace Ecopath.Tests.Services;

public class AegeanSeaSemanticsTests
{
    [Fact]
    public async Task MarketMappings_UseEuForEveryGreekFleet()
    {
        // Arrange
        var path = Path.Combine(AppContext.BaseDirectory, "Includes", "aegean_sea", "aegean_sea.semantics");
        var json = await File.ReadAllTextAsync(path);
        var semantics = JsonSerializer.Deserialize<SemanticsFileDto>(json)!;
        var registry = SemanticsToRegistryConverter.ToRegistry(semantics);
        var markets = registry.GetRegistry(KeyDomain.Market);
        var fleets = registry.GetRegistry(KeyDomain.FleetSegment);

        // Act
        var marketMappings = markets.GetAllSources().Select(source =>
        {
            Assert.True(markets.TryGet(source, out var target));
            return (Gear: source.GetField("gearcode").Value, Market: source.GetField("marketcode").Value, Dbid: target.GetField("dbid").Value);
        }).ToArray();
        var fleetMappings = fleets.GetAllSources().Select(source =>
        {
            Assert.True(fleets.TryGet(source, out var target));
            return (Gear: source.GetField("gearcode").Value, Country: source.GetField("countrycode").Value, Dbid: target.GetField("dbid").Value);
        }).ToArray();

        // Assert
        Assert.Equal(new[] { ("OTB", "EU", "1"), ("PS", "EU", "2"), ("BS", "EU", "3"), ("SSC", "EU", "4") }.OrderBy(x => x.Item3), marketMappings.OrderBy(x => x.Dbid));
        Assert.Equal(new[] { ("OTB", "GRC", "1"), ("PS", "GRC", "2"), ("BS", "GRC", "3"), ("SSC", "GRC", "4") }.OrderBy(x => x.Item3), fleetMappings.OrderBy(x => x.Dbid));
    }
}

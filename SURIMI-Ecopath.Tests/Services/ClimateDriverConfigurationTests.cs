using System.Reflection;
using System.Xml;
using Ecopath.EwE;
using EwECore.Common;
using Moq;
using Xunit;

namespace Ecopath.Tests.Services;

public class ClimateDriverConfigurationTests
{
    [Theory]
    [InlineData("northwestern_med", "26", "ssp126")]
    [InlineData("northwestern_med", "45", "ssp245")]
    [InlineData("northwestern_med", "85", "ssp585")]
    [InlineData("anchovy_bay", "26", "ssp126")]
    [InlineData("anchovy_bay", "45", "ssp245")]
    [InlineData("anchovy_bay", "85", "ssp585")]
    public void NormalizeSpatialDataSource_ResolvesAsciiRastersFromExistingXml(string scenario, string climateCode, string ssp)
    {
        // Arrange
        var scenarioDirectory = Path.Combine(AppContext.BaseDirectory, "Includes", scenario);
        var configPath = Path.Combine(scenarioDirectory, $"{scenario}_drivers_rcp_{climateCode}_annual.xml");
        var document = new XmlDocument();
        document.Load(configPath);
        var pluginPath = Path.Combine(AppContext.BaseDirectory, "Plugins", "SpatialAssetsEnginePlugin", "Eii.Ecopath.SpatialAssetsEnginePlugin.dll");
        var pluginType = Assembly.LoadFrom(pluginPath).GetType("Eii.Ecopath.SpatialAssetsEnginePlugin.SpatialData.cASCIIFilesDataSetPlugin", throwOnError: true)!;
        var nodes = document.SelectNodes("/Datasets/Dataset/Configuration")!.Cast<XmlNode>().ToArray();
        var datasets = nodes.Select(node =>
        {
            var dataset = (ISpatialDataSet)Activator.CreateInstance(pluginType)!;
            pluginType.GetMethod("set_Configuration")!.Invoke(dataset, [document, scenarioDirectory, node]);
            return dataset;
        }).ToArray();

        // Act
        foreach (var dataset in datasets)
            EwEController.NormalizeSpatialDataSource(dataset, '/', scenarioDirectory);

        // Assert
        Assert.Equal(2, datasets.Length);
        Assert.Equal(Path.Combine(scenarioDirectory, ssp, "mean", "phyc_surface-150m_annual").Replace('\\', '/'), datasets[0].Source);
        Assert.Equal(Path.Combine(scenarioDirectory, ssp, "mean", "thetao_surface-150m_annual").Replace('\\', '/'), datasets[1].Source);
        for (var i = 0; i < datasets.Length; i++)
        {
            var files = nodes[i].SelectNodes("Files/File")!.Cast<XmlNode>().ToArray();
            Assert.Contains(files, file => file.Attributes!["Date"]!.Value == "2000-01-01");
            foreach (var file in files)
            {
                var date = DateTime.ParseExact(file.Attributes!["Date"]!.Value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                var path = (string)pluginType.GetMethod("get_File")!.Invoke(datasets[i], [date])!;
                var expectedPath = Path.GetFullPath(Path.Combine(datasets[i].Source, file.InnerText));
                Assert.Equal(expectedPath.Replace('\\', '/'), path);
                Assert.True(File.Exists(path), $"Referenced climate raster does not exist: {path}");
            }
        }
    }

    [Fact]
    public void NormalizeSpatialDataSource_DoesNotChangeOtherDatasetTypes()
    {
        // Arrange
        var dataset = new Mock<ISpatialDataSet>(MockBehavior.Strict);

        // Act
        EwEController.NormalizeSpatialDataSource(dataset.Object, '/', "unused");

        // Assert
        dataset.VerifyNoOtherCalls();
    }

    [Fact]
    public void NormalizeSpatialDataSource_DoesNotChangeWindowsPaths()
    {
        // Arrange
        var pluginPath = Path.Combine(AppContext.BaseDirectory, "Plugins", "SpatialAssetsEnginePlugin", "Eii.Ecopath.SpatialAssetsEnginePlugin.dll");
        var pluginType = Assembly.LoadFrom(pluginPath).GetType("Eii.Ecopath.SpatialAssetsEnginePlugin.SpatialData.cASCIIFilesDataSetPlugin", throwOnError: true)!;
        var dataset = (ISpatialDataSet)Activator.CreateInstance(pluginType)!;
        dataset.Source = @"C:\climate\rasters";

        // Act
        EwEController.NormalizeSpatialDataSource(dataset, '\\', "unused");

        // Assert
        Assert.Equal(@"C:\climate\rasters", dataset.Source);
    }
}

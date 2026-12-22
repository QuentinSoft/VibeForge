using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using PadForge.SteamWorkshop;
using PadForge.SteamWorkshop.Api;
using PadForge.SteamWorkshop.Vdf;
using PadForge.Views;
using Xunit;

namespace PadForge.Tests
{
    public sealed class Dev034BuildGraphTests
    {
        [Fact]
        public void AppUsesLocalImportAssemblyWithoutLegacyProtocolReferences()
        {
            var importer = typeof(VdfParser).Assembly;
            Assert.Equal("PadForge.ConfigImport", importer.GetName().Name);
            Assert.Same(importer, typeof(SteamWorkshopClient).Assembly);
            foreach (var assembly in new[] { importer, typeof(CommunityConfigsPanel).Assembly })
            {
                Assert.DoesNotContain(assembly.GetReferencedAssemblies(),
                    a => a.Name == "SteamKit2" || a.Name == "PadForge.SteamWorkshop");
            }
            Assert.Contains(typeof(CommunityConfigsPanel).Assembly.GetReferencedAssemblies(),
                a => a.Name == "PadForge.ConfigImport");
        }

        [Fact]
        public void LocalControllerConfigParsingStillWorks()
        {
            var root = VdfParser.Parse("\"controller_mappings\" { \"version\" \"3\" \"title\" \"Local controller\" }");
            Assert.Equal("3", root["controller_mappings"]["version"].AsString);
            Assert.Equal("Local controller", root["controller_mappings"]["title"].AsString);
        }

        [Fact]
        public async Task LegacyGateCannotRestoreOnlineWorkshopSearch()
        {
            Assert.Throws<InvalidOperationException>(
                () => new SteamWorkshopClient(new DelegateSteamWorkshopGate(() => false)));
            await using var client = new SteamWorkshopClient(new DelegateSteamWorkshopGate(() => true));
            var logon = await Assert.ThrowsAsync<SteamWorkshopException>(() => client.EnsureLoggedOnAsync());
            var result = await Assert.ThrowsAsync<SteamWorkshopException>(() => client.SearchAsync(730));
            Assert.Equal(SteamWorkshopClient.RetiredMessage, logon.Message);
            Assert.Equal(SteamWorkshopClient.RetiredMessage, result.Message);
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SearchAsync(730, ct: cts.Token));
        }

        [Fact]
        public void ArtPackUsesDedicatedStableInputAndSkipsWpfTempBuild()
        {
            var app = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "PadForge.App.csproj"));
            Assert.Contains(app.Descendants("Import"),
                x => (string)x.Attribute("Project") == @"Build\PackControllerArt.targets");
            Assert.Empty(app.Descendants("UsingTask").Where(x => (string)x.Attribute("TaskName") == "PackAssets"));

            var art = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Build", "PackControllerArt.targets"));
            var target = art.Descendants("Target").Single(x => (string)x.Attribute("Name") == "EmbedPackedArt");
            Assert.Contains("_wpftmp", (string)target.Attribute("Condition"));
            var pack = target.Descendants("PackAssets").Single();
            Assert.Equal(@"$(MSBuildProjectDirectory)\Build\PackControllerArt.targets", (string)pack.Attribute("PackerFile"));
            Assert.Equal("false", target.Descendants("EmbeddedResource").Single().Element("WithCulture")?.Value);
        }
    }
}

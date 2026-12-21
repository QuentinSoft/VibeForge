using System;
using System.IO;
using System.Xml.Linq;
using PadForge.ViewModels;
using Xunit;

namespace PadForge.Tests
{
    public class VibingBrandingTests
    {
        [Fact]
        public void RunningStatusUsesVibingAcrossResourceOverrides()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null &&
                   !File.Exists(Path.Combine(directory.FullName, "PadForge.sln")))
                directory = directory.Parent;

            Assert.NotNull(directory);
            var resources = Path.Combine(directory!.FullName, "PadForge.App", "Resources", "Strings");
            var neutral = XDocument.Load(Path.Combine(resources, "Strings.resx"));

            foreach (var key in new[] { "Main_Active", "Engine_Forging" })
            {
                Assert.Contains(neutral.Root!.Elements("data"),
                    entry => (string?)entry.Attribute("name") == key &&
                             (string?)entry.Element("value") == "Vibing");

                foreach (var file in Directory.EnumerateFiles(resources, "Strings.*.resx"))
                {
                    var document = XDocument.Load(file);
                    foreach (var entry in document.Root!.Elements("data"))
                    {
                        if ((string?)entry.Attribute("name") == key)
                            Assert.Equal("Vibing", (string?)entry.Element("value"));
                    }
                }
            }
        }

        [Fact]
        public void ExistingHeatStateTokenRemainsCompatibleWithXamlTriggers()
        {
            Assert.Equal("Forging", SlotSummary.HeatForging);
        }
    }
}

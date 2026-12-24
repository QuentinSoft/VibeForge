using PadForge.Services;
using Xunit;
using Cloak = PadForge.Services.ControllerDiagnostics.Cloak;

namespace PadForge.Tests
{
    public sealed class Dev055ControllerDiagnosticsTests
    {
        [Theory]
        [InlineData((int)Cloak.Inactive)]
        [InlineData((int)Cloak.NotListed)]
        public void MappedPhysicalDeviceWithoutCloak_IsPotentialDuplicate(int cloak)
        {
            string verdict = ControllerDiagnostics.Assess(true, true, false, false, (Cloak)cloak, false, true);
            Assert.Contains("POSSIBLE DOUBLE INPUT", verdict);
        }

        [Theory]
        [InlineData((int)Cloak.Unknown)]
        [InlineData((int)Cloak.Inverse)]
        [InlineData((int)Cloak.RelatedEntry)]
        [InlineData((int)Cloak.DirectEntry)]
        public void UncertainOrListedSource_DoesNotClaimDoubleInput(int cloak)
        {
            string verdict = ControllerDiagnostics.Assess(true, true, false, false, (Cloak)cloak, false, true);
            Assert.DoesNotContain("POSSIBLE DOUBLE INPUT", verdict);
            Assert.Contains("visibility", verdict, System.StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void StoppedVibing_OwnedCloakIsFlaggedButForeignCloakMayBeIntentional()
        {
            Assert.Contains("CHECK RESTORATION",
                ControllerDiagnostics.Assess(false, false, false, false, Cloak.DirectEntry, true, true));
            Assert.Contains("may be intentional",
                ControllerDiagnostics.Assess(false, false, false, false, Cloak.DirectEntry, false, true));
            Assert.DoesNotContain("CHECK RESTORATION",
                ControllerDiagnostics.Assess(false, false, false, false, Cloak.DirectEntry, true, false));
        }

        [Fact]
        public void VirtualLookingAndDirectDriverSources_DoNotTriggerFalseDoubleInput()
        {
            Assert.DoesNotContain("POSSIBLE DOUBLE INPUT",
                ControllerDiagnostics.Assess(true, true, false, true, Cloak.Inactive, false, true));
            Assert.DoesNotContain("POSSIBLE DOUBLE INPUT",
                ControllerDiagnostics.Assess(true, true, true, false, Cloak.Inactive, false, true));
        }
    }
}

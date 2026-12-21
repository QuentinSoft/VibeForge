using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

[assembly: AssemblyTitle("VibeForge")]
[assembly: AssemblyDescription("VibeForge — precision controller tuning, based on PadForge.")]
[assembly: AssemblyConfiguration("")]
[assembly: AssemblyCompany("VibeForge Contributors")]
[assembly: AssemblyProduct("VibeForge")]
[assembly: AssemblyCopyright("Copyright © PadForge Contributors")]
[assembly: AssemblyTrademark("")]
[assembly: AssemblyCulture("")]

[assembly: ComVisible(false)]

// The audio/haptic services are internal by convention; the test project
// exercises them (e.g. the #185 mirror engage gate) through this grant.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("PadForge.Tests")]
// The output-family probe (tools/OutputFamilyProbe) drives the same packers
// and controllers the poll loop does.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("OutputFamilyProbe")]

[assembly: ThemeInfo(
    ResourceDictionaryLocation.None,
    ResourceDictionaryLocation.SourceAssembly
)]

[assembly: Guid("F0E1D2C3-B4A5-6789-0123-456789ABCDEF")]

// AssemblyVersion + AssemblyFileVersion live in ..\SharedVersion.cs,
// linked into both PadForge.App and PadForge.Engine so the two
// assemblies can never drift apart.

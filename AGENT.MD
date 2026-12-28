# VibeForge — ontwikkelinstructies

## Projectdoel
Maak VibeForge de beste opensource-controllertuningsoftware voor Rocket League: nauwkeurige stickoutput, minimale en consistente inputlatency, stabiele controllerondersteuning en een gebruiksvriendelijke interface. VibeForge is een fork van PadForge voor Windows (x64 en ARM64), geschreven in C# met .NET 10 en WPF.

## Architectuur
Behoud de bestaande projectnamen en structuur:
- `PadForge.Engine/`: engine, controllerdata en berekeningen voor input- en sticktuning.
- `PadForge.App/Common/Input/`: polling, verwerking, mappings en virtuele controlleroutput.
- `PadForge.App/ViewModels/`: instellingen, profieldata en UI-state; onder andere `PadViewModel.cs` en `StickConfigItem.cs`.
- `PadForge.App/Views/`: WPF/XAML-interface, waaronder `PadPage.xaml` (sticktuning en visualisatie).
- `PadForge.Tests/`: xUnit-tests voor functionaliteit, numerieke correctheid en regressies.
- `tools/`: PowerShell-scripts voor validatie, benchmarks en releasepackaging.

SDL, HidHide en de virtuele controller zijn belangrijke onderdelen van de inputketen. Controleer de actuele code en afhankelijkheden voordat je wijzigingen aanbrengt.

## Ontwikkelworkflow
1. Lees de opdracht, inspecteer relevante code, tests en `git status`.
2. Splits grotere opdrachten in overzichtelijke genummerde DEV-fases; houd iedere fase gericht.
3. Reproduceer bugs waar mogelijk, implementeer de kleinste consistente oplossing en voeg gerichte regressietests toe.
4. Valideer de wijziging, vergelijk relevante benchmarks en optimaliseer op basis van metingen.
5. Lever de fase op; commit, push of publiceer alleen wanneer gevraagd.

## Programmeerrichtlijnen
- Prioriteer correcte, voorspelbare output én lage latency. Behoud numerieke precisie; rond uitsluitend af voor weergave.
- Vermijd allocations, LINQ, blokkades, I/O en UI-updates in de polling-hotpath. Cache uitsluitend waar invalidatie correct en aantoonbaar is.
- Houd verwerking onafhankelijk van UI en visualisatie. Vermijd extra smoothing, inputvertraging of gewijzigde mappings zonder opdracht.
- Behoud controllercompatibiliteit, profielconfiguraties, veilige HidHide-lifecycle en de bestaande x64/ARM64-ondersteuning.
- Gebruik bestaande abstraheringen, conventies en dependencies. Wijzig native SDL-binaries alleen als dat noodzakelijk en expliciet onderdeel van de taak is.

## UI-richtlijnen
- Behoud de blauwe accenten, VibeForge-branding en bestaande WPF-stijl.
- Houd de interface overzichtelijk en uitsluitend gericht op controllerfunctionaliteit.
- Voorkom verspringende layout, dubbele informatie en trage visualisatie. Respecteer bestaande instellingen, vertalingen en profielgedrag.

## Testen
Voer vanuit de projectroot relevante tests uit:
```powershell
dotnet test .\PadForge.Tests\PadForge.Tests.csproj -c Release
```
Gebruik `--filter` voor gerichte tests. Test bij sticktuning ook assen, diagonalen, grenswaarden, symmetrie en combinaties van instellingen. Gebruik voor releasevalidatie inclusief benchmarks `tools\validate-vibeforge.ps1`. Meld timingpercentielen en regressies; verwar softwareverwerkingstijd niet met controller-tot-game-latency. Hardwarevalidatie vereist echte hardware.

## Oplevering en beperkingen
- Meld kort: DEV-fase, gewijzigde volledige projectrelatieve bestandspaden, uitgevoerde tests, resultaten, benchmarks en openstaande problemen.
- Lever indien gevraagd een ZIP met patch en PowerShell-installatiecommando's vanuit de projectroot. Gebruik bij releases beide architecturen en SHA-256-checksums.
- Wijzig niets buiten de opdracht; verwijder geen bestaande functionaliteit onbedoeld. Respecteer lokale wijzigingen en voorkom onnodige refactors, dependencies en documentatiebestanden.
- Claim nooit dat tests, builds, hardwaremetingen of releases succesvol zijn uitgevoerd wanneer dit niet daadwerkelijk is geverifieerd.

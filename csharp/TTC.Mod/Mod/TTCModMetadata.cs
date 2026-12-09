using SPTarkov.Server.Core.Models.Spt.Mod;
using SemVerVersion = SemanticVersioning.Version;
using SemVerRange = SemanticVersioning.Range;

namespace TTC.Mod.Mod;

// SPT 4.1 replaced the AbstractModMetadata record with the IModMetadata interface.
public sealed class TTCModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.chazut.tarkovtradingcards";
    public string Name { get; init; } = "TarkovTradingCards";
    public string Author { get; init; } = "Chazut";
    public List<string>? Contributors { get; init; } = ["rodrigoch25 (SPT 4.1.6 port)"];
    public SemVerVersion Version { get; init; } = new("3.1.0");
    public SemVerRange SptVersion { get; init; } = new("~4.1.0");
    public bool HasPrepatcher { get; init; } = false;
    public List<string>? Incompatibilities { get; init; } = null;
    public Dictionary<string, SemVerRange>? ModDependencies { get; init; } = null;
    public string? Url { get; init; } = "https://github.com/rodrigoch25/TarkovTradingCards";
    public string License { get; init; } = "MIT";
}

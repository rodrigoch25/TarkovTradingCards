using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;

namespace TTC.Mod.Compat;

// SPT 4.1 removed DatabaseService / DatabaseTables / ConfigServer: every table and config is now
// injected directly. These thin wrappers keep the old call sites (GetTables(), GetConfig<T>()) working.

/// <summary>Stand-in for the SPT 4.0 DatabaseTables aggregate.</summary>
public sealed class DatabaseTables(TemplateTable templates, TradersTable traders, LocationTable locations,
    LocaleTable locales, BotTable bots, HideoutTable hideout, GlobalTable globals)
{
    public TemplateTable Templates { get; } = templates;
    public TradersTable Traders { get; } = traders;
    public LocationTable Locations { get; } = locations;
    public LocaleTable Locales { get; } = locales;
    public BotTable Bots { get; } = bots;
    public HideoutTable Hideout { get; } = hideout;
    public GlobalTable Globals { get; } = globals;
}

/// <summary>Stand-in for the SPT 4.0 DatabaseService.</summary>
[Injectable(InjectionType.Singleton)]
public sealed class DatabaseService(TemplateTable templates, TradersTable traders, LocationTable locations,
    LocaleTable locales, BotTable bots, HideoutTable hideout, GlobalTable globals)
{
    private readonly DatabaseTables _tables = new(templates, traders, locations, locales, bots, hideout, globals);

    public DatabaseTables GetTables() => _tables;
    public Dictionary<MongoId, TemplateItem> GetItems() => templates.Items;
    public LocaleTable GetLocales() => locales;
    public BotTable GetBots() => bots;
    public HideoutTable GetHideout() => hideout;
    public TradersTable GetTraders() => traders;
}

/// <summary>Stand-in for the SPT 4.0 ConfigServer, covering the configs TTC reads.</summary>
[Injectable(InjectionType.Singleton)]
public sealed class ConfigServer(RagfairConfig ragfair, TraderConfig trader, PmcConfig pmc, HideoutConfig hideout)
{
    public T GetConfig<T>() where T : class => (ragfair as T) ?? (trader as T) ?? (pmc as T) ?? (hideout as T)
        ?? throw new InvalidOperationException($"[TTC] Config {typeof(T).Name} is not wired in ConfigServer shim");

    public T GetConfigByString<T>(string _) where T : class => GetConfig<T>();
}

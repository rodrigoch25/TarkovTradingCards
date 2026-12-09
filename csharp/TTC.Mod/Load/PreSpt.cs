using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Utils;
using TTC.Mod.Services.Common;

namespace TTC.Mod.Load;

[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.Preload + 10)]
public sealed class PreSpt : IOnLoad
{
	private readonly ISptLogger<PreSpt> _logger;
	private readonly ConfigLoader _loader;
	private readonly State _state;

	public PreSpt(ISptLogger<PreSpt> logger, ConfigLoader loader, State state)
	{
		_logger = logger;
		_loader = loader;
		_state = state;
	}

	private static readonly object LoadLock = new();
	private static bool _loaded;

	public Task OnLoadAsync(CancellationToken cancellationToken)
	{
		EnsureLoaded();
		return Task.CompletedTask;
	}

	/// <summary>
	/// Loads TTC configuration exactly once. SPT 4.1 does not guarantee that Preload-phase
	/// IOnLoad components run in TypePriority order, so PostDb calls this too before using config.
	/// </summary>
	public void EnsureLoaded()
	{
		lock (LoadLock)
		{
			if (_loaded) return;
			_loaded = true;
			LoadConfiguration();
		}
	}

	private void LoadConfiguration()
	{
		var verbose = _state.Config.debug || _state.Config.verbose_logs;
		if (verbose) _logger.Info("[TTC][Init] Loading configuration...");
		try
		{
			var (configDir, modConfigPath, cardsPath) = PathResolver.GetConfigPaths();
			if (verbose) _logger.Info($"[TTC][Config] Using config directory: {configDir}");
			if (verbose)
			{
				try
				{
					var norm = configDir.Replace('\\', '/');
					if (!norm.Contains("/user/mods/", StringComparison.OrdinalIgnoreCase))
					{
						_logger.Warning("[TTC][Config] Config not under user/mods. Ensure the mod is installed in SPT/user/mods/<TTC>/config");
					}
				}
				catch { }
			}
			var cfg = _loader.LoadModConfig(modConfigPath);
			var cards = _loader.LoadCards(cardsPath);
			var cardBasePath = Path.Combine(configDir, "card_base.json");
			var cardBase = _loader.LoadCardBase(cardBasePath);
			var containerBasePath = Path.Combine(configDir, "container_base.json");
			var containerBase = _loader.LoadContainerBase(containerBasePath);
			var binderBasePath = Path.Combine(configDir, "binder_base.json");
			var binderBase = _loader.LoadContainerBase(binderBasePath);
			var bindersDir = Path.Combine(configDir, "containers");
			var binders = _loader.LoadBinderOverrides(bindersDir);
			var emptyBooster = _loader.LoadEmptyBoosterOverride(bindersDir);
			var megaBinder = _loader.LoadContainerOverride(bindersDir, "ttc_mega_binder.json");
			var megaBooster = _loader.LoadContainerOverride(bindersDir, "ttc_mega_booster.json");

			_state.Set(cfg, cards, cardBase, containerBase, binderBase, binders, emptyBooster, megaBinder, megaBooster);

			// Set trader base path for Kolya registration
			var traderBasePath = Path.Combine(configDir, "trader", "kolya_base.json");
			_state.SetTraderBasePath(traderBasePath);

			if (verbose) _logger.Info($"[TTC][Config] Loaded {cards.Count} cards, binders={binders.Count}, emptyBooster={(emptyBooster?.id ?? "none")}, megaBinder={(megaBinder?.id ?? "none")}, megaBooster={(megaBooster?.id ?? "none")}");
		}
		catch (Exception ex)
		{
			_logger.Warning($"[TTC][Config] Failed to load configuration: {ex.Message}");
		}
	}
}

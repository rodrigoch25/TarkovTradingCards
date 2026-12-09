using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Utils;
using TTC.Mod.Services.Containers;
using TTC.Mod.Services.Traders;
using TTC.Mod.Services.Ragfair;
using TTC.Mod.Services.Cards;
using TTC.Mod.Services.Binders;
using TTC.Mod.Services.Loot;
using TTC.Mod.Services.Bots;
using TTC.Mod.Services.Quests;
using SPTarkov.Server.Core.Servers;
using TTC.Mod.Models;
using SPTarkov.Server.Core.Generators;
using TTC.Mod.Services.Common;

namespace TTC.Mod.Load;

[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.Preload + 50)]
/// <summary>
/// Main orchestrator that wires TTC items, trader offers, ragfair behavior, and loot injection after DB load.
/// </summary>
public sealed class PostDb : IOnLoad
{
	private readonly ISptLogger<PostDb> _logger;
	private readonly State _state;
	private readonly DatabaseService _db;
	private readonly LocaleService _localeService;
	private readonly ConfigServer _configServer;
	private readonly CustomItemService _customItemService;
	private readonly EmptyBoosterFactory _emptyBoosterFactory;
	private readonly SecureContainerFilterUpdater _secureContainerFilterUpdater;
	private readonly PouchCompatibilityUpdater _pouchCompatibilityUpdater;
	private readonly CardItemFactory _cardItemFactory;
	private readonly BinderFactory _binderFactory;
	private readonly TraderOfferService _traderOfferService;
	private readonly Services.Traders.FenceService _fenceService;
	private readonly RagfairConfigurator _ragfairConfigurator;
	private readonly LootInjector _lootInjector;
	private readonly BotLootCleanupService _botLootCleanup;
	private readonly KolyaRegistrationService _kolyaRegistration;
	private readonly QuestRegistrationService _questRegistration;
	private readonly QuestAssortService _questAssort;
	private readonly RewardCrateFactory _rewardCrateFactory;
	private readonly RewardCrateRegistry _rewardCrateRegistry;
	private readonly RagfairOfferGenerator _ragfairOfferGenerator;
	private readonly QuestFactory _questFactory;

	private readonly PreSpt _preSpt;

	public PostDb(ISptLogger<PostDb> logger, State state, PreSpt preSpt,
				  DatabaseService db, LocaleService localeService, CustomItemService customItemService, ConfigServer configServer,
				  EmptyBoosterFactory emptyBoosterFactory, SecureContainerFilterUpdater secureContainerFilterUpdater, PouchCompatibilityUpdater pouchCompatibilityUpdater,
				  CardItemFactory cardItemFactory, BinderFactory binderFactory,
				  TraderOfferService traderOfferService, TTC.Mod.Services.Traders.FenceService fenceService, RagfairConfigurator ragfairConfigurator,
				  LootInjector lootInjector, BotLootCleanupService botLootCleanup,
				  KolyaRegistrationService kolyaRegistration,
				  QuestRegistrationService questRegistration,
				  QuestAssortService questAssort,
				  RewardCrateFactory rewardCrateFactory,
				  RewardCrateRegistry rewardCrateRegistry,
				  RagfairOfferGenerator ragfairOfferGenerator,
				  QuestFactory questFactory)
	{
		_logger = logger;
		_state = state;
		_preSpt = preSpt;
		_db = db;
		_localeService = localeService;
		_customItemService = customItemService;
		_configServer = configServer;
		_emptyBoosterFactory = emptyBoosterFactory;
		_secureContainerFilterUpdater = secureContainerFilterUpdater;
		_pouchCompatibilityUpdater = pouchCompatibilityUpdater;
		_cardItemFactory = cardItemFactory;
		_binderFactory = binderFactory;
		_traderOfferService = traderOfferService;
		_fenceService = fenceService;
		_ragfairConfigurator = ragfairConfigurator;
		_lootInjector = lootInjector;
		_botLootCleanup = botLootCleanup;
		_kolyaRegistration = kolyaRegistration;
		_questRegistration = questRegistration;
		_questAssort = questAssort;
		_rewardCrateFactory = rewardCrateFactory;
		_rewardCrateRegistry = rewardCrateRegistry;
		_ragfairOfferGenerator = ragfairOfferGenerator;
		_questFactory = questFactory;
	}

	/// <summary>
	/// Entry point invoked by SPT after database load; creates items and applies runtime configuration.
	/// </summary>
	public Task OnLoadAsync(CancellationToken cancellationToken)
	{
		// Never take the whole server down: log and continue without TTC if a step throws.
		try
		{
			Run();
		}
		catch (Exception ex)
		{
			_logger.Error($"[TTC][Init] Startup failed, TTC content may be missing: {ex}");
		}
		return Task.CompletedTask;
	}

	private void Run()
	{
		_logger.Info("[TTC][Init] Wiring items, traders and loot...");
		_preSpt.EnsureLoaded();
		var count = _state.Cards.Count;
		if (count == 0)
		{
			_logger.Error("[TTC][Init] No cards loaded from config/cards.json - check that the mod is installed in SPT/user/mods/TTC with its config folder");
			return;
		}

		var verbose = _state.Config.debug || _state.Config.verbose_logs;
		var (created, failed) = _cardItemFactory.CreateAll();
		if (failed > 0)
			_logger.Warning($"[TTC][Cards] Created {created}, failed {failed}. Some cards may be missing in-game. First error: {_cardItemFactory.FirstError}");
		else
			_logger.Info($"[TTC][Cards] Created {created} cards.");

		// Ragfair status + adjustments if enabled
		if (_state.Config.cards_tradeable_on_flea)
		{
			if (!verbose) _logger.Info("[TTC][Ragfair] active");
			var removed = _ragfairConfigurator.ConfigureForCards();
			if (verbose) _logger.Info(removed > 0 ? $"[TTC][Ragfair] Removed {removed} TTC entry(ies) from dynamic blacklists" : "[TTC][Ragfair] No TTC entries found in dynamic blacklists");
		}
		else
		{
			_logger.Info("[TTC][Ragfair] inactive");
		}

		// Fence status + apply policy when disabled
		if (_state.Config.cards_sold_on_fence)
		{
			_logger.Info("[TTC][Fence] active");
		}
		else
		{
			_logger.Info("[TTC][Fence] inactive");
			_fenceService.PurgeTtcAndUpdateBlacklist();
		}

		// Create themed binders (basic pass)
		{
			var (createdBinders, failedBinders) = _binderFactory.CreateAll();
			if (failedBinders > 0)
				_logger.Warning($"[TTC][Binders] Created {createdBinders}, failed {failedBinders}");
			else if (verbose)
				_logger.Info($"[TTC][Binders] Created {createdBinders}");
		}

		// Create the Empty Booster container (4x4 grid accepting TTC cards)
		var emptyBoosterId = _emptyBoosterFactory.Create();
		if (!string.IsNullOrWhiteSpace(emptyBoosterId))
		{
			_secureContainerFilterUpdater.AddToSecureContainers(emptyBoosterId);
		}

		// Create MEGA containers (LL4 items)
		var megaBinderId = _binderFactory.CreateMegaBinder();
		if (!string.IsNullOrWhiteSpace(megaBinderId) && verbose)
			_logger.Info("[TTC][MegaBinder] Created MEGA Binder");

		var megaBoosterId = _emptyBoosterFactory.CreateMegaBooster();
		if (!string.IsNullOrWhiteSpace(megaBoosterId))
		{
			_secureContainerFilterUpdater.AddToSecureContainers(megaBoosterId);
			if (verbose) _logger.Info("[TTC][MegaBooster] Created MEGA Booster");
		}

		// Register custom trader Kolya (always if trader base path exists)
		if (!string.IsNullOrEmpty(_state.TraderBasePath))
		{
			var kolyaOk = _kolyaRegistration.Register(_state.TraderBasePath);
			if (kolyaOk)
			{
				_logger.Info("[TTC][Kolya] Trader registered");

				// Register quests (only when enabled)
				if (_state.Config.enable_quests)
				{
					// Exclude TTC card/binder/container IDs from HandoverItem category resolution
					var ttcIds = _state.Cards.Select(c => c.id)
						.Concat(_state.Binders?.Select(b => b.id) ?? Enumerable.Empty<string>());
					_questFactory.SetTtcItemIds(ttcIds);

					var (questsCreated, questsFailed) = _questRegistration.RegisterAll(emptyBoosterId);
					if (questsFailed > 0)
						_logger.Warning($"[TTC][Quests] Created {questsCreated}, failed {questsFailed}");
					else
						_logger.Info($"[TTC][Quests] Created {questsCreated} quests");
				}
				else
				{
					_logger.Info("[TTC][Quests] Quests disabled by config — barters will be unlocked without quests");
				}

				// Set up assort entries (quest-gated or unlocked depending on config)
				var allDefs = new List<Models.QuestDefinition>();
				allDefs.AddRange(BossesThemeDefinitions.GetAll());
				allDefs.AddRange(IconicWeaponsThemeDefinitions.GetAll());
				allDefs.AddRange(IconicLocationsThemeDefinitions.GetAll());
				allDefs.AddRange(HideoutThemeDefinitions.GetAll());
				allDefs.AddRange(FactionsThemeDefinitions.GetAll());
				allDefs.AddRange(ManyWaysToDieThemeDefinitions.GetAll());
				allDefs.AddRange(PlayerArchetypesThemeDefinitions.GetAll());
				allDefs.AddRange(TradersThemeDefinitions.GetAll());
				ScavLifeThemeDefinitions.InitSmallMagazines(_db);
				allDefs.AddRange(ScavLifeThemeDefinitions.GetAll());
				allDefs.AddRange(MemorableQuestItemsThemeDefinitions.GetAll());
				allDefs.AddRange(TarkovFailsThemeDefinitions.GetAll());
				allDefs.AddRange(CommunityMemesThemeDefinitions.GetAll());
				allDefs.AddRange(StreamerMomentsThemeDefinitions.GetAll());
				allDefs.AddRange(LegendsOfTheWipeThemeDefinitions.GetAll());
				allDefs.AddRange(BuggedRealityThemeDefinitions.GetAll());
				allDefs.AddRange(SecretArtifactsThemeDefinitions.GetAll());
				allDefs.AddRange(PatchNotesParodiesThemeDefinitions.GetAll());
				allDefs.AddRange(SeasonalEventsThemeDefinitions.GetAll());
				allDefs.AddRange(SptVsEftThemeDefinitions.GetAll());
				allDefs.AddRange(ModsSptLegendsThemeDefinitions.GetAll());
				var assortCount = _questAssort.SetupAll(allDefs, emptyBoosterId, megaBinderId, megaBoosterId);
				_logger.Info($"[TTC][QuestAssort] Linked {assortCount} items");

				// Create reward crate item templates (must happen after SetupAll populates the registry)
				var (cratesCreated, cratesFailed) = _rewardCrateFactory.CreateAll(_rewardCrateRegistry);
				if (cratesFailed > 0)
					_logger.Warning($"[TTC][RewardCrates] Created {cratesCreated}, failed {cratesFailed}");
				else if (cratesCreated > 0 && verbose)
					_logger.Info($"[TTC][RewardCrates] Created {cratesCreated} reward crate templates");

				// Blacklist reward crate IDs from Fence (created after initial Fence purge)
				_fenceService.BlacklistAdditionalIds(_rewardCrateRegistry.AllCrateTemplateIds);

				// Add Kolya to ragfair traders whitelist and generate his flea offers
				_ragfairConfigurator.AddKolyaToRagfairTraders();
				try
				{
					_ragfairOfferGenerator.GenerateFleaOffersForTrader(QuestIds.KolyaTraderId);
					_logger.Info("[TTC][Ragfair] Generated flea offers for Kolya");
				}
				catch (Exception ex)
				{
					_logger.Warning($"[TTC][Ragfair] Failed to generate flea offers for Kolya: {ex.Message}");
				}
			}
			else
			{
				_logger.Warning("[TTC][Kolya] Failed to register trader");
			}
		}

		// List binders and Empty Booster for sale at other traders (non-Kolya, if configured)
		_traderOfferService.AddOffers(emptyBoosterId);

		// Make TTC cards compatible with S I C C and Documents case containers
		_pouchCompatibilityUpdater.Update();

		// Remove TTC cards from PMC loot tables
		if (_state.Config.blacklist_cards_from_pmc_loot)
		{
			var botRemoved = _botLootCleanup.RemoveCardsFromPmcLoot();
			if (verbose && botRemoved > 0)
				_logger.Info($"[TTC][Bots] Blacklisted {botRemoved} card IDs from PMC loot");
		}

		// Inject TTC cards into scav bot loot pools
		if (_state.Config.enable_cards_in_scav_loot)
		{
			var scavAdded = _botLootCleanup.InjectCardsIntoScavLoot();
			if (verbose && scavAdded > 0)
				_logger.Info($"[TTC][Bots] Injected {scavAdded} card entries into scav loot pools");
		}

		// Inject TTC cards into static containers
		_lootInjector.InjectCardsIntoStaticLoot(_state, s => _logger.Info(s), s => _logger.Warning(s), verbose);
		_logger.Info("[TTC] Done.");
		return;
	}

}

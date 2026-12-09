using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Mod;
using TTC.Mod.Models;
using TTC.Mod.Services.Common;
using TTC.Mod.Services.Quests;

namespace TTC.Mod.Services.Containers;

[Injectable(InjectionType.Singleton)]
/// <summary>
/// Creates "Kolya's Reward Package" item templates for each multi-item barter.
/// These items are purchased from Kolya, then intercepted by RewardCrateRouter
/// which removes them and sends the actual reward items via mail.
/// Each crate gets a unique description listing its contents.
/// </summary>
public sealed class RewardCrateFactory
{
	private readonly State _state;
	private readonly DatabaseService _db;
	private readonly LocaleService _localeService;
	private readonly CustomItemService _customItemService;

	public RewardCrateFactory(State state, DatabaseService db, LocaleService localeService, CustomItemService customItemService)
	{
		_state = state;
		_db = db;
		_localeService = localeService;
		_customItemService = customItemService;
	}

	/// <summary>
	/// Create item templates for all registered reward crates.
	/// </summary>
	/// <returns>(created, failed) counts.</returns>
	public (int created, int failed) CreateAll(RewardCrateRegistry registry)
	{
		int created = 0, failed = 0;
		var containerBase = _state.ContainerBase;
		var gameLocale = _localeService.GetDesiredGameLocale();

		foreach (var crateTemplateId in registry.AllCrateTemplateIds)
		{
			var contents = registry.GetContents(crateTemplateId);
			var randomType = registry.GetRandomType(crateTemplateId);
			var randomCount = registry.GetRandomCount(crateTemplateId);
			var ok = CreateCrate(crateTemplateId, contents, randomType, randomCount, containerBase, gameLocale);
			if (ok) created++; else failed++;
		}

		return (created, failed);
	}

	private bool CreateCrate(string crateTemplateId, List<BarterRewardItem>? contents, RandomRewardType? randomType, int randomCount, Models.ContainerBase containerBase, string gameLocale)
	{
		try
		{
			const string english = "en";
			var tables = _db.GetTables();

			string shortName, name, description;
			if (randomType != null)
			{
				var baseName = randomType.Value switch
				{
					RandomRewardType.ScavCaseIntel => "Scav Case Jackpot",
					RandomRewardType.ScavCaseMoonshine => "Moonshine Jackpot",
					RandomRewardType.ScavCase95000 => "95K Scav Case",
					RandomRewardType.ScavCase15000 => "15K Scav Case",
					RandomRewardType.ScavCase2500 => "2.5K Scav Case",
					RandomRewardType.CultistCircle => "Cultist Offering",
					RandomRewardType.RandomMeds => "Medical Supply",
					RandomRewardType.RandomKeys => "Key Lottery",
					RandomRewardType.BoosterPack => "Booster Pack",
					_ => "Mystery Crate"
				};
				shortName = randomCount > 1 ? $"{randomCount}x {baseName}" : baseName;
				name = shortName;
				description = randomType.Value switch
				{
					RandomRewardType.CultistCircle => "A mysterious package from Kolya. The cultist circle has spoken — the contents are unknown until opened.",
					RandomRewardType.RandomMeds => $"A medical supply crate from Kolya. Contains {randomCount} random medical items — medkits, drugs, or stimulators.",
					RandomRewardType.RandomKeys => $"A key collection from Kolya's scav network. Contains {randomCount} random keys — could be worthless, could open a fortune.",
					RandomRewardType.BoosterPack => "A sealed TTC booster pack containing 5 random trading cards and an empty booster pack for storage. Rarity distribution: 40% Common, 30% Uncommon, 20% Rare, 8% Epic, 1.5% Legendary, 0.5% Secret. Kolya advises keeping the cards — they can be traded for interesting rewards later.",
					_ => randomCount > 1
						? $"A package from Kolya's scav network. Contains {randomCount} independent random rolls — each delivered as a separate message."
						: "A package from Kolya's scav network. The contents are random — could be junk, could be gold."
				};
			}
			else
			{
				var contentDesc = BuildContentDescription(contents, tables);
				shortName = BuildShortName(contents, tables);
				name = shortName;
				description = $"A package from Kolya containing your barter rewards. The items inside will be delivered to you via message.\n\nContents:\n{contentDesc}";
			}

			var locales = new Dictionary<string, LocaleDetails>
			{
				[gameLocale] = new LocaleDetails { Name = name, ShortName = shortName, Description = description },
				[english] = new LocaleDetails { Name = name, ShortName = shortName, Description = description }
			};

			var details = new NewItemFromCloneDetails
			{
				NewId = crateTemplateId,
				NewItemName = $"TTC_{crateTemplateId}",
				ItemTplToClone = containerBase.clone_item,
				ParentId = containerBase.item_parent,
				Locales = locales,
				HandbookParentId = containerBase.category_id,
				HandbookPriceRoubles = randomType switch
				{
					RandomRewardType.ScavCase2500 => 2500,
					RandomRewardType.ScavCase15000 => 15000,
					RandomRewardType.ScavCase95000 => 95000,
					RandomRewardType.ScavCaseMoonshine => 200000,
					RandomRewardType.ScavCaseIntel => 300000,
					RandomRewardType.CultistCircle => 1000000,
					RandomRewardType.RandomMeds => 50000,
					RandomRewardType.RandomKeys => 100000,
					RandomRewardType.BoosterPack => 200000,
					_ => 5000000 // Fixed reward crates (collection rewards, multi-item barters) — high value prevents scav case from rolling them
				},
				FleaPriceRoubles = null,
				// SPT 4.1 throws when adding to the flea price db without a price
				AddToFleaPriceDb = false
			};

			var prefabPath = randomType switch
			{
				RandomRewardType.BoosterPack when !string.IsNullOrEmpty(_state.EmptyBooster?.item_prefab_path)
					=> _state.EmptyBooster.item_prefab_path,
				not null => LookupPrefabPath(tables, "5b7c710788a4506dec015957"), // Lucky Scav Junk Box icon for other random crates
				_ => LookupPrefabPath(tables, contents)
			};
			var isRandom = randomType != null;
			var props = new TemplateItemProperties
			{
				Prefab = new Prefab { Path = prefabPath },
				BackgroundColor = randomType switch
				{
					RandomRewardType.ScavCase2500 => "grey",
					RandomRewardType.ScavCase15000 => "green",
					RandomRewardType.ScavCase95000 => "blue",
					RandomRewardType.ScavCaseMoonshine => "violet",
					RandomRewardType.ScavCaseIntel => "orange",
					RandomRewardType.CultistCircle => "red",
					RandomRewardType.RandomMeds => "blue",
					RandomRewardType.RandomKeys => "yellow",
					RandomRewardType.BoosterPack => "violet",
					_ => "grey"
				},
				Weight = 0.1f,
				ItemSound = containerBase.item_sound,
				ExaminedByDefault = true,
				Width = randomType == RandomRewardType.BoosterPack ? 1 : isRandom ? 2 : 1,
				Height = randomType == RandomRewardType.BoosterPack ? 1 : isRandom ? 2 : 1,
				CanSellOnRagfair = false,
				IsUnbuyable = true
			};

			details.OverrideProperties = props;
			var result = _customItemService.CreateItemFromClone(details);

			// If item already existed, update its prefab (in case reward order changed)
			if (tables.Templates?.Items?.TryGetValue(crateTemplateId, out var existing) == true
				&& existing.Properties != null)
			{
				existing.Properties.Prefab = new Prefab { Path = prefabPath };
			}

			return result.Success == true;
		}
		catch
		{
			return false;
		}
	}

	/// <summary>
	/// Builds a concise tooltip-friendly summary of crate contents.
	/// Example: "3x Propital, PVS-14" or "8x M67, 8x RGD-5, 8x F-1"
	/// </summary>
	private string BuildShortName(List<BarterRewardItem>? contents, DatabaseTables tables)
	{
		if (contents == null || contents.Count == 0)
			return "Reward Pkg";

		var parts = new List<string>();
		foreach (var item in contents)
		{
			var count = Math.Max(1, item.Count);
			var itemName = item.DisplayName ?? LookupItemName(tables, item.TemplateId);
			parts.Add(count > 1 ? $"{count}x {itemName}" : itemName);
		}

		return string.Join(", ", parts);
	}

	/// <summary>
	/// Builds a human-readable list of crate contents using item names from the database.
	/// Example: "- 3x Propital\n- 1x PVS-14"
	/// </summary>
	private string BuildContentDescription(List<BarterRewardItem>? contents, DatabaseTables tables)
	{
		if (contents == null || contents.Count == 0)
			return "- Unknown items";

		var lines = new List<string>();

		foreach (var item in contents)
		{
			var count = Math.Max(1, item.Count);
			var itemName = item.DisplayName ?? LookupItemName(tables, item.TemplateId);
			lines.Add($"- {count}x {itemName}");
		}

		return string.Join("\n", lines);
	}

	/// <summary>
	/// Look up an item's short name from the database locale, falling back to template Name, then ID.
	/// </summary>
	private string LookupItemName(DatabaseTables tables, string templateId)
	{
		// Try English locale
		var serverLocales = _db.GetLocales();
		if (serverLocales?.Global?.TryGetValue("en", out var lazyLocale) == true)
		{
			var localeData = lazyLocale.Value;
			var shortNameKey = $"{templateId} ShortName";
			var nameKey = $"{templateId} Name";
			if (localeData.TryGetValue(shortNameKey, out var shortName) && !string.IsNullOrEmpty(shortName))
				return shortName;
			if (localeData.TryGetValue(nameKey, out var name) && !string.IsNullOrEmpty(name))
				return name;
		}

		// Fallback to item template name
		if (tables.Templates?.Items?.TryGetValue(templateId, out var tpl) == true)
			return tpl.Name ?? templateId[..8];

		return templateId[..8];
	}

	/// <summary>
	/// Copy the Prefab path from the first reward item so the crate shows that item's icon.
	/// Falls back to empty string (default container icon) if lookup fails.
	/// </summary>
	private static string LookupPrefabPath(DatabaseTables tables, List<BarterRewardItem>? contents)
	{
		if (contents == null || contents.Count == 0)
			return "";
		return LookupPrefabPath(tables, contents[0].TemplateId);
	}

	private static string LookupPrefabPath(DatabaseTables tables, string templateId)
	{
		if (tables.Templates?.Items?.TryGetValue(templateId, out var itemTemplate) == true)
			return itemTemplate.Properties?.Prefab?.Path ?? "";
		return "";
	}
}

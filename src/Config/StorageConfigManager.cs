// File: src/Config/StorageConfigManager.cs
// Purpose: Manages configuration loading and saving for storage customization
// Author: GTx

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MelonLoader;
using MelonLoader.Utils;
#if IL2CPP
using S1BaseItemDefinition = Il2CppScheduleOne.Core.Items.Framework.BaseItemDefinition;
using S1EItemCategory = Il2CppScheduleOne.Core.Items.Framework.EItemCategory;
using S1ItemDefinition = Il2CppScheduleOne.ItemFramework.ItemDefinition;
using S1BuildableItemDefinition = Il2CppScheduleOne.ItemFramework.BuildableItemDefinition;
using S1BuildableItem = Il2CppScheduleOne.EntityFramework.BuildableItem;
using S1StorageEntity = Il2CppScheduleOne.Storage.StorageEntity;
using S1ItemSlot = Il2CppScheduleOne.ItemFramework.ItemSlot;
using S1Action = Il2CppSystem.Action;
#elif MONO
using S1BaseItemDefinition = ScheduleOne.Core.Items.Framework.BaseItemDefinition;
using S1EItemCategory = ScheduleOne.Core.Items.Framework.EItemCategory;
using S1ItemDefinition = ScheduleOne.ItemFramework.ItemDefinition;
using S1BuildableItemDefinition = ScheduleOne.ItemFramework.BuildableItemDefinition;
using S1BuildableItem = ScheduleOne.EntityFramework.BuildableItem;
using S1StorageEntity = ScheduleOne.Storage.StorageEntity;
using S1ItemSlot = ScheduleOne.ItemFramework.ItemSlot;
using S1Action = System.Action;
#endif

namespace S1StorageCustomization.Config
{
	/// <summary>
	/// Static class responsible for managing the storage configuration.
	/// Handles loading, saving, and accessing custom storage configs from the UserData folder.
	/// </summary>
	public static class StorageConfigManager
	{
		/// <summary>
		/// Name of the configuration file used to store storage configs.
		/// </summary>
		private const string ConfigFileName = "S1StorageConfig.cfg";

		/// <summary>
		/// The game's maximum cells per row (grid columns): StorageEntity.DisplayRowCount is
		/// [Range(1, 5)] and StorageMenu assigns it to GridLayoutGroup.constraintCount, i.e. the
		/// number of cells shown per row in the storage menu.
		/// </summary>
		public const int MaxCellsPerRow = 5;

		/// <summary>
		/// Header comment lines prepended to every saved configuration file (see SaveConfig).
		/// Documents the entry format, the meaning of each value, and the game limits.
		/// </summary>
		private static readonly string[] ConfigHeaderLines =
		{
			"; =============================================================================",
			"; S1StorageCustomization - storage layout configuration",
			"; =============================================================================",
			"; Format (one entry per line):",
			";",
			";   itemId = totalCells,cellsPerRow",
			";",
			";   totalCells   Total number of storage slots (cells) for the item.",
			";                Limit: 1-20. The game's storage menu shows at most",
			";                StorageEntity.MAX_SLOTS (20) slots, so larger values are",
			";                clamped to 20 and a warning is logged.",
			";   cellsPerRow  Cells shown per row (grid columns) in the storage menu.",
			";                Limit: 1-5. The game's storage grid is designed for up to",
			";                5 cells per row, so larger values are clamped to 5.",
			";",
			"; Notes:",
			";   - Items without an entry use the game's default layout.",
			";   - The visible row count is derived by the game (totalCells / cellsPerRow);",
			";     it is not a config value.",
			";   - Values outside the limits are clamped on load (a warning is logged).",
			";   - Legacy three-value lines (total,cellsPerRow,rowCount) are accepted;",
			";     the ignored rowCount value is dropped when the file is saved.",
			";   - Changes apply to newly placed items and grow already-placed containers;",
			";     slots are only ever added, never removed.",
			";   - Lines starting with ';' are comments and are ignored.",
			"; =============================================================================",
		};

		/// <summary>
		/// Path to the UserData directory where configuration files are stored.
		/// </summary>
		private static readonly string UserDataPath = MelonEnvironment.UserDataDirectory;

		/// <summary>
		/// Full path to the configuration file in the UserData directory.
		/// </summary>
		private static readonly string ConfigPath = Path.Combine(UserDataPath, ConfigFileName);

		/// <summary>
		/// Custom storage configs keyed by item ID.
		/// </summary>
		public static Dictionary<string, StorageConfigEntry> CustomStorageConfigs { get; set; } = new Dictionary<string, StorageConfigEntry>();

		/// <summary>
		/// Catalog snapshot of the discovered storage items, keyed by item ID.
		/// Built once per session before any configured limit is applied, so the definitions
		/// remain the live game objects the editor mutates.
		/// </summary>
		private static readonly Dictionary<string, S1BaseItemDefinition> _catalogDefinitions = new Dictionary<string, S1BaseItemDefinition>();

		/// <summary>
		/// Game-default storage configs as shipped, keyed by item ID; captured during catalog
		/// construction before any custom limit is applied to the definitions.
		/// </summary>
		private static readonly Dictionary<string, StorageConfigEntry> _catalogDefaults = new Dictionary<string, StorageConfigEntry>();

		/// <summary>
		/// Catalog entries (item ID + display name + category) in discovery order, for editor enumeration.
		/// </summary>
		private static readonly List<CatalogEntry> _catalogEntries = new List<CatalogEntry>();

		/// <summary>
		/// Tracks whether the catalog has been built this session (once-per-session guarantee).
		/// </summary>
		private static bool _catalogBuilt;

		/// <summary>
		/// Loads the configuration from the UserData directory.
		/// Creates an empty configuration file if none exists. Entries whose value is not
		/// positive are skipped with a warning, so the game default applies to those items.
		/// </summary>
		public static void LoadConfig()
		{
			try
			{
				Directory.CreateDirectory(UserDataPath);

				if (File.Exists(ConfigPath))
				{
					var configLines = File.ReadAllLines(ConfigPath);
					foreach (var line in configLines)
					{
						if (!string.IsNullOrWhiteSpace(line) && !line.StartsWith(";") && line.Contains("="))
						{
							var parts = line.Split(new char[] { '=' }, 2);
							if (parts.Length == 2)
							{
								var key = parts[0].Trim();
								var value = parts[1].Trim();
								if (StorageConfigEntry.TryParse(value, out var entry))
								{
									if (entry.TotalCells <= 0 || entry.CellsPerRow <= 0)
									{
										MelonLogger.Warning($"Skipping storage config entry for '{key}': values must be positive; the game defaults will be used.");
										continue;
									}

									CustomStorageConfigs[key] = entry;
								}
								else
								{
									MelonLogger.Warning($"Ignoring storage config entry '{key}': expected format total,cellsPerRow (two comma-separated integers).");
								}
							}
						}
					}
				}
				else
				{
					SaveConfig();
				}

				MelonLogger.Msg("Storage configuration loaded successfully.");
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"Error loading storage configuration: {ex.Message}");
				CustomStorageConfigs = new Dictionary<string, StorageConfigEntry>();
			}
		}

		/// <summary>
		/// Writes the current <see cref="CustomStorageConfigs"/> to the UserData configuration file.
		/// </summary>
		public static void SaveConfig()
		{
			try
			{
				Directory.CreateDirectory(UserDataPath);

				var sb = new StringBuilder();
				foreach (var headerLine in ConfigHeaderLines)
				{
					sb.AppendLine(headerLine);
				}

				sb.AppendLine("[S1StorageConfig]");

				foreach (var kvp in CustomStorageConfigs)
				{
					sb.AppendLine($"{kvp.Key} = {kvp.Value}");
				}

				File.WriteAllText(ConfigPath, sb.ToString());
				MelonLogger.Msg("Storage configuration saved successfully.");
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"Error saving storage configuration: {ex.Message}");
			}
		}

		/// <summary>
		/// Gets the custom storage config for an item, falling back to the supplied default.
		/// </summary>
		/// <param name="itemId">The ID of the item to look up.</param>
		/// <param name="defaultValue">Value returned when the item has no custom config.</param>
		/// <returns>The custom storage config, or <paramref name="defaultValue"/> if none is defined.</returns>
		public static StorageConfigEntry GetStorageConfig(string itemId, StorageConfigEntry defaultValue)
		{
			return CustomStorageConfigs.TryGetValue(itemId, out var config) ? config : defaultValue;
		}

		/// <summary>
		/// Number of storage items captured in the session catalog.
		/// </summary>
		public static int CatalogCount => _catalogDefinitions.Count;

		/// <summary>
		/// Read-only view of the catalog entries (item ID + display name + category) in discovery order.
		/// </summary>
		public static IReadOnlyList<CatalogEntry> CatalogEntries => _catalogEntries.AsReadOnly();

		/// <summary>
		/// Builds the session catalog snapshot from the discovered storage items. Must run
		/// before any configured storage config is applied to the definitions, so the captured
		/// game defaults are the shipped values. Builds once per session; later calls are
		/// ignored with a warning.
		/// </summary>
		/// <remarks>
		/// The catalog is intentionally session-scoped and is not reset when "Main" unloads:
		/// the game's item registry is a <c>PersistentSingleton</c> whose item definitions
		/// survive scene changes, so the captured definitions and defaults stay valid across
		/// Menu→Main re-entry.
		/// </remarks>
		/// <param name="discoveredItems">The storage item definitions returned by discovery.</param>
		public static void BuildCatalog(List<StorageItemInfo> discoveredItems)
		{
			if (_catalogBuilt)
			{
				MelonLogger.Warning("Storage item catalog was already built this session; ignoring the duplicate build request.");
				return;
			}

			_catalogBuilt = true;
			try
			{
				if (discoveredItems == null)
				{
					MelonLogger.Warning("BuildCatalog received a null item list; the catalog stays empty.");
					return;
				}

				int skippedCount = 0;
				foreach (var item in discoveredItems)
				{
					if (item.BaseItemDef == null)
					{
						skippedCount++;
						continue;
					}

					string itemId = item.BaseItemDef.ID;
					if (string.IsNullOrEmpty(itemId))
					{
						skippedCount++;
						continue;
					}

					if (_catalogDefinitions.ContainsKey(itemId))
					{
						MelonLogger.Warning($"Duplicate item ID '{itemId}' in discovery results; keeping the first definition.");
						continue;
					}

					_catalogDefinitions[itemId] = item.BaseItemDef;
					_catalogDefaults[itemId] = item.DefaultConfig;
					_catalogEntries.Add(new CatalogEntry(itemId, string.IsNullOrEmpty(item.BaseItemDef.Name) ? itemId : item.BaseItemDef.Name, item.BaseItemDef.Category));
				}

				if (skippedCount > 0)
				{
					MelonLogger.Warning($"Skipped {skippedCount} discovered item(s) while building the catalog (null, non-storage, or missing ID).");
				}

				MelonLogger.Msg($"Built storage item catalog with {_catalogDefinitions.Count} items.");
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"Error building the storage item catalog: {ex.Message}");
			}
		}

		/// <summary>
		/// Determines whether an item is present in the session catalog.
		/// </summary>
		/// <param name="itemId">The item ID to check.</param>
		/// <returns>True when the item is in the catalog.</returns>
		public static bool HasItem(string itemId)
		{
			return !string.IsNullOrEmpty(itemId) && _catalogDefinitions.ContainsKey(itemId);
		}

		/// <summary>
		/// Gets the game-default storage config captured in the catalog for an item (the
		/// definition's config as shipped, before any custom config was applied).
		/// </summary>
		/// <param name="itemId">The item ID to look up.</param>
		/// <param name="gameDefault">The captured game-default config when the method returns true.</param>
		/// <returns>True when the item is in the catalog and a default was captured.</returns>
		public static bool TryGetGameDefault(string itemId, out StorageConfigEntry gameDefault)
		{
			gameDefault = default;
			return !string.IsNullOrEmpty(itemId) && _catalogDefaults.TryGetValue(itemId, out gameDefault);
		}

		/// <summary>
		/// Sets a custom storage config for an item: validates the value, updates the custom-config
		/// table, applies it to the catalog definition immediately (live game effect), and saves
		/// the configuration.
		/// </summary>
		/// <param name="itemId">The item ID to update.</param>
		/// <param name="config">The new storage config; all values must be at least 1.</param>
		/// <returns>True when the config was applied and saved; false when the value or item ID was rejected.</returns>
		public static bool SetStorageConfig(string itemId, StorageConfigEntry config)
		{
			if (config.TotalCells <= 0 || config.CellsPerRow <= 0)
			{
				MelonLogger.Warning($"Skipping storage config set for '{itemId}': values must be positive; minimum is 1.");
				return false;
			}

			if (string.IsNullOrEmpty(itemId) || !_catalogDefinitions.ContainsKey(itemId))
			{
				MelonLogger.Warning($"Skipping storage config set for '{itemId}': the item is not in the discovery catalog.");
				return false;
			}

			S1BaseItemDefinition baseItemDef = _catalogDefinitions[itemId];
			CustomStorageConfigs[itemId] = config;
			ApplyConfigToDefinition(baseItemDef, config);
			SaveConfig();
			return true;
		}

		/// <summary>
		/// Restores an item's storage config to the game default captured in the catalog, updates
		/// the custom-config table, and saves the configuration. The table entry is set to the
		/// game default (the cfg line remains) so the file shape stays stable.
		/// </summary>
		/// <param name="itemId">The item ID to reset.</param>
		/// <returns>True when the default was applied and saved; false when the item ID was rejected.</returns>
		public static bool ResetToDefault(string itemId)
		{
			if (string.IsNullOrEmpty(itemId)
				|| !_catalogDefinitions.ContainsKey(itemId)
				|| !_catalogDefaults.ContainsKey(itemId))
			{
				MelonLogger.Warning($"Skipping storage config reset for '{itemId}': the item is not in the discovery catalog.");
				return false;
			}

			S1BaseItemDefinition baseItemDef = _catalogDefinitions[itemId];
			StorageConfigEntry gameDefault = _catalogDefaults[itemId];
			CustomStorageConfigs[itemId] = gameDefault;
			ApplyConfigToDefinition(baseItemDef, gameDefault);
			SaveConfig();
			return true;
		}

		/// <summary>
		/// Applies a storage config to a definition's StorageEntity component (both prefab and live instances).
		/// </summary>
		public static void ApplyConfigToDefinition(S1BaseItemDefinition baseItemDef, StorageConfigEntry config)
		{
			try
			{
				// Try to get the BuildableItemDefinition and its BuiltItem
				#if IL2CPP
				var buildableDef = baseItemDef.TryCast<S1BuildableItemDefinition>();
				#elif MONO
				var buildableDef = baseItemDef as S1BuildableItemDefinition;
				#endif
				if (buildableDef == null || buildableDef.BuiltItem == null)
				{
					MelonLogger.Warning($"Item '{baseItemDef.ID}' is not a BuildableItemDefinition or has no BuiltItem; cannot apply storage config.");
					return;
				}

				// Find StorageEntity on the BuiltItem or its children
				var storageEntity = FindStorageEntity(buildableDef.BuiltItem);
				if (storageEntity == null)
				{
					MelonLogger.Warning($"No StorageEntity found on BuiltItem for '{baseItemDef.ID}'; cannot apply storage config.");
					return;
				}

				// Clamp to the game's limits (documented in the config file header):
				// total <= StorageEntity.MAX_SLOTS (20); cellsPerRow <= MaxCellsPerRow (5).
				int clampedTotal = Math.Min(config.TotalCells, S1StorageEntity.MAX_SLOTS);
				int clampedCellsPerRow = Math.Min(config.CellsPerRow, MaxCellsPerRow);

				// Apply to the prefab's StorageEntity. Note: the game's DisplayRowCount is used by
				// StorageMenu as GridLayoutGroup.constraintCount, i.e. cells per row (columns) -
				// it maps to our CellsPerRow.
				storageEntity.SlotCount = clampedTotal;
				storageEntity.DisplayRowCount = clampedCellsPerRow;

				MelonLogger.Msg($"Applied storage config to '{baseItemDef.ID}': Total={clampedTotal}, CellsPerRow={clampedCellsPerRow}");

				// Also grow live instances' ItemSlots if needed and sync their grid columns
				GrowLiveInstances(baseItemDef.ID, clampedTotal, clampedCellsPerRow);
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"Error applying storage config to '{baseItemDef.ID}': {ex.Message}");
			}
		}

		/// <summary>
		/// Finds the StorageEntity component on a BuildableItem or its children.
		/// </summary>
		private static S1StorageEntity? FindStorageEntity(S1BuildableItem buildableItem)
		{
			// Check the BuildableItem itself first
			#if IL2CPP
			var storage = buildableItem.TryCast<S1StorageEntity>();
			if (storage != null) return storage;

			// Check children
			var components = buildableItem.GetComponentsInChildren<S1StorageEntity>(true);
			if (components != null && components.Count > 0)
				return components[0];
			#elif MONO
			var storage = buildableItem.GetComponent<S1StorageEntity>();
			if (storage != null) return storage;

			// Check children
			var components = buildableItem.GetComponentsInChildren<S1StorageEntity>(true);
			if (components != null && components.Length > 0)
				return components[0];
			#endif

			return null;
		}

		/// <summary>
		/// Grows live instances' ItemSlots to match the new total capacity and propagates the
		/// grid columns (DisplayRowCount) so already-placed containers render the new layout.
		/// Slots only grow (adds), never shrink to avoid item loss.
		/// </summary>
		private static void GrowLiveInstances(string itemId, int newTotal, int newCellsPerRow)
		{
			try
			{
				// Find all live StorageEntities that originated from this item definition
				// We can't easily track origin, so we check all StorageEntities in the scene
				#if IL2CPP
				var allStorageEntities = UnityEngine.Object.FindObjectsOfType<S1StorageEntity>();
				if (allStorageEntities == null) return;

				foreach (var entity in allStorageEntities)
				{
					// Grid columns are a pure layout parameter: propagate to every live entity so
					// the storage menu of already-placed containers shows the new column count.
					if (entity.DisplayRowCount != newCellsPerRow)
					{
						entity.DisplayRowCount = newCellsPerRow;
					}

					// Only grow if current count is less than new total
					if (entity.ItemSlots != null && entity.ItemSlots.Count < newTotal)
					{
						int currentCount = entity.ItemSlots.Count;
						for (int i = currentCount; i < newTotal; i++)
						{
							var newSlot = new S1ItemSlot(entity.SlotsAreFilterable);
							// The generated wrapper exposes protected game members as public; bridge the
							// managed delegate into the Il2Cpp delegate wrapper via its implicit conversion.
							// A fresh slot's onItemDataChanged is null, so plain assignment matches the
							// game's Delegate.Combine wiring (StorageEntity.Awake_UserLogic...).
							System.Action contentsChanged = entity.ContentsChanged;
							newSlot.onItemDataChanged = contentsChanged;
							newSlot.SetSlotOwner(entity.TryCast<Il2CppScheduleOne.ItemFramework.IItemSlotOwner>());
						}
						MelonLogger.Msg($"Grew live StorageEntity '{entity.StorageEntityName}' from {currentCount} to {entity.ItemSlots.Count} slots");
					}
				}
				#elif MONO
				var allStorageEntities = UnityEngine.Object.FindObjectsOfType<S1StorageEntity>();
				if (allStorageEntities == null) return;

				foreach (var entity in allStorageEntities)
				{
					// Grid columns are a pure layout parameter: propagate to every live entity so
					// the storage menu of already-placed containers shows the new column count.
					if (entity.DisplayRowCount != newCellsPerRow)
					{
						entity.DisplayRowCount = newCellsPerRow;
					}

					if (entity.ItemSlots != null && entity.ItemSlots.Count < newTotal)
					{
						int currentCount = entity.ItemSlots.Count;
						// StorageEntity.ContentsChanged is protected in the real game assembly; bridge it
						// via reflection once per entity so grown slots raise content changes exactly like
						// the game's own slots (StorageEntity.Awake_UserLogic wires new Action(ContentsChanged)).
						var contentsChanged = CreateContentsChangedHandler(entity);
						for (int i = currentCount; i < newTotal; i++)
						{
							var newSlot = new S1ItemSlot(entity.SlotsAreFilterable);
							if (contentsChanged != null)
							{
								newSlot.onItemDataChanged = contentsChanged;
							}
							newSlot.SetSlotOwner(entity);
						}
						MelonLogger.Msg($"Grew live StorageEntity '{entity.StorageEntityName}' from {currentCount} to {entity.ItemSlots.Count} slots");
					}
				}
				#endif
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"Error growing live instances for '{itemId}': {ex.Message}");
			}
		}

#if MONO
		/// <summary>
		/// Bridges StorageEntity's protected ContentsChanged method into a System.Action delegate
		/// via reflection, so grown slots raise content changes exactly like the game's own slots.
		/// Returns null if the method cannot be found or bridged (the game's event wiring is then
		/// left untouched; growth still works, listeners just won't observe the change).
		/// </summary>
		private static System.Action? CreateContentsChangedHandler(S1StorageEntity entity)
		{
			var method = typeof(S1StorageEntity).GetMethod(
				"ContentsChanged",
				System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
			if (method == null)
			{
				MelonLogger.Warning("StorageEntity.ContentsChanged not found via reflection; grown storage slots will not raise content changes.");
				return null;
			}

			try
			{
				return (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), entity, method);
			}
			catch (Exception ex)
			{
				MelonLogger.Warning($"Failed to bridge StorageEntity.ContentsChanged: {ex.Message}");
				return null;
			}
		}
#endif

		/// <summary>
		/// A stable catalog identity for a discovered storage item: the item ID used as the
		/// configuration key, the item's display name, and the item's game category.
		/// </summary>
		public readonly struct CatalogEntry
		{
			/// <summary>
			/// Initializes a catalog entry.
			/// </summary>
			/// <param name="itemId">The item ID (configuration key).</param>
			/// <param name="itemName">The item display name (falls back to the ID when the definition has no name).</param>
			/// <param name="category">The item's game category, captured from the definition; used for editor grouping.</param>
			public CatalogEntry(string itemId, string itemName, S1EItemCategory category)
			{
				ItemId = itemId;
				ItemName = itemName;
				Category = category;
			}

			/// <summary>
			/// The item ID used as the configuration key.
			/// </summary>
			public readonly string ItemId;

			/// <summary>
			/// The item display name.
			/// </summary>
			public readonly string ItemName;

			/// <summary>
			/// The item's game category (EItemCategory), captured from the definition; used for
			/// editor grouping. Never hardcode enum members: enumerate the values present in the
			/// catalog so the grouping stays correct across game versions that add categories.
			/// </summary>
			public readonly S1EItemCategory Category;
		}
	}

	/// <summary>
	/// Represents a storage configuration entry: total cells and cells per row.
	/// Game mapping: CellsPerRow is sent to StorageEntity.DisplayRowCount (the storage menu's grid
	/// columns; game range 1-5). The visible row count is derived by the game (total / cellsPerRow)
	/// and is intentionally not a config value.
	/// </summary>
	public readonly struct StorageConfigEntry
	{
		/// <summary>
		 /// Initializes a storage config entry.
		/// </summary>
		public StorageConfigEntry(int totalCells, int cellsPerRow)
		{
			TotalCells = totalCells;
			CellsPerRow = cellsPerRow;
		}

		/// <summary>
		/// Total number of storage cells (slots).
		/// </summary>
		public readonly int TotalCells;

		/// <summary>
		/// Number of cells per row (columns).
		/// </summary>
		public readonly int CellsPerRow;

		/// <summary>
		/// Parses a storage config entry from a string in the format "total,cellsPerRow".
		/// Values above the game limits (total: <see cref="S1StorageEntity.MAX_SLOTS"/>, cellsPerRow:
		/// <see cref="StorageConfigManager.MaxCellsPerRow"/>) are clamped with a warning. Legacy
		/// three-value strings (an extra trailing rowCount) are accepted and the third value ignored.
		/// </summary>
		public static bool TryParse(string value, out StorageConfigEntry entry)
		{
			entry = default;
			if (string.IsNullOrWhiteSpace(value))
				return false;

			var parts = value.Split(',');
			if (parts.Length != 2 && parts.Length != 3)
				return false;

			if (int.TryParse(parts[0].Trim(), out int total) &&
				int.TryParse(parts[1].Trim(), out int cellsPerRow))
			{
				if (parts.Length == 3)
				{
					// Legacy format from older mod versions: the trailing value was a
					// product-model row count that the game never consumed. Accept the line,
					// note it once, and drop it on the next save.
					if (!LegacyTripleLogged)
					{
						LegacyTripleLogged = true;
						MelonLogger.Warning("Storage config contains legacy three-value lines (total,cellsPerRow,rowCount); the rowCount value is no longer used and will be dropped on save.");
					}
				}

				// Clamp to the game's limits (documented in the config file header):
				// total <= StorageEntity.MAX_SLOTS (20), cellsPerRow <= MaxCellsPerRow (5).
				if (total > S1StorageEntity.MAX_SLOTS)
				{
					MelonLoader.MelonLogger.Warning($"Storage config value '{value}' has total={total} above the game limit {S1StorageEntity.MAX_SLOTS}; clamping to {S1StorageEntity.MAX_SLOTS}.");
					total = S1StorageEntity.MAX_SLOTS;
				}

				if (cellsPerRow > StorageConfigManager.MaxCellsPerRow)
				{
					MelonLoader.MelonLogger.Warning($"Storage config value '{value}' has cellsPerRow={cellsPerRow} above the game limit {StorageConfigManager.MaxCellsPerRow}; clamping to {StorageConfigManager.MaxCellsPerRow}.");
					cellsPerRow = StorageConfigManager.MaxCellsPerRow;
				}

				entry = new StorageConfigEntry(total, cellsPerRow);
				return true;
			}

			return false;
		}

		/// <summary>
		/// One-shot guard for the legacy three-value line warning (see <see cref="TryParse"/>).
		/// </summary>
		private static bool LegacyTripleLogged;

		public override string ToString()
		{
			return $"{TotalCells},{CellsPerRow}";
		}
	}

	/// <summary>
	/// Information about a discovered storage item.
	/// </summary>
	public readonly struct StorageItemInfo
	{
		public readonly S1BaseItemDefinition BaseItemDef;
		public readonly StorageConfigEntry DefaultConfig;

		public StorageItemInfo(S1BaseItemDefinition baseItemDef, StorageConfigEntry defaultConfig)
		{
			BaseItemDef = baseItemDef;
			DefaultConfig = defaultConfig;
		}
	}
}
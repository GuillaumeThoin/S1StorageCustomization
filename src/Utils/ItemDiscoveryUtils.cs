// File: src/Utils/ItemDiscoveryUtils.cs
// Purpose: Utility class for discovering storage items in the game registry
// Author: GTx

#nullable enable

using System;
using System.Collections.Generic;
using MelonLoader;
#if IL2CPP
    using Il2CppScheduleOne.ItemFramework;
    using Il2CppScheduleOne.Core.Items.Framework;
    using Il2CppScheduleOne.EntityFramework;
    using Il2CppScheduleOne.Storage;
    using Il2CppScheduleOne;
#elif MONO
	using ScheduleOne.ItemFramework;
	using ScheduleOne.Core.Items.Framework;
	using ScheduleOne.EntityFramework;
	using ScheduleOne.Storage;
	using ScheduleOne;
#endif

namespace S1StorageCustomization.Utils
{
	/// <summary>
	/// Static utility class for discovering storage items and creating the initial storage configuration.
	/// </summary>
	public static class ItemDiscoveryUtils
	{
		/// <summary>
		/// Discovers all storage items in the game registry.
		/// </summary>
		/// <returns>
		/// The storage item definitions found in the registry. Returns an empty list if the
		/// registry is unavailable or an error occurs.
		/// </returns>
		public static List<Config.StorageItemInfo> DiscoverStorageItems()
		{
			var storageItems = new List<Config.StorageItemInfo>();

			try
			{
				if (Registry.Instance == null)
				{
					MelonLogger.Warning("Registry.Instance is null - cannot discover storage items");
					return storageItems;
				}

				var allItems = Registry.Instance.GetAllItems();
				if (allItems == null)
				{
					MelonLogger.Warning("Registry.GetAllItems() returned null");
					return storageItems;
				}

				foreach (var item in allItems)
				{
					if (item == null) continue;

					#if IL2CPP
					// Il2Cpp objects don't match managed 'is' checks reliably; test the Il2Cpp type directly
					var buildableDef = item.TryCast<BuildableItemDefinition>();
					#elif MONO
					var buildableDef = item as BuildableItemDefinition;
					#endif

					if (buildableDef == null) continue;

					// Check if the BuiltItem has a StorageEntity component
					if (buildableDef.BuiltItem == null) continue;

					var storageEntity = FindStorageEntity(buildableDef.BuiltItem);
					if (storageEntity == null) continue;

					// Get the base item definition for ID/Name/Category
					#if IL2CPP
					var baseItemDef = buildableDef.TryCast<BaseItemDefinition>();
					#elif MONO
					var baseItemDef = buildableDef as BaseItemDefinition;
					#endif

					if (baseItemDef == null) continue;

					// Capture the game default config. Note: the game's DisplayRowCount is the grid's
					// cells-per-row (StorageMenu uses it as GridLayoutGroup.constraintCount), so it maps
					// to CellsPerRow here; RowCount is the derived row count (product model).
					var defaultConfig = new Config.StorageConfigEntry(
						storageEntity.SlotCount,
						storageEntity.DisplayRowCount > 0 ? storageEntity.DisplayRowCount : 1,
						storageEntity.DisplayRowCount > 0 ? storageEntity.SlotCount / storageEntity.DisplayRowCount : storageEntity.SlotCount
					);

					storageItems.Add(new Config.StorageItemInfo(baseItemDef, defaultConfig));
				}

				MelonLogger.Msg($"Discovered {storageItems.Count} storage items");
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"Error discovering storage items: {ex.Message}");
			}

			return storageItems;
		}

		/// <summary>
		/// Creates the initial configuration from the supplied items, using each item's current
		/// storage config as its default, then saves it.
		/// </summary>
		/// <param name="discoveredItems">Items returned by <see cref="DiscoverStorageItems"/>.</param>
		public static void CreateInitialConfig(List<Config.StorageItemInfo> discoveredItems)
		{
			try
			{
				var newConfig = new Dictionary<string, Config.StorageConfigEntry>();

				foreach (var item in discoveredItems)
				{
					if (item.BaseItemDef == null) continue;

					newConfig[item.BaseItemDef.ID] = item.DefaultConfig;
				}

				if (newConfig.Count > 0)
				{
					Config.StorageConfigManager.CustomStorageConfigs = newConfig;
					Config.StorageConfigManager.SaveConfig();
					MelonLogger.Msg($"Created initial storage configuration for {newConfig.Count} items");
				}
				else
				{
					MelonLogger.Warning("No storage items found to create initial configuration");
				}
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"Error creating initial storage configuration: {ex.Message}");
			}
		}

		/// <summary>
		/// Finds the StorageEntity component on a BuildableItem or its children.
		/// </summary>
		private static StorageEntity? FindStorageEntity(BuildableItem buildableItem)
		{
			// Check the BuildableItem itself first
			#if IL2CPP
			var storage = buildableItem.TryCast<StorageEntity>();
			if (storage != null) return storage;

			// Check children
			var components = buildableItem.GetComponentsInChildren<StorageEntity>(true);
			if (components != null && components.Count > 0)
				return components[0];
			#elif MONO
			var storage = buildableItem.GetComponent<StorageEntity>();
			if (storage != null) return storage;

			// Check children
			var components = buildableItem.GetComponentsInChildren<StorageEntity>(true);
			if (components != null && components.Length > 0)
				return components[0];
			#endif

			return null;
		}
	}
}
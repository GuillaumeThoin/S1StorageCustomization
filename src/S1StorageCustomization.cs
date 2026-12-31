// File: src/S1StorageCustomization.cs
// Purpose: Main mod class for storage customization functionality
// Author: GTx

using System;
using System.Collections.Generic;
using MelonLoader;
#if IL2CPP
    using Il2CppScheduleOne.ItemFramework;
    using Il2CppScheduleOne.Core.Items.Framework;
    using Il2CppScheduleOne.Storage;
#elif MONO
	using ScheduleOne.ItemFramework;
	using ScheduleOne.Core.Items.Framework;
	using ScheduleOne.Storage;
#endif

[assembly: MelonInfo(typeof(S1StorageCustomization.S1StorageCustomization), "S1StorageCustomization", "0.1.0", "GTx")]
[assembly: MelonGame("TVGS", "Schedule I")]

namespace S1StorageCustomization
{
	/// <summary>
	/// Main <see cref="MelonMod"/> entry point for the Storage Customization mod.
	/// Loads the storage configuration and applies custom storage limits once the
	/// "Main" scene has initialized.
	/// </summary>
	/// <remarks>
	/// Both the Mono and Il2Cpp builds share this class; the game-type
	/// namespaces are selected at compile time.
	/// </remarks>
	public class S1StorageCustomization : MelonMod
	{
		/// <summary>
		/// Tracks whether the configuration file has been loaded this session.
		/// </summary>
		private bool _configLoaded;

		/// <summary>
		/// Tracks whether storage configs have been applied this session.
		/// </summary>
		private bool _configsApplied;

		/// <summary>
		/// Called by MelonLoader when a scene finishes initializing.
		/// Loads configuration and applies storage configs when the "Main" scene is entered.
		/// </summary>
		/// <param name="buildIndex">Build index of the initialized scene.</param>
		/// <param name="sceneName">Name of the initialized scene. Only "Main" is handled.</param>
		public override void OnSceneWasInitialized(int buildIndex, string sceneName)
		{
			if (sceneName != "Main") return;

			if (!_configLoaded)
			{
				try
				{
					Config.StorageConfigManager.LoadConfig();
					_configLoaded = true;
					MelonLogger.Msg("S1StorageCustomization configuration loaded.");
				}
				catch (Exception ex)
				{
					MelonLogger.Error($"Error loading configuration: {ex.Message}");
				}
			}

			if (!_configsApplied)
			{
				DiscoverAndApplyStorageConfigs();
				_configsApplied = true;
			}

			Phone.PhoneAppInjector.BeginInjection();
		}

		/// <summary>
		/// Called by MelonLoader when a scene is unloaded.
		/// Resets the phone app injection state when the "Main" scene unloads so that
		/// re-entering "Main" injects the Storage app exactly once and never duplicates icons.
		/// </summary>
		/// <remarks>
		/// The config catalog is deliberately not reset here: the game's item registry is a
		/// PersistentSingleton whose item definitions survive scene changes, so the once-per-session
		/// catalog snapshot stays valid across Menu→Main re-entry.
		/// </remarks>
		/// <param name="buildIndex">Build index of the unloaded scene.</param>
		/// <param name="sceneName">Name of the unloaded scene. Only "Main" is handled.</param>
		public override void OnSceneWasUnloaded(int buildIndex, string sceneName)
		{
			if (sceneName != "Main") return;

			Phone.PhoneAppInjector.ResetForSceneUnload();
		}

		/// <summary>
		/// Discovers all storage items, creates the initial configuration if none exists,
		/// and applies the configured storage configs.
		/// </summary>
		/// <remarks>
		/// Discovery runs exactly once here. The resulting list is passed to
		/// <see cref="Utils.ItemDiscoveryUtils.CreateInitialConfig"/> so it is not scanned twice,
		/// and to <see cref="Config.StorageConfigManager.BuildCatalog"/> so the catalog snapshot
		/// (IDs, names, shipped game defaults) is captured before any config mutation.
		/// </remarks>
		private void DiscoverAndApplyStorageConfigs()
		{
			try
			{
				var discoveredItems = Utils.ItemDiscoveryUtils.DiscoverStorageItems();

				if (discoveredItems.Count == 0)
				{
					MelonLogger.Msg("No storage items found for storage config modification.");
					return;
				}

				// Capture the catalog snapshot before any configured config mutates the definitions.
				Config.StorageConfigManager.BuildCatalog(discoveredItems);

				if (Config.StorageConfigManager.CustomStorageConfigs.Count == 0)
				{
					Utils.ItemDiscoveryUtils.CreateInitialConfig(discoveredItems);
				}

				ApplyStorageConfigsToItems(discoveredItems);
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"Error discovering and applying storage configs: {ex.Message}");
			}
		}

		/// <summary>
		/// Applies the configured storage config to each item whose current config differs from the config.
		/// </summary>
		/// <param name="items">Storage item definitions to modify.</param>
		private void ApplyStorageConfigsToItems(List<Config.StorageItemInfo> items)
		{
			try
			{
				int modifiedCount = 0;

				foreach (var item in items)
				{
					if (item.BaseItemDef == null) continue;

					var customConfig = Config.StorageConfigManager.GetStorageConfig(item.BaseItemDef.ID, item.DefaultConfig);

					// Check if custom config differs from game default
					if (customConfig.TotalCells != item.DefaultConfig.TotalCells ||
						customConfig.CellsPerRow != item.DefaultConfig.CellsPerRow ||
						customConfig.RowCount != item.DefaultConfig.RowCount)
					{
						// ApplyConfigToDefinition is called inside SetStorageConfig, but we need to apply initial configs too
						Config.StorageConfigManager.ApplyConfigToDefinition(item.BaseItemDef, customConfig);
						modifiedCount++;
					}
				}

				MelonLogger.Msg($"Applied custom storage configs to {modifiedCount} items");
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"Error applying storage configs to items: {ex.Message}");
			}
		}
	}
}
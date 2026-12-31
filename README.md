# S1StorageCustomization

A Schedule I mod that allows customizing storage slots, slots per row, and row count for all storage items in the game.

## What It Does

This mod discovers all storage items at runtime and lets players set custom storage configurations per item through a configuration file. The mod will automatically create an initial configuration with default values, which can then be manually edited to customize:
- Total storage slots (cells)
- Slots per row (columns)
- Row count

As of version 0.1.0, the mod also adds a "Storage" app to the in-game phone (Main scene): items are grouped into foldable sections by the game's own item categories (e.g. Storage, Furniture), and within a section each item's storage configuration can be edited with steppers or reset to the game default. Changes save immediately to the configuration file and apply live. Item and category names follow the game's language settings.

## Compatibility

Verified against Schedule I **0.4.9f5** with MelonLoader **v0.7.5**, on both the Mono and IL2CPP runtimes.

## Installation

1. Install MelonLoader for Schedule I
2. Place the mod DLL in the Mods folder
3. Launch the game
4. Edit the configuration file at `UserData/S1StorageConfig.cfg` to set custom storage configs
5. Or use the in-game "Storage" phone app for live editing

## Configuration

The configuration file is located at: `UserData/S1StorageConfig.cfg`

Example entry:
```
[S1StorageConfig]
storage_locker = 20,5,4
```

Each line sets a custom storage configuration for an item. The format is `item_id = total_cells,cells_per_row,row_count`:

- `total_cells` — total storage slots; limit **1-20**. The game's storage menu shows at most `StorageEntity.MAX_SLOTS` (20) slots, so larger values are clamped.
- `cells_per_row` — cells shown per row (grid columns) in the storage menu; limit **1-5**. The game's grid is designed for up to 5 per row, so larger values are clamped.
- `row_count` — rows; product-model value (`total_cells = cells_per_row × row_count`). The game derives the visible row count from `total_cells / cells_per_row`, so this value is informational.

The generated file starts with a header comment documenting the format and limits. Out-of-range values are clamped on load and inconsistent triples are normalized (product wins), each with a logged warning.

## Building

The project is a .NET library built with a .NET SDK project file (`.csproj`) and a solution file (`.slnx`). Both the Mono and IL2CPP targets are supported.

### Local setup

Game-specific paths are not committed to the repository. Before building, create a `local.props` file at the root of the repository by copying the provided template:
```
copy local.empty.props local.props
```
Then edit `local.props` and set the paths to your local Schedule I installation and MelonLoader files. `local.props` is listed in `.gitignore` and must not be committed.

### Compiling

Open the solution in Visual Studio (or run `dotnet build` from the repository root) and select the desired configuration:

- **Mono**: builds against the Mono MelonLoader assemblies
- **IL2CPP**: builds against the IL2CPP interop assemblies

The output is written to the `bin/` and `obj/` directories, which are ignored by Git.

## License

This project is licensed under the MIT License - see the LICENSE file for details.
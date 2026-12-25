using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.GameData;
using StardewValley.GameData.Machines;
using StardewValley.Locations;
using StardewValley.Objects;

namespace ValleyDreams.Services
{
    /// <summary>
    /// Shared, side-effect free safety rules for Safe Farm Copy (precheck counts + applier protection).
    /// </summary>
    public static class FarmCopySafetyRules
    {
        private static readonly HashSet<string> VitalBuildingTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "Farmhouse",
            "Greenhouse",
            "Shipping Bin",
            "Pet Bowl"
        };

        private static readonly HashSet<string> EndgameBuildingTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "Earth Obelisk",
            "Water Obelisk",
            "Desert Obelisk",
            "Island Obelisk",
            "Gold Clock"
        };

        public static bool IsVitalBuildingType(string? buildingType)
        {
            return !string.IsNullOrWhiteSpace(buildingType) &&
                   (VitalBuildingTypes.Contains(buildingType) || buildingType.Contains("Cabin", StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsEndgameBuildingType(string? buildingType)
        {
            return !string.IsNullOrWhiteSpace(buildingType) && EndgameBuildingTypes.Contains(buildingType);
        }

        /// <summary>Animals in barns/coops, slimes in hutches or fish in ponds.</summary>
        public static bool HasLivingOccupants(Building? building)
        {
            if (building == null)
                return false;

            if (building is FishPond pond && pond.currentOccupants.Value > 0)
                return true;

            GameLocation? indoors = building.GetIndoors();
            if (indoors is AnimalHouse animalHouse && animalHouse.animalsThatLiveHere.Count > 0)
                return true;

            if (indoors is SlimeHutch hutch && hutch.characters.Count > 0)
                return true;

            return indoors?.animals != null && indoors.animals.Length > 0;
        }

        public static bool IsCabinWithOwner(Building? building)
        {
            return building?.GetIndoors() is Cabin cabin && cabin.HasOwner;
        }

        /// <summary>v1.3.2 (M7): functional buildings (Mill, JunimoHut) currently holding player items.</summary>
        public static bool HasFunctionalBuildingInventory(Building? building)
        {
            if (building == null)
                return false;

            if (building is JunimoHut hut && CountNonNull(hut.GetOutputChest()?.Items) > 0)
                return true;

            if (building.buildingChests != null)
            {
                foreach (Chest chest in building.buildingChests)
                {
                    if (chest != null && CountNonNull(chest.Items) > 0)
                        return true;
                }
            }

            return false;
        }

        /// <summary>Never demolished by Safe Farm Copy or its rollback.</summary>
        public static bool IsProtectedBuilding(Building? building)
        {
            if (building == null)
                return true;

            // v1.3.2 (M7): always protect Stable (horse home) and any functional building holding player items.
            return IsVitalBuildingType(building.buildingType.Value) ||
                   building is Stable ||
                   string.Equals(building.buildingType.Value, "Stable", StringComparison.OrdinalIgnoreCase) ||
                   building.isCabin ||
                   IsCabinWithOwner(building) ||
                   HasLivingOccupants(building) ||
                   HasFunctionalBuildingInventory(building);
        }

        /// <summary>Machine still processing an input: it stays in place untouched (its input would be lost otherwise).</summary>
        public static bool IsInProgressMachine(StardewValley.Object? obj)
        {
            if (obj == null || obj is Chest)
                return false;

            if (obj is CrabPot)
                return true;

            // Garden pots with a growing crop or tea bush would lose the plant if removed
            if (obj is IndoorPot pot && (pot.hoeDirt.Value?.crop != null || pot.bush.Value != null))
                return true;

            StardewValley.Object? held = obj.heldObject.Value;
            if (held == null || held is Chest)
                return false;

            if (obj.IsSprinkler())
                return false;

            return !obj.readyForHarvest.Value;
        }

        /// <summary>v1.4.2: a machine that works by itself (bee house, worm bin...) and holds nothing anybody has put in it.</summary>
        public static bool WorksByItself(StardewValley.Object? obj)
        {
            if (obj == null || obj is Chest || obj is CrabPot || obj is IndoorPot || obj.lastInputItem.Value != null)
                return false;

            const MachineOutputTrigger alone = MachineOutputTrigger.MachinePutDown | MachineOutputTrigger.DayUpdate | MachineOutputTrigger.OutputCollected;
            return obj.GetMachineData()?.OutputRules?.Any(rule => rule?.Triggers?.Any(t => (t.Trigger & alone) != 0) == true) == true;
        }

        /// <summary>Chests whose contents are per-player or otherwise unsafe to evacuate are left in place.</summary>
        public static bool IsUnmovableSpecialChest(StardewValley.Object? obj)
        {
            if (obj is not Chest chest)
                return false;

            return chest.SpecialChestType == Chest.SpecialChestTypes.MiniShippingBin;
        }

        public static bool IsDebris(StardewValley.Object? obj)
        {
            return obj != null && (obj.IsBreakableStone() || obj.IsTwig() || obj.IsWeeds());
        }

        /// <summary>True if the object stores player items (chest, auto-grabber, enricher, ready product).</summary>
        public static bool HoldsPlayerItems(StardewValley.Object? obj)
        {
            if (obj == null)
                return false;

            if (obj is Chest chest)
                return chest.SpecialChestType != Chest.SpecialChestTypes.JunimoChest && CountNonNull(chest.Items) > 0;

            StardewValley.Object? held = obj.heldObject.Value;
            if (held is Chest heldChest)
                return CountNonNull(heldChest.Items) > 0;

            return held != null;
        }

        public static bool HoldsPlayerItems(Furniture? furniture)
        {
            if (furniture == null)
                return false;

            if (furniture.heldObject.Value != null)
                return true;

            if (furniture is StorageFurniture storage && CountNonNull(storage.heldItems) > 0)
                return true;

            return furniture is FishTankFurniture tank && CountNonNull(tank.heldItems) > 0;
        }

        public static int CountNonNull(IEnumerable<Item?>? items)
        {
            if (items == null)
                return 0;

            int count = 0;
            foreach (Item? item in items)
            {
                if (item != null)
                    count++;
            }

            return count;
        }

        /// <summary>Locations touched by a copy: Farm, the host FarmHouse and every Shed interior.</summary>
        public static IEnumerable<GameLocation> EnumerateCopyTargetLocations(Farm farm, bool includeFarm, bool includeHouse, bool includeSheds)
        {
            if (includeFarm)
                yield return farm;

            if (includeHouse)
            {
                FarmHouse? home = Utility.getHomeOfFarmer(Game1.player);
                if (home != null)
                    yield return home;
            }

            if (includeSheds)
            {
                foreach (Building b in farm.buildings)
                {
                    if (b != null && !b.isUnderConstruction(ignoreUpgrades: true) && FreeDecorService.IsShedBuilding(b) && b.GetIndoors() != null)
                        yield return b.GetIndoors();
                }
            }
        }

        /// <summary>
        /// v1.3.3: Loads all custom wallpaper/flooring set IDs currently registered in Data/AdditionalWallpaperFlooring.
        /// </summary>
        public static HashSet<string> LoadInstalledCustomWallpaperFloorSets()
        {
            var sets = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                List<ModWallpaperOrFlooring>? customSets = DataLoader.AdditionalWallpaperFlooring(Game1.content);
                if (customSets != null)
                {
                    foreach (ModWallpaperOrFlooring? entry in customSets)
                    {
                        if (entry != null && !string.IsNullOrWhiteSpace(entry.Id))
                            sets.Add(entry.Id);
                    }
                }
            }
            catch (Exception)
            {
                return sets;
            }

            return sets;
        }

        /// <summary>
        /// v1.3.3: True when a wallpaper or floor ID is vanilla numeric or references an installed
        /// Data/AdditionalWallpaperFlooring set, preventing [game] missing-tilesheet errors in SMAPI.
        /// </summary>
        public static bool IsWallpaperOrFloorAvailable(string? id, HashSet<string> installedCustomSets)
        {
            if (string.IsNullOrWhiteSpace(id))
                return false;

            string trimmed = id.Trim();
            if (int.TryParse(trimmed, out _))
                return true;

            int colonIdx = trimmed.LastIndexOf(':');
            if (colonIdx > 0 && colonIdx < trimmed.Length - 1)
            {
                string setId = trimmed.Substring(0, colonIdx);
                string indexPart = trimmed.Substring(colonIdx + 1);
                if (int.TryParse(indexPart, out _) && installedCustomSets.Contains(setId))
                    return true;

                int firstColon = trimmed.IndexOf(':');
                if (firstColon != colonIdx && firstColon > 0)
                {
                    string[] parts = trimmed.Split(':');
                    return parts.Length >= 2 && int.TryParse(parts[1], out _) && installedCustomSets.Contains(parts[0]);
                }

                return false;
            }

            return installedCustomSets.Contains(trimmed);
        }
    }
}

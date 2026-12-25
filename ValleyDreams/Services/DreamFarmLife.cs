using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.GameData.Characters;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using ValleyDreams.Models;

namespace ValleyDreams.Services
{
    /// <summary>
    /// v2.0.0: what makes a farm look lived in and older versions never wrote down: the boulders that are left, the bushes,
    /// tilled soil, giant crops, fish in the ponds, the spouse's patio and, above all, the animals.
    /// </summary>
    internal static class DreamFarmLife
    {
        private const int MaxAnimals = 60;
        private const int MaxPets = 8;
        private const int OpenSpotTries = 80;
        private const string PatioOverrideKey = "ValleyDreams_Patio";
        private static readonly Rectangle HorseSprite = new(0, 32, 32, 32);

        // ---------------------------------------------------------------- saving a farm

        public static void Read(Farm farm, DreamFarmSnapshot snapshot)
        {
            snapshot.GreenhouseRepaired = farm.greenhouseUnlocked.Value;

            snapshot.Clumps = new List<DreamClump>();
            foreach (ResourceClump clump in farm.resourceClumps)
            {
                if (clump == null)
                    continue;

                snapshot.Clumps.Add(new DreamClump
                {
                    TileX = (int)clump.Tile.X,
                    TileY = (int)clump.Tile.Y,
                    Width = clump.width.Value,
                    Height = clump.height.Value,
                    Sprite = clump.parentSheetIndex.Value,
                    Texture = string.IsNullOrWhiteSpace(clump.textureName.Value) ? null : clump.textureName.Value,
                    GiantCropId = (clump as GiantCrop)?.Id
                });
            }

            snapshot.Bushes = new List<int[]>();
            foreach (LargeTerrainFeature feature in farm.largeTerrainFeatures)
            {
                if (feature is Bush bush)
                    snapshot.Bushes.Add(DescribeBush(bush));
            }

            var soil = new List<int[]>();
            foreach (KeyValuePair<Vector2, TerrainFeature> pair in farm.terrainFeatures.Pairs)
            {
                if (pair.Value is Bush teaBush)
                    snapshot.Bushes.Add(DescribeBush(teaBush));
                else if (pair.Value is HoeDirt { crop: null } dirt)
                    soil.Add(new[] { (int)pair.Key.X, (int)pair.Key.Y, dirt.state.Value == HoeDirt.watered ? 1 : 0 });
            }

            snapshot.TilledSoil = soil.Count > 0 ? soil : null;
            ReadAnimals(farm, snapshot);
            ReadPets(farm, snapshot);
        }

        /// <summary>What a building shows on the outside besides its walls and its paint.</summary>
        public static void Describe(Building building, DreamBuilding target)
        {
            if (building.animalDoorOpen.Value)
                target.AnimalDoorOpen = true;

            if (building is FishPond pond)
            {
                target.PondNetting = pond.nettingStyle.Value;
                if (!string.IsNullOrWhiteSpace(pond.fishType.Value) && pond.FishCount > 0)
                {
                    target.PondFishId = pond.fishType.Value;
                    target.PondFishCount = pond.FishCount;
                }
            }
            else if (building is Stable stable && building.buildingType.Value == "Stable" && stable.getStableHorse() != null)
            {
                target.HasHorse = true;
            }
        }

        private static int[] DescribeBush(Bush bush)
        {
            return new[]
            {
                (int)bush.Tile.X,
                (int)bush.Tile.Y,
                bush.size.Value,
                bush.tileSheetOffset.Value,
                bush.flipped.Value ? 1 : 0,
                bush.size.Value == Bush.greenTeaBush ? Math.Max(0, bush.getAge()) : 0
            };
        }

        private static void ReadAnimals(Farm farm, DreamFarmSnapshot snapshot)
        {
            var all = new List<DreamAnimal>();
            foreach (FarmAnimal animal in farm.animals.Values)
                AddAnimal(all, animal, animal.TilePoint);

            foreach (Building building in farm.buildings)
            {
                if (building?.GetIndoors() is not AnimalHouse house)
                    continue;

                var door = new Point(
                    building.tileX.Value + Math.Max(0, building.animalDoor.X),
                    building.tileY.Value + building.tilesHigh.Value);
                foreach (FarmAnimal animal in house.animals.Values)
                    AddAnimal(all, animal, door);
            }

            if (all.Count == 0)
                return;

            if (all.Count <= MaxAnimals)
            {
                snapshot.Animals = all;
                return;
            }

            // A big ranch lends one out of every few, so that all its barns are represented
            snapshot.Animals = new List<DreamAnimal>(MaxAnimals);
            for (int i = 0; i < MaxAnimals; i++)
                snapshot.Animals.Add(all[i * all.Count / MaxAnimals]);
        }

        private static void AddAnimal(List<DreamAnimal> target, FarmAnimal? animal, Point tile)
        {
            if (animal == null || string.IsNullOrWhiteSpace(animal.type.Value))
                return;

            target.Add(new DreamAnimal
            {
                Type = animal.type.Value,
                Name = (animal.Name ?? string.Empty).Trim(),
                SkinId = string.IsNullOrWhiteSpace(animal.skinID.Value) ? null : animal.skinID.Value,
                IsBaby = animal.isBaby(),
                TileX = tile.X,
                TileY = tile.Y
            });
        }

        private static void ReadPets(Farm farm, DreamFarmSnapshot snapshot)
        {
            var pets = new List<DreamPet>();
            Point porch = farm.GetMainFarmHouseEntry();
            Utility.ForEachLocation(location =>
            {
                foreach (NPC npc in location.characters)
                {
                    if (npc is not Pet pet || pets.Count >= MaxPets)
                        continue;

                    Point tile = location is Farm
                        ? pet.TilePoint
                        : pet.GetPetBowl()?.GetPetSpot() ?? new Point(porch.X - 2, porch.Y + 1);
                    pets.Add(new DreamPet
                    {
                        PetType = pet.petType.Value ?? string.Empty,
                        Breed = pet.whichBreed.Value ?? "0",
                        Name = (pet.Name ?? string.Empty).Trim(),
                        HatId = pet.hat.Value?.QualifiedItemId,
                        TileX = tile.X,
                        TileY = tile.Y
                    });
                }

                return true;
            });

            snapshot.Pets = pets.Count > 0 ? pets : null;
        }

        // ---------------------------------------------------------------- building the visit

        /// <summary>A building as its owner sees it, which the game works out from rooms that a visit doesn't have.</summary>
        public static Building CreateBuilding(DreamBuilding source, Vector2 tile, DreamFarmSnapshot snapshot)
        {
            if (source.BuildingType == "Greenhouse" && snapshot.GreenhouseRepaired == false)
                return new RuinedGreenhouse(tile);

            int upgrade = ResolveHouseUpgrade(source, snapshot, out bool isCabin);
            if (upgrade > 0)
                return new UpgradedHouse(source.BuildingType, tile, upgrade, isCabin);

            return Building.CreateInstanceFromId(source.BuildingType, tile) ?? new Building(source.BuildingType, tile);
        }

        public static void Dress(Building building, DreamBuilding source)
        {
            if (source.AnimalDoorOpen == true)
            {
                building.animalDoorOpen.Value = true;
                building.animalDoorOpenAmount.Value = 1f;
            }

            if (building is not FishPond pond)
                return;

            if (source.PondNetting is int netting)
                pond.nettingStyle.Value = Math.Clamp(netting, 0, FishPond.NUMBER_OF_NETTING_STYLE_TYPES - 1);

            if (!string.IsNullOrWhiteSpace(source.PondFishId) && ItemRegistry.Exists("(O)" + source.PondFishId))
            {
                pond.fishType.Value = source.PondFishId;
                pond.maxOccupants.Value = FishPond.MAXIMUM_OCCUPANCY;
                pond.currentOccupants.Value = Math.Clamp(source.PondFishCount ?? 1, 1, FishPond.MAXIMUM_OCCUPANCY);
            }
        }

        private static int ResolveHouseUpgrade(DreamBuilding building, DreamFarmSnapshot snapshot, out bool isCabin)
        {
            isCabin = false;
            if (string.Equals(building.BuildingType, "Farmhouse", StringComparison.OrdinalIgnoreCase))
                return snapshot.HouseInterior?.UpgradeLevel ?? 0;

            if (snapshot.ShedInteriors == null || !building.BuildingType.Contains("Cabin", StringComparison.OrdinalIgnoreCase))
                return 0;

            foreach (DreamInteriorSnapshot room in snapshot.ShedInteriors)
            {
                if (room.SourceBuildingTileX == building.TileX && room.SourceBuildingTileY == building.TileY)
                {
                    isCabin = true;
                    return room.UpgradeLevel;
                }
            }

            return 0;
        }

        /// <summary>
        /// Takes away what the empty map brings along. The boulders and stumps of the map stayed: they were drawn on top of
        /// the crops and paths of a farm whose owner had cleared them long ago.
        /// </summary>
        public static void ClearMapNature(GameLocation location, DreamFarmSnapshot snapshot)
        {
            location.resourceClumps.Clear();
            if (snapshot.Bushes != null)
                location.largeTerrainFeatures.Clear();
        }

        /// <summary>Lays the spouse's corner behind the house. It changes the map, so it comes before the seasonal tiles.</summary>
        public static void LayPatio(GameLocation location, DreamFarmSnapshot snapshot, IMonitor monitor)
        {
            string? spouse = snapshot.HouseInterior?.SpouseName;
            if (string.IsNullOrWhiteSpace(spouse) ||
                !NPC.TryGetData(spouse, out CharacterData? data) ||
                data?.SpousePatio is not { } patio)
            {
                return;
            }

            try
            {
                if (!location.TryGetMapPropertyAs("SpouseAreaLocation", out Point corner, required: false))
                    corner = new Point(69, 6);

                Rectangle source = patio.MapSourceRect;
                int width = Math.Min(source.Width, 4);
                int height = Math.Min(source.Height, 4);
                if (width <= 0 || height <= 0 ||
                    !location.isTileOnMap(corner) ||
                    !location.isTileOnMap(new Point(corner.X + width - 1, corner.Y + height - 1)))
                {
                    return;
                }

                location.ApplyMapOverride(
                    patio.MapAsset ?? "spousePatios",
                    PatioOverrideKey,
                    new Rectangle(source.X, source.Y, width, height),
                    new Rectangle(corner.X, corner.Y, width, height));
            }
            catch (Exception ex)
            {
                monitor.Log($"[ValleyDreams] The patio of '{spouse}' could not be laid: {ex.Message}", LogLevel.Trace);
            }
        }

        /// <summary>Boulders, giant crops, bushes and bare soil. After the season is set, which would shuffle the bushes.</summary>
        public static void AddLand(GameLocation location, DreamFarmSnapshot snapshot, Action onSkipped)
        {
            if (snapshot.TilledSoil != null)
            {
                foreach (int[] s in snapshot.TilledSoil)
                {
                    if (s == null || s.Length < 3)
                        continue;

                    var tile = new Vector2(s[0], s[1]);
                    if (location.isTileOnMap(tile) && !location.terrainFeatures.ContainsKey(tile))
                        location.terrainFeatures[tile] = new HoeDirt(s[2] != 0 ? HoeDirt.watered : HoeDirt.dry, location);
                }
            }

            if (snapshot.Clumps != null)
            {
                foreach (DreamClump clump in snapshot.Clumps)
                {
                    try
                    {
                        AddClump(location, clump);
                    }
                    catch (Exception)
                    {
                        onSkipped();
                    }
                }
            }

            if (snapshot.Bushes == null)
            {
                KeepBushesOffTheFarm(location, snapshot);
                return;
            }

            foreach (int[] b in snapshot.Bushes)
            {
                if (b == null || b.Length < 6)
                    continue;

                try
                {
                    AddBush(location, b);
                }
                catch (Exception)
                {
                    onSkipped();
                }
            }
        }

        private static void AddClump(GameLocation location, DreamClump clump)
        {
            var tile = new Vector2(clump.TileX, clump.TileY);
            if (!location.isTileOnMap(tile))
                return;

            if (!string.IsNullOrWhiteSpace(clump.GiantCropId))
            {
                if (DataLoader.GiantCrops(Game1.content).ContainsKey(clump.GiantCropId))
                    location.resourceClumps.Add(new GiantCrop(clump.GiantCropId, tile));
                return;
            }

            string? texture = string.IsNullOrWhiteSpace(clump.Texture) ? null : clump.Texture;
            if (texture != null && !Game1.content.DoesAssetExist<Texture2D>(texture))
                return;

            location.resourceClumps.Add(new ResourceClump(
                Math.Max(0, clump.Sprite),
                Math.Clamp(clump.Width, 1, 6),
                Math.Clamp(clump.Height, 1, 6),
                tile,
                textureName: texture));
        }

        private static void AddBush(GameLocation location, int[] b)
        {
            var tile = new Vector2(b[0], b[1]);
            int size = b[2];
            if (!location.isTileOnMap(tile) || size < Bush.smallBush || size > Bush.walnutBush)
                return;

            bool isTea = size == Bush.greenTeaBush;
            var bush = new Bush(tile, size, location, isTea ? (int)Game1.stats.DaysPlayed - Math.Max(0, b[5]) : -1)
            {
                Location = location
            };
            bush.tileSheetOffset.Value = Math.Clamp(b[3], 0, 1);
            bush.flipped.Value = b[4] != 0;
            bush.setUpSourceRect();

            if (isTea)
                location.terrainFeatures[tile] = bush;
            else
                location.largeTerrainFeatures.Add(bush);
        }

        /// <summary>Older farms didn't write their bushes down: the map's own stay, except where the owner put something.</summary>
        private static void KeepBushesOffTheFarm(GameLocation location, DreamFarmSnapshot snapshot)
        {
            var reshaped = new HashSet<Point>();
            if (snapshot.TerrainPatches != null)
            {
                foreach (int[]? patch in snapshot.TerrainPatches)
                {
                    if (patch is { Length: > 1 })
                        reshaped.Add(new Point(patch[0], patch[1]));
                }
            }

            for (int i = location.largeTerrainFeatures.Count - 1; i >= 0; i--)
            {
                if (IsTaken(location, location.largeTerrainFeatures[i], reshaped))
                    location.largeTerrainFeatures.RemoveAt(i);
            }
        }

        private static bool IsTaken(GameLocation location, LargeTerrainFeature feature, HashSet<Point> reshaped)
        {
            Rectangle box = feature.getBoundingBox();
            for (int x = box.Left / Game1.tileSize; x <= (box.Right - 1) / Game1.tileSize; x++)
            {
                for (int y = box.Top / Game1.tileSize; y <= (box.Bottom - 1) / Game1.tileSize; y++)
                {
                    var tile = new Vector2(x, y);
                    if (reshaped.Contains(new Point(x, y)) ||
                        location.objects.ContainsKey(tile) ||
                        location.terrainFeatures.ContainsKey(tile) ||
                        location.getBuildingAt(tile) != null)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Lets the animals out: near where they were, never inside a wall or a fence they weren't in.</summary>
        public static void AddCreatures(GameLocation location, DreamFarmSnapshot snapshot, Action onSkipped)
        {
            var random = new Random(snapshot.DreamCode?.Length > 0 ? StableHash(snapshot.DreamCode) : 7);
            if (snapshot.Animals != null)
            {
                // Ids the game never gives out, so that no farm animal of the visitor can be mistaken for one of these
                long id = -760_000_000L;
                foreach (DreamAnimal source in snapshot.Animals)
                {
                    try
                    {
                        AddAnimal(location, source, --id, random);
                    }
                    catch (Exception)
                    {
                        onSkipped();
                    }
                }
            }

            if (snapshot.Pets != null)
            {
                foreach (DreamPet source in snapshot.Pets)
                {
                    try
                    {
                        AddPet(location, source, random);
                    }
                    catch (Exception)
                    {
                        onSkipped();
                    }
                }
            }
        }

        private static void AddAnimal(GameLocation location, DreamAnimal source, long id, Random random)
        {
            if (string.IsNullOrWhiteSpace(source.Type) || !Game1.farmAnimalData.ContainsKey(source.Type))
                return;

            var animal = new FarmAnimal(source.Type, id, 0L)
            {
                Name = source.Name ?? string.Empty,
                currentLocation = location
            };
            animal.skinID.Value = source.SkinId;
            if (source.IsBaby)
                animal.age.Value = 0;
            else
                animal.growFully();

            // Nothing to collect from a dream: no milk, no wool, no truffles
            animal.currentProduce.Value = null;
            animal.ReloadTextureIfNeeded(forceReload: true);

            if (TryFindSpot(location, animal, new Point(source.TileX, source.TileY), random))
            {
                animal.faceDirection(random.Next(4));
                location.animals[id] = animal;
            }
        }

        private static void AddPet(GameLocation location, DreamPet source, Random random)
        {
            if (!Pet.TryGetData(source.PetType, out _))
                return;

            var pet = new Pet(source.TileX, source.TileY, source.Breed ?? "0", source.PetType)
            {
                currentLocation = location
            };
            pet.Name = source.Name ?? string.Empty;
            pet.displayName = pet.Name;
            pet.homeLocationName.Value = location.Name;
            if (!string.IsNullOrWhiteSpace(source.HatId) && ItemRegistry.Create(source.HatId, allowNull: true) is Hat hat)
                pet.hat.Value = hat;

            if (TryFindSpot(location, pet, new Point(source.TileX, source.TileY), random))
                location.characters.Add(pet);
        }

        private static bool TryFindSpot(GameLocation location, Character character, Point origin, Random random)
        {
            for (int i = 0; i < OpenSpotTries; i++)
            {
                int reach = i / 8;
                var tile = new Vector2(
                    origin.X + random.Next(-reach, reach + 1),
                    origin.Y + random.Next(-reach / 2, reach + 1));
                if (!location.isTileOnMap(tile) || location.terrainFeatures.TryGetValue(tile, out TerrainFeature? soil) && soil is HoeDirt)
                    continue;

                character.Position = tile * Game1.tileSize;
                Rectangle box = character.GetBoundingBox();
                if (!location.isCollidingPosition(box, Game1.viewport, isFarmer: false, 0, glider: false, character, pathfinding: false) &&
                    !IsAnyoneThere(location, box))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsAnyoneThere(GameLocation location, Rectangle box)
        {
            foreach (FarmAnimal other in location.animals.Values)
            {
                if (other.GetBoundingBox().Intersects(box))
                    return true;
            }

            foreach (NPC other in location.characters)
            {
                if (other.GetBoundingBox().Intersects(box))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// The horses look out of their stables. Only their picture: a real horse left behind on a dream map would have to be
        /// taken back to the visitor's own farm. The game forgets such pictures on every change of map, hence each time.
        /// </summary>
        public static void AddHorses(GameLocation location, DreamFarmSnapshot snapshot)
        {
            if (snapshot.Buildings == null)
                return;

            foreach (DreamBuilding building in snapshot.Buildings)
            {
                if (building.HasHorse != true)
                    continue;

                var feet = new Vector2((building.TileX + 1) * Game1.tileSize, (building.TileY + 1) * Game1.tileSize);
                location.temporarySprites.Add(new TemporaryAnimatedSprite(
                    "Animals\\horse",
                    HorseSprite,
                    999999f,
                    1,
                    999999,
                    feet + new Vector2(-32f, -72f),
                    flicker: false,
                    flipped: false,
                    (feet.Y + 48f) / 10000f,
                    0f,
                    Color.White,
                    4f,
                    0f,
                    0f,
                    0f));
            }
        }

        private static int StableHash(string text)
        {
            int hash = 17;
            foreach (char c in text)
                hash = unchecked(hash * 31 + c);
            return hash;
        }

        /// <summary>A house shows its floors outside, which the game counts by looking at the rooms: here they're told.</summary>
        private sealed class UpgradedHouse : Building
        {
            private readonly int _upgrade;
            private readonly bool _isCabin;

            public UpgradedHouse(string type, Vector2 tile, int upgrade, bool isCabin)
                : base(type, tile)
            {
                _upgrade = Math.Clamp(upgrade, 0, 2);
                _isCabin = isCabin;
            }

            public override Rectangle getSourceRect()
            {
                Rectangle source = base.getSourceRect();
                if (_isCabin)
                    source.X += source.Width * _upgrade;
                else
                    source.Y += source.Height * _upgrade;
                return source;
            }
        }

        /// <summary>The greenhouse nobody has repaired yet. The game only draws the ruin on the player's own farm.</summary>
        private sealed class RuinedGreenhouse : GreenhouseBuilding
        {
            public RuinedGreenhouse(Vector2 tile)
                : base(tile)
            {
            }

            public override Rectangle getSourceRect()
            {
                Rectangle source = base.getSourceRect();
                source.Y -= source.Height;
                return source;
            }
        }
    }
}

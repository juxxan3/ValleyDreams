using System;
using System.Collections.Generic;
using StardewValley;
using StardewValley.GameData.Objects;
using StardewValley.ItemTypeDefinitions;

namespace ValleyDreams.Services
{
    public enum FreeDecorCategory
    {
        Books,
        Food,
        Nature,
        Gems,
        Home,
        All
    }

    public sealed class FreeDecorCatalogItem
    {
        public string QualifiedItemId { get; init; } = string.Empty;

        public string DisplayName { get; init; } = string.Empty;

        public string InternalName { get; init; } = string.Empty;

        public FreeDecorCategory PrimaryCategory { get; init; } = FreeDecorCategory.All;
    }

    public sealed class FreeDecorCatalog
    {
        private static readonly HashSet<string> CuratedBookIds = new(StringComparer.OrdinalIgnoreCase)
        {
            "96", "97", "98", "99", "102", "444", "814", "105", "114",
            "Book_Trash", "Book_Crabbing", "Book_Bombs", "Book_Roe", "Book_WildSeeds",
            "Book_Woodcutting", "Book_Defense", "Book_Friendship", "Book_Void",
            "Book_Speed", "Book_Speed2", "Book_Marlon", "Book_PriceCatalogue",
            "Book_QueenOfSauce", "Book_Diamonds", "Book_Mystery", "Book_AnimalCatalogue",
            "Book_Artifact", "Book_Horse", "Book_Grass", "PurpleBook",
            "SkillBook_0", "SkillBook_1", "SkillBook_2", "SkillBook_3", "SkillBook_4"
        };

        private static readonly HashSet<string> CuratedFoodIds = new(StringComparer.OrdinalIgnoreCase)
        {
            "395", "253", "614", "815", "903", "348", "350", "459", "340", "344",
            "216", "220", "221", "223", "234", "608", "731", "195", "211", "233", "243"
        };

        private static readonly HashSet<string> CuratedNatureIds = new(StringComparer.OrdinalIgnoreCase)
        {
            "591", "597", "595", "421", "18", "402", "418", "376", "593",
            "257", "281", "404", "420", "422", "372", "392", "393", "394", "397", "Moss"
        };

        private static readonly HashSet<string> CuratedGemIds = new(StringComparer.OrdinalIgnoreCase)
        {
            "60", "62", "64", "66", "68", "70", "72", "74", "80", "82", "84", "86",
            "538", "539", "540", "541", "542", "543", "544", "545", "546", "547"
        };

        private static readonly HashSet<string> CuratedHomeIds = new(StringComparer.OrdinalIgnoreCase)
        {
            "93", "104", "106", "126", "127", "166", "341", "373", "428", "440",
            "458", "460", "797", "872", "896", "909", "910", "SeaJelly", "RiverJelly", "CaveJelly"
        };

        private static readonly HashSet<string> ExcludedInternalNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Stone", "Weeds", "Twig", "SupplyCrate", "Error Item", "Lumber", "Secret Note", "Journal Scrap"
        };

        private readonly Dictionary<FreeDecorCategory, List<FreeDecorCatalogItem>> _byCategory = new();
        private bool _built;

        public IReadOnlyList<FreeDecorCatalogItem> GetItems(FreeDecorCategory category)
        {
            EnsureBuilt();
            return _byCategory.TryGetValue(category, out List<FreeDecorCatalogItem>? list)
                ? list
                : Array.Empty<FreeDecorCatalogItem>();
        }

        public void Invalidate()
        {
            _built = false;
            _byCategory.Clear();
        }

        private void EnsureBuilt()
        {
            if (_built || Game1.objectData == null)
                return;

            foreach (FreeDecorCategory cat in Enum.GetValues<FreeDecorCategory>())
                _byCategory[cat] = new List<FreeDecorCatalogItem>();

            foreach (KeyValuePair<string, ObjectData> pair in Game1.objectData)
            {
                string rawId = pair.Key;
                ObjectData? objData = pair.Value;
                if (string.IsNullOrWhiteSpace(rawId) || objData == null)
                    continue;

                if (ExcludedInternalNames.Contains(objData.Name ?? string.Empty))
                    continue;

                string qualifiedId = ItemRegistry.QualifyItemId(rawId);
                if (string.IsNullOrWhiteSpace(qualifiedId) || !qualifiedId.StartsWith("(O)", StringComparison.Ordinal))
                    continue;

                ParsedItemData parsed = ItemRegistry.GetDataOrErrorItem(qualifiedId);
                if (parsed == null || parsed.IsErrorItem)
                    continue;

                try
                {
                    if (parsed.GetTexture() == null)
                        continue;
                }
                catch
                {
                    continue;
                }

                string displayName = string.IsNullOrWhiteSpace(parsed.DisplayName) ? rawId : parsed.DisplayName.Trim();
                if (displayName.Contains("Error", StringComparison.OrdinalIgnoreCase))
                    continue;

                FreeDecorCategory cat = Classify(rawId, objData, parsed);
                var entry = new FreeDecorCatalogItem
                {
                    QualifiedItemId = qualifiedId,
                    DisplayName = displayName,
                    InternalName = parsed.InternalName ?? objData.Name ?? rawId,
                    PrimaryCategory = cat
                };

                _byCategory[FreeDecorCategory.All].Add(entry);
                if (cat != FreeDecorCategory.All)
                    _byCategory[cat].Add(entry);
            }

            foreach (List<FreeDecorCatalogItem> list in _byCategory.Values)
            {
                list.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
            }

            _built = true;
        }

        private static FreeDecorCategory Classify(string rawId, ObjectData data, ParsedItemData parsed)
        {
            string internalLower = (data.Name ?? string.Empty).ToLowerInvariant();
            string idLower = rawId.ToLowerInvariant();

            if (CuratedBookIds.Contains(rawId) ||
                idLower.Contains("book") ||
                internalLower.Contains("book") ||
                internalLower.Contains("scroll") ||
                internalLower.Contains("feather") ||
                internalLower.Contains("glasses") ||
                internalLower.Contains("catalogue") ||
                internalLower.Contains("journal"))
            {
                return FreeDecorCategory.Books;
            }

            if (CuratedFoodIds.Contains(rawId) ||
                parsed.Category == StardewValley.Object.CookingCategory ||
                parsed.Category == StardewValley.Object.artisanGoodsCategory ||
                parsed.Category == StardewValley.Object.FruitsCategory)
            {
                return FreeDecorCategory.Food;
            }

            if (CuratedNatureIds.Contains(rawId) ||
                parsed.Category == StardewValley.Object.flowersCategory ||
                parsed.Category == StardewValley.Object.GreensCategory ||
                parsed.Category == StardewValley.Object.SeedsCategory)
            {
                return FreeDecorCategory.Nature;
            }

            if (CuratedGemIds.Contains(rawId) ||
                parsed.Category == StardewValley.Object.GemCategory ||
                parsed.Category == StardewValley.Object.mineralsCategory ||
                string.Equals(parsed.ObjectType, "Arch", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(parsed.ObjectType, "Minerals", StringComparison.OrdinalIgnoreCase))
            {
                return FreeDecorCategory.Gems;
            }

            if (CuratedHomeIds.Contains(rawId) ||
                parsed.Category == StardewValley.Object.CraftingCategory ||
                string.Equals(parsed.ObjectType, "Crafting", StringComparison.OrdinalIgnoreCase) ||
                internalLower.Contains("tea") ||
                internalLower.Contains("doll") ||
                internalLower.Contains("torch") ||
                internalLower.Contains("candle") ||
                internalLower.Contains("trophy") ||
                internalLower.Contains("pearl") ||
                internalLower.Contains("vase"))
            {
                return FreeDecorCategory.Home;
            }

            return FreeDecorCategory.All;
        }
    }
}

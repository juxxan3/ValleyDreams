using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Objects;
using ValleyDreams.Models;

namespace ValleyDreams.Services
{
    /// <summary>
    /// v1.4.2: things standing on a farm are more than items. The game builds a fence, a sign, a chest or a garden pot as its
    /// own kind of object when the player puts it down; asked for by id, it only hands over the item to carry around. Built
    /// that way a visited farm showed its fences as loose icons, its signs blank and its garden pots empty.
    /// </summary>
    internal static class PlacedObjects
    {
        private const string GateId = "325";
        private const string CookoutKitId = "(BC)278";

        private static readonly HashSet<string> ChestIds = new(StringComparer.OrdinalIgnoreCase)
        {
            "(BC)130", "(BC)232", "(BC)BigChest", "(BC)BigStoneChest", "(BC)248", "(BC)256"
        };

        /// <summary>Builds an object as if the player had just put it down on that tile, without sounds or side effects.</summary>
        public static StardewValley.Object? Create(string qualifiedItemId, Vector2 tile)
        {
            StardewValley.Object? item = ItemRegistry.Create<StardewValley.Object>(qualifiedItemId, allowNull: true);
            if (item == null)
                return null;

            if (item.IsFenceItem())
                return new Fence(tile, item.ItemId, item.ItemId == GateId);
            if (item.HasContextTag("sign_item"))
                return new Sign(tile, item.ItemId);
            if (item.bigCraftable.Value && item.HasContextTag("torch_item"))
                return new Torch(item.ItemId, bigCraftable: true);
            if (ChestIds.Contains(item.QualifiedItemId))
                return new Chest(playerChest: true, tile, item.ItemId);

            switch (item.QualifiedItemId)
            {
                case "(BC)62":
                    return new IndoorPot(tile);

                case "(BC)216":
                    var miniFridge = new Chest(item.ItemId, tile, 217, 2);
                    miniFridge.fridge.Value = true;
                    return miniFridge;

                case "(BC)275":
                    var hopper = new Chest(playerChest: true, tile, item.ItemId);
                    hopper.lidFrameCount.Value = 2;
                    return hopper;

                case "(O)710":
                    return new CrabPot();

                default:
                    return item;
            }
        }

        /// <summary>Hangs an item on a sign. The game draws nothing on it until it is told what sort of item that is.</summary>
        public static void ShowOnSign(Sign sign, Item? item)
        {
            if (item == null)
                return;

            sign.displayItem.Value = item;
            sign.displayType.Value = item switch
            {
                Hat => 2,
                Ring => 4,
                Furniture => 5,
                StardewValley.Object { bigCraftable.Value: true } => 3,
                _ => 1
            };
        }

        /// <summary>Whether it is a brazier or campfire the player can light and put out.</summary>
        public static bool IsBrazier(StardewValley.Object obj)
        {
            return obj is Torch && obj.bigCraftable.Value && obj.QualifiedItemId != CookoutKitId;
        }

        /// <summary>Lights or puts out a brazier that is already standing.</summary>
        public static void SetLit(StardewValley.Object obj, bool lit)
        {
            if (IsBrazier(obj) && obj.IsOn != lit)
                obj.checkForAction(null); // the game's own switch; it makes no sound when nobody uses it
        }

        /// <summary>What a mannequin wears, in the short form snapshots use; null when it wears nothing.</summary>
        public static List<string>? DescribeOutfit(Mannequin mannequin)
        {
            var outfit = new List<string>();
            if (mannequin.hat.Value != null)
                outfit.Add(mannequin.hat.Value.QualifiedItemId);
            if (mannequin.shirt.Value != null)
                outfit.Add(DescribeClothing(mannequin.shirt.Value));
            if (mannequin.pants.Value != null)
                outfit.Add(DescribeClothing(mannequin.pants.Value));
            if (mannequin.boots.Value != null)
                outfit.Add(mannequin.boots.Value.QualifiedItemId);
            return outfit.Count > 0 ? outfit : null;
        }

        private static string DescribeClothing(Clothing piece)
        {
            return piece.dyeable.Value
                ? $"{piece.QualifiedItemId}|{DreamHostAppearance.ColorToHex(piece.clothesColor.Value)}"
                : piece.QualifiedItemId;
        }

        /// <summary>Dresses a mannequin of a visited farm. Only for show: copying a farm never hands out clothes.</summary>
        public static void Dress(Mannequin mannequin, IEnumerable<string>? outfit)
        {
            if (outfit == null)
                return;

            foreach (string piece in outfit)
            {
                string[] parts = (piece ?? string.Empty).Split('|');
                if (parts[0].Length == 0 || !ItemRegistry.Exists(parts[0]))
                    continue;

                switch (ItemRegistry.Create(parts[0], allowNull: true))
                {
                    case Hat hat:
                        mannequin.hat.Value = hat;
                        break;
                    case Boots boots:
                        mannequin.boots.Value = boots;
                        break;
                    case Clothing clothing:
                        if (parts.Length > 1)
                            clothing.clothesColor.Value = DreamHostAppearance.ParseHexColor(parts[1], clothing.clothesColor.Value);
                        if (clothing.clothesType.Value == Clothing.ClothesType.PANTS)
                            mannequin.pants.Value = clothing;
                        else
                            mannequin.shirt.Value = clothing;
                        break;
                }
            }
        }
    }
}

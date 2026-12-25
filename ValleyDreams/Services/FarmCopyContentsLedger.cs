using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Objects;
using ValleyDreams.Models;

namespace ValleyDreams.Services
{
    /// <summary>
    /// v1.4.2: remembers what every chest, machine, table, dresser, fish tank and mannequin held before a copy emptied it,
    /// and puts it back when the copy is undone. The items always travel through the Moving Chests: this only moves what
    /// is still waiting there, so nothing is ever created, lost or duplicated, whatever the player did in between.
    /// It also remembers what the backup does not carry: the text of a sign and what other mods had noted on each of them.
    /// </summary>
    internal static class FarmCopyContentsLedger
    {
        public const string KindFurniture = "Furniture";

        private const string SlotItems = "items";
        private const string SlotHeld = "held";
        private const string SlotAttachment = "attachment";
        private const string SlotHat = "hat";
        private const string SlotShirt = "shirt";
        private const string SlotPants = "pants";
        private const string SlotBoots = "boots";

        // ==================================================================
        // Before the copy: take note
        // ==================================================================

        /// <summary>What a container holds and how it is set right now, or null when there is nothing worth remembering.</summary>
        public static ContainerContentsRecord? Describe(string locKey, string kind, int x, int y, StardewValley.Object container)
        {
            var stored = new List<StoredItemRecord>();
            void Note(string slot, Item? item)
            {
                if (item != null)
                    stored.Add(new StoredItemRecord { Slot = slot, Key = KeyOf(item), Stack = Math.Max(1, item.Stack) });
            }

            switch (container)
            {
                case Chest chest:
                    if (chest.SpecialChestType != Chest.SpecialChestTypes.JunimoChest)
                    {
                        foreach (Item? item in chest.Items)
                            Note(SlotItems, item);
                    }
                    break;

                case Mannequin mannequin:
                    Note(SlotHat, mannequin.hat.Value);
                    Note(SlotShirt, mannequin.shirt.Value);
                    Note(SlotPants, mannequin.pants.Value);
                    Note(SlotBoots, mannequin.boots.Value);
                    break;

                default:
                    if (container is StorageFurniture storage) // dressers and fish tanks
                    {
                        foreach (Item? item in storage.heldItems)
                            Note(SlotItems, item);
                    }

                    StardewValley.Object? held = container.heldObject.Value;
                    if (held is Chest inner) // auto-grabber
                    {
                        foreach (Item? item in inner.Items)
                            Note(SlotItems, item);
                    }
                    else if (held != null) // finished product, sprinkler attachment or something on a table
                    {
                        Note(SlotHeld, held);
                        if (held.heldObject.Value is Chest pouch)
                        {
                            foreach (Item? item in pouch.Items)
                                Note(SlotAttachment, item);
                        }
                    }
                    break;
            }

            var record = new ContainerContentsRecord
            {
                LocationKey = locKey,
                Kind = kind,
                TileX = x,
                TileY = y,
                QualifiedItemId = container.QualifiedItemId,
                Ready = container.readyForHarvest.Value,
                LastInputItemId = container.lastInputItem.Value?.QualifiedItemId,
                LastOutputRuleId = container.lastOutputRuleId.Value,
                Text = container.IsTextSign() && !string.IsNullOrEmpty(container.signText.Value) ? container.signText.Value : null,
                ModData = container.modData.Length > 0 ? container.modData.Pairs.ToDictionary(p => p.Key, p => p.Value) : null,
                Items = stored
            };

            bool worthIt = stored.Count > 0 || record.Text != null || record.ModData != null;
            return worthIt ? record : null;
        }

        // ==================================================================
        // Undo: put it back
        // ==================================================================

        /// <summary>
        /// Refills and sets as they were the containers that stand again. Whatever has no place to return to stays in its chest.
        /// </summary>
        /// <param name="records">What each container held before the copy.</param>
        /// <param name="locate">The location behind a location key, or null when it no longer exists.</param>
        /// <param name="isFresh">Whether the undo has just re-created that container.</param>
        /// <param name="stock">The items that may be put back.</param>
        /// <param name="monitor">Where to log a container that could not be refilled.</param>
        /// <param name="intoFurniture">How many of the stacks went to tables, dressers and fish tanks.</param>
        /// <returns>The number of stacks put back.</returns>
        public static int PutBack(
            IEnumerable<ContainerContentsRecord> records,
            Func<string, GameLocation?> locate,
            Func<ContainerContentsRecord, bool> isFresh,
            ItemStock stock,
            IMonitor monitor,
            out int intoFurniture)
        {
            int moved = 0;
            intoFurniture = 0;
            foreach (ContainerContentsRecord record in records)
            {
                try
                {
                    StardewValley.Object? container = Find(locate(record.LocationKey), record);
                    if (container == null)
                        continue;

                    bool fresh = isFresh(record);
                    if (fresh)
                        SetAsItWas(container, record);

                    int here = Refill(container, record, fresh, stock);
                    moved += here;
                    if (container is Furniture)
                        intoFurniture += here;
                }
                catch (Exception ex)
                {
                    monitor.Log($"[ValleyDreams] '{record.QualifiedItemId}' at {record.LocationKey} ({record.TileX},{record.TileY}) was not refilled, its items stay in the Moving Chests: {ex.Message}", LogLevel.Warn);
                }
            }

            return moved;
        }

        private static StardewValley.Object? Find(GameLocation? loc, ContainerContentsRecord record)
        {
            if (loc == null)
                return null;

            if (string.Equals(record.Kind, KindFurniture, StringComparison.OrdinalIgnoreCase))
            {
                foreach (Furniture furn in loc.furniture)
                {
                    if (furn != null && (int)furn.TileLocation.X == record.TileX && (int)furn.TileLocation.Y == record.TileY && SameId(furn, record))
                        return furn;
                }

                return null;
            }

            return loc.objects.TryGetValue(new Vector2(record.TileX, record.TileY), out StardewValley.Object? obj) && obj != null && SameId(obj, record)
                ? obj
                : null;
        }

        private static bool SameId(Item item, ContainerContentsRecord record)
        {
            return string.Equals(item.QualifiedItemId, record.QualifiedItemId, StringComparison.OrdinalIgnoreCase);
        }

        private static void SetAsItWas(StardewValley.Object container, ContainerContentsRecord record)
        {
            if (record.ModData != null)
            {
                foreach (KeyValuePair<string, string> pair in record.ModData)
                    container.modData[pair.Key] = pair.Value;
            }

            if (record.Text != null && container.IsTextSign())
            {
                container.signText.Value = record.Text;
                container.showNextIndex.Value = false; // the board with something written on it
            }
        }

        private static int Refill(StardewValley.Object container, ContainerContentsRecord record, bool fresh, ItemStock stock)
        {
            int moved = 0;
            foreach (StoredItemRecord stored in record.Items)
            {
                int missing = Math.Max(1, stored.Stack);
                bool placedAny = false;
                while (missing > 0 && CanReceive(container, stored.Slot, fresh))
                {
                    Item? item = stock.Take(stored.Key, missing, out IList<Item>? owner);
                    if (item == null)
                        break;

                    int taken = item.Stack;
                    Item? leftover = Place(container, record, stored.Slot, item);
                    if (leftover != null)
                    {
                        // No room for it (the player has been using this container): it goes back where it was waiting
                        stock.GiveBack(leftover, owner!);
                        placedAny |= leftover.Stack < taken;
                        break;
                    }

                    placedAny = true;
                    missing -= taken;
                }

                if (placedAny)
                    moved++;
            }

            if (moved > 0 && container is FishTankFurniture tank)
            {
                tank.ResetFish();
                tank.UpdateDecorAndFish();
            }

            return moved;
        }

        private static bool CanReceive(StardewValley.Object container, string slot, bool fresh)
        {
            switch (slot)
            {
                case SlotItems:
                    return container is Chest or StorageFurniture || container.heldObject.Value is Chest;
                case SlotAttachment:
                    return container.heldObject.Value is not (null or Chest);
                case SlotHeld:
                    // A bee house or a tapper starts working as soon as it is placed: its finished product comes first
                    return container.heldObject.Value == null ||
                           (fresh && container is not Furniture && container.heldObject.Value is not Chest && !container.readyForHarvest.Value);
                case SlotHat:
                    return container is Mannequin { hat.Value: null };
                case SlotShirt:
                    return container is Mannequin { shirt.Value: null };
                case SlotPants:
                    return container is Mannequin { pants.Value: null };
                case SlotBoots:
                    return container is Mannequin { boots.Value: null };
                default:
                    return false;
            }
        }

        /// <summary>Puts an item back in its place and returns whatever did not fit.</summary>
        private static Item? Place(StardewValley.Object container, ContainerContentsRecord record, string slot, Item item)
        {
            switch (slot)
            {
                case SlotItems when container is Chest chest:
                    return chest.addItem(item);

                case SlotItems when container is StorageFurniture storage:
                    storage.heldItems.Add(item);
                    return null;

                case SlotItems when container.heldObject.Value is Chest inner:
                    return inner.addItem(item);

                case SlotAttachment when container.heldObject.Value is { } attachment:
                    if (attachment.heldObject.Value is not Chest pouch)
                    {
                        pouch = new Chest { SpecialChestType = Chest.SpecialChestTypes.Enricher };
                        attachment.heldObject.Value = pouch;
                    }
                    return pouch.addItem(item);

                case SlotHeld when item is StardewValley.Object held:
                    if (container is Furniture furniture)
                    {
                        held.Location = furniture.Location;
                        furniture.SetHeldObject(held);
                        return null;
                    }

                    container.heldObject.Value = held;
                    container.readyForHarvest.Value = record.Ready;
                    container.MinutesUntilReady = 0;
                    if (!string.IsNullOrWhiteSpace(record.LastOutputRuleId))
                        container.lastOutputRuleId.Value = record.LastOutputRuleId;
                    if (!string.IsNullOrWhiteSpace(record.LastInputItemId) && ItemRegistry.Exists(record.LastInputItemId))
                        container.lastInputItem.Value = ItemRegistry.Create(record.LastInputItemId, allowNull: true); // what a crystalarium goes on copying
                    return null;

                case SlotHat when container is Mannequin mannequin && item is Hat hat:
                    mannequin.hat.Value = hat;
                    return null;

                case SlotShirt when container is Mannequin mannequin && item is Clothing shirt:
                    mannequin.shirt.Value = shirt;
                    return null;

                case SlotPants when container is Mannequin mannequin && item is Clothing pants:
                    mannequin.pants.Value = pants;
                    return null;

                case SlotBoots when container is Mannequin mannequin && item is Boots boots:
                    mannequin.boots.Value = boots;
                    return null;

                default:
                    return item;
            }
        }

        // ==================================================================
        // Telling items apart
        // ==================================================================

        /// <summary>
        /// Names an item by everything that makes it different from another one (quality, flavour, colour, upgrades,
        /// enchantments, mod data), and survives saving and loading the game.
        /// </summary>
        public static string KeyOf(Item item)
        {
            var detail = new StringBuilder(64);
            detail.Append(item.Name).Append('|').Append(item.Quality);
            if (item is StardewValley.Object obj)
                detail.Append('|').Append(obj.preserve.Value).Append('|').Append(obj.preservedParentSheetIndex.Value);
            if (item is ColoredObject colored)
                detail.Append('|').Append(colored.color.Value.PackedValue);
            if (item is Clothing clothing)
                detail.Append('|').Append(clothing.clothesColor.Value.PackedValue);
            if (item is Tool tool)
            {
                detail.Append('|').Append(tool.UpgradeLevel);
                foreach (var enchantment in tool.enchantments)
                    detail.Append('|').Append(enchantment.GetType().Name).Append(enchantment.GetLevel());
            }
            if (item is CombinedRing combined)
            {
                foreach (Ring ring in combined.combinedRings)
                    detail.Append('|').Append(ring.QualifiedItemId);
            }
            foreach (KeyValuePair<string, string> pair in item.modData.Pairs.OrderBy(p => p.Key, StringComparer.Ordinal))
                detail.Append('|').Append(pair.Key).Append('=').Append(pair.Value);

            return item.QualifiedItemId + "#" + Hash(detail).ToString("x16", CultureInfo.InvariantCulture);
        }

        /// <summary>FNV-1a: always the same number for the same text, unlike string.GetHashCode.</summary>
        private static ulong Hash(StringBuilder text)
        {
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < text.Length; i++)
                hash = (hash ^ text[i]) * 1099511628211UL;
            return hash;
        }

        /// <summary>The items an undo may put back: those waiting in the Moving Chests and those it has just picked up.</summary>
        internal sealed class ItemStock
        {
            private readonly Dictionary<string, List<(IList<Item> Owner, Item Item)>> _byKey = new(StringComparer.Ordinal);

            public void AddSource(IList<Item> owner)
            {
                for (int i = 0; i < owner.Count; i++)
                {
                    if (owner[i] != null)
                        Register(owner[i], owner);
                }
            }

            /// <summary>Takes up to <paramref name="wanted"/> units out of the list that holds them; null when none are left.</summary>
            public Item? Take(string key, int wanted, out IList<Item>? owner)
            {
                owner = null;
                if (!_byKey.TryGetValue(key, out List<(IList<Item> Owner, Item Item)>? slots))
                    return null;

                while (slots.Count > 0)
                {
                    (IList<Item> source, Item item) = slots[0];
                    int index = IndexOf(source, item);
                    if (index < 0)
                    {
                        slots.RemoveAt(0);
                        continue;
                    }

                    owner = source;
                    if (item.Stack <= wanted)
                    {
                        source.RemoveAt(index);
                        slots.RemoveAt(0);
                        return item;
                    }

                    Item part = item.getOne();
                    part.Stack = wanted;
                    item.Stack -= wanted;
                    return part;
                }

                return null;
            }

            public void GiveBack(Item item, IList<Item> owner)
            {
                owner.Add(item);
                Register(item, owner);
            }

            private void Register(Item item, IList<Item> owner)
            {
                string key = KeyOf(item);
                if (!_byKey.TryGetValue(key, out List<(IList<Item> Owner, Item Item)>? slots))
                    _byKey[key] = slots = new List<(IList<Item> Owner, Item Item)>();
                slots.Add((owner, item));
            }

            private static int IndexOf(IList<Item> owner, Item item)
            {
                for (int i = 0; i < owner.Count; i++)
                {
                    if (ReferenceEquals(owner[i], item))
                        return i;
                }

                return -1;
            }
        }
    }
}

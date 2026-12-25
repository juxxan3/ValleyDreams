using System;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Characters;

namespace ValleyDreams.Services
{
    /// <summary>
    /// v2.0.0: how a visitor gets to know the animals of a farm: their name under the cursor and, when touched, a heart and
    /// their voice. Nothing is given or taken: they belong to someone else.
    /// </summary>
    internal sealed class DreamCreatureGreeter
    {
        private const int HeartEmote = 20;
        private const float ArmReach = 2.6f * Game1.tileSize;
        private const ulong NameStaysTicks = 150;

        private Character? _named;
        private ulong _nameUntilTick;

        public string Label { get; private set; } = string.Empty;

        public Vector2 LabelSize { get; private set; }

        /// <summary>Where the name goes, in world pixels, or null when nobody is being named.</summary>
        public Vector2? LabelSpot
        {
            get
            {
                if (_named == null || Label.Length == 0 || _named.currentLocation != Game1.currentLocation)
                    return null;

                Rectangle box = _named.GetBoundingBox();
                return new Vector2(box.Center.X, box.Bottom - _named.Sprite.SpriteHeight * 4f - 14f);
            }
        }

        public void Update(GameLocation? location)
        {
            if (location == null)
            {
                Name(null);
                return;
            }

            if (_named != null && ModEntry.CurrentTick < _nameUntilTick)
                return;

            Name(Game1.activeClickableMenu == null ? FindAt(location, CursorInWorld()) : null);
        }

        /// <summary>Greets the animal at that spot of the world, if the visitor's arm reaches it.</summary>
        public bool TryGreet(GameLocation? location, Vector2 spot)
        {
            if (location == null || Game1.player == null)
                return false;

            Character? creature = FindAt(location, spot);
            if (creature == null || Vector2.Distance(Game1.player.getStandingPosition(), creature.getStandingPosition()) > ArmReach)
                return false;

            Game1.player.faceGeneralDirection(creature.getStandingPosition(), 0, opposite: false, useTileCalculations: false);
            creature.Halt();
            if (creature is FarmAnimal animal)
            {
                animal.Sprite.StopAnimation();
                animal.uniqueFrameAccumulator = -1;
                animal.pauseTimer = 1600;
                animal.makeSound();
            }
            else if (creature is Pet pet)
            {
                pet.playContentSound();
            }

            if (!creature.IsEmoting)
                creature.doEmote(HeartEmote);

            Name(creature);
            _nameUntilTick = ModEntry.CurrentTick + NameStaysTicks;
            return true;
        }

        private void Name(Character? creature)
        {
            if (ReferenceEquals(creature, _named))
                return;

            _named = creature;
            Label = creature?.displayName?.Trim() ?? string.Empty;
            LabelSize = Label.Length > 0 ? Game1.smallFont.MeasureString(Label) : Vector2.Zero;
        }

        private static Vector2 CursorInWorld()
        {
            return new Vector2(Game1.viewport.X + Game1.getMouseX(ui_scale: false), Game1.viewport.Y + Game1.getMouseY(ui_scale: false));
        }

        private static Character? FindAt(GameLocation location, Vector2 spot)
        {
            var point = new Point((int)spot.X, (int)spot.Y);
            foreach (FarmAnimal animal in location.animals.Values)
            {
                if (animal.GetCursorPetBoundingBox().Contains(point))
                    return animal;
            }

            foreach (NPC npc in location.characters)
            {
                if (npc is not Pet pet)
                    continue;

                Rectangle box = pet.GetBoundingBox();
                box.Inflate(8, 32);
                box.Y -= 32;
                if (box.Contains(point))
                    return pet;
            }

            return null;
        }
    }
}

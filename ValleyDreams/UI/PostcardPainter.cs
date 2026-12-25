using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyDreams.Models;
using ValleyDreams.Watercolor;

namespace ValleyDreams.UI
{
    /// <summary>
    /// v2.0.0: a postcard as an object: a white card with the painting, the stamp of the season, a postmark and two lines by hand.
    /// It measures itself once; after that it can be drawn anywhere, at any size and leaning.
    /// </summary>
    internal sealed class PostcardPainter
    {
        public const int Border = 14;
        private const int StampWidth = 72;
        private const int StampHeight = 88;
        private static readonly Color CardWhite = new(255, 252, 244);
        private static readonly Color CardEdge = new(196, 178, 160);
        private static readonly Color Ink = new(66, 60, 98);
        private static readonly Color SoftInk = new(128, 114, 128);
        private static readonly Color PostmarkInk = new(44, 38, 84);

        private readonly Line _title;
        private readonly Line _author;
        private readonly Line _date;
        private readonly string _stamp;

        /// <param name="picture">The size of the painting itself.</param>
        public PostcardPainter(DreamPostcard card, ITranslationHelper texts, Point picture, float maxWidth, float maxHeight)
        {
            Card = card;
            int lineHeight = DreamUiTheme.LineHeight;
            int band = lineHeight * 2 + 14;
            float fit = Math.Min((maxWidth - Border * 2) / picture.X, (maxHeight - Border - band) / picture.Y);
            PictureWidth = Math.Max(40, (int)(picture.X * fit));
            PictureHeight = Math.Max(30, (int)(picture.Y * fit));
            Width = PictureWidth + Border * 2;
            Height = PictureHeight + Border + band;

            string season = SeasonName(texts, card.VisitSeason);
            string date = texts.Get("postcard.date", new { season, day = card.VisitDay, year = card.VisitYear });
            string author = texts.Get(card.DreamCode.Length > 0 ? "entrance.author" : "postcard.painter", new { author = card.AuthorName });
            float top = Border + PictureHeight + 7;
            float dateWidth = Game1.smallFont.MeasureString(date).X;
            float authorRoom = PictureWidth - dateWidth - 22;
            if (WidthOf(author) > authorRoom)
                author = card.AuthorName;
            bool isWide = PictureWidth > 330 && WidthOf(author) <= authorRoom;

            // On a small card the date takes the place of the author: a cut name says less than a whole date
            _title = Write(card.FarmName.Length > 0 ? card.FarmName : card.DreamCode, Border + 2, top, PictureWidth - 4);
            _author = Write(isWide ? author : date, Border + 2, top + lineHeight, isWide ? authorRoom : PictureWidth - 4);
            _date = isWide ? Write(date, Border + PictureWidth - dateWidth - 2, top + lineHeight, dateWidth + 2) : default;
            _stamp = "stamp_" + (card.FarmSeason?.Trim().ToLowerInvariant() switch
            {
                "summer" => "summer",
                "fall" => "fall",
                "winter" => "winter",
                _ => "spring"
            });
        }

        public DreamPostcard Card { get; }

        public int Width { get; }

        public int Height { get; }

        public int PictureWidth { get; }

        public int PictureHeight { get; }

        /// <summary>From the centre of the card to the centre of its painting, at its own size.</summary>
        public Vector2 PictureOffset => new(0f, Border + PictureHeight / 2f - Height / 2f);

        public static string SeasonName(ITranslationHelper texts, string? season)
        {
            return texts.Get("season." + (season?.Trim().ToLowerInvariant() switch
            {
                "summer" => "summer",
                "fall" => "fall",
                "winter" => "winter",
                _ => "spring"
            }));
        }

        /// <param name="centre">Where the centre of the card goes.</param>
        /// <param name="postmark">From 0 (still in the air) to 1 (on the card).</param>
        /// <param name="written">From 0 to 1, how much of the text is there.</param>
        /// <param name="world">What the page this card is glued to is doing, if it moves.</param>
        public void Draw(SpriteBatch b, Texture2D? picture, Vector2 centre, float scale = 1f, float angle = 0f, float alpha = 1f, float postmark = 1f, float written = 1f, Matrix? world = null)
        {
            bool isStill = scale == 1f && angle == 0f && world == null;
            if (isStill)
                centre = new Vector2(MathF.Round(centre.X - Width / 2f) + Width / 2f, MathF.Round(centre.Y - Height / 2f) + Height / 2f);

            Matrix place = Matrix.CreateTranslation(-Width / 2f, -Height / 2f, 0f) *
                           Matrix.CreateScale(scale, scale, 1f) *
                           Matrix.CreateRotationZ(angle) *
                           Matrix.CreateTranslation(centre.X, centre.Y, 0f) *
                           (world ?? Matrix.Identity);
            Color tint = Color.White * alpha;

            b.End();
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, null, RasterizerState.CullNone, null, place);
            for (int i = 0; i < 4; i++)
                b.Draw(Game1.staminaRect, new Rectangle(1 - i * 2, 5 - i * 2 + i, Width + i * 4, Height + i * 4), new Color(20, 12, 30) * (0.085f * alpha));
            b.Draw(Game1.staminaRect, new Rectangle(-1, -1, Width + 2, Height + 2), CardEdge * alpha);
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, Width, Height), CardWhite * alpha);
            var window = new Rectangle(Border, Border, PictureWidth, PictureHeight);
            if (picture is { IsDisposed: false })
                b.Draw(picture, window, tint);
            else
                b.Draw(Game1.staminaRect, window, PaperGrain.Cream * alpha);

            float stampX = Width - StampWidth + 6f;
            if (DreamscapeArt.Get(_stamp) is { } stamp)
                b.Draw(stamp, new Vector2(stampX + StampWidth / 2f, StampHeight / 2f - 5f), null, tint, 0.06f, new Vector2(stamp.Width / 2f, stamp.Height / 2f), 1f, SpriteEffects.None, 0f);
            if (postmark > 0f && DreamscapeArt.Get("postmark") is { } mark)
            {
                float height = 1f - Math.Min(1f, postmark);
                b.Draw(
                    mark,
                    new Vector2(stampX - 18f, 62f),
                    null,
                    PostmarkInk * (alpha * 0.80f * Math.Min(1f, postmark * 2.4f)),
                    -0.16f,
                    new Vector2(66f, 66f),
                    0.80f + height * height * 1.5f,
                    SpriteEffects.None,
                    0f);
            }

            b.End();

            if (written > 0f)
            {
                b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, isStill ? SamplerState.PointClamp : SamplerState.LinearClamp, null, RasterizerState.CullNone, null, place);
                DrawLine(b, _title, Ink * alpha, written * 2f);
                DrawLine(b, _author, SoftInk * alpha, written * 2f - 0.7f);
                DrawLine(b, _date, SoftInk * alpha, written * 2f - 1f);
                b.End();
            }

            PaintingStage.BeginNormal(b);
        }

        private static float WidthOf(string text)
        {
            return DreamLettering.For(Game1.smallFont, text).MeasureString(text).X;
        }

        private static Line Write(string text, float x, float y, float room)
        {
            string fitted = DreamUiTheme.TrimEllipsis(Game1.smallFont, text, room);
            return new Line
            {
                Text = fitted,
                Font = DreamLettering.For(Game1.smallFont, fitted),
                Spot = new Vector2(MathF.Round(x), MathF.Round(y))
            };
        }

        private static void DrawLine(SpriteBatch b, Line line, Color color, float shown)
        {
            if (line.Font != null && shown > 0f)
                b.DrawString(line.Font, line.Text, line.Spot, color * Math.Min(1f, shown));
        }

        private struct Line
        {
            public string Text;
            public SpriteFont? Font;
            public Vector2 Spot;
        }
    }
}

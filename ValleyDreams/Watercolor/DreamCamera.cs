using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Network;

namespace ValleyDreams.Watercolor
{
    /// <summary>
    /// v2.0.0: photographs part of the map the player stands on, in daylight and fine weather, without bars, menus or files.
    /// It works by pieces, one per <see cref="Step"/>, so that a big farm does not freeze the screen.
    /// </summary>
    internal sealed class DreamCamera : IDisposable
    {
        private const int PieceSize = 2048;

        private static MethodInfo? _drawMethod;

        private readonly IMonitor _monitor;
        private readonly GameLocation _location;
        private readonly Rectangle _area;
        private readonly float _scale;
        private readonly int _pieceOut;
        private readonly int _columns;
        private readonly int _rows;
        private RenderTarget2D? _piece;
        private RenderTarget2D? _small;
        private Color[]? _buffer;
        private int _next;

        /// <param name="area">What to photograph, in world pixels (64 per tile).</param>
        /// <param name="scale">Picture pixels per world pixel: 0.25 is the game's art at its own size.</param>
        public DreamCamera(GameLocation location, Rectangle area, float scale, IMonitor monitor)
        {
            _location = location;
            _area = area;
            _scale = scale;
            _monitor = monitor;
            _pieceOut = Math.Max(1, (int)(PieceSize * scale));
            Width = Math.Max(1, (int)(area.Width * scale));
            Height = Math.Max(1, (int)(area.Height * scale));
            _columns = (Width + _pieceOut - 1) / _pieceOut;
            _rows = (Height + _pieceOut - 1) / _pieceOut;
            Pixels = new Color[Width * Height];
        }

        public int Width { get; }

        public int Height { get; }

        public Color[] Pixels { get; }

        public bool IsReady { get; private set; }

        public bool HasFailed { get; private set; }

        /// <summary>The whole map, or the part of it the map itself says is worth a picture.</summary>
        public static Rectangle WholeMap(GameLocation location)
        {
            var area = new Rectangle(0, 0, location.Map.DisplayWidth, location.Map.DisplayHeight);
            string[] region = location.GetMapPropertySplitBySpaces("ScreenshotRegion");
            if (region.Length >= 4 &&
                int.TryParse(region[0], out int left) && int.TryParse(region[1], out int top) &&
                int.TryParse(region[2], out int right) && int.TryParse(region[3], out int bottom) &&
                right > left && bottom > top)
            {
                area = Rectangle.Intersect(area, new Rectangle(left * 64, top * 64, (right + 1 - left) * 64, (bottom + 1 - top) * 64));
            }

            return area;
        }

        /// <summary>Takes the picture in one go.</summary>
        public static DreamCamera Shoot(GameLocation location, Rectangle area, float scale, IMonitor monitor)
        {
            var camera = new DreamCamera(location, area, scale, monitor);
            while (!camera.IsReady && !camera.HasFailed)
                camera.Step();

            camera.Dispose();
            return camera;
        }

        /// <summary>Photographs the next piece.</summary>
        public void Step()
        {
            if (IsReady || HasFailed)
                return;

            Game1? game = Game1.game1;
            if (game == null || !ReferenceEquals(Game1.currentLocation, _location) || game.takingMapScreenshot || !FindDrawMethod(game))
            {
                HasFailed = true;
                return;
            }

            GraphicsDevice device = Game1.graphics.GraphicsDevice;
            xTile.Dimensions.Rectangle viewport = Game1.viewport;
            float zoom = Game1.options.baseZoomLevel;
            bool hasLighting = Game1.drawLighting;
            LocationWeather? weather = Context.IsMainPlayer ? _location.GetWeather() : null;
            bool isRaining = weather is { IsRaining: true };
            bool isSnowing = weather is { IsSnowing: true };
            bool isWindy = weather is { IsDebrisWeather: true };

            try
            {
                _piece ??= new RenderTarget2D(device, PieceSize, PieceSize, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
                _small ??= new RenderTarget2D(device, _pieceOut, _pieceOut, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
                _buffer ??= new Color[_pieceOut * _pieceOut];

                int column = _next % _columns;
                int row = _next / _columns;

                game.takingMapScreenshot = true;
                Game1.options.baseZoomLevel = 1f;
                Game1.drawLighting = false;
                if (isRaining)
                    weather!.IsRaining = false;
                if (isSnowing)
                    weather!.IsSnowing = false;
                if (isWindy)
                    weather!.IsDebrisWeather = false;

                Game1.viewport = new xTile.Dimensions.Rectangle(_area.X + column * PieceSize, _area.Y + row * PieceSize, PieceSize, PieceSize);
                _drawMethod!.Invoke(game, new object[] { Game1.currentGameTime, _piece });

                device.SetRenderTarget(_small);
                SpriteBatch b = Game1.spriteBatch;
                b.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
                b.Draw(_piece, new Rectangle(0, 0, _pieceOut, _pieceOut), Color.White);
                b.End();
                device.SetRenderTarget(null);

                _small.GetData(_buffer);
                int left = column * _pieceOut;
                int top = row * _pieceOut;
                int columns = Math.Min(_pieceOut, Width - left);
                int rows = Math.Min(_pieceOut, Height - top);
                for (int y = 0; y < rows; y++)
                    Array.Copy(_buffer, y * _pieceOut, Pixels, (top + y) * Width + left, columns);

                _next++;
                IsReady = _next >= _columns * _rows;
            }
            catch (Exception ex)
            {
                HasFailed = true;
                device.SetRenderTarget(null);
                _monitor.Log($"[ValleyDreams] The land could not be photographed: {(ex.InnerException ?? ex).Message}", LogLevel.Trace);
            }
            finally
            {
                if (isRaining)
                    weather!.IsRaining = true;
                if (isSnowing)
                    weather!.IsSnowing = true;
                if (isWindy)
                    weather!.IsDebrisWeather = true;

                Game1.viewport = viewport;
                Game1.drawLighting = hasLighting;
                Game1.options.baseZoomLevel = zoom;
                game.takingMapScreenshot = false;
            }

            if (IsReady || HasFailed)
                Dispose();
        }

        public void Dispose()
        {
            _piece?.Dispose();
            _small?.Dispose();
            _piece = null;
            _small = null;
            _buffer = null;
        }

        private static bool FindDrawMethod(Game1 game)
        {
            _drawMethod ??= typeof(Game1).GetMethod(
                "_draw",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(GameTime), typeof(RenderTarget2D) },
                null);
            return _drawMethod != null;
        }
    }
}

using SkiaSharp;

using System.Collections.Immutable;

namespace STRIPES.Extensibility;

public class Quadtree
{
	public static readonly decimal WEB_MERCATOR_MAX_LAT = 85.0511287798065893639432033524m;
	public event Action? LoadComplete;

	public static int MaxZoom { get; set; } = 0;

	public int Zoom { get; init; }
	public int X { get; init; }
	public int Y { get; init; }
	private ImmutableArray<OsmFeature>? _features;

	Quadtree? _topLeft = null,
			  _topRight = null,
			  _bottomLeft = null,
			  _bottomRight = null;

	public Quadtree(int zoom, int x, int y) => (Zoom, X, Y) = (zoom, x, y);

	/// <summary>Pulls from the cache if possible, otherwise generates the tile.</summary>
	private Quadtree WrapReturn(Quadtree? target, int xOffset, int yOffset, Action<Quadtree> assignment)
	{
		if (target is null)
		{
			int z = Zoom + 1,
				x = X * 2 + xOffset,
				y = Y * 2 + yOffset;

			target = new(z, x, y) {
				BackgroundColour = BackgroundColour,
				DisplayFeature = DisplayFeature,
				FeaturePaint = FeaturePaint,
				_renderComplete = false
			};

#if DEBUG
			// Randomise tile background colours a bit to help with troubleshooting.
			target.BackgroundColour = new(
				(byte)(_backgroundColour.Red + Random.Shared.Next(10)),
				(byte)(_backgroundColour.Green + Random.Shared.Next(10)),
				(byte)(_backgroundColour.Blue + Random.Shared.Next(10))
			);
#endif

			target.LoadComplete += () => LoadComplete?.Invoke();
			assignment(target);
		}

		return target;
	}

	public Quadtree TopLeft => WrapReturn(_topLeft, 0, 0, q => _topLeft = q);
	public Quadtree TopRight => WrapReturn(_topRight, 1, 0, q => _topRight = q);
	public Quadtree BottomLeft => WrapReturn(_bottomLeft, 0, 1, q => _bottomLeft = q);
	public Quadtree BottomRight => WrapReturn(_bottomRight, 1, 1, q => _bottomRight = q);

	private Func<OsmFeature, bool> _displayFeature = _ => true;
	private Func<OsmFeature, SKPaint> _featurePaint = _ => new() { Color = new(0xFF, 0xFF, 0xFF), IsStroke = true };
	private SKColor _backgroundColour = new(0, 0, 0);

	/// <returns><see langword="true"/> if the feature should be rendered.</returns>
	public Func<OsmFeature, bool> DisplayFeature { private get => _displayFeature; set { _displayFeature = value; Render(true); } }

	/// <summary>Given an <see cref="OsmFeature"/>, returns the <see cref="SKPaint"/> that should be used to render it.</summary>
	public Func<OsmFeature, SKPaint> FeaturePaint { private get => _featurePaint; set { _featurePaint = value; Render(true); } }

	public SKColor BackgroundColour { private get => _backgroundColour; set { _backgroundColour = value; Render(true); } }

	/// <summary>
	/// For a given set of tile coordinates, get the appropriate <see cref="Quadtree"/>.
	/// </summary>
	public Quadtree GetTile((int Zoom, int X, int Y) tile) => GetTile(tile.Zoom, tile.X, tile.Y);

	/// <summary>
	/// For a given set of tile coordinates, get the appropriate <see cref="Quadtree"/>.
	/// </summary>
	public Quadtree GetTile(int zoom, int x, int y)
	{
		ArgumentOutOfRangeException.ThrowIfGreaterThan(zoom, MaxZoom, nameof(zoom));

		if (zoom == Zoom)
		{
			ArgumentOutOfRangeException.ThrowIfNotEqual(x, X, nameof(x));
			ArgumentOutOfRangeException.ThrowIfNotEqual(y, Y, nameof(y));
			return this;
		}

		// Slowly move the x/y into one deeper than current to figure out where to go.
		int xCheck = x, yCheck = y;
		for (int zoomCheck = zoom - 1; zoomCheck > Zoom; --zoomCheck)
			(xCheck, yCheck) = (xCheck / 2, yCheck / 2);

		bool left = xCheck % 2 is 0,
			 top = yCheck % 2 is 0;

		if (left && top)
			return TopLeft.GetTile(zoom, x, y);
		else if (left)
			return BottomLeft.GetTile(zoom, x, y);
		else if (top)
			return TopRight.GetTile(zoom, x, y);
		else
			return BottomRight.GetTile(zoom, x, y);
	}


	/// <summary>
	/// Finds the tile coordinates of a given point at a given zoom.
	/// </summary>
	public static (int X, int Y) GetTileIndices(float lat, float lon, int zoom)
	{
		float latRad = lat * DEG_TO_RAD;
		int n = 1 << zoom;

		int x = (int)((lon + 180f) / 360f * n),
			y = (int)((1f - MathF.Log(MathF.Tan(latRad) + 1f / MathF.Cos(latRad)) / MathF.PI) * 0.5f * n);

		return (
			x == n ? x - 1 : x,
			y == n ? y - 1 : y
		);
	}

	/// <summary>
	/// Finds the latitude and longitude of the top-left corner of a given tile.
	/// </summary>
	public static (float Latitude, float Longitude) GetTileCoordinates(int tileX, int tileY, int zoom)
	{
		// Number of tiles per axis at this zoom level
		float n = 1 << zoom;

		float latRad = MathF.Atan(
			MathF.Sinh(
				MathF.PI * (1f - 2f * tileY / n)
			)
		);

		float lon = tileX / n * 360f - 180f;
		float lat = latRad * RAD_TO_DEG;

		return (lat, lon);
	}

	/// <summary>
	/// Determines the highest zoom level at which two lat/lon bounds fall within the same tile.
	/// </summary>
	/// <returns>The zoom level and tile coordinates for that shared tile.</returns>
	public static (int Zoom, int X, int Y) FindTile(decimal minLat, decimal maxLat, decimal minLon, decimal maxLon)
	{
		float lat1 = (float)minLat,
			  lat2 = (float)maxLat,
			  lon1 = (float)minLon,
			  lon2 = (float)maxLon;

		// Work back from the maximum zoom level until we find a tile that both points fit on.
		for (int z = 1; z <= MaxZoom; ++z)
		{
			var bottomLeftTile = GetTileIndices(lat1, lon1, z);
			var topRightTile = GetTileIndices(lat2, lon2, z);

			if (bottomLeftTile != topRightTile)
			{
				int fallbackZoom = z - 1;
				var tile = GetTileIndices(lat1, lon1, fallbackZoom);
				return (fallbackZoom, tile.X, tile.Y);
			}
		}

		// Made it out. Looks like we're good all the way down to max zoom!
		var maxTile = GetTileIndices(lat1, lon1, MaxZoom);
		return (MaxZoom, maxTile.X, maxTile.Y);
	}

	/// <summary>
	/// Finds the web mercator coordinates for a given lat/lon pair.
	/// </summary>
	public static (float X, float Y) CoordToWebMercator(decimal latitude, decimal longitude)
	{
		// The radius parameter from web mercator.
		float radius = 6378137f,
			  xRad = (float)longitude * DEG_TO_RAD,
			  yRad = (float)latitude * DEG_TO_RAD;

		// Convert everything to web mercator coordinates.
		float x = radius * xRad,
			  y = radius * MathF.Log(MathF.Tan(MathF.PI * 0.25f + yRad * 0.5f));

		return (x, y);
	}

	public static (int Zoom, (int Min, int Max) XTiles, (int Min, int Max) YTiles, int TileScreenSize)? GetTileRanges(SKRect screenArea, SKRect worldArea)
	{
		// The zoom is the number of halvings of the world to get the specified size.
		int zoom = (int)MathF.Max(
			MathF.Log2(360f / worldArea.Width),
			MathF.Log2(MathF.Abs((float)WEB_MERCATOR_MAX_LAT * 2 / worldArea.Height))
		);

		if (zoom > MaxZoom)
			zoom = MaxZoom;

		(int leftX, int topY) = GetTileIndices(worldArea.Top, worldArea.Left, zoom);

		if (zoom is 0)
			zoom = 1;

		int tileSize = (int)MathF.Min(screenArea.Height, screenArea.Width) / 2;
		if (tileSize is 0)
			return null;

		int xTiles = (int)screenArea.Width / tileSize,
			yTiles = (int)screenArea.Height / tileSize;

		// Ensure we're not operating out-of-bounds.
		if (leftX < 0)
			leftX = 0;
		if (topY < 0)
			topY = 0;

		int rightX = leftX + xTiles,
			bottomY = topY + yTiles;

		// Ensure we're not operating out-of-bounds.
		if (rightX >= 1 << zoom)
			rightX = 1 << zoom - 1;
		if (bottomY >= 1 << zoom)
			bottomY = 1 << zoom - 1;

		return (zoom, (leftX, rightX), (topY, bottomY), tileSize);
	}

	private bool _renderComplete = false;
	public void Render(SKCanvas target, SKRect screenArea, SKRect worldArea)
	{
		// This is the only way I've found to ensure it's initialised…
		if (target.LocalClipBounds.Left <= -10000)
			return;

		if (GetTileRanges(screenArea, worldArea) is not var (zoom, (leftX, rightX), (topY, bottomY), tileSize))
			return;

		for (int y = topY; y <= bottomY; ++y)
			for (int x = leftX; x <= rightX; ++x)
			{
				Quadtree tile = GetTile(zoom, x, y);

				if (!tile._renderComplete || tile._renderSurface.Snapshot() is not SKImage image)
				{
					tile.Render();
					image = tile._renderSurface.Snapshot();
				}

				// Sometimes it somehow gets "un-initialised" during runtime. This extra check is unfortunately required.
				if (target.LocalClipBounds.Left <= -10000)
					return;

				System.Diagnostics.Debug.WriteLine($"Rendering tile: ({tile.X}, {tile.Y}) @ {tile.Zoom}");

				// Figure out where on the screen to put it.
				int screenLeft = (x - leftX) * tileSize,
					screenTop = (y - topY) * tileSize;
				SKRect drawSpace = new(
					screenLeft, screenTop,
					screenLeft + tileSize, screenTop + tileSize
				);

				// Draw it!
				target.DrawImage(image, drawSpace);
			}
	}

	const int TILE_SIZE = 2048;
	private readonly SKSurface _renderSurface = SKSurface.Create(new SKImageInfo(TILE_SIZE, TILE_SIZE));
	private readonly SemaphoreSlim _featureLoadingSemaphore = new(1);

	private void Render(bool skipLoad = false)
	{
		_renderSurface.Canvas.Clear(BackgroundColour);

		if (_features is null)
		{
			// Haven't loaded the tile yet. Check if we're allowed to do so.
			if (!skipLoad)
				Task.Run(async () => {
					// Only bother loading if it's not already. It'll trigger the event when it's done anyway.
					if (!await _featureLoadingSemaphore.WaitAsync(0))
						return;

					try
					{
						_features = await LoadFeaturesAsync(Zoom, X, Y);
						LoadComplete?.Invoke();
					}
					finally
					{
						_featureLoadingSemaphore.Release();
					}
				});

			return;
		}

		SKPath path = new();
		SKPaint paint = new();
		foreach (OsmFeature feature in _features)
		{
			if (!DisplayFeature(feature))
				continue;

			SKPaint newPaint = FeaturePaint(feature);
			if (newPaint != paint)
			{
				if (path.PointCount > 0)
				{
					path.Close();
					_renderSurface.Canvas.DrawPath(path, paint);
					path = new();
				}

				paint = newPaint;
			}

			SKPoint lastJump = SKPoint.Empty;
			SKPoint tilePoint = SKPoint.Empty;

			foreach (OsmGeoCommand cmd in feature.Geometry)
				switch (cmd)
				{
					case OsmGeoCommand.MoveTo mt:
						tilePoint = new(tilePoint.X + mt.X, tilePoint.Y + mt.Y);
						path.MoveTo(tilePoint);
						lastJump = tilePoint;
						break;

					case OsmGeoCommand.LineTo lt:
						tilePoint = new(tilePoint.X + lt.X, tilePoint.Y + lt.Y);

						if (tilePoint.X is 0 or TILE_SIZE || tilePoint.Y is 0 or TILE_SIZE)
							path.MoveTo(tilePoint);
						else
							path.LineTo(tilePoint);
						break;

					case OsmGeoCommand.ClosePath _:
						path.LineTo(lastJump);
						break;

					default: throw new NotImplementedException();
				}
		}

		if (path.PointCount is not 0)
		{
			path.Close();
			_renderSurface.Canvas.DrawPath(path, paint);
		}

		_renderComplete = true;
	}

	/// <summary>
	/// When called with (Zoom, X, Y), must return an <see cref="ImmutableArray{T}"/> containing all the <see cref="OsmFeature"/> objects within the specified tile.
	/// </summary>
	public static Func<int, int, int, Task<ImmutableArray<OsmFeature>>> LoadFeaturesAsync { get; set; } = (_, _, _) => Task.FromResult<ImmutableArray<OsmFeature>>([]);

	public override string ToString() => $"Quadtree: ({X}, {Y}) @ Z = {Zoom}{(_renderComplete ? " (prerendered)" : "")}";

	const float DEG_TO_RAD = MathF.Tau / 360;
	const float RAD_TO_DEG = 360 / MathF.Tau;

	/// <summary>Copy a <see cref="Quadtree"/> and preserve its interior tiles.</summary>
	/// <param name="other">The <see cref="Quadtree"/> to copy.</param>
	protected Quadtree(Quadtree other) : base()
	{
		_renderSurface = SKSurface.Create(new SKImageInfo(TILE_SIZE, TILE_SIZE));
		_renderComplete = false;

		(Zoom, X, Y, _features) = (other.Zoom, other.X, other.Y, other._features);
		(_topLeft, _topRight, _bottomLeft, _bottomRight) = (other._topLeft, other._topRight, other._bottomLeft, other._bottomRight);
		(_displayFeature, _featurePaint, _backgroundColour) = (other.DisplayFeature, other.FeaturePaint, other.BackgroundColour);
	}

	public static Quadtree Default => new(-1, 0, 0);

	public delegate Task<IEnumerable<OsmFeature>> QuadtreeLoader(int zoom, int x, int y);
}

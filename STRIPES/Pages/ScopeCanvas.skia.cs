using SkiaSharp;

using STRIPES.Extensibility;

using Uno.WinUI.Graphics2DSK;

using Windows.Foundation;

namespace STRIPES.Pages;

public class ScopeCanvas : SKCanvasElement
{
	decimal _maxLatitude = Quadtree.WEB_MERCATOR_MAX_LAT;
	decimal _minLatitude = -Quadtree.WEB_MERCATOR_MAX_LAT;
	decimal _maxLongitude = 180;
	decimal _minLongitude = -180;

	public void SetBounds(decimal minLat, decimal maxLat, decimal minLon, decimal maxLon)
	{
		(_minLatitude, _maxLatitude) = (minLat, maxLat);
		(_minLongitude, _maxLongitude) = (minLon, maxLon);

		try
		{
			Invalidate();
		}
		catch (NullReferenceException) { } // Loading isn't finished yet.
	}

	const float INV_TAU = 1 / MathF.Tau;
	const float DEG_TO_RAD = MathF.Tau / 360;

	/// <summary>Web mercator</summary>
	static SKPoint? WorldToScreen(Coordinate coord, SKRect worldArea, Size area, int zoom)
	{
		const float EarthRadius = 6378137f;
		const float OriginShift = MathF.PI * EarthRadius;

		// Converts latitude/longitude to Web Mercator meters
		static (float X, float Y) LatLonToMeters(float lat, float lon)
		{
			float x = lon * OriginShift / 180f;
			float y = MathF.Log(MathF.Tan((90f + lat) * MathF.PI / 360f)) * EarthRadius;
			return (x, y);
		}

		// Convert input coordinates from decimal to float
		float lat = (float)coord.Latitude;
		float lon = (float)coord.Longitude;

		// Use top-left corner of SKRect as reference
		float originLat = worldArea.Top;
		float originLon = worldArea.Left;

		// Project both the target and origin coordinates
		var (xMeters, yMeters) = LatLonToMeters(lat, lon);
		var (xOriginMeters, yOriginMeters) = LatLonToMeters(originLat, originLon);

		float mapSize = 256f * MathF.Pow(2f, zoom);

		// Convert projected meters to pixel space
		float xPixels = ((xMeters + OriginShift) / (2f * OriginShift)) * mapSize;
		float yPixels = (1f - (yMeters + OriginShift) / (2f * OriginShift)) * mapSize;

		float xOriginPixels = ((xOriginMeters + OriginShift) / (2f * OriginShift)) * mapSize;
		float yOriginPixels = (1f - (yOriginMeters + OriginShift) / (2f * OriginShift)) * mapSize;

		// Compute screen-relative position
		float x = xPixels - xOriginPixels;
		float y = yPixels - yOriginPixels;

		// SkiaSharp Size uses double internally — cast once
		float width = (float)area.Width;
		float height = (float)area.Height;

		if (x < 0 || x > width)
			return null;
		else if (y < 0 || y > height)
			return null;

		return new SKPoint(x, y);
	}

	public void CopyBounds(ScopeCanvas other) =>
		other.SetBounds(_minLatitude, _maxLatitude, _minLongitude, _maxLongitude);

	protected override void RenderOverride(SKCanvas canvas, Size area)
	{
		canvas.Clear(SKColor.Empty);

		SKRect worldArea = new((float)_minLongitude, (float)_maxLatitude, (float)_maxLongitude, (float)_minLatitude);

		if (ScopeData.Quadtree.Zoom is not -1)
			ScopeData.Quadtree.Render(canvas,
				new(0, 0, (float)area.Width, (float)area.Height),
				worldArea
			);

		if (ScopeData.ControlVolumes.Count is not 0)
			RenderPolys(canvas, area, worldArea, new() {
				Color = new(0xFF, 0xFF, 0xFF)
				//Color = new(0x13, 0x1C, 0X27, 0x55)
			}, ScopeData.ControlVolumes.Values);
	}

	private static void RenderPolys(SKCanvas canvas, Size screenArea, SKRect worldArea, SKPaint paint, params IEnumerable<Coordinate[]> polys)
	{
		decimal minLon = 180, maxLon = -180, minLat = 90, maxLat = -90;
		double minX = screenArea.Width * 100, maxX = 0, minY = screenArea.Height * 100, maxY = 0;

		// The zoom is the number of halvings of the world to get the specified size.
		int zoom = (int)MathF.Max(
			MathF.Log2(360f / worldArea.Width),
			MathF.Log2(MathF.Abs((float)Quadtree.WEB_MERCATOR_MAX_LAT * 2 / worldArea.Height))
		);

		if (zoom > Quadtree.MaxZoom)
			zoom = Quadtree.MaxZoom;

		SKPath path = new();
		foreach (var poly in polys)
		{
			bool first = true;

			foreach (Coordinate coord in poly)
			{
				if (WorldToScreen(coord.Normalised(), worldArea, screenArea, zoom) is not SKPoint endpoint)
					continue;

				if (!((double.IsNormal(endpoint.X) || endpoint.X is 0) && (double.IsNormal(endpoint.Y) || endpoint.Y is 0)))
					throw new Exception();

				minLon = Math.Min(coord.Longitude, minLon);
				maxLon = Math.Max(coord.Longitude, maxLon);
				minLat = Math.Min(coord.Latitude, minLat);
				maxLat = Math.Max(coord.Latitude, maxLat);
				minX = Math.Min(endpoint.X, minX);
				maxX = Math.Max(endpoint.X, maxX);
				minY = Math.Min(endpoint.Y, minY);
				maxY = Math.Max(endpoint.Y, maxY);

				if (first)
					path.MoveTo(endpoint);
				else
					path.LineTo(endpoint);

				first = false;
			}
		}

		System.Diagnostics.Debug.WriteLine($"Drawing poly of {polys.Sum(p => p.Length)} points in ({minLon:0.00} = {minX:0} to {maxLon:0.00} = {maxX:0}), ({minLat:0.00} = {maxY:0} to {maxLat:0.00} = {minY:0})");

		canvas.DrawPath(path, paint);
	}
}

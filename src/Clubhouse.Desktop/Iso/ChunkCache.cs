using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Clubhouse.Desktop.Iso;

/// <summary>
/// One thing in a chunked picture: where it lands on the picture, what it looks like now (any change to
/// <see cref="Version"/> redraws the chunks it covers), and its place in the painter's order.
/// </summary>
/// <param name="Flat">Flat things (ground, pitches, roads) are drawn before anything standing, whatever their depth.</param>
internal sealed record ChunkItem(string Key, string Version, Rect Bounds, double Depth, bool Flat = false);

/// <summary>
/// A picture cut into square chunks, each painted into its own bitmap and kept until something in it changes. A chunk
/// paints every item that overlaps it, in the painter's order (flat things first, then by depth), clipped to itself, so
/// the chunks put together are exactly the whole picture; but a change to one item repaints only the chunks it covers,
/// and only chunks in view are painted at all.
/// </summary>
internal sealed class ChunkCache : IDisposable
{
    readonly int _size;
    readonly Dictionary<(int X, int Y), (string Key, RenderTargetBitmap Bitmap)> _chunks = [];
    double _scale;

    /// <param name="size">A chunk's side, in picture units.</param>
    public ChunkCache(int size = 256) => _size = size;

    /// <summary>How many chunks the last <see cref="Render"/> painted afresh, for tests and the frame budget.</summary>
    public int Painted { get; private set; }
    /// <summary>How many chunks the cache holds.</summary>
    public int Count => _chunks.Count;

    /// <summary>Forget every chunk: the look, the size or the scale changed.</summary>
    public void Clear()
    {
        foreach (var c in _chunks.Values) c.Bitmap.Dispose();
        _chunks.Clear();
    }

    public void Dispose() => Clear();

    /// <summary>
    /// Draw the chunks of <paramref name="visible"/> into <paramref name="target"/>, painting those whose items changed
    /// with <paramref name="paint"/>, which draws one item into a context already moved and clipped to its chunk.
    /// </summary>
    public void Render(DrawingContext target, Rect visible, double scale, IReadOnlyList<ChunkItem> items, Action<DrawingContext, ChunkItem> paint)
    {
        Painted = 0;
        if (scale != _scale) { Clear(); _scale = scale; }
        int cx0 = (int)Math.Floor(visible.X / _size), cy0 = (int)Math.Floor(visible.Y / _size);
        int cx1 = (int)Math.Floor((visible.Right - 0.001) / _size), cy1 = (int)Math.Floor((visible.Bottom - 0.001) / _size);
        var ordered = items.OrderBy(i => i.Flat ? 0 : 1).ThenBy(i => i.Flat ? 0 : i.Depth).ToList();
        for (int cy = cy0; cy <= cy1; cy++)
            for (int cx = cx0; cx <= cx1; cx++)
            {
                var area = new Rect(cx * _size, cy * _size, _size, _size);
                var mine = ordered.Where(i => i.Bounds.Intersects(area)).ToList();
                if (mine.Count == 0) continue;
                string key = string.Join("|", mine.Select(i => i.Key + ":" + i.Version));
                if (!_chunks.TryGetValue((cx, cy), out var chunk) || chunk.Key != key)
                {
                    chunk.Bitmap?.Dispose();
                    var px = new PixelSize((int)Math.Ceiling(_size * scale), (int)Math.Ceiling(_size * scale));
                    var bmp = new RenderTargetBitmap(px, new Vector(96 * scale, 96 * scale));
                    using (var ctx = bmp.CreateDrawingContext())
                    using (ctx.PushClip(new Rect(0, 0, _size, _size)))
                    using (ctx.PushTransform(Matrix.CreateTranslation(-area.X, -area.Y)))
                        foreach (var item in mine) paint(ctx, item);
                    _chunks[(cx, cy)] = chunk = (key, bmp);
                    Painted++;
                }
                target.DrawImage(chunk.Bitmap, area);
            }
    }
}

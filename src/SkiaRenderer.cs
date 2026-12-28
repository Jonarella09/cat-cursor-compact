using System;
using System.IO;
using SkiaSharp;

// One instance per worker. Draw returns a borrowed view valid until the next Draw or Dispose.
// Input is an op11 stream in user coordinates. Alpha values are doubles in [0,1].
public sealed class SkiaRenderer : IDisposable
{
    private readonly uint[] backdrop = new uint[240*240];
    private readonly SKPaint paint = new() { IsAntialias = true };
    private readonly SKPath path = new();
    private readonly SKBitmap bitmap = new(240, 240, SKColorType.Rgba8888, SKAlphaType.Premul);
    private readonly SKCanvas canvas;
    public SkiaRenderer() => canvas = new(bitmap);
    public void Dispose() { canvas.Dispose(); bitmap.Dispose(); paint.Dispose(); path.Dispose(); }

    // Bank 16 uses the initial reach pose's inclusive bounds to anchor its stretched pose.
    public (int Left, int Top, int Right, int Bottom) FirstBounds { get; private set; }
    private unsafe (int, int, int, int) Bounds()
    {
        var pixels = new ReadOnlySpan<uint>((void*)bitmap.GetPixels(), 240*240);
        int left = 240, top = 240, right = -1, bottom = -1;
        for (int y = 0, start = 0; y < 240; y++, start += 240)
        {
            int x = 0;
            while (x < 240 && pixels[start+x] == 0) x++;
            if (x == 240) continue;
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            bottom = y;
            x = 239;
            while (x > right && pixels[start+x] == 0) x--;
            right = Math.Max(right, x);
        }
        return (left, top, right, bottom);
    }

    private void Reset()
    {
        canvas.RestoreToCount(1);
        canvas.ResetMatrix();
        canvas.Clear(SKColors.Transparent);
        canvas.Save();
        path.Rewind();
    }

    // The fast RGBA source-over path in this version of Skia approximates
    // division by 255. Preserve the original canvas's rounded multiplication.
    private unsafe void DrawTranslucent()
    {
        var pixels = new Span<uint>((void*)bitmap.GetPixels(), 240*240);
        pixels.CopyTo(backdrop);
        pixels.Clear();
        canvas.DrawPath(path, paint);
        for (int i = 0; i < pixels.Length; i++)
        {
            uint source = pixels[i], dest = backdrop[i];
            if (source == 0) { pixels[i] = dest; continue; }
            if (dest == 0) continue;
            uint inverse = 255 - (source >> 24);
            uint rb = (dest & 0x00ff00ff) * inverse + 0x00800080;
            uint ag = ((dest >> 8) & 0x00ff00ff) * inverse + 0x00800080;
            rb += (rb >> 8) & 0x00ff00ff;
            ag += (ag >> 8) & 0x00ff00ff;
            pixels[i] = source + ((rb >> 8) & 0x00ff00ff) + (ag & 0xff00ff00);
        }
    }

    public unsafe ReadOnlySpan<uint> Draw(ReadOnlySpan<double> ops)
    {
        Reset();
        FirstBounds = (240, 240, -1, -1);
        bool shadowOnly = true;
        int i = 0;
        while (i < ops.Length)
        {
            int code = (int)ops[i++];
            switch (code)
            {
                case 1: canvas.Save(); break;
                case 2: canvas.Restore(); break;
                case 3:
                    var matrix = new SKMatrix((float)ops[i], (float)ops[i+2], (float)ops[i+4],
                                              (float)ops[i+1], (float)ops[i+3], (float)ops[i+5],
                                              0f, 0f, 1f);
                    canvas.Concat(matrix);
                    i += 6;
                    break;
                case 4: path.Rewind(); break;
                case 5: path.MoveTo((float)ops[i], (float)ops[i+1]); i += 2; break;
                case 6: path.LineTo((float)ops[i], (float)ops[i+1]); i += 2; break;
                case 7:
                    path.QuadTo((float)ops[i], (float)ops[i+1], (float)ops[i+2], (float)ops[i+3]);
                    i += 4;
                    break;
                case 8:
                    path.CubicTo((float)ops[i], (float)ops[i+1], (float)ops[i+2], (float)ops[i+3], (float)ops[i+4], (float)ops[i+5]);
                    i += 6;
                    break;
                case 9: path.Close(); break;
                case 10:
                    float x = (float)ops[i], y = (float)ops[i+1], r = (float)ops[i+2];
                    double sweep = ops[i+4] - ops[i+3];
                    if (sweep >= Math.PI * 2 - 1e-7) path.AddCircle(x, y, r);
                    else
                    {
                        if (sweep < 0) sweep = sweep % (Math.PI * 2) + Math.PI * 2;
                        // Preserve Canvas's single-precision angle normalisation before Skia.
                        float start = (float)ops[i+3], end = (float)ops[i+4];
                        if (start < 0) { start += 2*MathF.PI; end += 2*MathF.PI; }
                        float degrees = start / MathF.PI * 180f;
                        float extent = (end - start) / MathF.PI * 180f;
                        if (extent < 0) extent = (float)(sweep*180/Math.PI);
                        path.ArcTo(new SKRect(x-r, y-r, x+r, y+r), degrees, extent, path.IsEmpty);
                    }
                    i += 5;
                    break;
                case 11: canvas.ClipPath(path, SKClipOperation.Intersect, true); break;
                case 12: case 13:
                    uint rgb = (uint)ops[i++];
                    int css = (int)(255 * (float)ops[i++]);
                    uint alpha = (uint)(css * (float)ops[i++]);
                    paint.Color = new SKColor(rgb | (alpha << 24));
                    paint.Style = code == 13 ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
                    if (code == 13)
                    {
                        paint.StrokeWidth = (float)ops[i++];
                        paint.StrokeCap = ops[i++] == 1 ? SKStrokeCap.Round : SKStrokeCap.Butt;
                        paint.StrokeJoin = ops[i++] == 1 ? SKStrokeJoin.Round : SKStrokeJoin.Miter;
                    }
                    // The scene starts with translucent black shadows on a clear surface.
                    // DstOver is equivalent on black and preserves rounded 8-bit compositing.
                    shadowOnly &= rgb == 0 && alpha <= 5;
                    paint.BlendMode = shadowOnly ? SKBlendMode.DstOver : SKBlendMode.SrcOver;
                    if (!shadowOnly && alpha is > 0 and < 255 && (code == 12 || paint.StrokeWidth * MathF.Abs(canvas.TotalMatrix.ScaleX) > 1f)) DrawTranslucent();
                    else canvas.DrawPath(path, paint);
                    break;
                case 14: FirstBounds = Bounds(); Reset(); shadowOnly = true; break;
                default: throw new InvalidDataException($"Unknown op11 code {code} at {i-1}");
            }
        }
        return new ReadOnlySpan<uint>((void*)bitmap.GetPixels(), 240*240);
    }
}

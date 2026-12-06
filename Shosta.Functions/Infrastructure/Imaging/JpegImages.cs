using SkiaSharp;

namespace Shosta.Functions.Infrastructure.Imaging;

/// <summary>
/// Re-encodes uploaded images (JPEG, PNG, WebP, GIF, BMP...) as sRGB JPEG for the site, with SkiaSharp.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The EXIF orientation of the upload is applied to the pixels: a phone photo is stored upright, since the JPEG
/// written has no metadata left to turn it.</item>
/// <item>The colours are converted to sRGB, the colour space browsers assume for an image without a profile: a
/// Display P3 or Adobe RGB photo keeps its colours.</item>
/// <item>Transparent pixels are flattened on white, since JPEG has no transparency.</item>
/// <item>Images above <see cref="MaxPixels"/> are refused before they're decoded, so that one upload can't exhaust
/// the memory of the Function.</item>
/// </list>
/// </remarks>
public static class JpegImages
{
    /// <summary>JPEG quality of every image written for the site.</summary>
    private const int Quality = 90;

    /// <summary>
    /// Largest image accepted, in pixels (50 megapixels, e.g. 8660x5770): about 200 MB once decoded, twice that while
    /// it's drawn on its white background.
    /// </summary>
    public const long MaxPixels = 50_000_000;

    /// <summary>
    /// Re-encodes an image as JPEG, upright, at its own size.
    /// </summary>
    /// <param name="source">The uploaded image.</param>
    /// <param name="cancellationToken">Cancellation token, checked before and after the decoding.</param>
    /// <returns>A new stream, positioned at its start, that the caller disposes.</returns>
    /// <exception cref="InvalidDataException">The upload isn't an image that can be read, or it's too large.</exception>
    public static MemoryStream ToJpeg(Stream source, CancellationToken cancellationToken = default)
    {
        using var decoded = Decode(source, cancellationToken);

        // An opaque, upright image is encoded as it is decoded, without a copy on a white background.
        if (decoded.Origin == SKEncodedOrigin.TopLeft && decoded.Bitmap.AlphaType == SKAlphaType.Opaque)
        {
            return Encode(decoded.Bitmap);
        }

        using var target = CreateWhiteCanvasBitmap(decoded.Width, decoded.Height, out var canvas);
        using (canvas)
        {
            DrawUpright(canvas, decoded, SKRect.Create(decoded.Width, decoded.Height), SKSamplingOptions.Default);
        }

        return Encode(target);
    }

    /// <summary>
    /// Fits a whole image, upright, in a white square and encodes it as JPEG. The image is scaled to touch two opposite
    /// sides of the square and centred: a wide or tall image gets white margins, it's never cropped.
    /// </summary>
    /// <param name="source">The uploaded image.</param>
    /// <param name="size">Side of the square, in pixels.</param>
    /// <param name="cancellationToken">Cancellation token, checked before and after the decoding.</param>
    /// <returns>A new stream, positioned at its start, that the caller disposes.</returns>
    /// <exception cref="InvalidDataException">The upload isn't an image that can be read, or it's too large.</exception>
    public static MemoryStream FitInWhiteSquare(Stream source, int size, CancellationToken cancellationToken = default)
    {
        using var decoded = Decode(source, cancellationToken);

        var scale = Math.Min((float)size / decoded.Width, (float)size / decoded.Height);
        var width = decoded.Width * scale;
        var height = decoded.Height * scale;
        var target = SKRect.Create((size - width) / 2, (size - height) / 2, width, height);

        using var square = CreateWhiteCanvasBitmap(size, size, out var canvas);
        using (canvas)
        {
            DrawUpright(canvas, decoded, target, new SKSamplingOptions(SKCubicResampler.Mitchell));
        }

        return Encode(square);
    }

    /// <summary>
    /// Decodes an image in sRGB, after checking its size, and reads its EXIF orientation.
    /// </summary>
    private static DecodedImage Decode(Stream source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        source.Position = 0;
        // Copied, so that the codec never owns (and disposes) the stream of the caller.
        using var data = SKData.Create(source)
                         ?? throw new InvalidDataException("The uploaded file is empty.");
        using var codec = SKCodec.Create(data)
                          ?? throw new InvalidDataException("The uploaded file is not an image that can be read.");

        var info = codec.Info;
        if ((long)info.Width * info.Height > MaxPixels)
        {
            throw new InvalidDataException(
                $"The image is too large ({info.Width}x{info.Height} pixels): the maximum is {MaxPixels / 1_000_000} megapixels.");
        }

        // The codec converts the pixels to sRGB while it decodes them.
        var bitmap = new SKBitmap(info.WithColorType(SKColorType.Rgba8888).WithColorSpace(SKColorSpace.CreateSrgb()));
        var result = codec.GetPixels(bitmap.Info, bitmap.GetPixels());
        if (result != SKCodecResult.Success)
        {
            bitmap.Dispose();
            throw new InvalidDataException($"The uploaded image could not be decoded ({result}).");
        }

        cancellationToken.ThrowIfCancellationRequested();

        return new DecodedImage(bitmap, codec.EncodedOrigin);
    }

    /// <summary>
    /// Creates an opaque sRGB bitmap filled with white, and a canvas drawing on it that the caller disposes.
    /// </summary>
    private static SKBitmap CreateWhiteCanvasBitmap(int width, int height, out SKCanvas canvas)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque,
                                                  SKColorSpace.CreateSrgb()));
        canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        return bitmap;
    }

    /// <summary>
    /// Draws a decoded image upright (its EXIF orientation applied) in a rectangle of the canvas.
    /// </summary>
    private static void DrawUpright(SKCanvas canvas, DecodedImage decoded, SKRect target, SKSamplingOptions sampling)
    {
        using var image = SKImage.FromBitmap(decoded.Bitmap);

        canvas.Save();
        canvas.Translate(target.Left, target.Top);
        canvas.Scale(target.Width / decoded.Width, target.Height / decoded.Height);
        canvas.Concat(OrientationMatrix(decoded.Origin, decoded.Bitmap.Width, decoded.Bitmap.Height));
        canvas.DrawImage(image, 0, 0, sampling);
        canvas.Restore();
    }

    /// <summary>
    /// Matrix that maps the stored pixels (<paramref name="w"/> x <paramref name="h"/>) to the upright image.
    /// </summary>
    private static SKMatrix OrientationMatrix(SKEncodedOrigin origin, int w, int h) => origin switch
    {
        // Mirrored horizontally.
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        // Turned 180°.
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        // Mirrored vertically.
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        // Transposed.
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        // To turn 90° clockwise (portrait photo of a phone).
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
        // Transverse.
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
        // To turn 90° counter-clockwise.
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity,
    };

    private static MemoryStream Encode(SKBitmap image)
    {
        var output = new MemoryStream();
        if (!image.Encode(output, SKEncodedImageFormat.Jpeg, Quality))
        {
            output.Dispose();
            throw new InvalidOperationException("The image could not be encoded as JPEG.");
        }

        output.Position = 0;
        return output;
    }

    /// <summary>
    /// A decoded image in sRGB, and the orientation given by its EXIF data.
    /// </summary>
    private sealed record DecodedImage(SKBitmap Bitmap, SKEncodedOrigin Origin) : IDisposable
    {
        /// <summary>Whether the upright image is turned a quarter, i.e. its width is the stored height.</summary>
        private bool IsQuarterTurned => Origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
                                                or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

        /// <summary>Width of the upright image.</summary>
        public int Width => IsQuarterTurned ? Bitmap.Height : Bitmap.Width;

        /// <summary>Height of the upright image.</summary>
        public int Height => IsQuarterTurned ? Bitmap.Width : Bitmap.Height;

        public void Dispose() => Bitmap.Dispose();
    }
}

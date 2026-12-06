using SkiaSharp;

namespace Shosta.Functions.Infrastructure.Imaging;

/// <summary>
/// Re-encodes uploaded images (JPEG, PNG, WebP, GIF, BMP...) as JPEG for the site, with SkiaSharp.
/// </summary>
public static class JpegImages
{
    /// <summary>JPEG quality of every image written for the site.</summary>
    private const int Quality = 90;

    /// <summary>
    /// Re-encodes an image as JPEG, at its own size.
    /// </summary>
    /// <param name="source">The uploaded image.</param>
    /// <returns>A new stream, positioned at its start, that the caller disposes.</returns>
    /// <exception cref="InvalidDataException">The upload isn't an image SkiaSharp can read.</exception>
    public static MemoryStream ToJpeg(Stream source)
    {
        using var image = Decode(source);
        using var canvasImage = new SKBitmap(image.Width, image.Height);
        using (var canvas = new SKCanvas(canvasImage))
        using (var original = SKImage.FromBitmap(image))
        {
            // JPEG has no transparency: transparent pixels are flattened on white, not black.
            canvas.Clear(SKColors.White);
            canvas.DrawImage(original, 0, 0, SKSamplingOptions.Default);
        }

        return Encode(canvasImage);
    }

    /// <summary>
    /// Fits a whole image in a white square and encodes it as JPEG. The image is scaled to touch two opposite sides of
    /// the square and centred: a wide or tall image gets white margins, it's never cropped.
    /// </summary>
    /// <param name="source">The uploaded image.</param>
    /// <param name="size">Side of the square, in pixels.</param>
    /// <returns>A new stream, positioned at its start, that the caller disposes.</returns>
    /// <exception cref="InvalidDataException">The upload isn't an image SkiaSharp can read.</exception>
    public static MemoryStream FitInWhiteSquare(Stream source, int size)
    {
        using var image = Decode(source);

        var scale = Math.Min((float)size / image.Width, (float)size / image.Height);
        var width = image.Width * scale;
        var height = image.Height * scale;
        var target = SKRect.Create((size - width) / 2, (size - height) / 2, width, height);

        using var square = new SKBitmap(size, size);
        using (var canvas = new SKCanvas(square))
        using (var scaled = SKImage.FromBitmap(image))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawImage(scaled, target, new SKSamplingOptions(SKCubicResampler.Mitchell));
        }

        return Encode(square);
    }

    private static SKBitmap Decode(Stream source)
    {
        source.Position = 0;
        return SKBitmap.Decode(source)
               ?? throw new InvalidDataException("The uploaded file is not an image that can be read.");
    }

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
}

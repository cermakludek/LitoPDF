using System;
using System.IO;
using SkiaSharp;

namespace LitoPDF.Infrastructure;

public sealed class Image : IDisposable
{
    internal SKImage SkImage { get; }

    private Image(SKImage image)
    {
        SkImage = image;
    }

    // SKImage.FromEncodedData returns null when the data is not an image it can decode
    private static SKImage Decoded(SKImage? image)
    {
        return image ?? throw new ArgumentException(
            "Cannot decode the provided image. Please make sure that it is a valid image file in a supported format (e.g. PNG, JPEG, WEBP).");
    }

    public void Dispose()
    {
        SkImage.Dispose();
    }

    public static Image FromBinaryData(byte[] imageBytes)
    {
        var skImage = Decoded(SKImage.FromEncodedData(imageBytes));
        var createdImage = new Image(skImage);
        return createdImage;
    }

    public static Image FromFile(string filePath)
    {
        var skImage = Decoded(SKImage.FromEncodedData(filePath));
        var createdImage = new Image(skImage);
        return createdImage;
    }

    public static Image FromStream(Stream stream)
    {
        var skImage = Decoded(SKImage.FromEncodedData(stream));
        var createdImage = new Image(skImage);
        return createdImage;
    }
}

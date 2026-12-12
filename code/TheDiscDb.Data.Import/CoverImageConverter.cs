namespace TheDiscDb.Data.Import;

using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Fantastic.FileSystem;
using ImageMagick;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;

public static class CoverImageConverter
{
    public static async Task Normalize(IFileSystem fileSystem, string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] original = await fileSystem.File.ReadAllBytes(path, cancellationToken);
        byte[]? converted = null;
        try
        {
            using var input = new MemoryStream(original);
            using var image = await Image.LoadAsync(input, cancellationToken);
            if (image.Metadata.DecodedImageFormat != JpegFormat.Instance)
            {
                image.Mutate(context => context.AutoOrient().BackgroundColor(Color.White));
                using var output = new MemoryStream();
                await image.SaveAsJpegAsync(output, new JpegEncoder { Quality = 90 }, cancellationToken);
                converted = output.ToArray();
            }
        }
        catch (UnknownImageFormatException) when (IsAvif(original))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var image = new MagickImage(original, new MagickReadSettings
                {
                    Format = MagickFormat.Avif,
                    FrameIndex = 0,
                    FrameCount = 1
                });
                image.AutoOrient();
                image.BackgroundColor = MagickColors.White;
                image.Alpha(AlphaAction.Remove);
                image.Quality = 90;
                converted = image.ToByteArray(MagickFormat.Jpeg);
            }
            catch (MagickException exception)
            {
                throw new InvalidDataException(
                    $"AVIF cover image '{path}' is invalid and could not be converted to JPEG. Replace it with a valid image.", exception);
            }
        }
        catch (UnknownImageFormatException exception)
        {
            throw new InvalidDataException(
                $"Cover image '{path}' uses an unsupported format. Replace it with a valid JPEG, PNG, WebP, or AVIF image.", exception);
        }
        catch (InvalidImageContentException exception)
        {
            throw new InvalidDataException(
                $"Cover image '{path}' is invalid and could not be converted to JPEG. Replace it with a valid JPEG, PNG, WebP, or AVIF image.", exception);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (converted != null)
        {
            await fileSystem.File.WriteAllBytes(path, converted, cancellationToken);
        }
    }

    private static bool IsAvif(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 16 || !bytes.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            return false;
        }

        ulong boxSize = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        int headerSize = 8;
        if (boxSize == 1)
        {
            if (bytes.Length < 24)
            {
                return false;
            }
            boxSize = BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(8, 8));
            headerSize = 16;
        }
        else if (boxSize == 0)
        {
            boxSize = (ulong)bytes.Length;
        }

        if (boxSize < (ulong)(headerSize + 8) || boxSize > (ulong)bytes.Length)
        {
            return false;
        }

        // The major brand is followed by a minor version, then compatible brands.
        for (int offset = headerSize; offset <= (int)boxSize - 4; offset += 4)
        {
            if (offset == headerSize + 4)
            {
                continue;
            }
            var brand = bytes.Slice(offset, 4);
            if (brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8))
            {
                return true;
            }
        }

        return false;
    }
}
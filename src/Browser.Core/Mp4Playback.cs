using System.Buffers.Binary;
using System.Text;

namespace Browser.Core;

// Conservative check for copying a standard MP4 without loading the media engine.
internal static class Mp4Playback
{
    private readonly record struct Box(string Type, long Start, long End);

    public static bool CanKeep(string path)
    {
        using var file = File.OpenRead(path);
        var top = Boxes(file, 0, file.Length).ToArray();
        if (top.FirstOrDefault() is not { Type: "ftyp" } format || format.End - format.Start < 8
            || !top.Any(box => box.Type == "mdat" && box.End > box.Start)
            || top.FirstOrDefault(box => box.Type == "moov") is not { Type: "moov" } movie) return false;
        var brand = ReadFourCc(file, format.Start);
        if (!brand.StartsWith("iso", StringComparison.Ordinal) && brand is not ("mp41" or "mp42" or "avc1" or "M4V ")) return false;

        var video = false;
        Span<byte> entryCount = stackalloc byte[4];
        foreach (var track in Boxes(file, movie.Start, movie.End).Where(box => box.Type == "trak"))
        {
            var sampleTable = Child(file, Child(file, Child(file, Child(file, track, "mdia"), "minf"), "stbl"), "stsd");
            if (sampleTable.End - sampleTable.Start < 16) return false;
            file.Position = sampleTable.Start + 4;
            file.ReadExactly(entryCount);
            if (BinaryPrimitives.ReadUInt32BigEndian(entryCount) != 1) return false;
            var sample = Boxes(file, sampleTable.Start + 8, sampleTable.End).FirstOrDefault();
            var headerSize = sample.Type == "avc1" ? 78 : 28;
            if (sample.End - sample.Start < headerSize) return false;
            var config = Boxes(file, sample.Start + headerSize, sample.End);
            if (sample.Type == "avc1" && IsAvc(file, config.FirstOrDefault(box => box.Type == "avcC"))) video = true;
            else if (sample.Type != "mp4a" || !IsAac(file, config.FirstOrDefault(box => box.Type == "esds"))) return false;
        }
        return video;
    }

    private static bool IsAvc(Stream file, Box box)
    {
        if (box.End - box.Start < 7) return false;
        file.Position = box.Start;
        return file.ReadByte() == 1 && file.ReadByte() is 66 or 77 or 100;
    }

    private static bool IsAac(Stream file, Box box)
    {
        var length = box.End - box.Start;
        if (length is < 12 or > 4096) return false;
        Span<byte> data = stackalloc byte[(int)length];
        file.Position = box.Start;
        file.ReadExactly(data);
        var es = Descriptor(data[4..], 3);
        if (es.Length < 3 || (es[2] & 0xe0) != 0) return false;
        var decoder = Descriptor(es[3..], 4);
        if (decoder.Length < 13 || decoder[0] != 0x40 || (decoder[1] >> 2) != 5) return false;
        var config = Descriptor(decoder[13..], 5);
        return config.Length >= 2 && config[0] >> 3 == 2 && ((config[1] >> 3) & 15) is 1 or 2;
    }

    private static ReadOnlySpan<byte> Descriptor(ReadOnlySpan<byte> data, byte tag)
    {
        if (data.IsEmpty || data[0] != tag) return [];
        var size = 0;
        for (var i = 1; i <= 4 && i < data.Length; i++)
        {
            size = (size << 7) | (data[i] & 0x7f);
            if ((data[i] & 0x80) == 0)
                return size <= data.Length - i - 1 ? data.Slice(i + 1, size) : [];
        }
        return [];
    }

    private static Box Child(Stream file, Box parent, string type) =>
        Boxes(file, parent.Start, parent.End).FirstOrDefault(box => box.Type == type);

    private static string ReadFourCc(Stream file, long offset)
    {
        Span<byte> bytes = stackalloc byte[4];
        file.Position = offset;
        file.ReadExactly(bytes);
        return Encoding.ASCII.GetString(bytes);
    }

    private static IEnumerable<Box> Boxes(Stream file, long start, long end)
    {
        var header = new byte[8];
        for (var count = 0; end - start >= 8 && count < 1024; count++)
        {
            file.Position = start;
            file.ReadExactly(header);
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var type = Encoding.ASCII.GetString(header.AsSpan(4));
            var headerSize = 8;
            if (size == 1)
            {
                if (end - start < 16) yield break;
                file.ReadExactly(header);
                size = BinaryPrimitives.ReadInt64BigEndian(header);
                headerSize = 16;
            }
            else if (size == 0) size = end - start;
            if (size < headerSize || size > end - start) yield break;
            yield return new(type, start + headerSize, start + size);
            start += size;
        }
    }
}

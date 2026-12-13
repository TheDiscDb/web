using System;
namespace MakeMkv;

public class HashInfoLogLine : LogLine
{
    public const string LinePrefix = "HSH";

    public HashInfoLogLine() : base(LinePrefix)
    {
    }

    public int Index { get; set; }
    public string? Name { get; set; }
    public DateTime CreationTime { get; set; }
    public long Size { get; set; }

    public static HashInfoLogLine Parse(string line)
    {
        var fields = ReadFields(line, LinePrefix);

        var result = new HashInfoLogLine
        {
            OriginalLine = line,
            Index = fields.TryParseInt(),
            Name = fields.GetString(),
            CreationTime = fields.TryParseDateTime(),
            Size = fields.TryParseLong()
        };

        return result;
    }

    public override string ToString()
    {
        return $"{LinePrefix}:{Index},{Name},{CreationTime},{Size}";
    }
}

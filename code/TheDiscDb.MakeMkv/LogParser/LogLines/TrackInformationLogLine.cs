namespace MakeMkv
{
    public class TrackInformationLogLine : LogLine
    {
        //TINFO:0,10,0,"31.0 GB"
        public TrackInformationLogLine() : base("TINFO")
        {
        }

        public int Index { get; set; }
        public int Code { get; set; }
        public int SubCode { get; set; }
        public string? Message { get; set; }

        public static TrackInformationLogLine Parse(string line)
        {
            var fields = ReadFields(line, "TINFO");

            return new TrackInformationLogLine
            {
                Index = fields.TryParseInt(),
                Code = fields.TryParseInt(),
                SubCode = fields.TryParseInt(),
                Message = fields.GetString(),
                OriginalLine = line
            };
        }
    }
}

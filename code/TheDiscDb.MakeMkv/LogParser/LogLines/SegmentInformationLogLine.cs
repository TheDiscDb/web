namespace MakeMkv
{
    public class SegmentInformationLogLine : LogLine
    {
        //SINFO:0,0,5,0,"V_MPEG4/ISO/AVC"
        public SegmentInformationLogLine() : base("SINFO")
        {
        }

        public int TrackIndex { get; set; }
        public int SegmentIndex { get; set; }
        public int Code { get; set; }
        public int SubCode { get; set; }
        public string? Message { get; set; }

        public static SegmentInformationLogLine Parse(string line)
        {
            var fields = ReadFields(line, "SINFO");

            return new SegmentInformationLogLine
            {
                TrackIndex = fields.TryParseInt(),
                SegmentIndex = fields.TryParseInt(),
                Code = fields.TryParseInt(),
                SubCode = fields.TryParseInt(),
                Message = fields.GetString(),
                OriginalLine = line
            };
        }
    }
}

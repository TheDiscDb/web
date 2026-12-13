namespace MakeMkv
{
    public class SourceInformationLogLine : LogLine
    {
        //CINFO:1,6209,"Blu-ray disc"
        public SourceInformationLogLine() : base("CINFO")
        {
        }

        public int Code { get; set; }
        public int SubCode { get; set; }
        public string? Message { get; set; }

        public static SourceInformationLogLine Parse(string line)
        {
            var fields = ReadFields(line, "CINFO");

            return new SourceInformationLogLine
            {
                Code = fields.TryParseInt(),
                SubCode = fields.TryParseInt(),
                Message = fields.GetString(),
                OriginalLine = line
            };
        }
    }
}

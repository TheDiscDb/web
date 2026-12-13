namespace MakeMkv
{
    public class DriveScanLogLine : LogLine
    {
        //DRV:1,2,999,12,"BD-ROM HL-DT-ST BDDVDRW UH12NS30 1.03","MR SELFRIDGE SEASON 2 DISC 1","E:"
        public DriveScanLogLine() : base("DRV")
        {
        }

        public int Index { get; set; }
        public bool Visible { get; set; }
        public bool Enabled { get; set; }
        public string? Flags { get; set; }
        public string? DriveName { get; set; }
        public string? DiscName { get; set; }
        public string? DriveLetter { get; set; }

        public static DriveScanLogLine Parse(string line)
        {
            var fields = ReadFields(line, "DRV");

            return new DriveScanLogLine
            {
                Index = fields.TryParseInt(),
                Visible = fields.TryParseBoolean(),
                Enabled = fields.TryParseBoolean(),
                Flags = fields.GetString(),
                DriveName = fields.GetString(),
                DiscName = fields.GetString(),
                DriveLetter = fields.GetString(),
                OriginalLine = line
            };
        }
    }
}

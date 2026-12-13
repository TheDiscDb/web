namespace MakeMkv
{
    using System;

    [System.Diagnostics.DebuggerDisplay("{OriginalLine}")]
    public abstract class LogLine
    {
        public string? OriginalLine { get; protected set; }

        public LogLine(string prefix)
        {
            this.Prefix = prefix;
        }

        public string? Prefix { get; set; }

        public bool Matches(string prefix)
        {
            if (string.IsNullOrEmpty(prefix))
            {
                return false;
            }

            return this.Prefix != null && this.Prefix.Equals(prefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Returns a quote-aware enumerator over the comma-separated fields that follow "<paramref name="prefix"/>:".
        /// </summary>
        protected static CsvEnumerator ReadFields(string line, string prefix)
        {
            int start = Math.Min(line.Length, prefix.Length + 1);
            return new CsvEnumerator(line[start..]);
        }
    }
}

namespace TheDiscDb
{
    using System.Text;

    public static class StringExtensions
    {
        const char Dash = '-';

        public static string Slugify(this string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            StringBuilder s = new();

            foreach (char c in value)
            {
                if (c == Dash || char.IsWhiteSpace(c))
                {
                    if (s.Length > 0 && s[^1] != Dash)
                    {
                        s.Append(Dash);
                    }
                }
                else if (char.IsLetterOrDigit(c))
                {
                    s.Append(char.ToLower(c));
                }
                else if (c == '&')
                {
                    s.Append("and");
                }
            }

            return s.ToString().TrimEnd(Dash);
        }
    }
}

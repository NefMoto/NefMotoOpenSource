using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Shared
{
    public static class TextFile
    {
        static readonly Encoding Utf8Strict = new UTF8Encoding(false, true);
        static readonly Encoding Latin1 = Encoding.GetEncoding(28591);

        public static string Decode(byte[] b)
        {
            int i = b.Length >= 3 && b[0] == 0xef && b[1] == 0xbb && b[2] == 0xbf ? 3 : 0;
            try { return Utf8Strict.GetString(b, i, b.Length - i); }
            catch (DecoderFallbackException) { return Latin1.GetString(b, i, b.Length - i); }
        }

        public static string[] ReadAllLines(string path)
        {
            var lines = new List<string>();
            using (var sr = new StringReader(Decode(File.ReadAllBytes(path))))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    lines.Add(line);
                }
            }
            return lines.ToArray();
        }
    }
}

// vi: set sw=4 ts=8 expandtab:

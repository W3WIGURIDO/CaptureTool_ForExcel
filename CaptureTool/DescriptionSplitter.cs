using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CaptureTool
{
    /// <summary>区切り文字も保持する説明分解。全候補の連結結果は元の文字列と同じ。</summary>
    internal static class DescriptionSplitter
    {
        private static readonly Regex LineBreaks = new Regex(@"\r\n|\r|\n", RegexOptions.CultureInvariant);
        private static readonly Regex BlankLines = new Regex(
            @"(?:\r\n|\r|\n)[ \t　]*(?:\r\n|\r|\n)(?:[ \t　]*(?:\r\n|\r|\n))*",
            RegexOptions.CultureInvariant);
        private static readonly Regex Numbers = new Regex(
            @"(?m)^[ \t　]*(?:[0-9０-９]+[\.．\)）、]|[（(][0-9０-９]+[)）]|[①-⑳])",
            RegexOptions.CultureInvariant);
        private static readonly Regex Bullets = new Regex(
            @"(?m)^[ \t　]*[・●■○]", RegexOptions.CultureInvariant);

        public static List<string> Split(string text, int mode)
        {
            text = text ?? "";
            if (text.Length == 0) return new List<string>();
            switch (mode)
            {
                case 0: return SplitAfterMatches(text, LineBreaks.Matches(text));
                case 1: return SplitBeforeMarkers(text, Numbers.Matches(text));
                case 2: return SplitBeforeMarkers(text, Bullets.Matches(text));
                case 3: return SplitAfterMatches(text, BlankLines.Matches(text));
                default: return new List<string> { text };
            }
        }

        public static List<string> SplitByDelimiter(string text, string delimiter)
        {
            text = text ?? "";
            if (text.Length == 0) return new List<string>();
            if (string.IsNullOrEmpty(delimiter)) return new List<string> { text };
            var values = new List<string>();
            int start = 0, index;
            while ((index = text.IndexOf(delimiter, start, StringComparison.Ordinal)) >= 0)
            {
                int end = index + delimiter.Length;
                values.Add(text.Substring(start, end - start));
                start = end;
            }
            if (start < text.Length) values.Add(text.Substring(start));
            return CombineWhitespace(values);
        }

        private static List<string> SplitAfterMatches(string text, MatchCollection matches)
        {
            var values = new List<string>();
            int start = 0;
            foreach (Match m in matches)
            {
                int end = m.Index + m.Length;
                if (end <= start) continue;
                values.Add(text.Substring(start, end - start));
                start = end;
            }
            if (start < text.Length) values.Add(text.Substring(start));
            return CombineWhitespace(values);
        }

        private static List<string> SplitBeforeMarkers(string text, MatchCollection matches)
        {
            // 先頭の番号より前の文章は1件目に含める。
            if (matches.Count < 2) return new List<string> { text };
            var values = new List<string>();
            int start = 0;
            foreach (Match m in matches.Cast<Match>().Skip(1))
            {
                if (m.Index <= start) continue;
                values.Add(text.Substring(start, m.Index - start));
                start = m.Index;
            }
            if (start < text.Length) values.Add(text.Substring(start));
            return CombineWhitespace(values);
        }

        private static List<string> CombineWhitespace(List<string> values)
        {
            var result = new List<string>();
            var prefix = new StringBuilder();
            foreach (string value in values)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    if (result.Count > 0) result[result.Count - 1] += value;
                    else prefix.Append(value);
                }
                else
                {
                    result.Add(prefix.ToString() + value);
                    prefix.Clear();
                }
            }
            if (prefix.Length > 0)
            {
                if (result.Count == 0) result.Add(prefix.ToString());
                else result[result.Count - 1] += prefix.ToString();
            }
            return result;
        }
    }
}

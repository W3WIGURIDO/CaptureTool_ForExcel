using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace CaptureTool
{
    internal sealed class SpecificationOptions
    {
        public string SheetName;
        public int StartRow;
        public int EndRow;
        public string NameColumn;
        public string NumberColumns;
        public string DescriptionColumn;
        public string NumberSeparator;
        public SpecificationOptions Clone() { return (SpecificationOptions)MemberwiseClone(); }
    }

    internal sealed class SpecificationItem
    {
        public int Row;
        public string Name;
        public string Number;
        public string Key;
        public string Description;
        public string Display
        {
            get { return string.Format("{0}  {1}  [行 {2}]",
                string.IsNullOrEmpty(Number) ? "番号未設定" : Number, Name, Row); }
        }
    }

    internal sealed class SpecificationResult
    {
        public List<SpecificationItem> Items = new List<SpecificationItem>();
        public int MissingNumber;
        public int UnsupportedNumberFormats;
        public int MissingFormulaValues;
    }

    /// <summary>
    /// 試験仕様書専用の読み取り器。xlsxを読み取り専用で開き、
    /// 対象シートのセル値だけを取得する。キャプチャ先のClosedXMLブックは触らない。
    /// </summary>
    internal static class SpecificationReader
    {
        private static readonly Regex NumberPattern = new Regex(
            @"(?<![0-9-])[0-9]+(?:-[0-9]+){2,}(?![0-9-])",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        private static readonly Regex AddressPattern = new Regex(
            @"^\$?([A-Za-z]{1,3})\$?([0-9]{1,7})$", RegexOptions.CultureInvariant);
        private static readonly Regex ExcelEscapePattern = new Regex(@"_x([0-9A-Fa-f]{4})_",
            RegexOptions.CultureInvariant);
        private const long MaxXmlBytes = 128L * 1024 * 1024;

        public static string NormalizeNumber(string value)
        {
            if (value == null) return string.Empty;
            var b = new StringBuilder();
            foreach (char c in value.Trim())
            {
                if (c >= '０' && c <= '９') b.Append((char)('0' + c - '０'));
                else if (c == '－' || c == '‐' || c == '‑' || c == '–' || c == '−') b.Append('-');
                else if (!char.IsWhiteSpace(c)) b.Append(c);
            }
            return b.ToString();
        }

        public static List<string> FindNumbers(string sheetName)
        {
            var b = new StringBuilder();
            foreach (char c in sheetName ?? "")
            {
                if (c >= '０' && c <= '９') b.Append((char)('0' + c - '０'));
                else if (c == '－' || c == '‐' || c == '‑' || c == '–' || c == '−') b.Append('-');
                else b.Append(c);
            }
            return NumberPattern.Matches(b.ToString()).Cast<Match>()
                .Select(m => m.Value).Distinct(StringComparer.Ordinal).ToList();
        }

        private static string DecodeExcel(string text)
        {
            // 1回だけ置換するため、_x005F_x000A_ はリテラルの _x000A_ になる。
            return ExcelEscapePattern.Replace(text ?? "", m =>
                ((char)int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());
        }

        private static int ColumnNumber(string value)
        {
            string name = (value ?? "").Trim().ToUpperInvariant();
            if (name.Length < 1 || name.Length > 3 || name.Any(c => c < 'A' || c > 'Z'))
                throw new ArgumentException("列は A や AA の形式で指定してください。");
            int n = 0;
            foreach (char c in name) n = checked(n * 26 + c - 'A' + 1);
            if (n > 16384) throw new ArgumentException("列は A～XFD で指定してください。");
            return n;
        }

        private static string ColumnName(int column)
        {
            var s = new StringBuilder();
            while (column > 0) { column--; s.Insert(0, (char)('A' + column % 26)); column /= 26; }
            return s.ToString();
        }

        private static bool TryAddress(string address, out int row, out int col)
        {
            row = 0; col = 0;
            Match m = AddressPattern.Match(address ?? "");
            if (!m.Success || !int.TryParse(m.Groups[2].Value, out row) || row < 1 || row > 1048576)
                return false;
            try { col = ColumnNumber(m.Groups[1].Value); return true; }
            catch (ArgumentException) { return false; }
        }

        private static long CellKey(int row, int col) { return ((long)row << 15) | (uint)col; }

        private static string TextFromRichElement(XElement element)
        {
            if (element == null) return "";
            var result = new StringBuilder();
            foreach (var child in element.Elements())
            {
                if (child.Name.LocalName == "t") result.Append(child.Value);
                else if (child.Name.LocalName == "r")
                    foreach (var t in child.Elements().Where(x => x.Name.LocalName == "t"))
                        result.Append(t.Value);
            }
            return DecodeExcel(result.ToString());
        }

        private sealed class SheetInfo
        {
            public string Name;
            public string Path;
        }

        private sealed class CellValue
        {
            public string Value;
            public int Style;
            public bool Numeric;
            public bool MissingFormulaValue;
        }

        private sealed class MergeRange
        {
            public int R1, R2, C1, C2;
        }

        private sealed class SheetData
        {
            public readonly Dictionary<long, CellValue> Cells = new Dictionary<long, CellValue>();
            public readonly SortedSet<int> Rows = new SortedSet<int>();
            public readonly List<MergeRange> Merges = new List<MergeRange>();

            public CellValue Get(int row, int col)
            {
                CellValue value;
                if (Cells.TryGetValue(CellKey(row, col), out value)) return value;
                foreach (var merge in Merges)
                    if (row >= merge.R1 && row <= merge.R2 && col >= merge.C1 && col <= merge.C2 &&
                        Cells.TryGetValue(CellKey(merge.R1, merge.C1), out value))
                        return value;
                return null;
            }
        }

        private sealed class Package : IDisposable
        {
            private readonly FileStream stream;
            private readonly ZipArchive archive;
            private List<string> strings;
            private Dictionary<int, string> formats;
            private List<int> styleFormats;
            public readonly List<SheetInfo> Sheets = new List<SheetInfo>();

            public Package(string path)
            {
                stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                try
                {
                    archive = new ZipArchive(stream, ZipArchiveMode.Read, false);
                    var book = ReadDocument("xl/workbook.xml");
                    var rels = ReadDocument("xl/_rels/workbook.xml.rels");
                    var targets = rels.Descendants().Where(x => x.Name.LocalName == "Relationship" &&
                        (string)x.Attribute("TargetMode") != "External")
                        .Where(x => ((string)x.Attribute("Type") ?? "").EndsWith("/worksheet", StringComparison.Ordinal))
                        .ToDictionary(x => (string)x.Attribute("Id"), x => (string)x.Attribute("Target"));
                    foreach (var sheet in book.Descendants().Where(x => x.Name.LocalName == "sheet"))
                    {
                        string id = sheet.Attributes().Where(x => x.Name.LocalName == "id").Select(x => x.Value).FirstOrDefault();
                        string target;
                        if (id == null || !targets.TryGetValue(id, out target) || string.IsNullOrEmpty(target)) continue;
                        var baseUri = new Uri("http://xlsx.local/xl/workbook.xml");
                        var pathUri = new Uri(baseUri, target);
                        if (pathUri.Host != "xlsx.local") continue;
                        string entryPath = Uri.UnescapeDataString(pathUri.AbsolutePath.TrimStart('/'));
                        Sheets.Add(new SheetInfo { Name = (string)sheet.Attribute("name") ?? "", Path = entryPath });
                    }
                }
                catch { stream.Dispose(); throw; }
            }

            private ZipArchiveEntry Entry(string name, bool required)
            {
                var entry = archive.GetEntry(name);
                if (entry == null && required) throw new InvalidDataException("Excel内の必要なデータが見つかりません：" + name);
                if (entry != null && entry.Length > MaxXmlBytes)
                    throw new InvalidDataException("Excel内のXMLが大きすぎるため読み込めません：" + name);
                return entry;
            }

            private static XmlReaderSettings XmlSettings()
            {
                return new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                    IgnoreComments = true, IgnoreProcessingInstructions = true };
            }

            private XDocument ReadDocument(string path)
            {
                using (var input = Entry(path, true).Open())
                using (var reader = XmlReader.Create(input, XmlSettings()))
                    return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            }

            private void LoadStrings()
            {
                if (strings != null) return;
                strings = new List<string>();
                var entry = Entry("xl/sharedStrings.xml", false);
                if (entry == null) return;
                using (var input = entry.Open())
                using (var reader = XmlReader.Create(input, XmlSettings()))
                {
                    while (reader.Read())
                    {
                        if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "si") continue;
                        using (var sub = reader.ReadSubtree())
                            strings.Add(TextFromRichElement(XElement.Load(sub, LoadOptions.PreserveWhitespace)));
                    }
                }
            }

            private void LoadStyles()
            {
                if (styleFormats != null) return;
                formats = new Dictionary<int, string>();
                styleFormats = new List<int>();
                var entry = Entry("xl/styles.xml", false);
                if (entry == null) return;
                XDocument document;
                using (var input = entry.Open())
                using (var reader = XmlReader.Create(input, XmlSettings()))
                    document = XDocument.Load(reader);
                foreach (var fmt in document.Descendants().Where(x => x.Name.LocalName == "numFmt"))
                {
                    int id;
                    if (int.TryParse((string)fmt.Attribute("numFmtId"), out id))
                        formats[id] = (string)fmt.Attribute("formatCode") ?? "";
                }
                var cellXfs = document.Descendants().FirstOrDefault(x => x.Name.LocalName == "cellXfs");
                if (cellXfs == null) return;
                foreach (var xf in cellXfs.Elements().Where(x => x.Name.LocalName == "xf"))
                {
                    int id;
                    int.TryParse((string)xf.Attribute("numFmtId"), out id);
                    styleFormats.Add(id);
                }
            }

            public string NumberValue(CellValue cell, out bool unsupported)
            {
                unsupported = false;
                if (cell == null) return "";
                string value = cell.Value ?? "";
                if (!cell.Numeric || value.Length == 0) return value;
                LoadStyles();
                int id = cell.Style >= 0 && cell.Style < styleFormats.Count ? styleFormats[cell.Style] : 0;
                if (id == 0 || id == 1) return value;
                string format;
                if (formats.TryGetValue(id, out format))
                {
                    // 整数ゼロ埋めのみを安全に扱う。その他のExcel書式は値を維持して警告する。
                    string basic = format.Split(';')[0];
                    if (Regex.IsMatch(basic, @"^0+$") &&
                        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number) &&
                        number >= 0 && basic.Length <= 32)
                        return number.ToString(new string('0', basic.Length), CultureInfo.InvariantCulture);
                }
                unsupported = true;
                return value;
            }

            public SheetData ReadSheet(SheetInfo sheet, int endRow, int maxColumn)
            {
                LoadStrings();
                var result = new SheetData();
                using (var input = Entry(sheet.Path, true).Open())
                using (var reader = XmlReader.Create(input, XmlSettings()))
                {
                    while (reader.Read())
                    {
                        if (reader.NodeType != XmlNodeType.Element) continue;
                        if (reader.LocalName == "c")
                        {
                            int row, col;
                            if (!TryAddress(reader.GetAttribute("r"), out row, out col) ||
                                row > endRow || col > maxColumn) continue;
                            string type = reader.GetAttribute("t") ?? "";
                            int style;
                            int.TryParse(reader.GetAttribute("s"), out style);
                            XElement cell;
                            using (var sub = reader.ReadSubtree())
                                cell = XElement.Load(sub, LoadOptions.PreserveWhitespace);
                            var v = cell.Elements().FirstOrDefault(x => x.Name.LocalName == "v");
                            var inline = cell.Elements().FirstOrDefault(x => x.Name.LocalName == "is");
                            bool formula = cell.Elements().Any(x => x.Name.LocalName == "f");
                            string value = v == null ? "" : v.Value;
                            if (type == "s" && value.Length == 0 && !formula) continue;
                            if (type == "s" && value.Length != 0)
                            {
                                int index;
                                if (!int.TryParse(value, out index) || index < 0 || index >= strings.Count)
                                    throw new InvalidDataException("共有文字列の参照が不正です。");
                                value = strings[index];
                            }
                            else if (type == "inlineStr") value = TextFromRichElement(inline);
                            else if (type == "e") value = "";
                            else value = DecodeExcel(value);
                            if (value.Length == 0 && !formula) continue;
                            result.Cells[CellKey(row, col)] = new CellValue {
                                Value = value, Style = style,
                                Numeric = string.IsNullOrEmpty(type) || type == "n",
                                MissingFormulaValue = formula && value.Length == 0
                            };
                            result.Rows.Add(row);
                        }
                        else if (reader.LocalName == "mergeCell")
                        {
                            string[] addresses = (reader.GetAttribute("ref") ?? "").Split(':');
                            int r1, c1, r2, c2;
                            if (addresses.Length == 2 && TryAddress(addresses[0], out r1, out c1) &&
                                TryAddress(addresses[1], out r2, out c2))
                                result.Merges.Add(new MergeRange { R1 = r1, C1 = c1, R2 = r2, C2 = c2 });
                        }
                    }
                }
                return result;
            }

            public void Dispose() { archive.Dispose(); stream.Dispose(); }
        }

        public static string[] GetSheets(string path)
        {
            using (var package = new Package(path)) return package.Sheets.Select(s => s.Name).ToArray();
        }

        public static SpecificationResult Read(string path, SpecificationOptions options)
        {
            if (options == null || string.IsNullOrWhiteSpace(options.SheetName))
                throw new ArgumentException("対象シートを選択してください。");
            if (options.StartRow < 1 || options.StartRow > 1048576 ||
                options.EndRow < 0 || options.EndRow > 1048576 ||
                (options.EndRow > 0 && options.EndRow < options.StartRow))
                throw new ArgumentException("開始行・終了行が不正です。");
            int nameCol = ColumnNumber(options.NameColumn);
            int descCol = ColumnNumber(options.DescriptionColumn);
            var numberNames = (options.NumberColumns ?? "").Split(',')
                .Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
            if (numberNames.Length == 0 || numberNames.Length > 10)
                throw new ArgumentException("試験番号の列を1～10列、カンマ区切りで指定してください。");
            int[] numberCols = numberNames.Select(ColumnNumber).ToArray();
            if (numberCols.Distinct().Count() != numberCols.Length)
                throw new ArgumentException("同じ試験番号列は重複指定できません。");

            using (var package = new Package(path))
            {
                var sheet = package.Sheets.FirstOrDefault(s => s.Name == options.SheetName);
                if (sheet == null) throw new ArgumentException("指定したシートが見つかりません。");
                int end = options.EndRow == 0 ? 1048576 : options.EndRow;
                int maxCol = Math.Max(Math.Max(nameCol, descCol), numberCols.Max());
                SheetData data = package.ReadSheet(sheet, end, maxCol);
                var result = new SpecificationResult();
                foreach (int row in data.Rows.Where(r => r >= options.StartRow))
                {
                    CellValue descriptionCell = data.Get(row, descCol);
                    string description = descriptionCell == null ? "" : descriptionCell.Value;
                    var values = numberCols.Select(c => data.Get(row, c)).ToArray();
                    bool complete = values.All(c => c != null && !string.IsNullOrWhiteSpace(c.Value));
                    if (!complete && string.IsNullOrWhiteSpace(description) &&
                        !(descriptionCell != null && descriptionCell.MissingFormulaValue) &&
                        !values.Any(c => c != null && c.MissingFormulaValue)) continue;
                    CellValue name = data.Get(row, nameCol);
                    bool unsupported = false;
                    string[] parts = values.Select(c => {
                        bool u; string value = package.NumberValue(c, out u);
                        unsupported |= u; return value.Trim();
                    }).ToArray();
                    bool missingFormula = (descriptionCell != null && descriptionCell.MissingFormulaValue) ||
                        values.Any(c => c != null && c.MissingFormulaValue);
                    if (missingFormula) result.MissingFormulaValues++;
                    if (unsupported) result.UnsupportedNumberFormats++;
                    string number = complete ? string.Join(options.NumberSeparator ?? "-", parts) : "";
                    if (!complete) result.MissingNumber++;
                    result.Items.Add(new SpecificationItem {
                        Row = row, Name = name == null ? "" : name.Value,
                        Number = number, Key = complete ? NormalizeNumber(number) : "",
                        Description = description
                    });
                }
                return result;
            }
        }

        private static string Header(string value)
        {
            return new string((value ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray())
                .Replace("№", "番号").Replace("No.", "番号").Replace("Ｎｏ．", "番号");
        }

        public static SpecificationOptions Detect(string path)
        {
            using (var package = new Package(path))
            {
                SpecificationOptions best = null;
                int bestScore = 0;
                foreach (var sheet in package.Sheets)
                {
                    SheetData data = package.ReadSheet(sheet, 100, 50);
                    foreach (int r in data.Rows.Where(row => row <= 100))
                    {
                        int number = 0, name = 0, desc = 0;
                        for (int c = 1; c <= 50; c++)
                        {
                            var value = data.Get(r, c);
                            string h = Header(value == null ? "" : value.Value);
                            if (h.Length == 0 || h.Length > 40) continue;
                            if (number == 0 && (h.Contains("試験番号") || h.Contains("テスト番号"))) number = c;
                            if (name == 0 && (h == "小項目" || h == "試験項目名" || h == "項目名" || h == "試験名")) name = c;
                            if (desc == 0 && (h.Contains("試験項目の説明") || h == "試験内容" || h == "試験項目説明" || h == "説明")) desc = c;
                        }
                        if (number == 0 || name == 0 || desc == 0) continue;
                        int score = 10 + (sheet.Name.Contains("試験") ? 2 : 0);
                        if (score <= bestScore) continue;
                        var merge = data.Merges.FirstOrDefault(x => r >= x.R1 && r <= x.R2 &&
                            number >= x.C1 && number <= x.C2);
                        int endCol = merge == null ? number : Math.Min(number + 9, merge.C2);
                        best = new SpecificationOptions {
                            SheetName = sheet.Name, StartRow = r + 1, EndRow = 0,
                            NameColumn = ColumnName(name),
                            NumberColumns = string.Join(",", Enumerable.Range(number, endCol - number + 1).Select(ColumnName)),
                            DescriptionColumn = ColumnName(desc), NumberSeparator = "-"
                        };
                        bestScore = score;
                    }
                }
                if (best == null)
                    throw new InvalidOperationException("見出しを推定できません。対象シート・列・開始行を手動で指定してください。");
                return best;
            }
        }
    }
}

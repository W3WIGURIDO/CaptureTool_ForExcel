using ClosedXML.Excel;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;

namespace CaptureTool
{
    public class BridgeClosedXML
    {
        private Settings settings;
        private XLWorkbook workbook;
        private IXLWorksheet worksheet;
        private const int MaxRow = 1048576;
        // 年号や長い連番の途中を試験番号と誤認しない。
        private static readonly Regex TestNumberInBookName = new Regex(
            @"(?<![0-9A-Za-z])(?<![0-9]-)[0-9]{1,3}(?:-[0-9]{1,3}){2,}(?![0-9]|-[0-9])",
            RegexOptions.CultureInvariant);

        private static string GetFirstWorksheetName(string fileName)
        {
            string baseName = Path.GetFileNameWithoutExtension(fileName ?? string.Empty);
            Match candidate = TestNumberInBookName.Match(baseName ?? string.Empty);
            // 使える番号がない場合は従来の初期名を維持する。
            return candidate.Success && candidate.Value.Length <= 31
                ? candidate.Value : "エビデンス";
        }
        // シートオブジェクトの存続期間中だけ利用。名前や表示順はキーにしない。
        private readonly Dictionary<IXLWorksheet, int> bottomRowCache = new Dictionary<IXLWorksheet, int>();
        private readonly Dictionary<IXLWorksheet, int> oneShotRows = new Dictionary<IXLWorksheet, int>();
        public bool ModFlag { get; set; } = false;
        public bool AutoSave { get; set; } = true;
        private bool hasSavedFile;
        public bool HasSavedFile => hasSavedFile;
        public bool HasWorkbook => workbook != null;
        // 開き直し・新規ブックの識別。保存先名変更では変わらない。
        internal object WorkbookIdentity => workbook;

        private enum PendingSaveKind { None, Regular, SaveAs }
        private PendingSaveKind pendingSaveKind;
        private string pendingSavePath;
        public bool HasPendingFileLock => pendingSaveKind != PendingSaveKind.None;
        public string PendingSavePath => pendingSavePath ?? settings.FileName;

        // 他の失敗（容量不足、アクセス権等）は共有違反と混同しない。
        public static bool IsSharingViolation(Exception exception)
        {
            for (Exception current = exception; current != null; current = current.InnerException)
            {
                var io = current as IOException;
                if (io != null &&
                    (io.HResult == unchecked((int)0x80070020) ||
                     io.HResult == unchecked((int)0x80070021)))
                    return true;
            }
            return false;
        }

        private void SetPendingSave(PendingSaveKind kind, string path)
        {
            pendingSaveKind = kind;
            pendingSavePath = path;
            ModFlag = true;
        }

        private void ClearPendingSave()
        {
            pendingSaveKind = PendingSaveKind.None;
            pendingSavePath = null;
        }

        // MainWindow のブック操作キューからのみ呼ぶ。共有違反なら false、その他は例外。
        public bool RetryPendingSave()
        {
            if (!HasPendingFileLock)
                return true;
            try
            {
                if (pendingSaveKind == PendingSaveKind.SaveAs)
                    workbook.SaveAs(pendingSavePath);
                else if (hasSavedFile)
                    workbook.Save();
                else
                    workbook.SaveAs(pendingSavePath);

                if (pendingSaveKind == PendingSaveKind.SaveAs || !hasSavedFile)
                    settings.FileName = pendingSavePath;
                hasSavedFile = true;
                ModFlag = false;
                ClearPendingSave();
                CompleteRestoredUndoAfterSave();
                return true;
            }
            catch (Exception ex) when (IsSharingViolation(ex))
            {
                ModFlag = true;
                return false;
            }
        }

        private void SetWorkSheetsDictionary()
        {
            settings.WorkSheets = workbook.Worksheets.OrderBy(ws => { return ws.Position; }).ToDictionary(ws => { return ws.Position; }, ws => { return ws.Name; });
        }

        public BridgeClosedXML(Settings settings)
        {
            this.settings = settings;
            if (File.Exists(settings.FileName))
            {
                try
                {
                    bottomRowCache.Clear();
                    oneShotRows.Clear();
                    workbook = new XLWorkbook(settings.FileName);
                    worksheet = workbook.Worksheet(1);
                    LoadWorkSheet(worksheet);
                    SetWorkSheetsDictionary();
                    hasSavedFile = true;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message);
                    throw;
                }
            }
            else
            {
                if (!CreateNewBook())
                    throw new InvalidOperationException("ワークブックの作成に失敗しました。");
            }
            AutoSave = settings.EnableWorkBookAutoSave == true;
        }


        public void AddImage(Bitmap bitmap, string description = null, Action imageInserted = null)
        {
            MemoryStream ms = new MemoryStream();
            bitmap.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            AddImage(ms, bitmap.Height, description);
            // 挿入済みと保存成功を区別する。通知失敗は保存処理を妨げない。
            try { imageInserted?.Invoke(); }
            catch (Exception ex) { Debug.WriteLine(ex); }
            AutoSaveOrModFlagUpdate();
        }

        // 一覧は画像データと配置情報を同じ順序で取得する。ブック切替後の古い一覧は利用しない。
        public sealed class ImageEntry
        {
            public MemoryStream ImageStream { get; set; }
            public string SheetName { get; set; }
            public string PictureName { get; set; }
            public int Index { get; set; }
            public int StartRow { get; set; }
            public int StartColumn { get; set; }
            public string Description { get; set; }
        }

        private static string GetDescription(IXLWorksheet ws, int startRow, bool legacyMode)
        {
            if (startRow < 2 || (legacyMode && startRow == 2))
                return string.Empty; // 旧方式のA1は行管理専用
            return ws.Cell(startRow - 1, 1).GetValue<string>();
        }

        public ImageEntry[] GetImageEntries()
        {
            return worksheet.Pictures.Select((picture, index) =>
            {
                double offset;
                IXLCell top = PictureTopLeftCell(picture, out offset);
                if (top == null)
                    throw new InvalidOperationException("画像の配置セルを読み取れません。");
                return new ImageEntry
                {
                    ImageStream = picture.ImageStream,
                    SheetName = worksheet.Name,
                    PictureName = ReadProperty(picture, "Name") as string,
                    Index = index,
                    StartRow = top.Address.RowNumber,
                    StartColumn = top.Address.ColumnNumber,
                    Description = top.Address.ColumnNumber == 1
                        ? GetDescription(worksheet, top.Address.RowNumber, !settings.IsPicturePositionMode)
                        : string.Empty
                };
            }).ToArray();
        }

        private void ValidateDescriptionCell(IXLWorksheet ws, int startRow, bool requireEmpty)
        {
            if (startRow < 2)
                throw new InvalidOperationException("説明を付ける画像は2行目以降に配置してください。");
            if (!settings.IsPicturePositionMode && startRow == 2)
                throw new InvalidOperationException("旧方式のA1は行管理に使用中です。画像を3行目以降に配置してください。");

            var cell = ws.Cell(startRow - 1, 1);
            if (cell.IsMerged())
                throw new InvalidOperationException("画像直上のセルが結合されています。説明を配置できません。");
            if (requireEmpty && !cell.IsEmpty())
                throw new InvalidOperationException("画像直上のセルには既に値があります。上書きせず挿入を中止しました。");

            // 通常の末尾追加ならキャッシュされた最終行だけで判定できる。
            if (startRow - 1 > GetBottomRow(ws)) return;
            // 手入力した挿入行にも対応。既存画像が説明行を覆う場合は配置しない。
            foreach (var pic in ws.Pictures)
            {
                double offsetY;
                var top = PictureTopLeftCell(pic, out offsetY);
                if (top == null)
                    throw new InvalidOperationException("既存画像の配置セルを読み取れません。");
                int picRow = top.Address.RowNumber;
                if (picRow == startRow)
                    throw new InvalidOperationException("同じ開始行に画像があります。画像ごとの説明を区別できません。");
                if (picRow > startRow - 1) continue;
                object displayHeight = ReadProperty(pic, "Height");
                double height = displayHeight == null ? pic.OriginalHeight : Convert.ToDouble(displayHeight);
                if (GetBottomRowForHeight(ws, picRow, height + Math.Max(0, offsetY)) >= startRow - 1)
                    throw new InvalidOperationException("説明を置く行に既存画像が重なっています。");
            }
        }

        private static bool HasDescriptionLineBreak(string text)
        {
            return !string.IsNullOrEmpty(text) &&
                   (text.IndexOf('\n') >= 0 || text.IndexOf('\r') >= 0);
        }

        // Excelの列幅はおおむね半角文字換算。日本語は約2文字分として見積もる。
        private static double RequiredDescriptionRowHeight(IXLWorksheet ws, string text)
        {
            int width = Math.Max(10, (int)Math.Floor(ws.Column(1).Width));
            int lines = 0;
            foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                int units = line.Sum(ch => ch > 0x7F ? 2 : 1);
                lines += Math.Max(1, (units + width - 1) / width);
                if (lines >= 25) return 400; // Excelの行高上限(409.5pt)より小さくする
            }
            return Math.Min(400, 16 * lines);
        }

        private static bool NeedsDescriptionFormatting(IXLWorksheet ws, int startRow, string description)
        {
            bool wrap = HasDescriptionLineBreak(description) ||
                        (!string.IsNullOrEmpty(description) && RequiredDescriptionRowHeight(ws, description) > 16);
            var cell = ws.Cell(startRow - 1, 1);
            return cell.Style.Alignment.WrapText != wrap ||
                   (wrap && ws.Row(startRow - 1).Height + 0.001 <
                       RequiredDescriptionRowHeight(ws, description));
        }

        // 値を変えずに既存説明の見た目だけ更新する際にも使用する。
        private bool FormatDescriptionCell(IXLWorksheet ws, int startRow, string description)
        {
            if (!NeedsDescriptionFormatting(ws, startRow, description))
                return false;
            bool wrap = HasDescriptionLineBreak(description) ||
                        (!string.IsNullOrEmpty(description) && RequiredDescriptionRowHeight(ws, description) > 16);
            var cell = ws.Cell(startRow - 1, 1);
            cell.Style.Alignment.WrapText = wrap;
            if (wrap)
            {
                var row = ws.Row(startRow - 1);
                row.Height = Math.Max(row.Height, RequiredDescriptionRowHeight(ws, description));
            }
            // 利用者が手動で設定した行高か判別できないので縮めない。
            bottomRowCache.Remove(ws);
            return true;
        }

        private void WriteDescription(IXLWorksheet ws, int startRow, string description)
        {
            if (description != null && description.Length > 32767)
                throw new ArgumentException("説明は32767文字以内にしてください。", nameof(description));
            var cell = ws.Cell(startRow - 1, 1);
            cell.Value = description ?? string.Empty;
            FormatDescriptionCell(ws, startRow, description);
            bottomRowCache.Remove(ws);
        }

        private int ReformatExistingDescriptionsCore(IXLWorksheet ws)
        {
            int changed = 0;
            // 同じ開始行の画像が複数あっても、説明セルは1回だけ書式変更する。
            var processedRows = new HashSet<int>();
            foreach (var picture in ws.Pictures)
            {
                double offset;
                var top = PictureTopLeftCell(picture, out offset);
                if (top == null)
                    throw new InvalidOperationException("画像の配置セルを読み取れません。");
                int row = top.Address.RowNumber;
                if (top.Address.ColumnNumber != 1 || row < 2 ||
                    (!settings.IsPicturePositionMode && row == 2) ||
                    !processedRows.Add(row) || ws.Cell(row - 1, 1).IsMerged())
                    continue; // 利用者が作成した結合セルには手を触れない
                string value = GetDescription(ws, row, !settings.IsPicturePositionMode);
                if (string.IsNullOrEmpty(value)) continue; // 無関係の空セルは変更しない
                if (!NeedsDescriptionFormatting(ws, row, value)) continue;
                MarkWorkbookChanged();
                if (FormatDescriptionCell(ws, row, value)) changed++;
            }
            return changed;
        }

        public int ReformatCurrentSheetDescriptions()
        {
            int changed = ReformatExistingDescriptionsCore(worksheet);
            if (changed > 0)
            {
                if (settings.IsPicturePositionMode)
                    LoadWorkSheet(worksheet);
                AutoSaveOrModFlagUpdate(); // 一覧中のすべての書式をまとめて1回保存
            }
            return changed;
        }

        // 既存シートのA列幅はUIの明示的な確認後にのみ変更する。
        public bool ApplyDescriptionColumnWidthToCurrentSheet()
        {
            bool changed = Math.Abs(worksheet.Column(1).Width -
                                    settings.DescriptionColumnWidth) > 0.001;
            if (changed)
            {
                MarkWorkbookChanged();
                worksheet.Column(1).Width = settings.DescriptionColumnWidth;
                bottomRowCache.Remove(worksheet);
            }
            int formatted = ReformatExistingDescriptionsCore(worksheet);
            if (!changed && formatted == 0) return false;
            if (settings.IsPicturePositionMode)
                LoadWorkSheet(worksheet);
            AutoSaveOrModFlagUpdate();
            return true;
        }

        // 一覧の画像が同じブック・同じ配置に残っている場合にだけ書き換える。
        public string UpdateImageDescription(ImageEntry entry, string description)
        {
            if (entry == null || !workbook.Worksheets.Contains(entry.SheetName))
                throw new InvalidOperationException("対象のシートが変更されました。画像一覧を開き直してください。");
            var ws = workbook.Worksheet(entry.SheetName);
            var pic = ws.Pictures.ElementAtOrDefault(entry.Index);
            double offset;
            var top = pic == null ? null : PictureTopLeftCell(pic, out offset);
            if (top == null || top.Address.RowNumber != entry.StartRow ||
                top.Address.ColumnNumber != entry.StartColumn || entry.StartColumn != 1 ||
                (entry.PictureName != null && entry.PictureName != (ReadProperty(pic, "Name") as string)))
                throw new InvalidOperationException("対象画像が変更されました。画像一覧を開き直してください。");
            ValidateDescriptionCellForEdit(ws, pic, entry.StartRow);
            string before = GetDescription(ws, entry.StartRow, !settings.IsPicturePositionMode);
            string current = description ?? string.Empty;
            if (before == current && !NeedsDescriptionFormatting(ws, entry.StartRow, current))
                return before;
            MarkWorkbookChanged();
            WriteDescription(ws, entry.StartRow, description);
            if (ReferenceEquals(worksheet, ws) && settings.IsPicturePositionMode)
                LoadWorkSheet(ws);
            AutoSaveOrModFlagUpdate();
            return description ?? string.Empty;
        }

        // 保存エラー時、セルへの反映だけ成功していないかを確認する。
        public string ReadImageDescription(ImageEntry entry)
        {
            if (entry == null || workbook == null || !workbook.Worksheets.Contains(entry.SheetName))
                throw new InvalidOperationException("対象のシートが変更されました。");
            var ws = workbook.Worksheet(entry.SheetName);
            var pic = ws.Pictures.ElementAtOrDefault(entry.Index);
            double offset;
            var top = pic == null ? null : PictureTopLeftCell(pic, out offset);
            if (top == null || top.Address.RowNumber != entry.StartRow ||
                top.Address.ColumnNumber != entry.StartColumn || entry.StartColumn != 1 ||
                (entry.PictureName != null && entry.PictureName != (ReadProperty(pic, "Name") as string)))
                throw new InvalidOperationException("対象画像が変更されました。");
            return GetDescription(ws, entry.StartRow, !settings.IsPicturePositionMode);
        }

        private void ValidateDescriptionCellForEdit(IXLWorksheet ws,
            ClosedXML.Excel.Drawings.IXLPicture current, int startRow)
        {
            // 自分自身の画像を除いて配置衝突を調べる。
            if (startRow < 2 || (!settings.IsPicturePositionMode && startRow == 2))
                throw new InvalidOperationException("画像直上のセルは説明に使用できません。");
            if (ws.Cell(startRow - 1, 1).IsMerged())
                throw new InvalidOperationException("画像直上のセルが結合されています。");
            foreach (var pic in ws.Pictures)
            {
                if (ReferenceEquals(pic, current)) continue;
                double offset;
                var top = PictureTopLeftCell(pic, out offset);
                if (top == null)
                    throw new InvalidOperationException("画像の配置セルを読み取れません。");
                int row = top.Address.RowNumber;
                if (row == startRow)
                    throw new InvalidOperationException("同じ行の画像が複数あります。");
                if (row >= startRow) continue;
                object h = ReadProperty(pic, "Height");
                if (GetBottomRowForHeight(ws, row,
                    (h == null ? pic.OriginalHeight : Convert.ToDouble(h)) + Math.Max(0, offset)) >= startRow - 1)
                    throw new InvalidOperationException("説明の行に別の画像が重なっています。");
            }
        }

        // 画像が占める最後の行。ピクセルと各行の実際の高さを比較する。
        private int GetBottomRowForHeight(IXLWorksheet ws, int startRow, double pixelHeight)
        {
            if (startRow < 1 || startRow > MaxRow || pixelHeight <= 0)
                throw new InvalidOperationException("画像の位置または高さが不正です。");
            double covered = 0;
            int row = startRow;
            while (row <= MaxRow && covered + 0.000001 < pixelHeight)
            {
                covered += ws.Row(row).Height / 0.75;
                row++;
            }
            if (covered + 0.000001 < pixelHeight)
                throw new InvalidOperationException("画像がExcelの最大行数を超えます。");
            return row - 1;
        }

        private static object ReadProperty(object target, string name)
        {
            return target?.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(target);
        }

        private static IXLCell PictureTopLeftCell(ClosedXML.Excel.Drawings.IXLPicture picture, out double offsetY)
        {
            object marker = ReadProperty(picture, "TopLeftMarker");
            object offset = ReadProperty(marker, "Offset");
            object y = ReadProperty(offset, "Y") ?? ReadProperty(marker, "OffsetY");
            offsetY = y == null ? 0 : Convert.ToDouble(y);
            // ClosedXMLのバージョンによる公開プロパティ名の差を吸収。
            return ReadProperty(picture, "TopLeftCell") as IXLCell ??
                   ReadProperty(marker, "Cell") as IXLCell;
        }

        private int CalculateBottomRow(IXLWorksheet ws)
        {
            int bottom = 0;
            foreach (var picture in ws.Pictures)
            {
                double offsetY;
                IXLCell topLeft = PictureTopLeftCell(picture, out offsetY);
                if (topLeft == null)
                    throw new InvalidOperationException("画像の配置セルを取得できません。画像位置を計算できるClosedXMLのAPIを確認してください。");
                object displayHeight = ReadProperty(picture, "Height");
                double height = displayHeight == null ? picture.OriginalHeight : Convert.ToDouble(displayHeight);
                int imageBottom = GetBottomRowForHeight(ws, topLeft.Address.RowNumber,
                    height + Math.Max(0, offsetY));
                bottom = Math.Max(bottom, imageBottom);
            }
            return bottom;
        }

        private int GetBottomRow(IXLWorksheet ws)
        {
            if (bottomRowCache.TryGetValue(ws, out int cached))
                return cached;
            int bottom = CalculateBottomRow(ws);
            bottomRowCache[ws] = bottom;
            return bottom;
        }

        private int GetComputedNextRow(IXLWorksheet ws)
        {
            int bottom = GetBottomRow(ws);
            long next = bottom == 0 ? settings.StartRow : (long)bottom + 1 + settings.ImageGapRows;
            if (next < 1 || next > MaxRow)
                throw new InvalidOperationException("次回挿入行がExcelの最大行数を超えます。");
            return (int)next;
        }

        // 手入力はシート別に保持し、次の成功した画像挿入で消費する。
        public void SetOneShotRow(int row)
        {
            if (row < 1 || row > MaxRow)
                throw new ArgumentOutOfRangeException(nameof(row));
            oneShotRows[worksheet] = row;
            settings.Row = row;
        }

        // 撮影直後の結果表示用。ファイルへ保存されたことは示さない。
        internal string LastInsertedDescriptionCell { get; private set; }
        internal string LastInsertedDescriptionSheet { get; private set; }
        internal bool LastInsertedDescriptionVerified { get; private set; }

        public void AddImage(MemoryStream ms, int height, string description = null, bool restoring = false)
        {
            LastInsertedDescriptionCell = null;
            LastInsertedDescriptionSheet = null;
            LastInsertedDescriptionVerified = false;
            bool hasOneShotRow = oneShotRows.TryGetValue(worksheet, out int enteredRow);
            int startRow = hasOneShotRow ? enteredRow : settings.Row;
            if (description != null && description.Length > 32767)
                throw new ArgumentException("説明は32767文字以内にしてください。", nameof(description));
            bool reserveDescription = !restoring && settings.EnableImageDescriptions ||
                                      !string.IsNullOrEmpty(description);
            // 説明付きで自動配置する場合、直上に説明行を確保する。
            // 明示された挿入行や画像復元時の位置は変更しない。
            if (!restoring && !hasOneShotRow && !string.IsNullOrEmpty(description))
            {
                int minimumRow = settings.IsPicturePositionMode ? 2 : 3;
                startRow = Math.Max(startRow, minimumRow);
                int bottom = GetBottomRow(worksheet);
                if (bottom > 0 && startRow == bottom + 1)
                {
                    if (bottom >= MaxRow - 1)
                        throw new InvalidOperationException("説明行と画像を配置する空き行がありません。");
                    startRow = bottom + 2;
                }
            }
            if (reserveDescription)
                ValidateDescriptionCell(worksheet, startRow, true);
            int imageBottom = GetBottomRowForHeight(worksheet, startRow, height);
            if (reserveDescription && startRow <= GetBottomRow(worksheet))
            {
                foreach (var pic in worksheet.Pictures)
                {
                    double offset;
                    var top = PictureTopLeftCell(pic, out offset);
                    if (top == null)
                        throw new InvalidOperationException("既存画像の配置セルを読み取れません。");
                    int row = top.Address.RowNumber;
                    if (row > startRow && row - 1 <= imageBottom)
                        throw new InvalidOperationException(
                            "挿入画像が既存画像の説明行に重なります。別の挿入行を指定してください。");
                }
            }
            int existingBottom = settings.IsPicturePositionMode ? GetBottomRow(worksheet) : 0;
            long next = settings.IsPicturePositionMode
                ? (long)Math.Max(existingBottom, imageBottom) + 1 + settings.ImageGapRows
                : (long)imageBottom + 1 + settings.ImageGapRows;
            if (next > MaxRow)
                throw new InvalidOperationException("画像または行間隔がExcelの最大行数を超えます。");

            ms.Position = 0;
            MarkWorkbookChanged();
            var insertedPic = worksheet.AddPicture(ms);
            insertedPic.MoveTo(worksheet.Cell(startRow, 1));
            if (!string.IsNullOrEmpty(description))
            {
                WriteDescription(worksheet, startRow, description);
                LastInsertedDescriptionSheet = worksheet.Name;
                LastInsertedDescriptionCell = "A" + (startRow - 1);
                try
                {
                    // セルの値まで確認してから選択を移動／解除する。
                    double imageOffsetY;
                    IXLCell imageCell = PictureTopLeftCell(insertedPic, out imageOffsetY);
                    LastInsertedDescriptionVerified =
                        imageCell != null && imageCell.Address.ColumnNumber == 1 &&
                        imageCell.Address.RowNumber == startRow &&
                        string.Equals(worksheet.Cell(startRow - 1, 1).GetValue<string>(),
                            description, StringComparison.Ordinal);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("画像説明の書込確認エラー: " + ex);
                }
                Debug.WriteLine(string.Format("画像説明反映: シート={0}, セル={1}, 文字数={2}, 確認={3}",
                    LastInsertedDescriptionSheet, LastInsertedDescriptionCell, description.Length,
                    LastInsertedDescriptionVerified));
            }
            // 挿入に成功するまで、手入力の一回限り指定は消費しない。
            oneShotRows.Remove(worksheet);
            bottomRowCache[worksheet] = Math.Max(existingBottom, imageBottom);
            settings.Row = (int)next;
            if (!settings.IsPicturePositionMode)
                worksheet.Cell(1, 1).Value = settings.Row;
        }

        public void ApplyStartRowToEmptySheet(int previousStartRow)
        {
            if (worksheet != null && worksheet.Pictures.Count == 0 &&
                !oneShotRows.ContainsKey(worksheet) &&
                (settings.Row == previousStartRow || settings.Row == 1) &&
                settings.Row != settings.StartRow)
            {
                settings.Row = settings.StartRow;
                if (!settings.IsPicturePositionMode)
                {
                    MarkWorkbookChanged();
                    worksheet.Cell(1, 1).Value = settings.Row;
                    AutoSaveOrModFlagUpdate();
                }
                worksheet.Cell(settings.Row, 1).Select();
            }
        }

        // 新方式へ切り替える場合はA1の値を参照しない。旧方式への切替時は
        // 古いA1を信用せず、全シートの実際の画像位置から同期する。
        public bool SwitchRowManagementMode(int mode)
        {
            if (mode == settings.RowManagementModeIndex)
                return true;
            bottomRowCache.Clear();
            if (mode == 1)
            {
                var values = new List<KeyValuePair<IXLWorksheet, int>>();
                var conflicts = new List<string>();
                foreach (var sheet in workbook.Worksheets)
                {
                    int next = GetComputedNextRow(sheet);
                    values.Add(new KeyValuePair<IXLWorksheet, int>(sheet, next));
                    string existing = sheet.Cell(1, 1).GetValue<string>();
                    if (!string.IsNullOrEmpty(existing) && sheet.Pictures.Any(pic =>
                    {
                        double offset;
                        var top = PictureTopLeftCell(pic, out offset);
                        return top != null && top.Address.RowNumber == 2;
                    }))
                        throw new InvalidOperationException(
                            "2行目の画像の直上A1に値があります。旧方式にするとA1が上書きされるため切り替えられません。");
                    if (!string.IsNullOrWhiteSpace(existing))
                        conflicts.Add(sheet.Name);
                }
                if (conflicts.Count > 0)
                {
                    string names = string.Join(", ", conflicts.Take(5));
                    var answer = MessageBox.Show(MainWindow.ActiveWindow,
                        "A1セルの既存値を上書きして旧方式へ移行します。対象シート：" + names +
                        (conflicts.Count > 5 ? " ほか" : "") + "\n実行しますか？",
                        "A1セルの上書き確認", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (answer != MessageBoxResult.Yes) return false;
                }
                MarkWorkbookChanged();
                foreach (var value in values)
                    value.Key.Cell(1, 1).Value = value.Value;
                AutoSaveOrModFlagUpdate();
            }
            InvalidateImageUndo();
            settings.RowManagementModeIndex = mode;
            oneShotRows.Clear();
            LoadWorkSheet(worksheet);
            return true;
        }

        public void RefreshCurrentRow()
        {
            bottomRowCache.Clear();
            LoadWorkSheet(worksheet);
        }

        public int CurrentWorksheetPosition => worksheet == null ? 0 : worksheet.Position;
        public string CurrentWorksheetName => worksheet?.Name;
        public double CurrentDescriptionColumnWidth => worksheet?.Column(1).Width ?? 0;

        public void ChangeSelectionWorkSheet(int position)
        {
            var nextSheet = workbook.Worksheet(position);
            if (!settings.EnableRowPositionCache)
                bottomRowCache.Remove(nextSheet);
            worksheet = nextSheet;
            LoadWorkSheet(worksheet);
        }

        private void LoadWorkSheet(IXLWorksheet ws)
        {
            if (settings.IsPicturePositionMode)
                settings.Row = GetComputedNextRow(ws);
            else if (int.TryParse(ws.Cell(1, 1).GetValue<string>(), out int savedRow) &&
                     savedRow >= 1 && savedRow <= MaxRow)
                settings.Row = savedRow;
            else
                settings.Row = settings.StartRow;
            if (oneShotRows.TryGetValue(ws, out int pending))
                settings.Row = pending;
            ws.Cell(settings.Row, 1).Select();
        }

        public bool AddWorkSheet(string name)
        {
            try
            {
                var addedSheet = workbook.AddWorksheet(name, workbook.Worksheets.Count + 1);
                MarkWorkbookChanged();
                addedSheet.Column(1).Width = settings.DescriptionColumnWidth;
                SetWorkSheetsDictionary();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
                return false;
            }

            try
            {
                AutoSaveOrModFlagUpdate();
            }
            catch (Exception ex)
            {
                MessageBox.Show("シートは追加されましたが、保存できていません。\n" + ex.Message);
            }
            return true;
        }

        public bool RenameWorkSheet(string name)
        {
            try
            {
                worksheet.Name = name;
                MarkWorkbookChanged();
                SetWorkSheetsDictionary();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
                return false;
            }

            try
            {
                AutoSaveOrModFlagUpdate();
            }
            catch (Exception ex)
            {
                MessageBox.Show("シート名は変更されましたが、保存できていません。\n" + ex.Message);
            }
            return true;
        }

        public bool SaveAsNowBook()
        {
            string target = settings.FileName;
            try
            {
                workbook.SaveAs(target);
                InvalidateImageUndo();
                hasSavedFile = true;
                ModFlag = false;
                ClearPendingSave();
                return true;
            }
            catch (Exception ex) when (IsSharingViolation(ex))
            {
                InvalidateImageUndo();
                SetPendingSave(PendingSaveKind.SaveAs, target);
                return false;
            }
            catch (Exception ex)
            {
                ModFlag = true;
                MessageBox.Show(ex.Message);
                return false;
            }
        }

        // 既存の引数なし呼出しは維持する。
        public bool OpenWorkBook()
        {
            return OpenWorkBook(null);
        }

        public bool OpenWorkBook(Window owner)
        {
            string path = settings.FileName;
            if (!File.Exists(path))
            {
                // File.Existsは不存在だけでなくアクセス不能・不正なパスでもfalseを返す。
                // ダイアログ確定後の削除・移動も無通知で終わらせない。
                ShowWorkbookOpenMessage(owner,
                    "指定されたExcelファイルが見つからないか、アクセスできません。\n\n" +
                    "ファイル：" + (string.IsNullOrWhiteSpace(path) ? "（未指定）" : path) +
                    "\n\nファイルの場所とアクセス権を確認してください。" +
                    "\n新しいブックを作成する場合は、メイン画面の「新規作成」を使用してください。",
                    MessageBoxImage.Warning);
                return false;
            }

            XLWorkbook nextWorkbook = null;
            XLWorkbook previousWorkbook = workbook;
            IXLWorksheet previousWorksheet = worksheet;
            bool previousHasSavedFile = hasSavedFile;
            try
            {
                nextWorkbook = new XLWorkbook(path);
                workbook = nextWorkbook;
                worksheet = workbook.Worksheet(1);
                bottomRowCache.Clear();
                oneShotRows.Clear();
                LoadWorkSheet(worksheet);
                SetWorkSheetsDictionary();
                InvalidateImageUndo();
                previousWorkbook?.Dispose();
                hasSavedFile = true;
                ModFlag = false;
                ClearPendingSave();
                return true;
            }
            catch (Exception ex)
            {
                if (nextWorkbook != null)
                    nextWorkbook.Dispose();
                workbook = previousWorkbook;
                worksheet = previousWorksheet;
                hasSavedFile = previousHasSavedFile;
                bottomRowCache.Clear();
                oneShotRows.Clear();
                if (workbook != null)
                    SetWorkSheetsDictionary();
                ShowWorkbookOpenMessage(owner, ex.Message, MessageBoxImage.Error);
                return false;
            }
        }

        private static void ShowWorkbookOpenMessage(Window owner, string message, MessageBoxImage image)
        {
            const string title = "Excelファイルを開けません";
            if (owner == null)
                MessageBox.Show(message, title, MessageBoxButton.OK, image);
            else
                MessageBox.Show(owner, message, title, MessageBoxButton.OK, image);
        }

        public bool CreateNewBook()
        {
            XLWorkbook nextWorkbook = null;
            IXLWorksheet nextWorksheet;
            Dictionary<int, string> nextSheets;
            try
            {
                // 新規ブック自体は保存先ファイルが使えなくても作成する。
                nextWorkbook = new XLWorkbook();
                nextWorksheet = nextWorkbook.Worksheets.Add(
                    GetFirstWorksheetName(settings.FileName));
                nextWorksheet.Column(1).Width = settings.DescriptionColumnWidth;
                nextWorksheet.Cell(settings.StartRow, 1).Select();
                nextSheets = nextWorkbook.Worksheets.OrderBy(ws => ws.Position)
                    .ToDictionary(ws => ws.Position, ws => ws.Name);
            }
            catch (Exception ex)
            {
                nextWorkbook?.Dispose();
                MessageBox.Show(ex.Message);
                return false;
            }

            InvalidateImageUndo();
            XLWorkbook previousWorkbook = workbook;
            workbook = nextWorkbook;
            worksheet = nextWorksheet;
            bottomRowCache.Clear();
            oneShotRows.Clear();
            hasSavedFile = false;
            ModFlag = true;
            ClearPendingSave();

            // 新ブック採用後の画面通知で例外が出ても、旧ブックを指し直さない。
            try
            {
                settings.Row = settings.StartRow;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                MessageBox.Show("新規ブックの行表示を更新できませんでした。\n" + ex.Message);
            }
            try
            {
                settings.WorkSheets = nextSheets;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                MessageBox.Show("新規ブックのシート一覧表示を更新できませんでした。\n" + ex.Message);
            }

            try
            {
                previousWorkbook?.Dispose();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                MessageBox.Show("以前のブックの解放に失敗しました: " + ex.Message);
            }

            try
            {
                ManualSave(); // 初回は SaveAs。失敗しても新規ブックを維持する。
            }
            catch (Exception ex)
            {
                MessageBox.Show("新規ブックは作成されましたが、ファイルへ保存できませんでした。\n" +
                                "未保存のまま保持しています。別の保存先への保存も可能です。\n" + ex.Message);
            }
            return true;
        }

        public MemoryStream[] GetImageList()
        {
            return worksheet.Pictures.Select(ixlpic =>
            {
                MemoryStream ms = ixlpic.ImageStream;
                return ms;
            }).ToArray();
        }

        public bool DeleteWorkSheet()
        {
            try
            {
                if (workbook.Worksheets.Count < 2)
                    throw new InvalidOperationException("ワークシートは１つ以上必要です。");

                // 削除後も worksheet が破棄済みシートを指さないようにする。
                // UI の選択規則に合わせ、先頭を削除したら次、その他は前を選択する。
                IXLWorksheet deletingSheet = worksheet;
                int deletingPosition = deletingSheet.Position;
                int nextPosition = deletingPosition == 1 ? 2 : deletingPosition - 1;
                IXLWorksheet nextSheet = workbook.Worksheet(nextPosition);

                bottomRowCache.Remove(deletingSheet);
                oneShotRows.Remove(deletingSheet);
                workbook.Worksheets.Delete(deletingPosition);
                worksheet = nextSheet;
                MarkWorkbookChanged();
                LoadWorkSheet(worksheet);
                SetWorkSheetsDictionary();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
                return false;
            }

            try
            {
                AutoSaveOrModFlagUpdate();
            }
            catch (Exception ex)
            {
                MessageBox.Show("シートは削除されましたが、保存できていません。\n" + ex.Message);
            }
            return true;
        }

        // シート再作成方式では画像・説明以外のセルは復元できないため、
        // 値や数式を含むセルがあれば削除せず中止する。
        private void ValidateImageOnlySheet(IXLWorksheet ws, ImageEntry[] entries)
        {
            if (ws.MergedRanges.Any())
                throw new InvalidOperationException(
                    "このシートには結合セルがあります。シート再作成時のデータ消失を防ぐため削除を中止しました。");
            var descriptionRows = new HashSet<int>(entries
                .Where(entry => entry.StartColumn == 1 && entry.StartRow >= 2 &&
                    (settings.IsPicturePositionMode || entry.StartRow > 2))
                .Select(entry => entry.StartRow - 1));
            var used = ws.RangeUsed();
            if (used == null) return;
            foreach (var cell in used.CellsUsed())
            {
                if (cell.IsEmpty() && string.IsNullOrEmpty(cell.FormulaA1)) continue;
                int row = cell.Address.RowNumber;
                int col = cell.Address.ColumnNumber;
                bool isDescription = col == 1 && descriptionRows.Contains(row);
                int legacyRow;
                bool isLegacyRow = !settings.IsPicturePositionMode && col == 1 && row == 1 &&
                    int.TryParse(cell.GetValue<string>(), out legacyRow) &&
                    legacyRow >= 1 && legacyRow <= MaxRow;
                if ((!isDescription && !isLegacyRow) ||
                    !string.IsNullOrEmpty(cell.FormulaA1) || cell.IsMerged())
                    throw new InvalidOperationException(
                        "このシートには画像・画像説明以外の値、数式、または結合セルがあります。" +
                        "シート再作成時のデータ消失を防ぐため削除を中止しました。");
            }
        }

        // 既存画像を別シートへ複製し、表示サイズ・セル位置・オフセットを復元する。
        private static void CopyPictureAt(IXLWorksheet target,
            ClosedXML.Excel.Drawings.IXLPicture source, int row, int column)
        {
            int offsetX, offsetY;
            ReadPictureOffset(source, out offsetX, out offsetY);
            double? width = ReadPictureNumber(source, "Width");
            double? height = ReadPictureNumber(source, "Height");
            var imageCopy = CopyImageStream(source.ImageStream);
            try
            {
                var added = target.AddPicture(imageCopy);
                MovePictureForUndo(added, target.Cell(row, column), offsetX, offsetY);
                RestorePictureNumber(added, "Width", width);
                RestorePictureNumber(added, "Height", height);
            }
            catch { imageCopy.Dispose(); throw; }
        }

        // 旧方式では A1 に次回画像挿入行を格納する。
        private void WriteLegacyNextRow(IXLWorksheet sheet)
        {
            if (settings.IsPicturePositionMode) return;
            bottomRowCache.Remove(sheet);
            sheet.Cell(1, 1).Value = GetComputedNextRow(sheet);
        }

        /// <summary>
        /// 画像削除処理（その２）
        /// ClosedXMLの仕様上画像の削除を行ってもシェイプオブジェクトが残るため、画像削除済みのシートを新たに作成し差し替える。
        /// 処理の都合上自動保存必須
        /// </summary>
        /// <param name="deleteSettings"></param>
        public void ReplaceDeletedImagesSheet(bool[] deleteSettings)
        {
            ReplaceDeletedImagesSheetCore(deleteSettings, null);
        }

        private void ReplaceDeletedImagesSheetCore(bool[] deleteSettings, ImageDeletionUndo backup)
        {
            var pictures = worksheet.Pictures.ToArray();
            if (deleteSettings == null || deleteSettings.Length != pictures.Length)
                throw new InvalidOperationException("画像一覧が変更されました。削除する画像を選び直してください。");

            var entries = GetImageEntries();
            ValidateImageOnlySheet(worksheet, entries);
            if (entries.GroupBy(entry => entry.StartRow)
                .Any(group => group.Count() > 1 &&
                     group.Any(entry => !string.IsNullOrEmpty(entry.Description))))
                throw new InvalidOperationException(
                    "同じ開始行に複数の画像があります。説明を取り違えるおそれがあるため、削除を中止しました。");

            // 表示上の上下順を維持し、同一行の画像は同一行に配置する。
            var retained = pictures.Select((pic, i) => new {
                    Picture = pic, Entry = entries[i], OriginalIndex = i, Delete = deleteSettings[i] })
                .Where(item => !item.Delete)
                .OrderBy(item => item.Entry.StartRow)
                .ThenBy(item => item.Entry.StartColumn)
                .ThenBy(item => item.OriginalIndex).ToArray();
            IXLWorksheet previous = worksheet;
            int position = previous.Position;
            string name = previous.Name;
            int previousRow = settings.Row;
            bool previousModFlag = ModFlag;
            bool hadOneShot = oneShotRows.TryGetValue(previous, out int pendingRow);
            IXLWorksheet replacement = null;
            string temporaryName;
            do { temporaryName = Guid.NewGuid().ToString("N").Substring(0, 25); }
            while (workbook.Worksheets.Contains(temporaryName));

            try
            {
                MarkWorkbookChanged();
                previous.Name = temporaryName;
                replacement = workbook.AddWorksheet(name, position + 1);
                replacement.Column(1).Width = previous.Column(1).Width;

                // 先頭位置は削除前の最上段を基準とし、間隔は現在の設定を使用する。
                int anchorRow = entries.Length == 0 ? settings.StartRow : entries.Min(e => e.StartRow);
                int lastBottom = 0;
                foreach (var group in retained.GroupBy(item => item.Entry.StartRow))
                {
                    int sourceRow = group.Key;
                    bool hasDescription = group.Any(item => !string.IsNullOrEmpty(item.Entry.Description));
                    bool reserveDescription = hasDescription || settings.EnableImageDescriptions;
                    long nextRow = lastBottom == 0 ? anchorRow :
                        (long)lastBottom + 1 + settings.ImageGapRows;
                    if (reserveDescription)
                    {
                        nextRow = Math.Max(nextRow, settings.IsPicturePositionMode ? 2L : 3L);
                        if (lastBottom > 0) nextRow = Math.Max(nextRow, (long)lastBottom + 2);
                    }
                    if (nextRow > MaxRow)
                        throw new InvalidOperationException("上詰め後の画像がExcelの最大行数を超えます。");
                    int targetRow = (int)nextRow;

                    // 行高を相対位置に対応させたうえで配置する。
                    int sourceBottom = sourceRow;
                    foreach (var item in group)
                    {
                        double offset;
                        PictureTopLeftCell(item.Picture, out offset);
                        double height = ReadPictureNumber(item.Picture, "Height") ?? item.Picture.OriginalHeight;
                        sourceBottom = Math.Max(sourceBottom,
                            GetBottomRowForHeight(previous, sourceRow, height + Math.Max(0, offset)));
                    }
                    long targetBottom = (long)targetRow + sourceBottom - sourceRow;
                    if (targetBottom > MaxRow)
                        throw new InvalidOperationException("上詰め後の画像がExcelの最大行数を超えます。");
                    for (int r = sourceRow; r <= sourceBottom; r++)
                        replacement.Row(targetRow + r - sourceRow).Height = previous.Row(r).Height;
                    if (hasDescription)
                        replacement.Row(targetRow - 1).Height = previous.Row(sourceRow - 1).Height;

                    foreach (var item in group)
                    {
                        CopyPictureAt(replacement, item.Picture, targetRow, item.Entry.StartColumn);
                        if (!string.IsNullOrEmpty(item.Entry.Description))
                            WriteDescription(replacement, targetRow, item.Entry.Description);
                    }
                    lastBottom = (int)targetBottom;
                }

                worksheet = replacement;
                oneShotRows.Remove(previous);
                bottomRowCache.Remove(replacement);
                WriteLegacyNextRow(replacement);
                if (hadOneShot) oneShotRows[replacement] = pendingRow;
                if (backup != null)
                {
                    backup.RetainedOriginalIndices = retained.Select(item => item.OriginalIndex).ToArray();
                    backup.RetainedEntries = GetImageEntries().Select(ToUndoSignature).ToArray();
                }
            }
            catch
            {
                if (replacement != null)
                {
                    oneShotRows.Remove(replacement);
                    replacement.Delete();
                }
                previous.Name = name;
                worksheet = previous;
                settings.Row = previousRow;
                if (hadOneShot) oneShotRows[previous] = pendingRow;
                bottomRowCache.Clear();
                ModFlag = previousModFlag;
                SetWorkSheetsDictionary();
                throw;
            }

            bottomRowCache.Remove(previous);
            oneShotRows.Remove(previous);
            previous.Delete();
            if (backup != null)
            {
                InvalidateImageUndo();
                imageDeletionUndo = backup;
                backup.Adopted = true;
            }
            SetWorkSheetsDictionary();
            LoadWorkSheet(worksheet);
            ManualSave();
        }


        // 取り消し用の画像バイト列は保持せず、一時ファイルへ直接退避する。
        private sealed class ImageUndoItem
        {
            public bool Deleted;
            public int StartRow;
            public int StartColumn;
            public int OriginalHeight;
            public string Description;
            public string FilePath;
            public double? Width;
            public double? Height;
            public int OffsetX;
            public int OffsetY;
            public readonly Dictionary<int, double> RowHeights = new Dictionary<int, double>();
        }

        private sealed class ImageUndoSignature
        {
            public string SheetName;
            public string Name;
            public int Index;
            public int Row;
            public int Column;
        }

        private sealed class ImageDeletionUndo
        {
            public string DirectoryPath;
            public string SheetName;
            public ImageUndoItem[] OriginalOrder;
            public ImageUndoSignature[] RetainedEntries;
            // 上詰め後の画像順と、削除前の元の順序の対応。
            public int[] RetainedOriginalIndices;
            public string OriginalLegacyRow;
            public bool Adopted;
            public bool RestoreApplied;
        }

        private ImageDeletionUndo imageDeletionUndo;
        private bool restoringImageUndo;
        private bool preparingImageDeletion;

        public bool CanUndoImageDeletion =>
            imageDeletionUndo != null && !imageDeletionUndo.RestoreApplied &&
            imageDeletionUndo.RetainedEntries != null && worksheet != null &&
            worksheet.Name == imageDeletionUndo.SheetName;

        private void MarkWorkbookChanged()
        {
            if (!restoringImageUndo && !preparingImageDeletion &&
                (imageDeletionUndo == null || !imageDeletionUndo.RestoreApplied))
                InvalidateImageUndo();
            ModFlag = true;
        }

        public void InvalidateImageUndo()
        {
            ImageDeletionUndo old = imageDeletionUndo;
            imageDeletionUndo = null;
            DeleteUndoFiles(old);
        }

        private static void DeleteUndoFiles(ImageDeletionUndo undo)
        {
            if (undo == null || string.IsNullOrEmpty(undo.DirectoryPath)) return;
            try
            {
                if (Directory.Exists(undo.DirectoryPath))
                    Directory.Delete(undo.DirectoryPath, true);
            }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }

        // 復元済みでファイル保存だけが未完了の場合、二重復元せず退避を保持する。
        private void CompleteRestoredUndoAfterSave()
        {
            if (imageDeletionUndo != null && imageDeletionUndo.RestoreApplied &&
                !ModFlag && !HasPendingFileLock)
                InvalidateImageUndo();
        }

        private static ImageUndoSignature ToUndoSignature(ImageEntry entry)
        {
            return new ImageUndoSignature
            {
                SheetName = entry.SheetName, Name = entry.PictureName, Index = entry.Index,
                Row = entry.StartRow, Column = entry.StartColumn
            };
        }

        private static bool MatchesUndoSignature(ImageUndoSignature signature, ImageEntry entry)
        {
            return signature != null && entry != null && signature.SheetName == entry.SheetName &&
                signature.Index == entry.Index && signature.Row == entry.StartRow &&
                signature.Column == entry.StartColumn && signature.Name == entry.PictureName;
        }

        private static double? ReadPictureNumber(object picture, string property)
        {
            object value = ReadProperty(picture, property);
            return value == null ? (double?)null : Convert.ToDouble(value);
        }

        private static void ReadPictureOffset(object picture, out int x, out int y)
        {
            object marker = ReadProperty(picture, "TopLeftMarker");
            object offset = ReadProperty(marker, "Offset");
            object ox = ReadProperty(offset, "X") ?? ReadProperty(marker, "OffsetX");
            object oy = ReadProperty(offset, "Y") ?? ReadProperty(marker, "OffsetY");
            x = ox == null ? 0 : Convert.ToInt32(ox);
            y = oy == null ? 0 : Convert.ToInt32(oy);
        }

        private static void RestorePictureNumber(object picture, string name, double? desired)
        {
            if (!desired.HasValue) return;
            object current = ReadProperty(picture, name);
            if (current != null && Math.Abs(Convert.ToDouble(current) - desired.Value) < 0.001)
                return;
            PropertyInfo property = picture.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property == null || !property.CanWrite)
                throw new InvalidOperationException("画像の" + name + "を復元できません。");
            property.SetValue(picture, Convert.ChangeType(desired.Value, property.PropertyType), null);
        }

        private static void MovePictureForUndo(ClosedXML.Excel.Drawings.IXLPicture picture,
            IXLCell cell, int offsetX, int offsetY)
        {
            if (offsetX == 0 && offsetY == 0)
            {
                picture.MoveTo(cell);
                return;
            }
            // 0.95.4 で公開されているオフセット付き MoveTo を利用する。
            MethodInfo method = picture.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "MoveTo" && m.GetParameters().Length == 2 &&
                    typeof(IXLCell).IsAssignableFrom(m.GetParameters()[0].ParameterType) &&
                    m.GetParameters()[1].ParameterType == typeof(System.Drawing.Point));
            if (method == null)
                throw new InvalidOperationException("画像の配置オフセットを復元できません。");
            method.Invoke(picture, new object[] { cell, new System.Drawing.Point(offsetX, offsetY) });
        }

        private ImageDeletionUndo CreateImageDeletionUndo(bool[] deleteSettings)
        {
            var pictures = worksheet.Pictures.ToArray();
            var entries = GetImageEntries();
            if (deleteSettings == null || deleteSettings.Length != pictures.Length ||
                !deleteSettings.Any(value => value))
                throw new InvalidOperationException("削除する画像を選び直してください。");

            var result = new ImageDeletionUndo
            {
                DirectoryPath = Path.Combine(Path.GetTempPath(), "CaptureToolForExcelUndo",
                    Guid.NewGuid().ToString("N")),
                SheetName = worksheet.Name,
                OriginalOrder = new ImageUndoItem[pictures.Length],
                OriginalLegacyRow = settings.IsPicturePositionMode
                    ? null : worksheet.Cell(1, 1).GetValue<string>()
            };
            try
            {
                Directory.CreateDirectory(result.DirectoryPath);
                for (int i = 0; i < pictures.Length; i++)
                {
                    var pic = pictures[i];
                    var entry = entries[i];
                    var item = new ImageUndoItem
                    {
                        Deleted = deleteSettings[i], StartRow = entry.StartRow,
                        StartColumn = entry.StartColumn, Description = entry.Description,
                        OriginalHeight = pic.OriginalHeight
                    };
                    result.OriginalOrder[i] = item;

                    // 残画像も上詰めで移動するため、元の位置と行高を全件控える。
                    item.Width = ReadPictureNumber(pic, "Width");
                    item.Height = ReadPictureNumber(pic, "Height");
                    ReadPictureOffset(pic, out item.OffsetX, out item.OffsetY);
                    double displayHeight = item.Height ?? pic.OriginalHeight;
                    int bottom = GetBottomRowForHeight(worksheet, item.StartRow,
                        displayHeight + Math.Max(0, item.OffsetY));
                    int first = Math.Max(1, item.StartRow - 1);
                    for (int row = first; row <= bottom; row++)
                        item.RowHeights[row] = worksheet.Row(row).Height;

                    if (!item.Deleted) continue; // バイト列の退避は削除対象のみ。
                    item.FilePath = Path.Combine(result.DirectoryPath, i.ToString() + ".image");
                    var source = pic.ImageStream; // ブック所有のストリームは破棄しない
                    long position = source.Position;
                    try
                    {
                        source.Position = 0;
                        using (var destination = new FileStream(item.FilePath, FileMode.CreateNew,
                            FileAccess.Write, FileShare.None))
                            source.CopyTo(destination);
                    }
                    finally { source.Position = position; }
                }
                return result;
            }
            catch
            {
                DeleteUndoFiles(result);
                throw;
            }
        }

        public void DeleteImagesWithUndo(bool[] deleteSettings)
        {
            ImageDeletionUndo backup = CreateImageDeletionUndo(deleteSettings);
            preparingImageDeletion = true;
            try { ReplaceDeletedImagesSheetCore(deleteSettings, backup); }
            finally
            {
                preparingImageDeletion = false;
                if (!backup.Adopted) DeleteUndoFiles(backup);
            }
        }

        private static MemoryStream CopyImageStream(Stream source)
        {
            long position = source.Position;
            var copy = new MemoryStream();
            try
            {
                source.Position = 0;
                source.CopyTo(copy);
                copy.Position = 0;
                return copy;
            }
            catch { copy.Dispose(); throw; }
            finally { source.Position = position; }
        }

        // 上詰め後の残画像と退避画像から、削除前の配置を再構築する。
        public void UndoDeletedImages()
        {
            if (!CanUndoImageDeletion)
                throw new InvalidOperationException("このシートで取り消せる画像削除はありません。");
            ImageDeletionUndo undo = imageDeletionUndo;
            var entries = GetImageEntries();
            var pictures = worksheet.Pictures.ToArray();
            if (undo.RetainedOriginalIndices == null ||
                entries.Length != undo.RetainedEntries.Length ||
                undo.RetainedOriginalIndices.Length != pictures.Length ||
                undo.RetainedOriginalIndices.Distinct().Count() != pictures.Length ||
                undo.RetainedOriginalIndices.Any(i => i < 0 || i >= undo.OriginalOrder.Length ||
                    undo.OriginalOrder[i].Deleted) ||
                entries.Where((entry, i) => !MatchesUndoSignature(undo.RetainedEntries[i], entry)).Any() ||
                undo.OriginalOrder.Count(item => !item.Deleted) != pictures.Length)
                throw new InvalidOperationException("画像一覧が変更されたため、削除を取り消せません。");

            IXLWorksheet previous = worksheet;
            int position = previous.Position;
            string name = previous.Name;
            int previousRow = settings.Row;
            bool previousModFlag = ModFlag;
            bool hadOneShot = oneShotRows.TryGetValue(previous, out int pendingRow);
            IXLWorksheet replacement = null;
            string temporaryName;
            do { temporaryName = Guid.NewGuid().ToString("N").Substring(0, 25); }
            while (workbook.Worksheets.Contains(temporaryName));

            restoringImageUndo = true;
            try
            {
                try
                {
                    MarkWorkbookChanged();
                    previous.Name = temporaryName;
                    replacement = workbook.AddWorksheet(name, position + 1);
                    replacement.Column(1).Width = previous.Column(1).Width;

                    // 全画像の移動前の行高を復元する。
                    foreach (var item in undo.OriginalOrder)
                        foreach (var row in item.RowHeights)
                            replacement.Row(row.Key).Height = row.Value;

                    worksheet = replacement;
                    oneShotRows.Remove(previous);
                    var retainedByOriginalIndex = undo.RetainedOriginalIndices
                        .Select((originalIndex, i) => new { originalIndex, Picture = pictures[i] })
                        .ToDictionary(x => x.originalIndex, x => x.Picture);
                    for (int i = 0; i < undo.OriginalOrder.Length; i++)
                    {
                        var item = undo.OriginalOrder[i];
                        if (item.Deleted)
                        {
                            MemoryStream imageCopy;
                            using (var file = new FileStream(item.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                                imageCopy = CopyImageStream(file);
                            try
                            {
                                var added = replacement.AddPicture(imageCopy);
                                MovePictureForUndo(added, replacement.Cell(item.StartRow, item.StartColumn),
                                    item.OffsetX, item.OffsetY);
                                RestorePictureNumber(added, "Width", item.Width);
                                RestorePictureNumber(added, "Height", item.Height);
                            }
                            catch { imageCopy.Dispose(); throw; }
                        }
                        else
                        {
                            CopyPictureAt(replacement, retainedByOriginalIndex[i],
                                item.StartRow, item.StartColumn);
                        }
                        if (!string.IsNullOrEmpty(item.Description))
                            WriteDescription(replacement, item.StartRow, item.Description);
                    }

                    if (!settings.IsPicturePositionMode && !string.IsNullOrEmpty(undo.OriginalLegacyRow))
                    {
                        int originalNextRow;
                        if (int.TryParse(undo.OriginalLegacyRow, out originalNextRow))
                            replacement.Cell(1, 1).Value = originalNextRow;
                        else
                            replacement.Cell(1, 1).Value = undo.OriginalLegacyRow;
                    }
                    if (hadOneShot) oneShotRows[replacement] = pendingRow;
                }
                catch
                {
                    if (replacement != null)
                    {
                        oneShotRows.Remove(replacement);
                        replacement.Delete();
                    }
                    previous.Name = name;
                    worksheet = previous;
                    settings.Row = previousRow;
                    if (hadOneShot) oneShotRows[previous] = pendingRow;
                    bottomRowCache.Clear();
                    ModFlag = previousModFlag;
                    SetWorkSheetsDictionary();
                    throw;
                }

                bottomRowCache.Remove(previous);
                oneShotRows.Remove(previous);
                previous.Delete();
                // 以後の保存失敗時は、二度同じ画像を追加しない。
                undo.RestoreApplied = true;
                SetWorkSheetsDictionary();
                bottomRowCache.Clear();
                LoadWorkSheet(worksheet);
                ManualSave();
            }
            finally { restoringImageUndo = false; }
        }

        public bool[] DeleteImages(bool[] deleteSettings)
        {
            try
            {
                int count = 0;
                List<ClosedXML.Excel.Drawings.IXLPicture> deleteList = new List<ClosedXML.Excel.Drawings.IXLPicture>();
                deleteSettings.Select(ds =>
                {
                    if (ds)
                    {
                        if (worksheet.Pictures.Count > count)
                        {
                            deleteList.Add(worksheet.Pictures.ElementAt(count));
                        }
                    }
                    return count++;
                }).ToArray();
                if (deleteList.Count > 0) MarkWorkbookChanged();
                bool[] dlResult = deleteList.Select(dl =>
                  {
                      if (worksheet.Pictures.Contains(dl))
                      {
                          dl.Delete();
                          dl.Dispose();
                          return true;
                      }
                      return false;
                  }).ToArray();
                bottomRowCache.Remove(worksheet);
                if (settings.IsPicturePositionMode)
                    LoadWorkSheet(worksheet);
                AutoSaveOrModFlagUpdate();
                return dlResult;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
                return null;
            }
        }

        public bool SortWorkSheet(Dictionary<int, string> sortInfo)
        {
            bool changed = false;
            try
            {
                var sheetsByName = workbook.Worksheets.ToDictionary(ws => ws.Name, ws => ws);
                int count = sheetsByName.Count;
                if (sortInfo == null || sortInfo.Count != count ||
                    sortInfo.Values.Distinct().Count() != count ||
                    sortInfo.Keys.Any(position => position < 1 || position > count) ||
                    sortInfo.Values.Any(name => !sheetsByName.ContainsKey(name)))
                    throw new InvalidOperationException("ワークシートの並び替え情報が不正です。");

                foreach (var entry in sortInfo)
                {
                    IXLWorksheet sheet = sheetsByName[entry.Value];
                    if (sheet.Position != entry.Key)
                    {
                        // 並び替え中の例外でも変更が未保存として残るようにする。
                        changed = true;
                        MarkWorkbookChanged();
                        sheet.Position = entry.Key;
                    }
                }
                SetWorkSheetsDictionary();
            }
            catch (Exception ex)
            {
                if (changed)
                {
                    ModFlag = true;
                    try { SetWorkSheetsDictionary(); }
                    catch (Exception syncError) { Debug.WriteLine(syncError); }
                }
                MessageBox.Show(ex.Message);
                return false;
            }

            try
            {
                AutoSaveOrModFlagUpdate();
            }
            catch (Exception ex)
            {
                MessageBox.Show("並び替えは適用されましたが、保存できていません。\n" + ex.Message);
            }
            return true;
        }

        public bool CopyWorkSheet(string newName)
        {
            try
            {
                worksheet.CopyTo(newName, worksheet.Position + 1);
                MarkWorkbookChanged();
                SetWorkSheetsDictionary();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
                return false;
            }

            try
            {
                AutoSaveOrModFlagUpdate();
            }
            catch (Exception ex)
            {
                MessageBox.Show("コピーは適用されましたが、保存できていません。\n" + ex.Message);
            }
            return true;
        }

        private void AutoSaveOrModFlagUpdate()
        {
            if (AutoSave && !HasPendingFileLock)
                ManualSave();
            else
                ModFlag = true;
        }

        public void ManualSave()
        {
            ModFlag = true;
            if (HasPendingFileLock)
            {
                RetryPendingSave();
                return;
            }

            string target = settings.FileName;
            try
            {
                if (hasSavedFile)
                    workbook.Save();
                else
                    workbook.SaveAs(target);
                hasSavedFile = true;
                ModFlag = false;
                ClearPendingSave();
                CompleteRestoredUndoAfterSave();
            }
            catch (Exception ex) when (IsSharingViolation(ex))
            {
                SetPendingSave(PendingSaveKind.Regular, target);
            }
        }


        public int AddImageFromFolder(string dirName, string firstDescription = null)
        {                // FileNameで選択されたフォルダを取得する
            int count = 0;
            if (Directory.Exists(dirName))
            {
                IEnumerable<string> files = Directory.EnumerateFiles(dirName).Where(s =>
                    s.EndsWith(".jpg", StringComparison.CurrentCultureIgnoreCase) ||
                    s.EndsWith(".jpeg", StringComparison.CurrentCultureIgnoreCase) ||
                    s.EndsWith(".png", StringComparison.CurrentCultureIgnoreCase) ||
                    s.EndsWith(".bmp", StringComparison.CurrentCultureIgnoreCase) ||
                    s.EndsWith(".gif", StringComparison.CurrentCultureIgnoreCase)
                ).OrderBy(d => d);

                foreach (string str in files)
                {
                    try
                    {
                        using (Bitmap image = new Bitmap(str))
                            AddImage(image, count == 0 ? firstDescription : null);
                        count++;
                    }
                    catch (InvalidOperationException ex)
                    {
                        MessageBox.Show(ex.Message, "画像の配置に失敗しました");
                        break; // 設定・セルの衝突は次のファイルでも解消しない
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine(ex);
                    }
                }
            }
            return count;
        }

        public bool AddImageFromFile(string fileName, string description = null)
        {
            try
            {
                using (Bitmap bitmap = new Bitmap(fileName))
                    AddImage(bitmap, description);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                MessageBox.Show(ex.Message, "画像の追加に失敗しました");
                return false;
            }
        }

        public void UnloadWorkBook()
        {
            InvalidateImageUndo();
            workbook?.Dispose();
            workbook = null;
            worksheet = null;
            hasSavedFile = false;
            ModFlag = false;
            ClearPendingSave();
            bottomRowCache.Clear();
            oneShotRows.Clear();
        }
    }
}

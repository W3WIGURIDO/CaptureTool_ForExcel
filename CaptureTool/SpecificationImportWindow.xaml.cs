using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace CaptureTool
{
    public partial class SpecificationImportWindow : Window
    {
        internal int SelectedMode { get; private set; }
        internal SpecificationOptions SelectedOptions { get; private set; }

        public SpecificationImportWindow(Settings settings)
        {
            InitializeComponent();
            sheetBox.Text = settings.SpecSheetName ?? "試験項目票３";
            startBox.Text = settings.SpecStartRow.ToString();
            endBox.Text = settings.SpecEndRow == 0 ? "" : settings.SpecEndRow.ToString();
            nameBox.Text = settings.SpecNameColumn ?? "C";
            numberBox.Text = settings.SpecNumberColumns ?? "D,E,F";
            separatorBox.Text = settings.SpecNumberSeparator ?? "-";
            descriptionBox.Text = settings.SpecDescriptionColumn ?? "I";
            modeBox.SelectedIndex = Math.Max(0, Math.Min(2, settings.SpecImportMode));
        }

        private void Mode_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (manualPanel == null || manualScroll == null || hintText == null || modeBox == null) return;
            bool isManual = modeBox.SelectedIndex == 2;
            manualPanel.IsEnabled = isManual;
            manualPanel.Visibility = isManual ? Visibility.Visible : Visibility.Collapsed;
            manualScroll.Visibility = isManual ? Visibility.Visible : Visibility.Collapsed;
            hintText.Text = modeBox.SelectedIndex == 0
                ? "様式３：シート「試験項目票３」、7行目以降、項目名C列、番号D～F列、説明I列。"
                : modeBox.SelectedIndex == 1
                ? "ファイルを選んだ後、見出しからシート・列を自動推定します。推定結果は読込後に表示します。"
                : "手動設定では、ファイル選択前にシート名と列を入力します。";
            // ユーザーがウィンドウを手動リサイズした後も、方式切替時は内容に合わせる。
            SizeToContent = System.Windows.SizeToContent.Height;
        }

        private static bool ValidColumn(string value)
        {
            string s = (value ?? "").Trim().ToUpperInvariant();
            if (!Regex.IsMatch(s, @"^[A-Z]{1,3}$")) return false;
            int number = 0;
            foreach (char c in s) number = number * 26 + c - 'A' + 1;
            return number <= 16384;
        }

        private void Next_Click(object sender, RoutedEventArgs e)
        {
            SelectedMode = modeBox.SelectedIndex;
            if (SelectedMode == 0)
            {
                SelectedOptions = new SpecificationOptions { SheetName = "試験項目票３",
                    StartRow = 7, EndRow = 0, NameColumn = "C", NumberColumns = "D,E,F",
                    NumberSeparator = "-", DescriptionColumn = "I" };
            }
            else if (SelectedMode == 2)
            {
                int start = 0, end = 0;
                string[] cols = (numberBox.Text ?? "").Split(',').Select(x => x.Trim()).ToArray();
                if (string.IsNullOrWhiteSpace(sheetBox.Text) ||
                    !int.TryParse(startBox.Text, out start) || start < 1 || start > 1048576 ||
                    (!string.IsNullOrWhiteSpace(endBox.Text) &&
                        (!int.TryParse(endBox.Text, out end) || end < start || end > 1048576)) ||
                    !ValidColumn(nameBox.Text) || !ValidColumn(descriptionBox.Text) ||
                    cols.Length < 1 || cols.Length > 10 || cols.Any(x => !ValidColumn(x)) ||
                    cols.Distinct(StringComparer.OrdinalIgnoreCase).Count() != cols.Length)
                {
                    hintText.Text = "⚠ シート名、開始・終了行、A～XFDの列指定を確認してください。番号列は重複できません。";
                    return;
                }
                SelectedOptions = new SpecificationOptions { SheetName = sheetBox.Text.Trim(),
                    StartRow = start, EndRow = end, NameColumn = nameBox.Text.Trim(),
                    NumberColumns = string.Join(",", cols), NumberSeparator = separatorBox.Text,
                    DescriptionColumn = descriptionBox.Text.Trim() };
            }
            DialogResult = true;
        }
    }
}

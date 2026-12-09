using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Xml;
using System.Xml.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;

namespace CaptureTool
{
    public sealed class DescriptionPart : INotifyPropertyChanged
    {
        public string Text { get; set; }
        private bool selected;
        public bool IsChecked
        {
            get { return selected; }
            set { if (selected != value) { selected = value; OnPropertyChanged(); } }
        }
        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null)
        { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
    }

    /// <summary>
    /// 項目末尾の改行は表示上の空行を作らない。元の説明文字列は変更しない。
    /// </summary>
    public sealed class DescriptionDisplayConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return (value as string ?? string.Empty).TrimEnd('\r', '\n');
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    // 検索に一致しない選択中項目も表示し、説明と左ペインの選択を一致させる。
    internal sealed class SpecificationListEntry
    {
        public SpecificationItem Item { get; private set; }
        public string Display => Item.Display;
        public string FilterNote { get; private set; }

        internal SpecificationListEntry(SpecificationItem item, string filterNote)
        {
            Item = item;
            FilterNote = filterNote ?? "";
        }
    }

    // ドラッグ中の同一プロセスのデータだけを受け付ける。説明の選択状態は持ち込まない。
    internal sealed class DescriptionDragData
    {
        internal const string Format = "CaptureTool.DescriptionPart.1";
        internal static DescriptionDragData Current;
        internal readonly string Text;
        internal readonly string Token = Guid.NewGuid().ToString("N");

        internal DescriptionDragData(string text) { Text = text ?? ""; }

        internal static bool TryRead(IDataObject data, out DescriptionDragData value)
        {
            value = null;
            if (Current == null || data == null) return false;
            try
            {
                if (!data.GetDataPresent(Format, false)) return false;
                string token = data.GetData(Format, false) as string;
                if (!string.Equals(token, Current.Token, StringComparison.Ordinal)) return false;
                value = Current;
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("説明ドラッグデータの読取失敗: " + ex);
                value = null;
                return false;
            }
        }
    }

    internal sealed class DescriptionSnapshot
    {
        public string Text;
        public SpecificationItem Item;
        public long Version;
        public int LastIndex;
        public bool Advance;
        public bool ClearAfterCapture;
    }

    public partial class TestSpecificationWindow : Window
    {
        private readonly Settings settings;
        private readonly ObservableCollection<DescriptionPart> parts = new ObservableCollection<DescriptionPart>();
        private SpecificationResult active;
        private Dictionary<string, List<SpecificationItem>> byNumber = new Dictionary<string, List<SpecificationItem>>(StringComparer.Ordinal);
        private string activePath;
        private string currentSheet;
        private SpecificationItem currentItem;
        private long version;
        private bool updating;
        private bool allowClose;
        private bool loading;
        private bool restoringPreferences = true;
        private bool preferencesReadable = true;
        private readonly SpecificationPreferences preferences;
        private readonly DispatcherTimer noticeTimer = new DispatcherTimer();
        private string warningReason = "";
        internal bool IsSettingsDialogOpen { get; private set; }
        public event Action<string> WarningChanged;
        public event Action<string> CaptureStatusChanged;
        internal event Func<int, Task> CaptureSheetChangeRequested;
        private bool syncingCaptureSheets;
        private int confirmedCaptureSheetPosition;
        private List<KeyValuePair<int, string>> captureSheets = new List<KeyValuePair<int, string>>();
        private FrameworkElement descriptionDragSource;
        private DescriptionPart descriptionDragPart;
        private Point descriptionDragStart;
        private string lastLoadStatus = "";

        public TestSpecificationWindow(Settings value)
        {
            InitializeComponent();
            settings = value;
            partsList.ItemsSource = parts;
            noticeTimer.Tick += (sender, args) =>
            {
                noticeTimer.Stop();
                noticeBorder.Visibility = Visibility.Collapsed;
            };
            Closed += (sender, args) =>
            {
                noticeTimer.Stop();
                ResetDescriptionDrag();
            };

            string loadError;
            preferences = SpecificationPreferences.Load(out loadError);
            preferencesReadable = loadError == null;
            if (loadError != null)
                ShowPersistenceWarning("⚠ 試験仕様書の履歴・選択設定を読めません。設定ファイルを確認してください：" + loadError);

            selectFirstOnItemChangeCheck.IsChecked = preferences.SelectFirst;
            advanceCheck.IsChecked = preferences.Advance;
            clearAfterCaptureCheck.IsChecked = preferences.ClearAfterCapture;
            clearAfterCaptureCheck.IsEnabled = advanceCheck.IsChecked != true;
            restoringPreferences = false;
            UpdateSelectionOptionsToolTip();
            UpdateLoadToolTip();
            Closing += (s, e) => { if (!allowClose) { e.Cancel = true; Hide(); } };
            RefreshStatus();
        }

        public void CloseForExit() { allowClose = true; Close(); }

        private void SetMatchWarning(string reason)
        {
            warningReason = reason ?? "";
            string text = warningReason.Length == 0 ? "" : warningReason + " 表示中：" + CurrentLabel();
            warningText.Text = text;
            warningBorder.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            WarningChanged?.Invoke(text);
        }

        private bool IsEvidencePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(settings.FileName)) return false;
            try
            {
                return string.Equals(System.IO.Path.GetFullPath(path), System.IO.Path.GetFullPath(settings.FileName),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        private async void Open_Click(object sender, RoutedEventArgs e)
        {
            if (loading || IsSettingsDialogOpen) return;
            string path = null;
            int mode = 0;
            SpecificationOptions selectedOptions = null;
            IsSettingsDialogOpen = true;
            try
            {
                var config = new SpecificationImportWindow(settings) { Owner = this };
                if (config.ShowDialog() != true) return;
                mode = config.SelectedMode;
                selectedOptions = config.SelectedOptions;
                var dialog = new OpenFileDialog { Filter = "Excel ブック (*.xlsx)|*.xlsx", CheckFileExists = true };
                if (dialog.ShowDialog(this) != true) return;
                path = dialog.FileName;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("取込設定またはファイル選択の失敗: " + ex);
                ShowLoadStatus("⚠ 取込設定を開けません：" + ex.Message);
                return;
            }
            finally { IsSettingsDialogOpen = false; }

            await LoadSpecificationAsync(path, mode, selectedOptions, mode == 1);
        }

        private void Recent_Click(object sender, RoutedEventArgs e)
        {
            if (loading || IsSettingsDialogOpen) return;
            var menu = new ContextMenu { PlacementTarget = recentButton };
            menu.Items.Add(new MenuItem
            {
                Header = "現在の読込情報",
                IsEnabled = false,
                ToolTip = recentButton.ToolTip
            });
            menu.Items.Add(new Separator());
            if (preferences.Recent.Count == 0)
            {
                menu.Items.Add(new MenuItem { Header = "履歴はありません", IsEnabled = false });
            }
            else
            {
                foreach (var entry in preferences.Recent.ToArray())
                {
                    // メニュー項目ごとにファイルと設定の組を保持する。
                    var item = new MenuItem
                    {
                        Header = new TextBlock
                        {
                            Text = Path.GetFileName(entry.Path) + "  —  " + Path.GetDirectoryName(entry.Path),
                            MaxWidth = 600,
                            TextTrimming = TextTrimming.CharacterEllipsis
                        },
                        ToolTip = entry.Path + "\nシート: " + entry.Options.SheetName +
                                  " / 項目: " + entry.Options.NameColumn +
                                  " / 番号: " + entry.Options.NumberColumns +
                                  " / 説明: " + entry.Options.DescriptionColumn
                    };
                    item.Click += async (sender2, e2) =>
                    {
                        if (loading || IsSettingsDialogOpen) return;
                        await LoadSpecificationAsync(entry.Path, entry.Mode, entry.Options.Clone(), false);
                    };
                    menu.Items.Add(item);
                }
            }
            menu.IsOpen = true;
        }

        private async Task LoadSpecificationAsync(string path, int mode,
            SpecificationOptions selectedOptions, bool detect)
        {
            if (loading) return;
            loading = true;
            ShowLoadStatus("読込中…（完了までは前の内容を表示します）");
            RefreshStatus();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var loaded = await Task.Run(() =>
                {
                    // 履歴からは再推定せず、成功時に保存した列・行をそのまま使う。
                    var options = detect ? SpecificationReader.Detect(path) : selectedOptions;
                    return Tuple.Create(options, SpecificationReader.Read(path, options));
                });
                if (allowClose) return;
                var optionsUsed = loaded.Item1;
                var result = loaded.Item2;
                if (result.Items.Count == 0)
                {
                    ShowLoadStatus("⚠ 対象項目が0件です。取込設定のシート名・列・開始行を確認してください。前の結果は維持します。");
                    return;
                }

                SetItem(null);
                active = result;
                activePath = path;
                byNumber = result.Items.Where(x => !string.IsNullOrEmpty(x.Key))
                    .GroupBy(x => x.Key, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
                settings.SpecImportMode = mode;
                settings.SpecSheetName = optionsUsed.SheetName;
                settings.SpecNameColumn = optionsUsed.NameColumn;
                settings.SpecNumberColumns = optionsUsed.NumberColumns;
                settings.SpecDescriptionColumn = optionsUsed.DescriptionColumn;
                settings.SpecNumberSeparator = optionsUsed.NumberSeparator;
                settings.SpecStartRow = optionsUsed.StartRow;
                settings.SpecEndRow = optionsUsed.EndRow;
                preferences.Remember(path, mode, optionsUsed);
                SavePreferences();
                updating = true;
                searchBox.Text = "";
                updating = false;
                UpdateItemList();
                SyncSheet(currentSheet, true);
                Title = "試験項目 - " + System.IO.Path.GetFileName(activePath);
                string notes = result.MissingNumber > 0 ? " ⚠ 番号未設定 " + result.MissingNumber + "件。" : "";
                if (result.UnsupportedNumberFormats > 0)
                    notes += " ⚠ 番号の表示書式を確認してください：" + result.UnsupportedNumberFormats + "件。";
                if (result.MissingFormulaValues > 0)
                    notes += " ⚠ 計算結果未保存：" + result.MissingFormulaValues + "件。Excelで再計算・保存してから再読込してください。";
                string guess = mode == 1
                    ? (detect ? " 推定：" : " 保存済み設定：") + optionsUsed.SheetName + "／" + optionsUsed.NameColumn + "・" +
                      optionsUsed.NumberColumns + "・" + optionsUsed.DescriptionColumn + "列／" + optionsUsed.StartRow + "行～。"
                    : "";
                string guide = currentItem == null ? " 左の一覧から項目を選択してください。" : "";
                string same = IsEvidencePath(activePath)
                    ? " ⚠ キャプチャ先と同一ファイルです。仕様書はディスク上の保存済み内容を読み込みます。" : "";
                ShowLoadStatus(string.Format("{0}件読込（{1:0.00}秒）。", result.Items.Count, watch.Elapsed.TotalSeconds)
                    + notes + guess + guide + same);
                System.Diagnostics.Debug.WriteLine(string.Format(
                    "仕様書読込完了: 件数={0}, 番号未設定={1}, 説明あり={2}, 時間={3:0.00}秒",
                    result.Items.Count, result.MissingNumber,
                    result.Items.Count(x => !string.IsNullOrWhiteSpace(x.Description)), watch.Elapsed.TotalSeconds));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("試験仕様書読込失敗: " + ex);
                ShowLoadStatus("⚠ 読込失敗：" + ex.Message + "。前の取込結果は維持します。詳細はデバッグ出力を確認してください。");
            }
            finally
            {
                loading = false;
                if (!allowClose) RefreshStatus();
            }
        }

        private void SplitSettings_Click(object sender, RoutedEventArgs e)
        {
            if (loading || IsSettingsDialogOpen) return;
            IsSettingsDialogOpen = true;
            try
            {
                var dialog = new DescriptionSplitWindow(settings) { Owner = this };
                if (dialog.ShowDialog() != true) return;
                bool changed = settings.SpecSplitMode != dialog.SelectedMode;
                settings.SpecSplitMode = dialog.SelectedMode;
                settings.SpecSplitDelimiter = dialog.SelectedDelimiter;
                if (changed) RebuildParts();
                else RefreshStatus();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("分解設定の表示失敗: " + ex);
                SetActionStatus("⚠ 分解設定を開けません：" + ex.Message);
            }
            finally { IsSettingsDialogOpen = false; }
        }

        private void UpdateItemList()
        {
            if (itemList == null) return;
            string text = (searchBox.Text ?? "").Trim();
            var filtered = active == null ? new List<SpecificationItem>() :
                active.Items.Where(x => text.Length == 0 ||
                    x.Display.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            bool pinned = currentItem != null && active != null && active.Items.Contains(currentItem) &&
                          !filtered.Contains(currentItem);
            if (pinned) filtered.Insert(0, currentItem);
            var entries = filtered.Select(x => new SpecificationListEntry(x,
                pinned && ReferenceEquals(x, currentItem) ? "選択中（検索条件の対象外）" : "")).ToList();
            updating = true;
            try
            {
                itemList.ItemsSource = entries;
                itemList.SelectedItem = entries.FirstOrDefault(x => ReferenceEquals(x.Item, currentItem));
            }
            finally { updating = false; }
        }

        private void Search_Changed(object sender, TextChangedEventArgs e)
        { if (!updating && itemList != null) UpdateItemList(); }

        private void Item_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (updating || !(itemList.SelectedItem is SpecificationListEntry entry)) return;
            SetItem(entry.Item);
            if (warningReason.Length > 0) SetMatchWarning(warningReason);
        }

        private void SetItem(SpecificationItem item)
        {
            if (ReferenceEquals(currentItem, item)) return;
            currentItem = item;
            version++;
            RebuildParts();
            // 説明の分解設定変更時ではなく、試験項目が切り替わったときだけ適用する。
            if (item != null && selectFirstOnItemChangeCheck.IsChecked == true && parts.Count > 0)
                parts[0].IsChecked = true;
            UpdateItemList();
            if (itemList.SelectedItem != null)
                itemList.ScrollIntoView(itemList.SelectedItem);
        }

        internal void SetCaptureSheets(IEnumerable<KeyValuePair<int, string>> sheets,
            int position, bool available, bool pending)
        {
            var next = available && sheets != null ? sheets.ToList() : new List<KeyValuePair<int, string>>();
            if (next.Count == 0) next.Add(new KeyValuePair<int, string>(0, "未選択"));
            syncingCaptureSheets = true;
            try
            {
                if (!captureSheets.SequenceEqual(next))
                {
                    captureSheets = next;
                    captureSheetSelect.ItemsSource = captureSheets;
                }
                confirmedCaptureSheetPosition = position;
                captureSheetSelect.SelectedValue = available ? position : 0;
                captureSheetSelect.IsEnabled = available && !pending;
                sheetChangeStatus.Text = pending ? "切替中…" : available ? "" : "未選択";
            }
            finally { syncingCaptureSheets = false; }
        }

        private async void CaptureSheet_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingCaptureSheets || !(captureSheetSelect.SelectedValue is int position) ||
                position == confirmedCaptureSheetPosition) return;
            if (IsSettingsDialogOpen)
            {
                syncingCaptureSheets = true;
                try { captureSheetSelect.SelectedValue = confirmedCaptureSheetPosition; }
                finally { syncingCaptureSheets = false; }
                return;
            }
            var change = CaptureSheetChangeRequested;
            if (change == null) return;
            try { await change(position); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("キャプチャ先シート切替失敗: " + ex);
                SetActionStatus("⚠ シートを切り替えられません：" + ex.Message);
            }
        }

        public void SyncSheet(string sheetName, bool force = false)
        {
            if (!force && currentSheet == sheetName) return;
            currentSheet = sheetName;
            if (active == null) { SetMatchWarning(""); return; }
            var numbers = SpecificationReader.FindNumbers(sheetName ?? "");
            if (numbers.Count == 0)
            {
                SetMatchWarning("⚠ シート「" + (sheetName ?? "未選択") +
                    "」から試験番号を特定できません。項目を維持しています。");
                return;
            }
            SpecificationItem found = null;
            string match = null;
            List<SpecificationItem> matching = null;
            int matchingNumbers = 0;
            foreach (string n in numbers)
            {
                List<SpecificationItem> matches;
                if (!byNumber.TryGetValue(n, out matches) || matches.Count == 0) continue;
                matchingNumbers++;
                if (found == null) { found = matches[0]; match = n; matching = matches; }
            }
            if (found == null)
            {
                SetMatchWarning("⚠ シート「" + sheetName + "」の番号に一致する項目がありません。項目を維持しています。");
                return;
            }
            SetItem(found);
            if (matching.Count > 1 || matchingNumbers > 1)
                SetMatchWarning("⚠ シート「" + sheetName + "」は複数一致します。最初の一致「" +
                    match + "」、仕様書の先頭（行 " + found.Row + "）を使用します。");
            else SetMatchWarning("");
        }

        private string CurrentLabel() { return currentItem == null ? "なし" : currentItem.Display; }

        private void AddPart(string text, int index = -1)
        {
            var part = new DescriptionPart { Text = text };
            part.PropertyChanged += Part_Changed;
            if (index < 0) parts.Add(part); else parts.Insert(index, part);
        }

        private void RebuildParts()
        {
            foreach (var p in parts) p.PropertyChanged -= Part_Changed;
            parts.Clear();
            foreach (string text in DescriptionSplitter.Split(currentItem?.Description, settings.SpecSplitMode))
                AddPart(text);
            version++;
            if (descriptionGuide != null)
            {
                descriptionGuide.Visibility = parts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                descriptionGuide.Text = currentItem == null
                    ? "左側の試験項目をクリックすると、ここに説明を表示します。"
                    : "この項目の説明欄は空です。";
            }
            System.Diagnostics.Debug.WriteLine(string.Format(
                "試験項目表示: 選択={0}, 説明文字数={1}, 分解件数={2}",
                currentItem != null, currentItem?.Description?.Length ?? 0, parts.Count));
            RefreshStatus();
        }

        private void Part_Changed(object sender, PropertyChangedEventArgs e)
        { version++; RefreshStatus(); }

        private void Options_Changed(object sender, RoutedEventArgs e)
        {
            if (restoringPreferences || advanceCheck == null || clearAfterCaptureCheck == null ||
                selectFirstOnItemChangeCheck == null || settings == null || preferences == null) return;
            // 次の説明へ移動する場合は解除オプションより移動を優先する。
            // 無効化された解除設定のチェック値は記憶し、次へ移動をOFFにすると復元する。
            clearAfterCaptureCheck.IsEnabled = advanceCheck.IsChecked != true;
            preferences.SelectFirst = selectFirstOnItemChangeCheck.IsChecked == true;
            preferences.Advance = advanceCheck.IsChecked == true;
            preferences.ClearAfterCapture = clearAfterCaptureCheck.IsChecked == true;
            SavePreferences();
            version++;
            UpdateSelectionOptionsToolTip();
            RefreshStatus();
        }

        private void SelectionOptions_Click(object sender, RoutedEventArgs e)
        {
            selectionOptionsButton.ContextMenu.PlacementTarget = selectionOptionsButton;
            selectionOptionsButton.ContextMenu.IsOpen = true;
        }

        private void UpdateSelectionOptionsToolTip()
        {
            selectionOptionsButton.ToolTip =
                "項目切替時に最初の説明を選択：" + (selectFirstOnItemChangeCheck.IsChecked ? "オン" : "オフ") +
                "\n撮影後に次の説明を選択：" + (advanceCheck.IsChecked ? "オン" : "オフ") +
                "\n撮影後に説明の選択を解除：" +
                (advanceCheck.IsChecked ? "次の説明への移動を優先" : clearAfterCaptureCheck.IsChecked ? "オン" : "オフ");
        }

        private void UpdateLoadToolTip()
        {
            recentButton.ToolTip = "現在表示中：" + (activePath ?? "未読込") +
                "\n最終通知：" + (lastLoadStatus.Length == 0 ? "なし" : lastLoadStatus) +
                "\n最近の仕様書は、そのときの取込設定で再読込します。";
        }

        // マウスのチェック切替はボタンを離すまで保留する。
        // ドラッグへ移行した場合はクリック扱いにせず、元のチェック状態を保持する。
        private void Description_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!(sender is FrameworkElement row) || !(row.DataContext is DescriptionPart part))
                return;
            ResetDescriptionDrag();
            descriptionDragSource = row;
            descriptionDragPart = part;
            descriptionDragStart = e.GetPosition(row);
            var check = row is Panel panel ? panel.Children.OfType<CheckBox>().FirstOrDefault() : null;
            check?.Focus();
            row.CaptureMouse();
            e.Handled = true;
        }

        private void Description_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (descriptionDragSource == null || descriptionDragPart == null ||
                e.LeftButton != MouseButtonState.Pressed) return;
            Point point = e.GetPosition(descriptionDragSource);
            if (Math.Abs(point.X - descriptionDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(point.Y - descriptionDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            if (loading || IsSettingsDialogOpen || !parts.Contains(descriptionDragPart)) return;
            var row = descriptionDragSource;
            var payload = new DescriptionDragData(descriptionDragPart.Text);
            ResetDescriptionDrag();
            var data = new DataObject();
            // HWNDをまたぐOLE転送では文字列トークンだけを渡し、説明本文はプロセス内で保持する。
            data.SetData(DescriptionDragData.Format, payload.Token);
            DescriptionDragData.Current = payload;
            try
            {
                e.Handled = true;
                DragDrop.DoDragDrop(row, data, DragDropEffects.Copy);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("説明ドラッグ失敗: " + ex);
                SetActionStatus("⚠ 説明をドラッグできません：" + ex.Message);
            }
            finally { DescriptionDragData.Current = null; ResetDescriptionDrag(); }
        }

        private void Description_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var row = descriptionDragSource;
            var part = descriptionDragPart;
            if (row == null || part == null) return;
            Point point = e.GetPosition(row);
            bool inside = point.X >= 0 && point.Y >= 0 &&
                          point.X <= row.ActualWidth && point.Y <= row.ActualHeight;
            ResetDescriptionDrag();
            if (inside && parts.Contains(part)) part.IsChecked = !part.IsChecked;
            e.Handled = true;
        }

        private void Description_LostMouseCapture(object sender, MouseEventArgs e)
        {
            descriptionDragSource = null;
            descriptionDragPart = null;
        }

        private void ResetDescriptionDrag()
        {
            var row = descriptionDragSource;
            descriptionDragSource = null;
            descriptionDragPart = null;
            if (row != null && row.IsMouseCaptured) row.ReleaseMouseCapture();
        }

        internal void NotifyDescriptionDropResult(string message) { SetActionStatus(message); }

        private void ShowPersistenceWarning(string message)
        {
            persistenceStatus.Text = message;
            persistenceStatus.Visibility = Visibility.Visible;
        }

        private void SavePreferences()
        {
            // 読込不能なファイルを既定値で上書きしない。
            if (!preferencesReadable) return;
            try
            {
                preferences.Save();
                persistenceStatus.Visibility = Visibility.Collapsed;
                persistenceStatus.Text = "";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("仕様書の設定保存失敗: " + ex);
                ShowPersistenceWarning("⚠ 試験仕様書の履歴・選択設定を保存できません：" + ex.Message);
            }
        }

        private void RefreshStatus()
        {
            if (actionStatus == null || settings == null) return;
            int selectedCount = parts.Count(p => p.IsChecked);
            string status = "説明の選択：" + selectedCount + "件。";
            actionStatus.Text = loading ? "読込中・" + status : status;

            // メイン画面への通知は従来どおり維持する。
            CaptureStatusChanged?.Invoke(loading
                ? "⚠ 仕様書の読込中です。表示中の選択が対象です。 " + status
                : status);
        }

        private void SetActionStatus(string text)
        {
            // 選択件数はボタン横に残し、操作結果や警告は一時通知で表示する。
            actionStatus.ToolTip = text;
            ShowNotice(text);
            CaptureStatusChanged?.Invoke(text);
        }

        private void ShowLoadStatus(string text)
        {
            lastLoadStatus = text ?? "";
            UpdateLoadToolTip();
            ShowNotice(text);
        }

        private void ShowNotice(string text)
        {
            if (allowClose || noticeBorder == null) return;
            bool warning = (text ?? "").IndexOf("⚠", StringComparison.Ordinal) >= 0;
            noticeTimer.Stop();
            noticeText.Text = text ?? "";
            noticeText.Foreground = warning ? Brushes.Black : Brushes.White;
            noticeBorder.Background = warning ? Brushes.LemonChiffon : Brushes.DimGray;
            noticeBorder.BorderBrush = warning ? Brushes.DarkGoldenrod : Brushes.Gray;
            noticeBorder.Visibility = Visibility.Visible;
            noticeTimer.Interval = TimeSpan.FromSeconds(warning ? 8 : 3);
            noticeTimer.Start();
        }

        internal void PublishCaptureStatus() { RefreshStatus(); }

        private void SelectAll_Click(object sender, RoutedEventArgs e) { foreach (var p in parts) p.IsChecked = true; }
        private void ClearSelection_Click(object sender, RoutedEventArgs e) { foreach (var p in parts) p.IsChecked = false; }

        private void Merge_Click(object sender, RoutedEventArgs e)
        {
            int[] selected = parts.Select((p, i) => new { p, i }).Where(x => x.p.IsChecked).Select(x => x.i).ToArray();
            if (selected.Length < 2 || selected[selected.Length - 1] - selected[0] + 1 != selected.Length)
            { SetActionStatus("⚠ 連続する2件以上を選択してください。"); return; }
            string text = string.Concat(selected.Select(i => parts[i].Text));
            int index = selected[0];
            for (int i = selected.Length - 1; i >= 0; i--)
            { parts[selected[i]].PropertyChanged -= Part_Changed; parts.RemoveAt(selected[i]); }
            AddPart(text, index);
            parts[index].IsChecked = true;
            version++;
            RefreshStatus();
        }

        private void ManualSplit_Click(object sender, RoutedEventArgs e)
        {
            var selected = parts.Where(p => p.IsChecked).ToArray();
            if (selected.Length != 1) { SetActionStatus("⚠ 分割する項目を1件選択してください。"); return; }
            string delimiter = (settings.SpecSplitDelimiter ?? "").Replace("\\r", "\r").Replace("\\n", "\n");
            if (delimiter.Length == 0) { SetActionStatus("⚠ 分解設定で区切り文字を指定してください。"); return; }
            var values = DescriptionSplitter.SplitByDelimiter(selected[0].Text, delimiter);
            if (values.Count < 2) { SetActionStatus("⚠ 指定した区切りでは2件以上に分割できません。"); return; }
            int index = parts.IndexOf(selected[0]);
            selected[0].PropertyChanged -= Part_Changed;
            parts.RemoveAt(index);
            foreach (string value in values) AddPart(value, index++);
            version++;
            RefreshStatus();
        }

        internal DescriptionSnapshot Snapshot()
        {
            RefreshStatus();
            // 手入力欄の有効・無効とは独立し、選択されている説明を使う。
            // 読込中も、画面に表示されている従来の選択を対象とする。
            if (IsSettingsDialogOpen || currentItem == null) return null;
            var selected = parts.Select((p, i) => new { p, i }).Where(x => x.p.IsChecked).ToArray();
            System.Diagnostics.Debug.WriteLine("仕様書の撮影時選択件数: " + selected.Length);
            if (selected.Length == 0) return null;
            return new DescriptionSnapshot {
                Text = string.Concat(selected.Select(x => x.p.Text)),
                Item = currentItem, Version = version, LastIndex = selected.Last().i,
                Advance = advanceCheck.IsChecked == true,
                ClearAfterCapture = clearAfterCaptureCheck.IsChecked == true
            };
        }

        internal void Captured(DescriptionSnapshot snapshot, string sheetName, string cellAddress)
        {
            if (snapshot == null) return;
            bool selectionUnchanged = snapshot.Version == version && ReferenceEquals(snapshot.Item, currentItem);
            if (selectionUnchanged && (snapshot.Advance || snapshot.ClearAfterCapture))
            {
                foreach (var p in parts) p.IsChecked = false;
                if (snapshot.Advance && snapshot.LastIndex + 1 < parts.Count)
                    parts[snapshot.LastIndex + 1].IsChecked = true;
            }
            string suffix = !selectionUnchanged
                ? " 選択が変更されたため現在の選択を維持しました。"
                : snapshot.Advance && snapshot.LastIndex + 1 >= parts.Count
                    ? " 最後の説明です。"
                    : "";
            SetActionStatus("画像の説明を反映：シート「" + sheetName + "」の " + cellAddress +
                "（ファイルへの保存は別）。" + suffix);
        }

        internal void CaptureFailedWarning()
        { SetActionStatus("⚠ 説明付き画像の挿入を完了できませんでした。画像が既に追加されていないか確認してください。選択は維持しています。"); }

        internal void DescriptionVerificationWarning(string sheetName, string cellAddress)
        {
            SetActionStatus("⚠ 画像は追加されましたが、説明の反映を確認できません。シート「" +
                sheetName + "」" + cellAddress + " を確認してください。選択は維持しています。");
        }

        internal void FocusWarning()
        { SetActionStatus("⚠ 撮影対象へフォーカスを移してからウィンドウ撮影してください。"); }
        internal void PendingSheetWarning()
        { SetActionStatus("⚠ シート切替の完了後、もう一度撮影してください。"); }
        internal void SettingsDialogWarning()
        { SetActionStatus("⚠ 設定ダイアログを閉じてから撮影してください。"); }
        internal void TooLongWarning()
        { SetActionStatus("⚠ 選択した説明が32767文字を超えています。選択を減らしてください。"); }
        internal void ManualDraftTakesPriority()
        { SetActionStatus("⚠ 手入力の説明を優先しました。自動説明は適用・移動していません。"); }
    }

    /// <summary>
    /// 選択動作と最近の仕様書を、setting.xml と同じフォルダーに別ファイルで保存する。
    /// 説明本文・画像・項目選択は保存しない。
    /// </summary>
    internal sealed class SpecificationPreferences
    {
        private const int MaxHistory = 3;
        internal bool SelectFirst;
        internal bool Advance;
        internal bool ClearAfterCapture = true;
        internal readonly List<SpecificationHistoryEntry> Recent = new List<SpecificationHistoryEntry>();

        internal static string FilePath
        {
            get
            {
                // Settings.SettingFile と同じ、実行ファイルのあるフォルダーに保存する。
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestSpecificationState.xml");
            }
        }

        internal static SpecificationPreferences Load(out string error)
        {
            error = null;
            var state = new SpecificationPreferences();
            try
            {
                string path = FilePath;
                if (!File.Exists(path)) return state;
                var readerSettings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = 100000
                };
                XDocument doc;
                using (var reader = XmlReader.Create(path, readerSettings))
                    doc = XDocument.Load(reader);
                var root = doc.Element("TestSpecificationState");
                if (root == null) throw new FormatException("設定ファイルの形式が不正です。");

                var check = root.Element("SelectionOptions");
                if (check == null) throw new FormatException("選択設定がありません。");
                state.SelectFirst = ReadBool(check, "SelectFirst");
                state.Advance = ReadBool(check, "Advance");
                state.ClearAfterCapture = ReadBool(check, "ClearAfterCapture");

                var history = root.Element("RecentFiles");
                if (history != null)
                {
                    foreach (var item in history.Elements("File"))
                    {
                        string savedPath = (string)item.Element("Path");
                        int mode = ReadInt(item, "Mode");
                        if (string.IsNullOrWhiteSpace(savedPath) || !Path.IsPathRooted(savedPath) ||
                            mode < 0 || mode > 2)
                            throw new FormatException("履歴のファイル名または取込方法が不正です。");

                        var options = new SpecificationOptions
                        {
                            SheetName = (string)item.Element("SheetName"),
                            NameColumn = (string)item.Element("NameColumn"),
                            NumberColumns = (string)item.Element("NumberColumns"),
                            DescriptionColumn = (string)item.Element("DescriptionColumn"),
                            NumberSeparator = (string)item.Element("NumberSeparator"),
                            StartRow = ReadInt(item, "StartRow"),
                            EndRow = ReadInt(item, "EndRow")
                        };
                        if (string.IsNullOrWhiteSpace(options.SheetName) ||
                            string.IsNullOrWhiteSpace(options.NameColumn) ||
                            string.IsNullOrWhiteSpace(options.NumberColumns) ||
                            string.IsNullOrWhiteSpace(options.DescriptionColumn) ||
                            options.NumberSeparator == null ||
                            options.StartRow < 1 || options.StartRow > 1048576 ||
                            options.EndRow < 0 || options.EndRow > 1048576 ||
                            (options.EndRow != 0 && options.EndRow < options.StartRow))
                            throw new FormatException("履歴の取込設定が不正です。");

                        string normalizedPath = Path.GetFullPath(savedPath);
                        if (!state.Recent.Any(x => string.Equals(x.Path, normalizedPath, StringComparison.OrdinalIgnoreCase)))
                            state.Recent.Add(new SpecificationHistoryEntry
                            {
                                Path = normalizedPath, Mode = mode, Options = options
                            });
                        if (state.Recent.Count == MaxHistory) break;
                    }
                }
                return state;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("仕様書の設定読込失敗: " + ex);
                error = ex.Message;
                // 壊れた設定を一部だけ使わず、ファイル自体も上書きしない。
                return new SpecificationPreferences();
            }
        }

        private static bool ReadBool(XElement element, string name)
        {
            bool value;
            if (!bool.TryParse((string)element.Attribute(name), out value))
                throw new FormatException("選択設定 " + name + " が不正です。");
            return value;
        }

        private static int ReadInt(XElement element, string name)
        {
            int value;
            if (!int.TryParse((string)element.Element(name), out value))
                throw new FormatException("履歴の " + name + " が不正です。");
            return value;
        }

        internal void Remember(string path, int mode, SpecificationOptions options)
        {
            string normalized = Path.GetFullPath(path);
            Recent.RemoveAll(x => string.Equals(x.Path, normalized, StringComparison.OrdinalIgnoreCase));
            Recent.Insert(0, new SpecificationHistoryEntry
            {
                Path = normalized, Mode = mode, Options = options.Clone()
            });
            if (Recent.Count > MaxHistory)
                Recent.RemoveRange(MaxHistory, Recent.Count - MaxHistory);
        }

        internal void Save()
        {
            var root = new XElement("TestSpecificationState",
                new XAttribute("Version", "1"),
                new XElement("SelectionOptions",
                    new XAttribute("SelectFirst", SelectFirst),
                    new XAttribute("Advance", Advance),
                    new XAttribute("ClearAfterCapture", ClearAfterCapture)),
                new XElement("RecentFiles", Recent.Select(entry =>
                    new XElement("File",
                        new XElement("Path", entry.Path),
                        new XElement("Mode", entry.Mode),
                        new XElement("SheetName", entry.Options.SheetName),
                        new XElement("NameColumn", entry.Options.NameColumn),
                        new XElement("NumberColumns", entry.Options.NumberColumns),
                        new XElement("DescriptionColumn", entry.Options.DescriptionColumn),
                        new XElement("NumberSeparator", entry.Options.NumberSeparator ?? ""),
                        new XElement("StartRow", entry.Options.StartRow),
                        new XElement("EndRow", entry.Options.EndRow)))));

            string path = FilePath;
            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            // 同じフォルダーに書き切ってから置き換え、途中失敗時は従来ファイルを残す。
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                new XDocument(root).Save(temporary);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }
        }
    }

    internal sealed class SpecificationHistoryEntry
    {
        internal string Path;
        internal int Mode;
        internal SpecificationOptions Options;
    }
}

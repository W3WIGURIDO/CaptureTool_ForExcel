using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace CaptureTool
{
    /// <summary>
    /// ImageGridWindow.xaml の相互作用ロジック
    /// </summary>
    public partial class ImageGridWindow : Window
    {
        private ImageGridSource imageGridSource;
        private bool isOK = false;
        private bool allowClose;
        private bool closeRequested;
        private bool isClosedForEditing;
        private Photo[] pendingPhotos;
        private bool pendingPhotosFromCapture;
        private bool pendingScrollToBottom;
        private int photoRefreshVersion;
        private int photoSourceVersion;
        internal Func<bool> CaptureAutoUpdateEnabled { get; set; }
        private readonly System.Windows.Threading.DispatcherTimer descriptionDropNoticeTimer =
            new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        private int deleteSelectionVersion;
        public int DeleteSelectionVersion => deleteSelectionVersion;
        public bool IsDeleteSelectionMode => imageGridSource.EnableCheckBox;
        public string ActiveSheetName { get; private set; }
        public bool IsClosedForEditing => isClosedForEditing;
        internal bool IsCloseRequested => closeRequested;
        private readonly System.Windows.Threading.DispatcherTimer savedStatusTimer =
            new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        public event Action<Photo> EditDescriptionRequested;
        public event Action<ImageGridWindow, Photo> InlineDescriptionCommitRequested;
        public event Action<ImageGridWindow> InlineCloseRequested;
        public event Action<ImageGridWindow, Photo[]> DeleteImagesRequested;
        public event Action<ImageGridWindow> UndoDeleteRequested;
        public event Action<ImageGridWindow, Photo, string> DescriptionDropRequested;

        public void SetUndoAvailability(bool available)
        {
            undoDeleteButton.IsEnabled = available;
        }
        public ImageGridWindow(ImageGridSource imageGridSource)
        {
            InitializeComponent();
            DataContext = imageGridSource;
            this.imageGridSource = imageGridSource;
            savedStatusTimer.Tick += (sender, args) =>
            {
                savedStatusTimer.Stop();
                foreach (var photo in imageGridSource.Photos ?? new Photo[0])
                    if (!photo.HasDirtyDescription && !photo.IsCommitPending &&
                        photo.StatusText == "保存済み")
                        photo.StatusText = string.Empty;
            };
            Closing += ImageGridWindow_Closing;
            descriptionDropNoticeTimer.Tick += (sender, args) =>
            {
                descriptionDropNoticeTimer.Stop();
                descriptionDropNoticeBorder.Visibility = Visibility.Collapsed;
            };
            Closed += (sender, args) =>
            {
                isClosedForEditing = true;
                savedStatusTimer.Stop();
                descriptionDropNoticeTimer.Stop();
                CancelPendingRefreshAndScroll();
            };
            IsVisibleChanged += (sender, args) =>
            {
                if (IsVisible && pendingScrollToBottom && pendingPhotos == null)
                    ScheduleScrollToBottom();
            };
        }

        public void SetInlineMode(bool enabled)
        {
            imageGridSource.InlineMode = enabled;
        }

        public Photo[] Photos => imageGridSource.Photos ?? new Photo[0];

        // シート変更時は旧シートの編集・画像を混ぜない。呼び出し元が先に未確定入力を反映する。
        public void ShowSheet(string sheetName, Photo[] photos)
        {
            if (isClosedForEditing || string.IsNullOrEmpty(sheetName) || photos == null ||
                photos.Any(p => p.Entry == null || p.Entry.SheetName != sheetName))
                throw new InvalidOperationException("画像一覧のシート情報を更新できません。");
            if (ActiveSheetName != null && ActiveSheetName != sheetName)
                EndDeleteSelection();
            photoSourceVersion++;
            CancelPendingRefreshAndScroll();
            savedStatusTimer.Stop();
            imagePopupGrid.Visibility = Visibility.Hidden;
            imagePopup.Source = null;
            photoListView.SelectedItems.Clear();
            imageGridSource.Photos = photos;
            ActiveSheetName = sheetName;
            Title = string.Format("シート：[{0}]の画像一覧", sheetName);
        }

        public void ClearWorkbook()
        {
            EndDeleteSelection();
            photoSourceVersion++;
            CancelPendingRefreshAndScroll();
            savedStatusTimer.Stop();
            imagePopupGrid.Visibility = Visibility.Hidden;
            imagePopup.Source = null;
            photoListView.SelectedItems.Clear();
            imageGridSource.Photos = new Photo[0];
            ActiveSheetName = null;
            Title = "画像一覧";
            SetUndoAvailability(false);
        }

        private static bool SameImage(Photo left, Photo right)
        {
            var a = left.Entry;
            var b = right.Entry;
            return a != null && b != null &&
                   a.SheetName == b.SheetName && a.Index == b.Index &&
                   a.StartRow == b.StartRow && a.StartColumn == b.StartColumn &&
                   a.PictureName == b.PictureName;
        }

        public void SetPhotos(Photo[] photos, bool scrollToBottom = false)
        {
            if (photos == null || isClosedForEditing ||
                (ActiveSheetName != null &&
                 photos.Any(p => p.Entry == null || p.Entry.SheetName != ActiveSheetName)))
                return;
            photoRefreshVersion++;
            pendingScrollToBottom |= scrollToBottom;
            // 配列を差し替えるとWPFがTextBoxを作り直す。入力中は最新の更新だけ保留する。
            if (HasFocusedDescriptionEditor())
            {
                pendingPhotos = photos;
                pendingPhotosFromCapture = scrollToBottom;
                return;
            }
            pendingPhotos = null;
            pendingPhotosFromCapture = false;
            // 自動更新では写真とTextBoxを可能な限り再利用し、未確定の内容を保持する。
            var existing = Photos.Where(p => p.Entry != null)
                .GroupBy(p => p.Entry.Index)
                .ToDictionary(group => group.Key,
                    group => group.FirstOrDefault(p => !p.HasDirtyDescription && !p.IsCommitPending)
                             ?? group.First());
            for (int i = 0; i < photos.Length; i++)
            {
                Photo photo = photos[i];
                if (photo.Entry == null || !existing.TryGetValue(photo.Entry.Index, out Photo old) ||
                    !SameImage(old, photo))
                    continue;
                if (!old.HasDirtyDescription && !old.IsCommitPending)
                    old.Description = photo.Description;
                old.Entry = photo.Entry;
                photos[i] = old;
            }
            // アンカーが変わった画像の入力中テキストを捨てない。
            var unmatched = Photos.Where(p => (p.HasDirtyDescription || p.IsCommitPending) &&
                !photos.Any(item => ReferenceEquals(item, p))).ToArray();
            imageGridSource.Photos = photos.Concat(unmatched).ToArray();
            foreach (var photo in unmatched)
            {
                photo.StatusText = "画像が変更されました";
                photo.StatusDetail = "編集中の説明を保持しています。対象画像を確認してください。";
            }
            if (pendingScrollToBottom) ScheduleScrollToBottom();
        }

        private bool HasFocusedDescriptionEditor()
        {
            return Keyboard.FocusedElement is TextBox editor &&
                   editor.DataContext is Photo photo && Photos.Contains(photo);
        }

        private bool IsCaptureAutoUpdateEnabled()
        {
            return CaptureAutoUpdateEnabled == null || CaptureAutoUpdateEnabled();
        }

        private void CancelPendingRefreshAndScroll()
        {
            pendingPhotos = null;
            pendingPhotosFromCapture = false;
            pendingScrollToBottom = false;
            photoRefreshVersion++;
            foreach (var photo in Photos) photo.IsDescriptionDropTarget = false;
        }

        // レイアウトと一覧差替えの後に最下部へ移動する。選択・フォーカス・前面状態は変更しない。
        private void ScheduleScrollToBottom()
        {
            int sourceVersion = photoSourceVersion;
            int refreshVersion = photoRefreshVersion;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (isClosedForEditing || sourceVersion != photoSourceVersion ||
                    refreshVersion != photoRefreshVersion || !pendingScrollToBottom)
                    return;
                if (!IsCaptureAutoUpdateEnabled())
                {
                    pendingScrollToBottom = false;
                    return;
                }
                if (!IsVisible || pendingPhotos != null || HasFocusedDescriptionEditor()) return;
                photoListView.UpdateLayout();
                var scroll = FindVisualChild<ScrollViewer>(photoListView);
                if (scroll == null) return;
                scroll.ScrollToEnd();
                pendingScrollToBottom = false;
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T found) return found;
                var nested = FindVisualChild<T>(child);
                if (nested != null) return nested;
            }
            return null;
        }

        internal void ShowDescriptionDropNotice(string message)
        {
            if (isClosedForEditing) return;
            descriptionDropNoticeTimer.Stop();
            descriptionDropNoticeText.Text = message ?? "";
            descriptionDropNoticeBorder.Visibility = Visibility.Visible;
            descriptionDropNoticeTimer.Start();
        }

        private bool CanAcceptDescriptionDrop(Photo photo)
        {
            return !isClosedForEditing && !closeRequested && !IsDeleteSelectionMode &&
                   photo != null && photo.Entry != null && Photos.Contains(photo) &&
                   photo.Entry.SheetName == ActiveSheetName &&
                   !photo.HasDirtyDescription && !photo.IsCommitPending;
        }

        private void Description_DragOver(object sender, DragEventArgs e)
        {
            var photo = (sender as FrameworkElement)?.DataContext as Photo;
            DescriptionDragData payload;
            bool allowed = DescriptionDragData.TryRead(e.Data, out payload) &&
                           (e.AllowedEffects & DragDropEffects.Copy) != 0 &&
                           DescriptionDropRequested != null && CanAcceptDescriptionDrop(photo);
            if (photo != null) photo.IsDescriptionDropTarget = allowed;
            e.Effects = allowed ? DragDropEffects.Copy : DragDropEffects.None;
            // TextBoxの標準テキストドロップを含め、外部データでは説明を書き換えない。
            e.Handled = true;
        }

        private void Description_DragLeave(object sender, DragEventArgs e)
        {
            var photo = (sender as FrameworkElement)?.DataContext as Photo;
            if (photo != null) photo.IsDescriptionDropTarget = false;
            e.Handled = true;
        }

        private void Description_Drop(object sender, DragEventArgs e)
        {
            var photo = (sender as FrameworkElement)?.DataContext as Photo;
            if (photo != null) photo.IsDescriptionDropTarget = false;
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            DescriptionDragData payload;
            if (!DescriptionDragData.TryRead(e.Data, out payload)) return;
            if (!CanAcceptDescriptionDrop(photo) || DescriptionDropRequested == null)
            {
                ShowDescriptionDropNotice(IsDeleteSelectionMode
                    ? "⚠ 選択削除モードでは説明を追加できません。"
                    : "⚠ 対象画像の説明が編集中・反映待ち、または対象画像が変更されています。内容を確定してから再度ドロップしてください。");
                return;
            }
            // Copyは受付を示す。ブック反映・ファイル保存の完了は後から状態表示する。
            e.Effects = DragDropEffects.Copy;
            DescriptionDropRequested?.Invoke(this, photo, payload.Text);
        }

        private void ImageGridWindow_Closing(object sender, CancelEventArgs e)
        {
            if (allowClose ||
                !Photos.Any(p => p.HasDirtyDescription || p.IsCommitPending))
                return;
            e.Cancel = true;
            if (closeRequested) return;
            closeRequested = true;
            InlineCloseRequested?.Invoke(this);
        }

        public void AllowCloseAfterCommit()
        {
            if (isClosedForEditing) return;
            allowClose = true;
            Close();
        }

        public void CancelCloseRequest() => closeRequested = false;

        public void ShowSavedBriefly()
        {
            savedStatusTimer.Stop();
            savedStatusTimer.Start();
        }

        private void InlineDescription_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (sender is TextBox editor && editor.DataContext is Photo photo)
                InlineDescriptionCommitRequested?.Invoke(this, photo);
            if (pendingPhotos != null)
            {
                Photo[] latest = pendingPhotos;
                bool captureUpdate = pendingPhotosFromCapture;
                int sourceVersion = photoSourceVersion;
                int refreshVersion = photoRefreshVersion;
                pendingPhotos = null;
                pendingPhotosFromCapture = false;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (sourceVersion != photoSourceVersion || refreshVersion != photoRefreshVersion ||
                        isClosedForEditing) return;
                    if (captureUpdate && !IsCaptureAutoUpdateEnabled())
                    {
                        pendingScrollToBottom = false;
                        return;
                    }
                    SetPhotos(latest, captureUpdate);
                }), System.Windows.Threading.DispatcherPriority.Background);
            }
            else if (pendingScrollToBottom)
                ScheduleScrollToBottom();
        }

        private void InlineDescription_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!(sender is TextBox editor) || !(editor.DataContext is Photo photo))
                return;
            if (e.Key == Key.Escape)
            {
                photo.CancelDraft();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            {
                InlineDescriptionCommitRequested?.Invoke(this, photo);
                e.Handled = true;
            }
            else if (e.Key == Key.Tab && imageGridSource.InlineMode &&
                     (Keyboard.Modifiers == ModifierKeys.None ||
                      Keyboard.Modifiers == ModifierKeys.Shift))
            {
                // DataTemplate内のListViewItemを経由せず、表示順の説明欄へ移る。
                // 先頭・末尾では処理せず、WPF標準のTab移動に任せる。
                Photo[] photos = Photos;
                int index = Array.IndexOf(photos, photo);
                bool backward = Keyboard.Modifiers == ModifierKeys.Shift;
                int nextIndex = index + (backward ? -1 : 1);
                if (index < 0 || nextIndex < 0 || nextIndex >= photos.Length)
                    return;

                Photo next = photos[nextIndex];
                e.Handled = true;
                if (!FocusDescriptionEditor(next))
                {
                    // 後から仮想化を導入しても、ScrollIntoView後の生成を待って移動する。
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (isClosedForEditing || !imageGridSource.InlineMode ||
                            !ReferenceEquals(Keyboard.FocusedElement, editor))
                            return;
                        if (!FocusDescriptionEditor(next))
                            editor.MoveFocus(new TraversalRequest(backward
                                ? FocusNavigationDirection.Previous
                                : FocusNavigationDirection.Next));
                    }), System.Windows.Threading.DispatcherPriority.Loaded);
                }
            }
        }

        private bool FocusDescriptionEditor(Photo photo)
        {
            photoListView.ScrollIntoView(photo);
            photoListView.UpdateLayout();
            var item = photoListView.ItemContainerGenerator.ContainerFromItem(photo) as ListViewItem;
            var target = FindDescriptionEditor(item);
            return target != null && target.IsVisible && target.IsEnabled &&
                   target.Focus() && ReferenceEquals(Keyboard.FocusedElement, target);
        }

        private static TextBox FindDescriptionEditor(DependencyObject parent)
        {
            if (parent == null) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is TextBox editor) return editor;
                TextBox nested = FindDescriptionEditor(child);
                if (nested != null) return nested;
            }
            return null;
        }

        private void ListViewItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!imageGridSource.EnableCheckBox ||
                !(sender is ListViewItem item) || !(item.Content is Photo photo))
                return;

            // 選択モードでは画像・チェックボックス・ボタンなどのクリックを選択切替にする。
            photo.CheckBoxIsChecked = photo.CheckBoxIsChecked != true;
            e.Handled = true;
        }

        private void ListViewItem_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            // タイル上の編集ボタンを押した場合は画像拡大を開かない。
            DependencyObject element = e.OriginalSource as DependencyObject;
            while (element != null && !(element is ListViewItem))
            {
                if (element is Button || element is CheckBox || element is TextBox) return;
                element = element is Visual ? VisualTreeHelper.GetParent(element) : null;
            }
            if (sender is ListViewItem viewItem && viewItem.Content is Photo photo && !imageGridSource.EnableCheckBox)
                ShowImagePopup(photo);
        }

        private void EditDescriptionButton_Click(object sender, RoutedEventArgs e)
        {
            if (imageGridSource.EnableCheckBox) return;
            if (sender is Button button && button.DataContext is Photo photo)
                EditDescriptionRequested?.Invoke(photo);
        }

        public void RenameSheet(string sheetName)
        {
            if (ActiveSheetName == null) return;
            photoSourceVersion++;
            CancelPendingRefreshAndScroll(); // 旧名で作られた更新が後から実行されないようにする。
            foreach (var photo in Photos)
                if (photo.Entry != null) photo.Entry.SheetName = sheetName;
            ActiveSheetName = sheetName;
            Title = string.Format("シート：[{0}]の画像一覧", sheetName);
        }

        private void ShowImagePopup(Photo photo)
        {
            imagePopup.Source = photo.ImageSource;
            imagePopupGrid.Visibility = Visibility.Visible;
        }

        private void imagePopupGrid_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            imagePopupGrid.Visibility = Visibility.Hidden;
        }

        public new bool ShowDialog()
        {
            base.ShowDialog();
            return isOK;
        }

        public bool ShowDialog(out bool[] result)
        {
            ShowDialog();
            result = imageGridSource.Photos.Select(ph => { return ph.CheckBoxIsChecked == true; }).ToArray();
            return isOK;
        }

        public void BeginDeleteSelection()
        {
            if (imageGridSource.EnableCheckBox) return;
            foreach (var photo in Photos) photo.CheckBoxIsChecked = false;
            photoListView.SelectedItems.Clear();
            imagePopupGrid.Visibility = Visibility.Hidden;
            imagePopup.Source = null;
            deleteSelectionVersion++;
            imageGridSource.EnableCheckBox = true;
        }

        public void EndDeleteSelection()
        {
            if (imageGridSource.EnableCheckBox) deleteSelectionVersion++;
            foreach (var photo in Photos) photo.CheckBoxIsChecked = false;
            photoListView.SelectedItems.Clear();
            imageGridSource.EnableCheckBox = false;
        }

        private void BeginDeleteSelectionButton_Click(object sender, RoutedEventArgs e)
        {
            BeginDeleteSelection();
        }

        private void DeletePhotoButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (imageGridSource.EnableCheckBox) return;
            if (sender is Button button && button.DataContext is Photo photo)
                DeleteImagesRequested?.Invoke(this, new[] { photo });
        }

        private void deleteButton_Click(object sender, RoutedEventArgs e)
        {
            var selected = Photos.Where(photo => photo.CheckBoxIsChecked == true).ToArray();
            if (selected.Length == 0)
            {
                MessageBox.Show(this, "削除する画像を選択してください。", "画像削除",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            DeleteImagesRequested?.Invoke(this, selected);
        }

        private void ClearDeleteSelectionButton_Click(object sender, RoutedEventArgs e)
        {
            if (!imageGridSource.EnableCheckBox) return;

            // 処理待ちの削除要求が、解除後の選択に対して実行されないようにする。
            deleteSelectionVersion++;
            foreach (var photo in Photos)
                photo.CheckBoxIsChecked = false;
            photoListView.SelectedItems.Clear();
        }

        private void cancelButton_Click(object sender, RoutedEventArgs e)
        {
            EndDeleteSelection();
        }

        private void UndoDeleteButton_Click(object sender, RoutedEventArgs e)
        {
            UndoDeleteRequested?.Invoke(this);
        }
    }
    public class Photo : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        private void RaisePropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        public ImageSource ImageSource { get; set; }
        public BridgeClosedXML.ImageEntry Entry { get; set; }
        private string _description = string.Empty;
        private string _draftDescription = string.Empty;
        private string _statusText = string.Empty;
        private string _statusDetail = string.Empty;
        private bool _isDescriptionDropTarget;
        public bool IsDescriptionDropTarget
        {
            get => _isDescriptionDropTarget;
            set
            {
                if (_isDescriptionDropTarget == value) return;
                _isDescriptionDropTarget = value;
                RaisePropertyChanged();
            }
        }
        public bool IsCommitPending { get; set; }
        public bool CommitAgain { get; set; }
        public bool IsWorkbookUnsaved { get; set; }
        public bool HasDirtyDescription =>
            !string.Equals(_draftDescription ?? string.Empty, _description ?? string.Empty, StringComparison.Ordinal);

        public string Description
        {
            get => _description;
            set
            {
                bool wasClean = !HasDirtyDescription;
                _description = value ?? string.Empty;
                RaisePropertyChanged();
                if (wasClean) DraftDescription = _description;
            }
        }
        public string DraftDescription
        {
            get => _draftDescription;
            set
            {
                if (_draftDescription == value) return;
                _draftDescription = value ?? string.Empty;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(HasDirtyDescription));
                StatusText = HasDirtyDescription ? "編集中" : string.Empty;
            }
        }
        public string StatusText
        {
            get => _statusText;
            set { _statusText = value; RaisePropertyChanged(); }
        }
        public string StatusDetail
        {
            get => _statusDetail;
            set { _statusDetail = value; RaisePropertyChanged(); }
        }
        public void CancelDraft()
        {
            DraftDescription = Description;
            StatusDetail = string.Empty;
            StatusText = IsWorkbookUnsaved ? "ブック未保存" : string.Empty;
        }
        public string Caption { get; set; }
        public Visibility CaptionVisibility { get; set; }
        public Visibility CheckBoxVisibility { get; set; }

        private bool? _CheckBoxIsChecked = false;
        public bool? CheckBoxIsChecked
        {
            get => _CheckBoxIsChecked;
            set
            {
                _CheckBoxIsChecked = value;
                RaisePropertyChanged();
            }
        }
    }

    public class ImageGridSource : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private void RaisePropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        private Photo[] _Photos;
        public Photo[] Photos
        {
            get => _Photos;
            set
            {
                if (value != null)
                {
                    if (_Photos != null)
                        foreach (var photo in _Photos.Where(p => p != null).Distinct())
                            photo.PropertyChanged -= Photo_PropertyChanged;
                    _Photos = value;
                    foreach (var photo in _Photos.Where(p => p != null).Distinct())
                        photo.PropertyChanged += Photo_PropertyChanged;
                    RaisePropertyChanged();
                    RaisePropertyChanged(nameof(SelectedCountText));
                }
            }
        }

        public string SelectedCountText => string.Format("選択中：{0}枚",
            _Photos == null ? 0 : _Photos.Count(photo => photo != null && photo.CheckBoxIsChecked == true));

        private void Photo_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(Photo.CheckBoxIsChecked))
                RaisePropertyChanged(nameof(SelectedCountText));
        }

        private bool _EnableCheckBox;
        public bool EnableCheckBox
        {
            get => _EnableCheckBox;
            set
            {
                if (_EnableCheckBox == value) return;
                _EnableCheckBox = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(DeleteModeVisibility));
                RaisePropertyChanged(nameof(NormalModeVisibility));
            }
        }

        public Visibility DeleteModeVisibility => EnableCheckBox ? Visibility.Visible : Visibility.Collapsed;
        public Visibility NormalModeVisibility => EnableCheckBox ? Visibility.Collapsed : Visibility.Visible;

        private bool _inlineMode;
        public bool InlineMode
        {
            get => _inlineMode;
            set
            {
                if (_inlineMode == value) return;
                _inlineMode = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(InlineVisibility));
                RaisePropertyChanged(nameof(LegacyVisibility));
            }
        }
        public Visibility InlineVisibility => InlineMode ? Visibility.Visible : Visibility.Collapsed;
        public Visibility LegacyVisibility => InlineMode ? Visibility.Collapsed : Visibility.Visible;

        private Visibility _SelectionVisibility;
        public Visibility SelectionVisibility
        {
            get => _SelectionVisibility;
            set
            {
                _SelectionVisibility = value;
                RaisePropertyChanged();
            }
        }

        public static Photo[] GetPhotosFromMemoryStream(MemoryStream[] memoryStreams)
        {
            return GetPhotosFromMemoryStream(memoryStreams, false);
        }
        public static Photo[] GetPhotosFromMemoryStream(MemoryStream[] memoryStreams, bool enableCheckBox)
        {
            int count = 1;
            try
            {
                Photo[] photos = memoryStreams.Select(ms =>
                {
                    ms.Seek(0, SeekOrigin.Begin);   // ストリームの位置をリセット
                    BitmapImage bitmapImage = new BitmapImage();
                    bitmapImage.BeginInit();            // BitmapImage の初期化の開始を通知します。
                    bitmapImage.StreamSource = ms;      // ブックが切り替わっても画像を参照できるようロードする。
                    bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                    bitmapImage.EndInit();
                    if (bitmapImage.CanFreeze) bitmapImage.Freeze();              // BitmapImage の初期化の終了を通知します。
                    string caption = count.ToString();
                    count++;
                    Photo photo = new Photo() { Caption = caption, ImageSource = bitmapImage };
                    if (enableCheckBox)
                    {
                        photo.CaptionVisibility = Visibility.Collapsed;
                        photo.CheckBoxVisibility = Visibility.Visible;
                    }
                    else
                    {
                        photo.CaptionVisibility = Visibility.Visible;
                        photo.CheckBoxVisibility = Visibility.Collapsed;
                    }
                    return photo;
                }).ToArray();
                return photos;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
                return null;
            }
        }

        public static ImageGridSource GetSourceFromImageEntries(BridgeClosedXML.ImageEntry[] entries)
        {
            return new ImageGridSource
            {
                Photos = GetPhotosFromImageEntries(entries),
                EnableCheckBox = false,
                SelectionVisibility = Visibility.Visible
            };
        }

        public static Photo[] GetPhotosFromImageEntries(BridgeClosedXML.ImageEntry[] entries)
        {
            var photos = GetPhotosFromMemoryStream(entries.Select(entry => entry.ImageStream).ToArray());
            if (photos == null) return null;
            for (int i = 0; i < photos.Length; i++)
            {
                photos[i].Entry = entries[i];
                photos[i].Description = entries[i].Description;
                photos[i].CheckBoxVisibility = Visibility.Visible;
            }
            return photos;
        }

        public static ImageGridSource GetSourceFromMemoryStream(MemoryStream[] memoryStreams)
        {
            return GetSourceFromMemoryStream(memoryStreams, false);
        }
        public static ImageGridSource GetSourceFromMemoryStream(MemoryStream[] memoryStreams, bool enableCheckBox)
        {
            Photo[] photos = GetPhotosFromMemoryStream(memoryStreams, enableCheckBox);
            Visibility selectionVisibility;
            if (enableCheckBox)
            {
                selectionVisibility = Visibility.Visible;
            }
            else
            {
                selectionVisibility = Visibility.Collapsed;
            }
            return new ImageGridSource() { Photos = photos, EnableCheckBox = enableCheckBox, SelectionVisibility = selectionVisibility };
        }
    }
    internal enum DescriptionDropAction { Cancel, Append, Replace }

    internal sealed class DescriptionDropChoiceWindow : Window
    {
        internal DescriptionDropAction SelectedAction { get; private set; }

        internal DescriptionDropChoiceWindow(string existing, string added)
        {
            SelectedAction = DescriptionDropAction.Cancel;
            Title = "既存の説明への反映方法";
            Width = 560;
            Height = 400;
            MinWidth = 400;
            MinHeight = 280;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var layout = new Grid { Margin = new Thickness(10) };
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition());
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition());
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.Children.Add(new TextBlock { Text = "現在の説明", FontWeight = FontWeights.SemiBold });
            var before = MakePreview(existing);
            Grid.SetRow(before, 1);
            layout.Children.Add(before);
            var label = new TextBlock
            {
                Text = "ドロップした説明（追加は末尾へ、置き換えは現在の説明全体を変更）",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 3)
            };
            Grid.SetRow(label, 2);
            layout.Children.Add(label);
            var incoming = MakePreview(added);
            Grid.SetRow(incoming, 3);
            layout.Children.Add(incoming);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            var append = new Button { Content = "追加", MinWidth = 85, Padding = new Thickness(8, 4, 8, 4) };
            append.Click += (sender, args) => { SelectedAction = DescriptionDropAction.Append; DialogResult = true; };
            var replace = new Button
            {
                Content = "置き換え", MinWidth = 85, Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(6, 0, 0, 0)
            };
            replace.Click += (sender, args) => { SelectedAction = DescriptionDropAction.Replace; DialogResult = true; };
            var cancel = new Button
            {
                Content = "キャンセル", MinWidth = 95, Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(6, 0, 0, 0), IsCancel = true, IsDefault = true
            };
            buttons.Children.Add(append);
            buttons.Children.Add(replace);
            buttons.Children.Add(cancel);
            Grid.SetRow(buttons, 4);
            layout.Children.Add(buttons);
            Content = layout;
            Loaded += (sender, args) => cancel.Focus();
        }

        private static TextBox MakePreview(string text)
        {
            return new TextBox
            {
                Text = text ?? "", IsReadOnly = true, AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
        }
    }

    // Excelの説明は複数行のセル文字列。既存の単一行StringInputWindowは変更しない。
    internal sealed class ImageDescriptionWindow : Window
    {
        private readonly TextBox editor;
        public string Description => editor.Text;

        public ImageDescriptionWindow(string initialText)
        {
            Title = "画像の説明を追加・編集";
            Width = 520;
            Height = 280;
            MinWidth = 360;
            MinHeight = 200;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var layout = new DockPanel { Margin = new Thickness(10) };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            DockPanel.SetDock(buttons, Dock.Bottom);
            buttons.Children.Add(new Button
            {
                Content = "保存", Width = 85, Margin = new Thickness(0, 8, 6, 0),
                IsDefault = true
            });
            var save = (Button)buttons.Children[0];
            save.Click += (s, e) => DialogResult = true;
            var cancel = new Button { Content = "キャンセル", Width = 85, Margin = new Thickness(0, 8, 0, 0), IsCancel = true };
            buttons.Children.Add(cancel);
            layout.Children.Add(buttons);
            editor = new TextBox
            {
                Text = initialText ?? string.Empty, AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap, MaxLength = 32767,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            layout.Children.Add(editor);
            Content = layout;
            Loaded += (s, e) => editor.Focus();
        }
    }

}

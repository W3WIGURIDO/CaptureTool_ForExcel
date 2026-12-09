using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;

namespace CaptureTool
{
    public class Settings : INotifyPropertyChanged
    {
        private string defaultDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) + "\\Capture";
        public event PropertyChangedEventHandler PropertyChanged;

        private void RaisePropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        private Keys _Key;
        public Keys Key
        {
            get => _Key;
            set
            {
                _Key = value;
                _KeyText = Enum.GetName(typeof(Keys), value);
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(KeyText));
            }
        }

        private Keys _PreKey;
        public Keys PreKey
        {
            get => _PreKey;
            set
            {
                _PreKey = value;
                _PreKeyText = Enum.GetName(typeof(Keys), value);
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(PreKeyText));
            }
        }

        private string _KeyText;
        public string KeyText
        {
            get => _KeyText;
        }

        private string _PreKeyText;
        public string PreKeyText
        {
            get => _PreKeyText;
        }

        private Keys _ScreenKey;
        public Keys ScreenKey
        {
            get => _ScreenKey;
            set
            {
                _ScreenKey = value;
                _ScreenKeyText = Enum.GetName(typeof(Keys), value);
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(ScreenKeyText));
            }
        }

        private Keys _ScreenPreKey;
        public Keys ScreenPreKey
        {
            get => _ScreenPreKey;
            set
            {
                _ScreenPreKey = value;
                _ScreenPreKeyText = Enum.GetName(typeof(Keys), value);
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(ScreenPreKeyText));
            }
        }

        private string _ScreenKeyText;
        public string ScreenKeyText
        {
            get => _ScreenKeyText;
        }

        private string _ScreenPreKeyText;
        public string ScreenPreKeyText
        {
            get => _ScreenPreKeyText;
        }

        private Keys _MSaveKey;
        public Keys MSaveKey
        {
            get => _MSaveKey;
            set
            {
                _MSaveKey = value;
                _MSaveKeyText = Enum.GetName(typeof(Keys), value);
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(MSaveKeyText));
            }
        }

        private Keys _MSavePreKey;
        public Keys MSavePreKey
        {
            get => _MSavePreKey;
            set
            {
                _MSavePreKey = value;
                _MSavePreKeyText = Enum.GetName(typeof(Keys), value);
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(MSavePreKeyText));
            }
        }

        private string _MSaveKeyText;
        public string MSaveKeyText
        {
            get => _MSaveKeyText;
        }

        private string _MSavePreKeyText;
        public string MSavePreKeyText
        {
            get => _MSavePreKeyText;
        }

        private Keys _AddSheetKey;
        public Keys AddSheetKey
        {
            get => _AddSheetKey;
            set
            {
                _AddSheetKey = value;
                _AddSheetKeyText = Enum.GetName(typeof(Keys), value);
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(AddSheetKeyText));
            }
        }

        private Keys _AddSheetPreKey;
        public Keys AddSheetPreKey
        {
            get => _AddSheetPreKey;
            set
            {
                _AddSheetPreKey = value;
                _AddSheetPreKeyText = Enum.GetName(typeof(Keys), value);
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(AddSheetPreKeyText));
            }
        }

        private string _AddSheetKeyText;
        public string AddSheetKeyText
        {
            get => _AddSheetKeyText;
        }

        private string _AddSheetPreKeyText;
        public string AddSheetPreKeyText
        {
            get => _AddSheetPreKeyText;
        }

        private Keys _SelectKey;
        public Keys SelectKey
        {
            get => _SelectKey;
            set
            {
                _SelectKey = value;
                _SelectKeyText = Enum.GetName(typeof(Keys), value);
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(SelectKeyText));
            }
        }

        private Keys _SelectPreKey;
        public Keys SelectPreKey
        {
            get => _SelectPreKey;
            set
            {
                _SelectPreKey = value;
                _SelectPreKeyText = Enum.GetName(typeof(Keys), value);
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(SelectPreKeyText));
            }
        }

        private string _SelectKeyText;
        public string SelectKeyText
        {
            get => _SelectKeyText;
        }

        private string _SelectPreKeyText;
        public string SelectPreKeyText
        {
            get => _SelectPreKeyText;
        }

        private string _Directory;
        public string Directory
        {
            get => _Directory;
            set
            {
                _Directory = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(Directory));
            }
        }

        private string _FileName;
        public string FileName
        {
            get => _FileName;
            set
            {
                //string tmpValue = System.Text.RegularExpressions.Regex.Replace(value, "[\\\\/:*?\"<>|\r\n]", string.Empty);
                //string tmpValue = System.Text.RegularExpressions.Regex.Replace(value, "[/:*?\"<>|\r\n]", string.Empty);
                //string[] enSplited = tmpValue.Split('\\');
                //if (enSplited.Length == 1)
                //{
                //    _FileName = tmpValue;
                //}
                //else
                //{
                //    _FileName = enSplited.Last();
                //    if (Directory.Last() != '\\')
                //    {
                //        Directory += "\\";
                //    }
                //    Directory += string.Join("\\", enSplited.Take(enSplited.Length - 1));
                //}
                _FileName = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(FileName));
                //CreateSampleFileName();
            }
        }

        private string _SampleFileName;
        public string SampleFileName
        {
            get => _SampleFileName;
        }

        private bool? _EnableNumber;
        public bool? EnableNumber
        {
            get => _EnableNumber;
            set
            {
                _EnableNumber = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(EnableNumber));
                //CreateSampleFileName();
            }
        }

        private int _NumberDigits;
        public int NumberDigits
        {
            get => _NumberDigits;
        }

        private string _DigitsText;
        public string DigitsText
        {
            get => _DigitsText;
            set
            {
                _DigitsText = value;
                if (int.TryParse(value, out int result))
                {
                    _NumberDigits = result;
                }
                else
                {
                    _NumberDigits = 1;
                    _DigitsText = 1.ToString();
                }
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(DigitsText));
                RaisePropertyChanged(nameof(NumberDigits));
                //CreateSampleFileName();
            }
        }

        private int _NumberCount;
        public int NumberCount
        {
            get => _NumberCount;
            set
            {
                _NumberCount = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(NumberCount));
                //CreateSampleFileName();
            }
        }

        // 新規シートの最初の画像位置と、画像間に空ける行数。
        private int _StartRow = 1;
        public int StartRow
        {
            get => _StartRow;
            set
            {
                if (value < 1 || value > 1048576)
                    throw new ArgumentOutOfRangeException(nameof(StartRow));
                _StartRow = value;
                RaisePropertyChanged();
            }
        }

        private int _ImageGapRows = 1;
        public int ImageGapRows
        {
            get => _ImageGapRows;
            set
            {
                if (value < 0 || value > 1048575)
                    throw new ArgumentOutOfRangeException(nameof(ImageGapRows));
                _ImageGapRows = value;
                RaisePropertyChanged();
            }
        }

        // アプリが作る新しいシートの説明列(A)の幅。既存シートは自動変更しない。
        private int _DescriptionColumnWidth = 160;
        public int DescriptionColumnWidth
        {
            get => _DescriptionColumnWidth;
            set
            {
                if (value < 15 || value > 255)
                    throw new ArgumentOutOfRangeException(nameof(DescriptionColumnWidth));
                _DescriptionColumnWidth = value;
                RaisePropertyChanged();
            }
        }

        // 0=画像位置から算出（既定）、1=A1セルを使う従来方式
        private int _RowManagementModeIndex;
        public int RowManagementModeIndex
        {
            get => _RowManagementModeIndex;
            set
            {
                if (value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(RowManagementModeIndex));
                _RowManagementModeIndex = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(IsPicturePositionMode));
            }
        }

        public bool IsPicturePositionMode => RowManagementModeIndex == 0;
        private readonly Dictionary<int, string> _RowManagementModes =
            new Dictionary<int, string> { { 0, "画像位置から計算（推奨）" }, { 1, "A1セルを使用（旧方式）" } };
        public Dictionary<int, string> RowManagementModes => _RowManagementModes;

        private bool _EnableImageDescriptions;
        public bool EnableImageDescriptions
        {
            get => _EnableImageDescriptions;
            set { _EnableImageDescriptions = value; RaisePropertyChanged(); }
        }

        private bool _EnableRowPositionCache;
        public bool EnableRowPositionCache
        {
            get => _EnableRowPositionCache;
            set { _EnableRowPositionCache = value; RaisePropertyChanged(); }
        }

        private int _Row;
        public int Row
        {
            get => _Row;
            set
            {
                _Row = value;
                RaisePropertyChanged();
            }
        }

        private int _SaveFormatIndex;
        public int SaveFormatIndex
        {
            get => _SaveFormatIndex;
            set
            {
                _SaveFormatIndex = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(SaveFormatIndex));
                //CreateSampleFileName();
            }
        }

        private readonly Dictionary<SaveFormat, string> _SaveFormats = new Dictionary<SaveFormat, string>() { { SaveFormat.PNG, "PNG" }, { SaveFormat.JPG, "JPG" } };
        public Dictionary<SaveFormat, string> SaveFormats
        {
            get => _SaveFormats;
        }

        private bool? _EnableTray;
        public bool? EnableTray
        {
            get => _EnableTray;
            set
            {
                _EnableTray = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(EnableTray));
            }
        }

        private bool? _EnableOverlay;
        public bool? EnableOverlay
        {
            get => _EnableOverlay;
            set
            {
                _EnableOverlay = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(EnableOverlay));
            }
        }

        private string _OverlayTime;
        public string OverlayTime
        {
            get => _OverlayTime;
            set
            {
                _OverlayTime = value;
                if (int.TryParse(value, out int result))
                {
                    _OverlayTimeInt = result;
                }
                else
                {
                    _OverlayTimeInt = 3000;
                    _OverlayTime = 3000.ToString();
                }
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(OverlayTime));
                RaisePropertyChanged(nameof(OverlayTimeInt));
            }
        }

        private int _OverlayTimeInt;
        public int OverlayTimeInt
        {
            get => _OverlayTimeInt;
        }

        private int _PositionIndex;
        public int PositionIndex
        {
            get => _PositionIndex;
            set
            {
                _PositionIndex = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(PositionIndex));
            }
        }

        private readonly Dictionary<string, PositionSet> _ViewPosition = new Dictionary<string, PositionSet>() {
            { "左上", new PositionSet(System.Windows.HorizontalAlignment.Left, System.Windows.VerticalAlignment.Top) },
            { "右上", new PositionSet(System.Windows.HorizontalAlignment.Right, System.Windows.VerticalAlignment.Top) },
            { "左下", new PositionSet(System.Windows.HorizontalAlignment.Left, System.Windows.VerticalAlignment.Bottom) },
            { "右下", new PositionSet(System.Windows.HorizontalAlignment.Right, System.Windows.VerticalAlignment.Bottom) }
        };
        public Dictionary<string, PositionSet> ViewPosition
        {
            get => _ViewPosition;
        }

        private bool? _EnableAero;
        public bool? EnableAero
        {
            get => _EnableAero;
            set
            {
                _EnableAero = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(EnableAero));
            }
        }

        private bool? _EnableAutoSave;
        public bool? EnableAutoSave
        {
            get => _EnableAutoSave;
            set
            {
                _EnableAutoSave = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(EnableAutoSave));
            }
        }

        private bool? _EnableWorkBookAutoSave;
        public bool? EnableWorkBookAutoSave
        {
            get => _EnableWorkBookAutoSave;
            set
            {
                _EnableWorkBookAutoSave = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(EnableWorkBookAutoSave));
            }
        }

        private double _WindowOpacity = 1.0;
        public double WindowOpacity
        {
            get => _WindowOpacity;
            set
            {
                _WindowOpacity = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(WindowOpacity));
            }
        }

        private bool? _EnableCursor;
        public bool? EnableCursor
        {
            get => _EnableCursor;
            set
            {
                _EnableCursor = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(EnableCursor));
            }
        }

        private bool? _EnableChangeCapture;
        public bool? EnableChangeCapture
        {
            get => _EnableChangeCapture;
            set
            {
                _EnableChangeCapture = value;
                DisableAero = !value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(EnableChangeCapture));
            }
        }

        private bool? _DisableAero;
        public bool? DisableAero
        {
            get => _DisableAero;
            set
            {
                _DisableAero = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(DisableAero));
            }
        }

        private int _OverlayX;
        public int OverlayX
        {
            get => _OverlayX;
            set
            {
                _OverlayX = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(OverlayX));
            }
        }

        private int _OverlayY;
        public int OverlayY
        {
            get => _OverlayY;
            set
            {
                _OverlayY = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(OverlayY));
            }
        }

        private bool? _EnableSetArrow;
        public bool? EnableSetArrow
        {
            get => _EnableSetArrow;
            set
            {
                _EnableSetArrow = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(EnableSetArrow));
            }
        }

        private int _PixelFormatIndex;
        public int PixelFormatIndex
        {
            get => _PixelFormatIndex;
            set
            {
                _PixelFormatIndex = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(PixelFormatIndex));
            }
        }

        private readonly Dictionary<System.Drawing.Imaging.PixelFormat, string> _PixelFormats = new Dictionary<System.Drawing.Imaging.PixelFormat, string>() { { System.Drawing.Imaging.PixelFormat.Format32bppArgb, "32bppArgb" }, { System.Drawing.Imaging.PixelFormat.Format24bppRgb, "24bppRgb" }, { System.Drawing.Imaging.PixelFormat.Format16bppRgb555, "16bppRgb555" }, { System.Drawing.Imaging.PixelFormat.Format8bppIndexed, "8bppIndexed" } };
        public Dictionary<System.Drawing.Imaging.PixelFormat, string> PixelFormats
        {
            get => _PixelFormats;
        }

        private int _CaptureModeIndex;
        public int CaptureModeIndex
        {
            get => _CaptureModeIndex;
            set
            {
                _CaptureModeIndex = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(CaptureModeIndex));
            }
        }

        // 表示名だけ変更。キー(0/1/2)と設定ファイルのCaptureModeIndexは維持。
        private readonly Dictionary<int, string> _CaptureModes = new Dictionary<int, string>()
        {
            { 0, "PrintWindow（ウィンドウ描画）" },
            { 1, "CopyFromScreen（画面取得）(デフォルト)" },
            { 2, "BitBlt（GDI直接取得）" }
        };
        public Dictionary<int, string> CaptureModes
        {
            get => _CaptureModes;
        }

        private int _WorkSheetsIndex;
        public int WorkSheetsIndex
        {
            get => _WorkSheetsIndex;
            set
            {
                _WorkSheetsIndex = value;
                RaisePropertyChanged();
            }
        }

        private Dictionary<int, string> _WorkSheets;
        public Dictionary<int, string> WorkSheets
        {
            get => _WorkSheets;
            set
            {
                _WorkSheets = value;
                RaisePropertyChanged();
            }
        }

        public bool TryGetSelectedWorkSheet(out KeyValuePair<int, string> selection)
        {
            selection = default(KeyValuePair<int, string>);
            if (WorkSheets == null || WorkSheetsIndex < 0 ||
                WorkSheetsIndex >= WorkSheets.Count)
                return false;

            selection = WorkSheets.ElementAt(WorkSheetsIndex);
            return true;
        }

        // ComboBox が ItemsSource 更新中に SelectedIndex=-1 になる場合がある。
        public int SelectedWorkSheetsKey
        {
            get
            {
                return TryGetSelectedWorkSheet(out var selection) ? selection.Key : 0;
            }
        }

        public string SelectedWorkSheetsValue
        {
            get
            {
                return TryGetSelectedWorkSheet(out var selection) ? selection.Value : string.Empty;
            }
        }

        private bool? _AutoSetWorkSheetName;
        public bool? AutoSetWorkSheetName
        {
            get => _AutoSetWorkSheetName;
            set
            {
                _AutoSetWorkSheetName = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(AutoSetWorkSheetName));
            }
        }

        // 0=従来の編集ボタン、1=画像一覧に説明を直接入力
        private int _ImageListDisplayModeIndex;
        public int ImageListDisplayModeIndex
        {
            get => _ImageListDisplayModeIndex;
            set
            {
                if (value < 0 || value > 1)
                    throw new ArgumentOutOfRangeException(nameof(ImageListDisplayModeIndex));
                _ImageListDisplayModeIndex = value;
                RaisePropertyChanged();
            }
        }

        private bool? _EnableImageGridSourceAutoUpdate;
        public bool? EnableImageGridSourceAutoUpdate
        {
            get => _EnableImageGridSourceAutoUpdate;
            set
            {
                _EnableImageGridSourceAutoUpdate = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(EnableImageGridSourceAutoUpdate));
            }
        }

        private string CreateSampleFileName()
        {
            string numberFormat = "{0:D" + NumberDigits + "}";
            string formatedNumber = string.Format(numberFormat, NumberCount);
            string tmpSampleFileName;
            if (EnableNumber == true)
            {
                tmpSampleFileName = FileName + formatedNumber;
            }
            else
            {
                tmpSampleFileName = FileName;
            }
            _SampleFileName = tmpSampleFileName + "." + SaveFormats[(SaveFormat)SaveFormatIndex];
            RaisePropertyChanged(nameof(SampleFileName));
            return tmpSampleFileName;
        }

        // 試験仕様書の読込設定。文書パス・本文・自動追加のON状態は保存しない。
        public string SpecSheetName { get; set; } = "試験項目票３";
        public string SpecNameColumn { get; set; } = "C";
        public string SpecNumberColumns { get; set; } = "D,E,F";
        public string SpecDescriptionColumn { get; set; } = "I";
        public string SpecNumberSeparator { get; set; } = "-";
        public int SpecStartRow { get; set; } = 7;
        public int SpecEndRow { get; set; } = 0;
        public int SpecSplitMode { get; set; } = 0;
        public int SpecImportMode { get; set; } = 0;
        public string SpecSplitDelimiter { get; set; } = @"\n";

        const string SettingFile = "setting.xml";
        public Settings()
        {
            string fullPath = AppDomain.CurrentDomain.BaseDirectory + SettingFile;
            if (System.IO.File.Exists(fullPath))
            {
                var xml = XDocument.Load(fullPath);
                XElement tmpel = xml.Element("Settings");
                KeysConverter keysConverter = new KeysConverter();
                Keys GetKeyFromString(string name, Keys defaultKey)
                {
                    try
                    {
                        if (tmpel.Element(name) is XElement xElement && xElement.Value is string keyName)
                        {
                            return (Keys)keysConverter.ConvertFromString(keyName);
                        }
                        return defaultKey;
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine(ex.Message);
                        return defaultKey;
                    }
                }
                Key = GetKeyFromString(nameof(Key), Keys.Q);
                PreKey = GetKeyFromString(nameof(PreKey), Keys.Control);
                ScreenKey = GetKeyFromString(nameof(ScreenKey), Keys.Q);
                ScreenPreKey = GetKeyFromString(nameof(ScreenPreKey), Keys.Alt);
                SelectKey = GetKeyFromString(nameof(SelectKey), Keys.S);
                SelectPreKey = GetKeyFromString(nameof(SelectPreKey), Keys.Alt);
                MSaveKey = GetKeyFromString(nameof(MSaveKey), Keys.S);
                MSavePreKey = GetKeyFromString(nameof(MSavePreKey), Keys.Alt);
                AddSheetKey = GetKeyFromString(nameof(AddSheetKey), Keys.W);
                AddSheetPreKey = GetKeyFromString(nameof(AddSheetPreKey), Keys.Alt);

                string GetStringFromSettingFile(string name, string defaultString)
                {
                    string tmpStr = tmpel.Element(name)?.Value;
                    if (string.IsNullOrEmpty(tmpStr))
                    {
                        return defaultString;
                    }
                    else
                    {
                        return tmpStr;
                    }
                }
                Directory = GetStringFromSettingFile(nameof(Directory), defaultDirectory);
                FileName = GetStringFromSettingFile(nameof(FileName), "Capture");
                DigitsText = GetStringFromSettingFile(nameof(DigitsText), "3");
                OverlayTime = GetStringFromSettingFile(nameof(OverlayTime), "3000");

                int GetIntFromString(string name, int defaultInt)
                {
                    if (int.TryParse(tmpel.Element(name)?.Value, out int result))
                    {
                        return result;
                    }
                    else
                    {
                        return defaultInt;
                    }
                }
                NumberCount = GetIntFromString(nameof(NumberCount), 0);
                SaveFormatIndex = GetIntFromString(nameof(SaveFormatIndex), 0);
                PositionIndex = GetIntFromString(nameof(PositionIndex), 0);
                OverlayX = GetIntFromString(nameof(OverlayX), 200);
                OverlayY = GetIntFromString(nameof(OverlayY), 150);
                PixelFormatIndex = GetIntFromString(nameof(PixelFormatIndex), 0);
                CaptureModeIndex = GetIntFromString(nameof(CaptureModeIndex), 1);
                int startRow = GetIntFromString(nameof(StartRow), 1);
                StartRow = startRow >= 1 && startRow <= 1048576 ? startRow : 1;
                int gapRows = GetIntFromString(nameof(ImageGapRows), 1);
                ImageGapRows = gapRows >= 0 && gapRows <= 1048575 ? gapRows : 1;
                int descriptionWidth = GetIntFromString(nameof(DescriptionColumnWidth), 160);
                DescriptionColumnWidth = descriptionWidth >= 15 && descriptionWidth <= 255
                    ? descriptionWidth : 160;
                int rowMode = GetIntFromString(nameof(RowManagementModeIndex), 0);
                RowManagementModeIndex = rowMode == 1 ? 1 : 0;

                bool GetBoolFromString(string name, bool defaultBool)
                {
                    if (bool.TryParse(tmpel.Element(name)?.Value, out bool result))
                    {
                        return result;
                    }
                    else
                    {
                        return defaultBool;
                    }
                }
                EnableNumber = GetBoolFromString(nameof(EnableNumber), true);
                EnableTray = GetBoolFromString(nameof(EnableTray), true);
                EnableOverlay = GetBoolFromString(nameof(EnableOverlay), true);
                EnableAero = GetBoolFromString(nameof(EnableAero), true);
                EnableAutoSave = GetBoolFromString(nameof(EnableAutoSave), true);
                EnableCursor = GetBoolFromString(nameof(EnableCursor), false);
                EnableChangeCapture = GetBoolFromString(nameof(EnableChangeCapture), false);
                EnableSetArrow = GetBoolFromString(nameof(EnableSetArrow), false);
                AutoSetWorkSheetName = GetBoolFromString(nameof(AutoSetWorkSheetName), false);
                EnableImageGridSourceAutoUpdate = GetBoolFromString(nameof(EnableImageGridSourceAutoUpdate), false);
                int imageListMode = GetIntFromString(nameof(ImageListDisplayModeIndex), 0);
                ImageListDisplayModeIndex = imageListMode == 1 ? 1 : 0;
                EnableWorkBookAutoSave = GetBoolFromString(nameof(EnableWorkBookAutoSave), true);
                EnableRowPositionCache = GetBoolFromString(nameof(EnableRowPositionCache), false);
                EnableImageDescriptions = GetBoolFromString(nameof(EnableImageDescriptions), false);
                SpecSheetName = GetStringFromSettingFile(nameof(SpecSheetName), "試験項目票３");
                SpecNameColumn = GetStringFromSettingFile(nameof(SpecNameColumn), "C");
                SpecNumberColumns = GetStringFromSettingFile(nameof(SpecNumberColumns), "D,E,F");
                SpecDescriptionColumn = GetStringFromSettingFile(nameof(SpecDescriptionColumn), "I");
                SpecNumberSeparator = tmpel.Element(nameof(SpecNumberSeparator))?.Value ?? "-";
                int specStart = GetIntFromString(nameof(SpecStartRow), 7);
                SpecStartRow = specStart >= 1 && specStart <= 1048576 ? specStart : 7;
                int specEnd = GetIntFromString(nameof(SpecEndRow), 0);
                SpecEndRow = specEnd >= 0 && specEnd <= 1048576 ? specEnd : 0;
                int specSplit = GetIntFromString(nameof(SpecSplitMode), 0);
                SpecSplitMode = specSplit >= 0 && specSplit <= 4 ? specSplit : 0;
                int specImport = GetIntFromString(nameof(SpecImportMode), 0);
                SpecImportMode = specImport >= 0 && specImport <= 2 ? specImport : 0;
                SpecSplitDelimiter = tmpel.Element(nameof(SpecSplitDelimiter))?.Value ?? @"\n";
            }
            else
            {
                ResetSettings();
            }

            /*
            Key = Properties.Settings.Default.Key;
            PreKey = Properties.Settings.Default.PreKey;
            Directory = Properties.Settings.Default.Directory;
            if (string.IsNullOrEmpty(Directory))
            {
                Directory = defaultDirectory;
            }
            FileName = Properties.Settings.Default.FileName;
            EnableNumber = Properties.Settings.Default.EnableNumber;
            DigitsText = Properties.Settings.Default.DigitsText;
            NumberCount = Properties.Settings.Default.NumberCount;
            SaveFormatIndex = Properties.Settings.Default.SaveFormatIndex;
            EnableTray = Properties.Settings.Default.EnableTray;
            EnableOverlay = Properties.Settings.Default.EnableOverlay;
            OverlayTime = Properties.Settings.Default.OverlayTime;
            PositionIndex = Properties.Settings.Default.PositionIndex;
            ScreenKey = Properties.Settings.Default.ScreenKey;
            ScreenPreKey = Properties.Settings.Default.ScreenPreKey;
            EnableAero = Properties.Settings.Default.EnableAero;
            EnableAutoSave = Properties.Settings.Default.EnableAutoSave;
            SelectKey = Properties.Settings.Default.SelectKey;
            SelectPreKey = Properties.Settings.Default.SelectPreKey;
            */
        }

        public void SaveSettings()
        {
            XElement tmpel = new XElement("Settings",
                new XElement(nameof(Key), Key.ToString()),
                new XElement(nameof(PreKey), PreKey.ToString()),
                new XElement(nameof(Directory), Directory),
                new XElement(nameof(FileName), FileName),
                new XElement(nameof(EnableNumber), EnableNumber.ToString()),
                new XElement(nameof(DigitsText), DigitsText),
                new XElement(nameof(NumberCount), NumberCount.ToString()),
                new XElement(nameof(StartRow), StartRow.ToString()),
                new XElement(nameof(ImageGapRows), ImageGapRows.ToString()),
                new XElement(nameof(DescriptionColumnWidth), DescriptionColumnWidth.ToString()),
                new XElement(nameof(SpecSheetName), SpecSheetName ?? ""),
                new XElement(nameof(SpecNameColumn), SpecNameColumn ?? ""),
                new XElement(nameof(SpecNumberColumns), SpecNumberColumns ?? ""),
                new XElement(nameof(SpecDescriptionColumn), SpecDescriptionColumn ?? ""),
                new XElement(nameof(SpecNumberSeparator), SpecNumberSeparator ?? ""),
                new XElement(nameof(SpecStartRow), SpecStartRow.ToString()),
                new XElement(nameof(SpecEndRow), SpecEndRow.ToString()),
                new XElement(nameof(SpecSplitMode), SpecSplitMode.ToString()),
                new XElement(nameof(SpecImportMode), SpecImportMode.ToString()),
                new XElement(nameof(SpecSplitDelimiter), SpecSplitDelimiter ?? @"\n"),
                new XElement(nameof(RowManagementModeIndex), RowManagementModeIndex.ToString()),
                new XElement(nameof(EnableRowPositionCache), EnableRowPositionCache.ToString()),
                new XElement(nameof(EnableImageDescriptions), EnableImageDescriptions.ToString()),
                new XElement(nameof(SaveFormatIndex), SaveFormatIndex.ToString()),
                new XElement(nameof(EnableTray), EnableTray.ToString()),
                new XElement(nameof(OverlayTime), OverlayTime),
                new XElement(nameof(PositionIndex), PositionIndex.ToString()),
                new XElement(nameof(ScreenKey), ScreenKey.ToString()),
                new XElement(nameof(ScreenPreKey), ScreenPreKey.ToString()),
                new XElement(nameof(EnableAero), EnableAero.ToString()),
                new XElement(nameof(EnableAutoSave), EnableAutoSave.ToString()),
                new XElement(nameof(EnableWorkBookAutoSave), EnableWorkBookAutoSave.ToString()),
                new XElement(nameof(SelectKey), SelectKey.ToString()),
                new XElement(nameof(SelectPreKey), SelectPreKey.ToString()),
                new XElement(nameof(EnableCursor), EnableCursor.ToString()),
                new XElement(nameof(EnableChangeCapture), EnableChangeCapture.ToString()),
                new XElement(nameof(OverlayX), OverlayX.ToString()),
                new XElement(nameof(OverlayY), OverlayY.ToString()),
                new XElement(nameof(EnableSetArrow), EnableSetArrow.ToString()),
                new XElement(nameof(PixelFormatIndex), PixelFormatIndex.ToString()),
                new XElement(nameof(CaptureModeIndex), CaptureModeIndex.ToString()),
                new XElement(nameof(AutoSetWorkSheetName), AutoSetWorkSheetName.ToString()),
                new XElement(nameof(EnableImageGridSourceAutoUpdate), EnableImageGridSourceAutoUpdate.ToString()),
                new XElement(nameof(ImageListDisplayModeIndex), ImageListDisplayModeIndex.ToString()),
                new XElement(nameof(MSaveKey), MSaveKey.ToString()),
                new XElement(nameof(MSavePreKey), MSavePreKey.ToString()),
                new XElement(nameof(AddSheetKey), AddSheetKey.ToString()),
                new XElement(nameof(AddSheetPreKey), AddSheetPreKey.ToString())
                );
            XDocument xml = new XDocument(new XDeclaration("1.0", "utf-8", "true"), tmpel);
            xml.Save(AppDomain.CurrentDomain.BaseDirectory + SettingFile);

            /*
            Properties.Settings.Default.Key = Key;
            Properties.Settings.Default.PreKey = PreKey;
            Properties.Settings.Default.Directory = Directory;
            Properties.Settings.Default.FileName = FileName;
            Properties.Settings.Default.EnableNumber = EnableNumber == true;
            Properties.Settings.Default.DigitsText = DigitsText;
            Properties.Settings.Default.NumberCount = NumberCount;
            Properties.Settings.Default.SaveFormatIndex = SaveFormatIndex;
            Properties.Settings.Default.EnableTray = EnableTray == true;
            Properties.Settings.Default.EnableOverlay = EnableOverlay == true;
            Properties.Settings.Default.OverlayTime = OverlayTime;
            Properties.Settings.Default.PositionIndex = PositionIndex;
            Properties.Settings.Default.ScreenKey = ScreenKey;
            Properties.Settings.Default.ScreenPreKey = ScreenPreKey;
            Properties.Settings.Default.EnableAero = EnableAero == true;
            Properties.Settings.Default.EnableAutoSave = EnableAutoSave == true;
            Properties.Settings.Default.SelectKey = SelectKey;
            Properties.Settings.Default.SelectPreKey = SelectPreKey;
            Properties.Settings.Default.Save();
            */
        }

        public void NumberCountSave()
        {
            Properties.Settings.Default.NumberCount = NumberCount;
            Properties.Settings.Default.Save();
        }

        public void ResetSettings()
        {
            StartRow = 1;
            ImageGapRows = 1;
            DescriptionColumnWidth = 160;
            SpecSheetName = "試験項目票３";
            SpecNameColumn = "C";
            SpecNumberColumns = "D,E,F";
            SpecDescriptionColumn = "I";
            SpecNumberSeparator = "-";
            SpecStartRow = 7;
            SpecEndRow = 0;
            SpecSplitMode = 0;
            SpecImportMode = 0;
            SpecSplitDelimiter = @"\n";
            RowManagementModeIndex = 0;
            EnableRowPositionCache = false;
            EnableImageDescriptions = false;
            ImageListDisplayModeIndex = 0;
            Key = Keys.Q;
            PreKey = Keys.Control;
            EnableTray = true;
            EnableOverlay = true;
            OverlayTime = "3000";
            ScreenKey = Keys.Q;
            ScreenPreKey = Keys.Alt;
            EnableCursor = false;
            EnableChangeCapture = false;
            OverlayX = 200;
            OverlayY = 150;
            EnableSetArrow = false;
            PixelFormatIndex = 0;
            CaptureModeIndex = 1;
            EnableWorkBookAutoSave = true;
            MSaveKey = Keys.S;
            MSavePreKey = Keys.Alt;
            AddSheetKey = Keys.W;
            AddSheetPreKey = Keys.Alt;
        }
    }

    public enum SaveFormat
    {
        PNG, JPG
    }

    public struct PositionSet
    {
        public System.Windows.HorizontalAlignment HorizontalAlignment { get; }
        public System.Windows.VerticalAlignment VerticalAlignment { get; }
        public PositionSet(System.Windows.HorizontalAlignment horizontalAlignment, System.Windows.VerticalAlignment verticalAlignment)
        {
            this.HorizontalAlignment = horizontalAlignment;
            this.VerticalAlignment = verticalAlignment;
        }
    }
}

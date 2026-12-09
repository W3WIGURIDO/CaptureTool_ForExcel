using System;
using System.Windows;

namespace CaptureTool
{
    public partial class DescriptionSplitWindow : Window
    {
        internal int SelectedMode { get; private set; }
        internal string SelectedDelimiter { get; private set; }

        public DescriptionSplitWindow(Settings settings)
        {
            InitializeComponent();
            modeBox.SelectedIndex = Math.Max(0, Math.Min(4, settings.SpecSplitMode));
            delimiterBox.Text = settings.SpecSplitDelimiter ?? @"\n";
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            SelectedMode = modeBox.SelectedIndex;
            SelectedDelimiter = delimiterBox.Text;
            DialogResult = true;
        }
    }
}

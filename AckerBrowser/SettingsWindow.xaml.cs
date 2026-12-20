using System.Windows;
using System.Windows.Controls;

namespace AckerBrowser;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        ThemeBox.SelectedItem = ThemeBox.Items.Cast<ComboBoxItem>().First(x => (string)x.Content == ThemeManager.Current.Theme);
        AccentBox.SelectedItem = AccentBox.Items.Cast<ComboBoxItem>().First(x => (string)x.Content == ThemeManager.Current.Accent);
        ThemeBox.SelectionChanged += SelectionChanged;
        AccentBox.SelectionChanged += SelectionChanged;
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeBox.SelectedItem is ComboBoxItem theme && AccentBox.SelectedItem is ComboBoxItem accent)
            ThemeManager.Apply(Application.Current, (string)theme.Content, (string)accent.Content);
    }

    private void Done_Click(object sender, RoutedEventArgs e) => Close();
}
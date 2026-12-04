using System.Windows;

namespace $safeprojectname$;

/// <summary>
/// Interaction logic for MainWindow.faml. FAML generates InitializeComponent and the named fields.
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        Greeting.Text = "Clicked!";
    }
}

using System.Windows;

namespace XamlUpgrade
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        public int Clicks;

        public MainWindow()
        {
            InitializeComponent();
            DataContext = new Person { Name = "Ada" };
        }

        private void OnGreet(object sender, RoutedEventArgs e)
        {
            Clicks++;
            Greeting.Text = "Clicked";
        }
    }

    public class Person
    {
        public string Name { get; set; }
    }
}

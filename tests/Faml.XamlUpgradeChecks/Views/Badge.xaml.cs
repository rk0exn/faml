using System.Windows;
using System.Windows.Controls;

namespace XamlUpgrade.Views
{
    public partial class Badge : UserControl
    {
        public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
            "Label", typeof(string), typeof(Badge), new PropertyMetadata("", (d, e) => ((Badge)d).Caption.Text = (string)e.NewValue));

        public Badge()
        {
            InitializeComponent();
        }

        public string Label
        {
            get { return (string)GetValue(LabelProperty); }
            set { SetValue(LabelProperty, value); }
        }
    }
}

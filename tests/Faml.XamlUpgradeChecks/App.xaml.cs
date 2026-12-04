using System;
using System.Windows;
using System.Windows.Threading;

namespace XamlUpgrade
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Shutdown(Checks.Run(this))));
        }
    }
}

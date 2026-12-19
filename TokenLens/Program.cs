using System.IO;
using System.Windows;

namespace TokenLens;

internal static class Program
{
    public static string Folder="";
    public static string CodexHome=Environment.GetEnvironmentVariable("CODEX_HOME") is {Length:>0} dir ? dir :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
    [STAThread]
    public static int Main(string[] args)
    {
        I18n.Configure(args);
        Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Codex-TokenLens");
        try
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            using var guard=new Mutex(true,@"Local\CodexTokenLensDesktop",out var first);
            using var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CodexTokenLensShow");
            if(!first){signal.Set();return 0;}
            var dashboard=new Dashboard(true);
            if(args.Contains("--projects")||args.Contains("--quota"))dashboard.ContentRendered+=ShowMenu;
            void ShowMenu(object? sender, EventArgs e)
            {
                dashboard.ContentRendered-=ShowMenu;
                if(args.Contains("--quota"))dashboard.ToggleQuota(dashboard,new RoutedEventArgs());
                else dashboard.ToggleProjects(dashboard,new RoutedEventArgs());
            }
            var registration=ThreadPool.RegisterWaitForSingleObject(signal,(_,_)=>app.Dispatcher.InvokeAsync(()=>
            {
                dashboard.WindowState=WindowState.Normal;
                dashboard.Activate();
            }),null,-1,false);
            int status=app.Run(dashboard);
            registration.Unregister(null);
            return status;
        }
        catch(Exception e)
        {
            MessageBox.Show(I18n.T("无法打开监视器。","Could not start TokenLens. ")+e.Message,"Codex-TokenLens",MessageBoxButton.OK,MessageBoxImage.Error);
            return 1;
        }
    }
}

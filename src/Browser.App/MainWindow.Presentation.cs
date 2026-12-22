using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Browser.App;

public sealed partial class MainWindow
{
    private bool _chromePainted, _layoutReady, _revealed;
    private async Task StartInterfaceAsync()
    {
        if (_playOpening) _ = PlayOpeningAsync();
        try { await InitAsync(); }
        catch(Exception error)
        {
            DebugLog.Write($"startup.failed {error}");
            StartupText.Text="Sol n’a pas pu ouvrir son interface. Fermez cette fenêtre et relancez le navigateur.";
            _interfaceShown.TrySetResult();
            _welcomeDrawn.TrySetResult();
        }
    }
    private void WirePresentation(UiBridge bridge, PageHost pages)
    {
        bridge.LayoutRequested+=layout=>
        {
            if(_beforeFullScreen.HasValue)return;
            _sidebar!.Apply(layout.Sidebar);
            Root.RowDefinitions[0].Height=new GridLength(layout.Header);
            SidebarGrip.Visibility=layout.Sidebar>1?Visibility.Visible:Visibility.Collapsed;
            _layoutReady=true;
            RevealInterface();
        };
        bridge.Painted+=()=>
        {
            _chromePainted=true;
            DebugLog.Write("startup.chrome.ready");
            RevealInterface();
        };
        pages.ContentPainted+=()=>DebugLog.Write("startup.content.ready");
    }
    private void RevealInterface()
    {
        if(_revealed||!_chromePainted||!_layoutReady)return;
        _revealed=true;
        StartupShield.Visibility=Visibility.Collapsed;
        _interfaceShown.TrySetResult();
        DebugLog.Write("startup.ready coordinated");
    }
}

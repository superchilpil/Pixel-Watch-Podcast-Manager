using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace PixelWatchPodcastManager.App;
public partial class MainWindow : Window
{
    public MainWindow() { InitializeComponent(); ShowPage("Dashboard"); }
    private void ShowPage(string page)
    {
        PageTitle.Text = page;
        PageSubtitle.Text = page switch { "Dashboard"=>"Manage your podcast library and Pixel Watch sync.", "Playlists"=>"Add and monitor independent YouTube playlists.", "Downloads"=>"Track new episodes and audio conversion jobs.", "Library"=>"Your local podcast collection is the source of truth.", "Watch & Sync"=>"Review transfers and queued watch deletions.", _=>"Configure paths, quality, and scheduling." };
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = page switch { "Dashboard"=>"Welcome to Pixel Watch Podcast Manager", "Playlists"=>"Playlist management is coming in the next milestone.", "Downloads"=>"Download queue will appear here.", "Library"=>"Your downloaded episodes will appear here.", "Watch & Sync"=>"Connect your Pixel Watch to browse files and synchronize.", _=>"Application settings will appear here." }, FontSize=20, FontWeight=FontWeights.SemiBold, Margin=new Thickness(0,0,0,12) });
        panel.Children.Add(new TextBlock { Text="Initial application shell. The next milestones add the downloader, SQLite-backed library, ADB device manager, and sync engine.", Foreground=new SolidColorBrush(Color.FromRgb(154,164,184)), TextWrapping=TextWrapping.Wrap, FontSize=14, MaxWidth=720 });
        if (page=="Watch & Sync") panel.Children.Add(new Border { Background=new SolidColorBrush(Color.FromRgb(34,42,57)), CornerRadius=new CornerRadius(8), Padding=new Thickness(18), Margin=new Thickness(0,24,0,0), Child=new TextBlock { Text="Deletion policy: deleting an episode from the PC library automatically queues its watch copy for deletion during the next sync. No keep-on-watch option.", TextWrapping=TextWrapping.Wrap, FontSize=14 } });
        PageContent.Content=panel;
    }
    private void Dashboard_Click(object s,RoutedEventArgs e)=>ShowPage("Dashboard");
    private void Playlists_Click(object s,RoutedEventArgs e)=>ShowPage("Playlists");
    private void Downloads_Click(object s,RoutedEventArgs e)=>ShowPage("Downloads");
    private void Library_Click(object s,RoutedEventArgs e)=>ShowPage("Library");
    private void Sync_Click(object s,RoutedEventArgs e)=>ShowPage("Watch & Sync");
    private void Settings_Click(object s,RoutedEventArgs e)=>ShowPage("Settings");
}
